using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

internal sealed class JoinDecisionJournal(Func<AppDbContext> open)
{
    private static string Prefix(string group) => $"join.v1.{group}.";
    internal static string Key(string group, string user, string? created) => Prefix(group) +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(user + "|" + created)))[..40];

    internal async Task<Dictionary<string,string>> ReadAsync(string group, IEnumerable<GroupJoinRequest> requests)
    {
        using var db = open();
        var keys = requests.Select(r => Key(group, r.UserId, r.Identity)).Distinct().ToArray();
        var results = new Dictionary<string,string>();
        foreach (var batch in keys.Chunk(300))
            foreach (var row in await db.AppSettings.AsNoTracking().Where(x => batch.Contains(x.Key)).ToListAsync())
                results[row.Key] = row.Value;
        return results;
    }

    internal async Task<JoinDecision> SendAsync(string group, string user, string? created, string action,
        Func<bool> valid, IVRChatApiService api)
    {
        using var db = open();
        var key = Key(group, user, created);
        var claim = $"{action}|{Guid.NewGuid()}";
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var row = await db.AppSettings.SingleOrDefaultAsync(x => x.Key == key);
            if (!valid()) return JoinDecision.Stopped;
            if (row != null && row.Value != action + "|refused") return JoinDecision.Unknown;
            if (row == null) db.AppSettings.Add(row = new AppSettingEntity { Key = key });
            var pending = "pj." + key[8..];
            var marker = await db.AppSettings.SingleOrDefaultAsync(x => x.Key == pending);
            if (marker == null) db.AppSettings.Add(marker = new AppSettingEntity { Key = pending });
            marker.Value = user + "|" + claim;
            marker.LastUpdated = DateTime.UtcNow;
            row.Value = claim;
            row.LastUpdated = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        var result = valid() ? await api.DecideJoinAsync(group, user, action, valid) : JoinDecision.Stopped;
        await using var finish = await db.Database.BeginTransactionAsync();
        var owned = db.AppSettings.Where(x => x.Key == key && x.Value == claim);
        if (result == JoinDecision.Stopped) await owned.ExecuteDeleteAsync();
        else if (result is JoinDecision.Rejected or JoinDecision.Confirmed)
        {
            var outcome = action + (result == JoinDecision.Confirmed ? "|confirmed" : "|refused");
            await owned.ExecuteUpdateAsync(x => x.SetProperty(r => r.Value, outcome));
        }
        if (result != JoinDecision.Unknown)
            await db.AppSettings.Where(x => x.Key == "pj." + key.Substring(8) && x.Value == user + "|" + claim).ExecuteDeleteAsync();
        await finish.CommitAsync();
        return result;
    }
}
