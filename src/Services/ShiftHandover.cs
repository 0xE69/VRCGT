using VRCGroupTools.Data;
using VRCGroupTools.Models;

namespace VRCGroupTools.Services;

internal sealed record ShiftHandover(string Events, string Coverage, string Cases)
{
    internal static readonly ShiftHandover Empty = new("Calendar unavailable", "No observation data", "Cases unavailable");

    internal static string Upcoming(IEnumerable<CalendarEvent> calendar, string group, DateTime utc)
    {
        var next = calendar.Where(e => e.GroupId == group)
            .Select(e => (e.Name, At: ScheduleTime.TryUtc(e.StartTime, e.TimeZoneId, out var at) ? at : DateTime.MinValue))
            .Where(e => e.At >= utc).OrderBy(e => e.At).Take(2)
            .Select(e => $"{e.At.ToLocalTime():ddd dd MMM HH:mm}  {e.Name.ReplaceLineEndings(" ")}").ToList();
        return next.Count == 0 ? "No upcoming events" : string.Join("\n", next);
    }

    internal static string OpenCases(IEnumerable<PeopleRecord> entries) =>
        $"{entries.Count(e => e.Kind == "Report" && e.State == "Open")} open reports";

    internal static async Task<ShiftHandover> LoadAsync(GroupConfiguration config, ICacheService cache,
        ICalendarEventService? calendar, Func<AppDbContext> open)
    {
        var group = config.GroupId;
        var now = DateTime.UtcNow;
        var result = Empty;
        try { if (calendar != null) result = result with { Events = Upcoming(await calendar.GetEventsAsync(), group, now) }; }
        catch { /* The other sections are independent. */ }
        try
        {
            var cases = await Task.Run(() => new PeopleRecords(open, group).EntriesAsync());
            result = result with { Cases = OpenCases(cases) };
        }
        catch { /* Keep unavailable distinct from zero. */ }
        try
        {
            var staff = new Dictionary<string, string>(config.StaffMembers);
            if (config.StaffRoles.Count > 0)
            {
                var roster = await cache.LoadAsync<List<GroupMember>>("group_members_" + group);
                if (roster == null) return result with { Coverage = "Refresh members for coverage" };
                foreach (var member in roster.Where(m => m.RoleIds?.Any(config.StaffRoles.ContainsKey) == true))
                    staff[member.UserId] = member.DisplayName;
            }
            if (staff.Count == 0) return result with { Coverage = "No staff selected" };
            var visits = await cache.LoadAsync<List<StaffVisit>>("staff_visits_v1_" + group);
            if (visits == null || visits.Count == 0) return result;
            var start = now.AddHours(-24);
            if (config.StaffHistoryFromUtc is { } reset && reset > start) start = reset;
            var report = await Task.Run(() => StaffActivityReport.Build(group, staff, visits, [], start, now));
            result = result with { Coverage = $"{report.Present} staff · {report.CoverageText} covered" };
        }
        catch { /* Leave observation status unavailable. */ }
        return result;
    }
}
