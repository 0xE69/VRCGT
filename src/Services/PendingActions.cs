using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;

namespace VRCGroupTools.Services;

internal sealed record PendingItem(string Key, string Value, DateTime At, string Action, string User, string Role, string Incident)
{
    public string LastCheck { get; set; } = "Not checked";
    public string When => DateTime.SpecifyKind(At, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm");
    public string Details => string.Join("   ·   ", new[] { Action, User, Role, Incident }.Where(x => x.Length > 0));
}

internal sealed class PendingActions(Func<AppDbContext> open, string group)
{
    private PendingItem? _verified;
    internal bool Verified(PendingItem item) => _verified == item;

    internal async Task<List<PendingItem>> ReadAsync(bool archive = false)
    {
        using var db = open();
        string role = $"pending.role.{group}.", security = $"ps.{group}.", join = $"pj.{group}.";
        if (archive) { role="reviewed."+role; security="reviewed."+security; join="reviewed."+join; }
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
        foreach (var batch in items.Chunk(250))
        {
            var keys = batch.Select(i=>CheckKey(i.Key)).ToArray();
            var proof = await db.AppSettings.AsNoTracking().Where(x=>keys.Contains(x.Key))
                .ToDictionaryAsync(x=>x.Key);
            foreach(var item in batch)
                if(proof.TryGetValue(CheckKey(item.Key),out var check) && check.LastUpdated >= item.At)
                    item.LastCheck = $"{DateTime.SpecifyKind(check.LastUpdated,DateTimeKind.Utc).ToLocalTime():g} · {check.Value}";
        }
        return items;
    }

    private static string CheckKey(string key) => "proof." + key.Replace("reviewed.","");

    internal async Task<bool> ReopenAsync(PendingItem item)
    {
        if (!(await ReadAsync(true)).Contains(item)) return false;
        using var db=open();
        var original=item.Key["reviewed.".Length..];
        if (await db.AppSettings.AnyAsync(x=>x.Key==original)) return false;
        _verified=null;
        return await db.AppSettings.Where(x=>x.Key==item.Key && x.Value==item.Value)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Key,original))==1;
    }

    internal async Task<string> VerifyAsync(PendingItem row, IVRChatApiService api, Func<bool> current)
    {
        _verified = null;
        string result;
        try { result = await InspectAsync(row,api,current); }
        catch { result = "Verification unavailable. No confirmation recorded."; }
        if (!current() || !(await ReadAsync()).Any(i=>i.Key==row.Key && i.Value==row.Value)) { _verified=null; return "Reload before checking again."; }
        using var db=open();
        var key=CheckKey(row.Key);
        var proof=await db.AppSettings.SingleOrDefaultAsync(x=>x.Key==key);
        if(proof==null) db.AppSettings.Add(proof=new(){Key=key});
        proof.LastUpdated=DateTime.UtcNow;
        proof.Value=result;
        await db.SaveChangesAsync();
        row.LastCheck=$"{DateTime.Now:g} · {result}";
        return result;
    }

    private async Task<string> InspectAsync(PendingItem row, IVRChatApiService api, Func<bool> current)
    {
        _verified = null;
        if (!current() || !(await ReadAsync()).Any(i=>i.Key==row.Key && i.Value==row.Value) || !current()) return "Reload this list before verifying.";
        if (row.Role.Length == 0)
        {
            var requests = await api.GetGroupJoinRequestsAsync(group);
            if (!current()) return "Session changed.";
            var listed = requests.Any(r => r.UserId == row.User && "pj." + JoinDecisionJournal.Key(group,row.User,r.Identity)[8..] == row.Key);
            if (listed) _verified = row;
            return listed
                ? "The request is still listed. Review it in VRChat. No decision was repeated."
                : "No matching request is listed. This does not prove approval or rejection.";
        }
        var member = await api.GetGroupMemberAsync(group,row.User);
        if (!current() || member is not { HasVerifiedRoles:true, IsVerifiedMember:true } || member.UserId != row.User || !ApprovalPublisher.Id(row.Role, "grol") ||
            member.RoleIds.Any(id => !ApprovalPublisher.Id(id,"grol")))
            return "Membership could not be confirmed. The action remains pending.";
        _verified = row;
        var held = member.RoleIds.Contains(row.Role);
        return (held ? "Role currently held." : "Role currently absent.") +
            (row.Incident.Length > 0 ? " Review incident evidence in Member history before making changes." :
            " Use Members → Verify roles to refresh the roster and clear the pending change.");
    }

    internal async Task<bool> AcknowledgeAsync(PendingItem item)
    {
        if (!Verified(item) || item.Key.StartsWith("pending.role.") || !(await ReadAsync()).Any(i=>i.Key==item.Key && i.Value==item.Value)) return false;
        using var db = open();
        // Preserve both evidence and the separate anti-replay claim.
        return await db.AppSettings.Where(x => x.Key == item.Key && x.Value == item.Value)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Key, "reviewed." + item.Key)) == 1;
    }
}
