using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

internal sealed class RoleChangeJournal(Func<AppDbContext> open)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string Prefix(string group) => $"pending.role.{group}.";
    private static string Key(string group, string user, string role) =>
        Prefix(group) + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(user + "/" + role)))[..40];

    public async Task<HashSet<string>> PendingAsync(string group)
    {
        using var db = open();
        string prefix = Prefix(group);
        var values = await db.AppSettings.Where(x => x.Key.StartsWith(prefix)).Select(x => x.Value).ToListAsync();
        return values.Select(v => v.Split('|')[0]).ToHashSet();
    }

    public async Task<bool> ChangeAsync(IVRChatApiService api, string group, string user, string role, bool add, Func<bool> valid)
    {
        await Gate.WaitAsync();
        try
        {
            using var db = open();
            string key = Key(group, user, role);
            if (await db.AppSettings.AnyAsync(x => x.Key == key))
                throw new InvalidOperationException("Previous role change unconfirmed. Choose Verify roles before retrying.");
            if (!valid()) return false;
            var entry = new AppSettingEntity { Key = key, Value = $"{user}|{role}|{add}|{Guid.NewGuid()}", LastUpdated = DateTime.UtcNow };
            db.AppSettings.Add(entry);
            await db.SaveChangesAsync();
            bool cancelledBeforeDispatch = false;
            bool Guard()
            {
                if (valid()) return true;
                cancelledBeforeDispatch = true;
                return false;
            }
            var success = Guard() && await api.ChangeIncidentRoleAsync(group, user, role, add, Guard);
            if (!success && !cancelledBeforeDispatch) return false;
            await db.AppSettings.Where(x => x.Key == key && x.Value == entry.Value).ExecuteDeleteAsync();
            return success;
        }
        finally { Gate.Release(); }
    }

    public async Task<List<string>?> VerifyAsync(IVRChatApiService api, string group, string user, Func<bool> valid)
    {
        await Gate.WaitAsync();
        try
        {
            using var db = open();
            string prefix = Prefix(group), member = user + "|";
            var rows = await db.AppSettings.AsNoTracking().Where(x => x.Key.StartsWith(prefix) &&
                x.Value.StartsWith(member)).ToListAsync();
            if (!valid()) return null;
            var live = await api.GetGroupMemberAsync(group, user);
            if (!valid() || live is not { IsVerifiedMember: true, HasVerifiedRoles: true } || live.UserId != user ||
                live.RoleIds == null || live.RoleIds.Any(id => !ApprovalPublisher.Id(id,"grol"))) return null;
            await using var tx = await db.Database.BeginTransactionAsync();
            foreach (var row in rows)
                await db.AppSettings.Where(x => x.Key == row.Key && x.Value == row.Value).ExecuteDeleteAsync();
            await tx.CommitAsync();
            return live.RoleIds;
        }
        finally { Gate.Release(); }
    }
}
