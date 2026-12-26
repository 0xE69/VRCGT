using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;

namespace VRCGroupTools.Services;

internal sealed record PendingItem(string Key, string Value, DateTime At, string Action, string User, string Role, string Incident)
{
    public string When => DateTime.SpecifyKind(At, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm");
    public string Details => string.Join("   ·   ", new[] { Action, User, Role, Incident }.Where(x => x.Length > 0));
}

internal sealed class PendingActions(Func<AppDbContext> open, string group)
{
    internal async Task<List<PendingItem>> ReadAsync()
    {
        using var db = open();
        string role = $"pending.role.{group}.", security = $"ps.{group}.", join = $"pj.{group}.";
        var rows = await db.AppSettings.AsNoTracking().Where(x => x.Key.StartsWith(role) ||
            x.Key.StartsWith(security) || x.Key.StartsWith(join)).OrderByDescending(x => x.LastUpdated).ToListAsync();
        List<PendingItem> items = [];
        foreach (var row in rows)
        {
            var parts = row.Value.Split('|');
            if (parts.Length < 3 || !ApprovalPublisher.Id(parts[0],"usr")) continue;
            bool request = row.Key.StartsWith(join), automatic = row.Key.StartsWith(security);
            items.Add(new(row.Key, row.Value, row.LastUpdated, request ? (parts[1]=="accept" ? "Approve join" : "Reject join")
                : automatic ? "Security removal" : parts[2]=="True" ? "Assign role" : "Remove role",
                parts[0], request ? "" : parts[1], automatic ? parts[2] : ""));
        }
        return items;
    }

    internal async Task<string> VerifyAsync(PendingItem row, IVRChatApiService api, Func<bool> current)
    {
        if (!current() || !(await ReadAsync()).Contains(row) || !current()) return "Reload this list before verifying.";
        if (row.Role.Length == 0)
        {
            var requests = await api.GetGroupJoinRequestsAsync(group);
            if (!current()) return "Session changed.";
            return requests.Any(r => r.UserId == row.User && "pj." + JoinDecisionJournal.Key(group,row.User,r.Identity)[8..] == row.Key)
                ? "The request is still listed. Review it in VRChat. No decision was repeated."
                : "No matching request is listed. This does not prove approval or rejection.";
        }
        var member = await api.GetGroupMemberAsync(group,row.User);
        if (!current() || member is not { HasVerifiedRoles:true, IsVerifiedMember:true } || member.UserId != row.User)
            return "Membership could not be confirmed. The action remains pending.";
        var held = member.RoleIds.Contains(row.Role);
        return (held ? "Role currently held." : "Role currently absent.") +
            (row.Incident.Length > 0 ? " Review incident evidence in Member history before making changes." :
            " Use Members → Verify roles to refresh the roster and clear the pending change.");
    }

    internal async Task<bool> AcknowledgeAsync(PendingItem item)
    {
        if (item.Key.StartsWith("pending.role.") || !(await ReadAsync()).Contains(item)) return false;
        using var db = open();
        // Preserve both evidence and the separate anti-replay claim.
        return await db.AppSettings.Where(x => x.Key == item.Key && x.Value == item.Value)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Key, "reviewed." + item.Key)) == 1;
    }
}
