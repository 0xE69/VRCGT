using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

public sealed record PeopleRecord(string Subject, string Kind, string Text, string Author, string Avatar = "",
    string Evidence = "", string State = "Open", string Reviewer = "", DateTime? Reviewed = null)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTime Created { get; init; } = DateTime.UtcNow;
    public string When => Created.ToLocalTime().ToString("dd MMM yy HH:mm");
    public string Summary => Text.ReplaceLineEndings(" ");
}

public sealed record TeamGoals(int Days, int TargetHours, int HostingHours);
public sealed record StaffLeave(DateTime Start, DateTime End);

public sealed record PeopleEvent(DateTime Utc, string Source, string Detail)
{
    public string Summary => Detail?.ReplaceLineEndings(" ") ?? "";
    public string When => DateTime.SpecifyKind(Utc, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM yy HH:mm");
}

public sealed record TeamResult(string Id, string Member, string Observed, string Hosting, int Visits,
    int Warnings, int Kicks, int Bans, string Leave, string Progress);

public sealed class PeopleRecords(Func<AppDbContext> open, string group)
{
    private readonly string _root = ApprovalPublisher.Id(group, "grp")
        ? $"people.v1.{group}." : throw new ArgumentException("Choose a managed group.");

    public async Task SaveAsync(PeopleRecord entry)
    {
        if (!ApprovalPublisher.Id(entry.Subject, "usr") || !ApprovalPublisher.Id(entry.Author, "usr")
            || (entry.Avatar.Length != 0 && !ApprovalPublisher.Id(entry.Avatar, "avtr"))
            || entry.Kind is not ("Note" or "Report") || string.IsNullOrWhiteSpace(entry.Text)
            || entry.Text.Length > 2500 || entry.Evidence.Length > 32768)
            throw new ArgumentException("Check the user, avatar ID and report details.");
        await PutAsync("entry." + entry.Id, entry);
    }

    public async Task ReviewAsync(PeopleRecord entry, string reviewer, string state)
    {
        if (entry.Kind != "Report" || !ApprovalPublisher.Id(reviewer, "usr") || state is not ("Reviewed" or "Dismissed" or "Open"))
            throw new ArgumentException("Select a report to review.");
        using var db = open();
        var key = _root + "entry." + entry.Id;
        var replacement = entry with { State = state, Reviewer = reviewer, Reviewed = DateTime.UtcNow };
        var old = JsonSerializer.Serialize(entry);
        var json = JsonSerializer.Serialize(replacement);
        var count = await db.AppSettings.Where(x => x.Key == key && x.Value == old)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Value, json).SetProperty(x => x.LastUpdated, DateTime.UtcNow));
        if (count != 1) throw new InvalidOperationException("Report changed. Refresh and review it again.");
    }

    public async Task<List<PeopleRecord>> EntriesAsync()
    {
        using var db = open();
        var prefix = _root + "entry.";
        var items = await db.AppSettings.AsNoTracking().Where(e => e.Key.StartsWith(prefix))
            .Select(e => e.Value).ToListAsync();
        return items.Select(json => JsonSerializer.Deserialize<PeopleRecord>(json)!)
            .OrderByDescending(e => e.Created).ToList();
    }

    public async Task PutAsync<T>(string name, T value)
    {
        using var db = open();
        string key = _root + name;
        var row = await db.AppSettings.SingleOrDefaultAsync(r => r.Key == key);
        if (row == null) db.AppSettings.Add(row = new AppSettingEntity { Key = key });
        row.Value = JsonSerializer.Serialize(value);
        row.LastUpdated = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<T> GetAsync<T>(string name, T fallback)
    {
        using var db = open();
        string key = _root + name;
        var row = await db.AppSettings.AsNoTracking().SingleOrDefaultAsync(r => r.Key == key);
        return row == null ? fallback : JsonSerializer.Deserialize<T>(row.Value) ?? fallback;
    }

    public async Task<List<PeopleEvent>> TimelineAsync(string user)
    {
        using var db = open();
        var timeline = await db.AuditLogs.AsNoTracking().Where(e => e.GroupId == group && (e.ActorId == user || e.TargetId == user))
            .OrderByDescending(e => e.CreatedAt).Take(200)
            .Select(e => new PeopleEvent(e.CreatedAt, e.ActorId == user ? "Actor" : "Target", e.EventType + "  ·  " + e.Description)).ToListAsync();
        timeline.AddRange(await db.ModerationActions.AsNoTracking().Where(e => e.GroupId == group && e.TargetUserId == user)
            .Select(e => new PeopleEvent(e.ActionTime, e.ActionType, e.Reason)).ToListAsync());
        timeline.AddRange(await db.RoleSnapshots.AsNoTracking().Where(e => e.GroupId == group && e.UserId == user)
            .Select(e => new PeopleEvent(e.CreatedAt, "Role snapshot", e.RoleName)).ToListAsync());
        return timeline;
    }

    public async Task<List<TeamResult>> TeamAsync(StaffActivityReport report, TeamGoals goals,
        Dictionary<string, StaffLeave> leaves, DateTime startUtc, DateTime nowUtc)
    {
        using var db = open();
        var acts = (await db.ModerationActions.AsNoTracking().Where(e => e.GroupId == group &&
            e.ActionTime >= startUtc && e.ActionTime <= nowUtc)
            .Select(e => new { e.ActorUserId, e.ActionType }).ToListAsync()).ToLookup(e => e.ActorUserId);
        return report.Rows.Select(s =>
        {
            var leave = leaves.GetValueOrDefault(s.Id);
            var away = leave != null && leave.End.Date >= startUtc.ToLocalTime().Date && leave.Start.Date <= nowUtc.ToLocalTime().Date;
            var met = s.Observed > TimeSpan.Zero && s.Observed.TotalHours >= goals.TargetHours && s.Hosting.TotalHours >= goals.HostingHours;
            int Count(string kind) => acts[s.Id].Count(e => e.ActionType.Equals(kind, StringComparison.OrdinalIgnoreCase));
            return new TeamResult(s.Id, s.Name, s.ObservedText, s.HostingText, s.Visits.Count, Count("warning"), Count("kick"), Count("ban"),
                leave == null ? "—" : $"{leave.Start:dd MMM} – {leave.End:dd MMM}",
                away ? "Leave" : met ? "Review" : s.Observed == TimeSpan.Zero ? "No data" : "In progress");
        }).ToList();
    }
}
