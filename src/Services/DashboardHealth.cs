using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;

namespace VRCGroupTools.Services;

internal sealed record HealthSection(string Title, List<string> Rows, string? Error = null)
{
    public string Label => Title + " · " + (Error == null ? Rows.Count.ToString("N0") : "Unavailable");
}

internal sealed class DashboardHealth(Func<AppDbContext> open)
{
    internal async Task<List<HealthSection>> ReadAsync(string group, RecoveryService? recovery = null)
    {
        List<HealthSection> sections = [];
        try
        {
            using var db = open();
            await db.Database.OpenConnectionAsync();
            using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='GroupMembershipSnapshots'";
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0) throw new InvalidOperationException();
            cmd.CommandText = "SELECT Snapshot FROM GroupMembershipSnapshots WHERE GroupId=$group";
            var p = cmd.CreateParameter(); p.ParameterName = "$group"; p.Value = group; cmd.Parameters.Add(p);
            var snapshot = System.Text.Json.JsonSerializer.Deserialize<GroupMembershipSnapshot>((string)(await cmd.ExecuteScalarAsync())!);
            if (snapshot?.GroupId != group) throw new InvalidOperationException();
            sections.Add(new("Roster conflicts", snapshot.ConflictUtc is DateTime at ?
                [$"{at.ToLocalTime():g} · Older refresh discarded · roster revision {snapshot.Revision}"] : []));
            sections.Add(new("Invitation holds", (snapshot.Held ?? []).Order().Select(u => u + " · Removed · held until a verified rejoin").ToList()));
        }
        catch (Exception)
        {
            foreach (var label in new[] { "Roster conflicts", "Invitation holds" })
                sections.Add(new(label, [], "No readable roster. Refresh Members first."));
        }
        try
        {
            var pending = await new PendingActions(open, group).ReadAsync();
            sections.Add(new("Pending actions", pending.Select(x => $"{x.When} · {x.Action} · {x.User} · {x.Role} · {x.Key}").ToList()));
        }
        catch (Exception) { sections.Add(new("Pending actions", [], "Could not read action history.")); }
        try
        {
            var deliveries = await new DeliveryHistory(open).PageAsync(group);
            var rows = deliveries.Rows.Where(r => r.State != DeliveryState.Delivered).Select(r => $"{r.When} · {r.Outcome} · {r.EventId}").ToList();
            if (deliveries.Skipped > 0) rows.Add($"Unreadable receipts · {deliveries.Skipped}");
            sections.Add(new("Delivery issues", rows));
        }
        catch (Exception) { sections.Add(new("Delivery issues", [], "Could not read delivery history.")); }
        if (recovery != null)
        {
            try
            {
                var latest = recovery.List().FirstOrDefault();
                sections.Add(latest == null ? new("Backup differences", [], "No encrypted backup yet.") :
                    new($"Backup {latest.Created:g}", recovery.GroupDifferences(latest.File, group)));
            }
            catch (Exception) { sections.Add(new("Backup differences", [], "Backup comparison failed. Check recovery settings.")); }
        }
        return sections;
    }
}
