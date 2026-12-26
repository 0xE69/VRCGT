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

    internal sealed record Slot(Guid Id, string Name, DateTime Start, DateTime End, string Host, string Status, int Available)
    {
        public string Label => $"{Start:ddd dd MMM HH:mm}   {Name}   ·   {Status}   ·   {Available} without recorded leave";
    }

    internal static bool Overlaps(Slot a,Slot b) => a.Id != b.Id &&
        a.Start.ToUniversalTime() < b.End.ToUniversalTime() && b.Start.ToUniversalTime() < a.End.ToUniversalTime();

    internal static string Observation(Slot slot,List<StaffVisit>? visits,DateTime now,DateTime? reset)
    {
        var from = slot.Start.ToUniversalTime();
        var until = slot.End.ToUniversalTime();
        var planned = StaffActivityReport.Clock(until-from);
        if (from>now) return $"Planned {planned} · Future event";
        if (slot.Host=="" || visits==null || reset>=until) return $"Planned {planned} · No observation data";
        var report=StaffActivityReport.Build("",new Dictionary<string,string>{{slot.Host,"Host"}},visits,[],
            reset>from ? reset.Value : from,until>now ? now : until);
        return $"Planned {planned} · Host observed {report.CoverageText} in group rooms during this window";
    }

    internal static List<Slot> Plan(IEnumerable<CalendarEvent> events, string group, DateTime now,
        Dictionary<string,string> staff, Dictionary<string,StaffLeave> leave, Dictionary<Guid,string> hosts)
    {
        List<Slot> result = [];
        foreach (var e in events.Where(e => e.GroupId == group))
        {
            if (!ScheduleTime.TryUtc(e.StartTime,e.TimeZoneId,out var start) || start < now ||
                !ScheduleTime.TryUtc(e.EndTime,e.TimeZoneId,out var end) || end <= start) continue;
            var local = start.ToLocalTime();
            var until = end.ToLocalTime();
            bool Away(string user) => leave.TryGetValue(user,out var period) &&
                period.Start.Date <= until.AddTicks(-1).Date && period.End.Date >= local.Date;
            var id = hosts.GetValueOrDefault(e.Id,"");
            var status = id == "" ? "Needs host" : !staff.TryGetValue(id,out var name) ? "Host no longer on staff" :
                Away(id) ? $"On leave · {name}" : $"Host · {name}";
            result.Add(new(e.Id,e.Name.ReplaceLineEndings(" ") + (e.SeriesLabel=="" ? "" : " · "+e.SeriesLabel),local,until,id,status,staff.Keys.Count(user => !Away(user))));
        }
        return result.Select(slot => slot.Host.Length > 0 && result.Any(other =>
                other.Host == slot.Host && Overlaps(slot,other))
            ? slot with { Status = "Overlap · " + slot.Status } : slot).OrderBy(e => e.Start.ToUniversalTime()).ToList();
    }

    private static async Task<List<GroupMember>?> VerifiedRosterAsync(ICacheService cache, string group)
    {
        var ledger = (cache as CacheService)?.Roster;
        var snapshot = ledger == null ? null : await ledger.ReadMembershipAsync(group);
        if (ledger != null && snapshot is not { IsComplete:true, RolesComplete:true }) return null;
        var rows = await cache.LoadAsync<List<GroupMember>>("group_members_" + group);
        if (ledger != null && (await ledger.ReadMembershipAsync(group))?.Revision != snapshot?.Revision) return null;
        return rows;
    }

    internal static async Task<(List<Slot> Slots, Dictionary<string,string> Staff, Dictionary<string,StaffLeave> Leave)> PlanningAsync(
        GroupConfiguration config, ICacheService cache, ICalendarEventService calendar, PeopleRecords store, bool recent = false)
    {
        var staff = new Dictionary<string,string>(config.StaffMembers);
        if (config.StaffRoles.Count > 0)
        {
            var roster = await VerifiedRosterAsync(cache, config.GroupId)
                ?? throw new InvalidOperationException("Refresh members before assigning staff.");
            foreach (var member in roster.Where(m => m.RoleIds?.Any(config.StaffRoles.ContainsKey) == true))
                staff[member.UserId] = member.DisplayName;
        }
        var leave = await store.GetAsync("leave", new Dictionary<string,StaffLeave>());
        var hosts = await store.GetAsync("event-hosts",new Dictionary<Guid,string>());
        return (Plan(await calendar.GetEventsAsync(),config.GroupId,recent ? DateTime.UtcNow.AddDays(-7) : DateTime.UtcNow,staff,leave,hosts),staff,leave);
    }

    internal static string OpenCases(IEnumerable<PeopleRecord> entries) =>
        $"{entries.Count(e => e.Kind == "Report" && e.State == "Open")} open reports";

    internal static async Task<ShiftHandover> LoadAsync(GroupConfiguration config, ICacheService cache,
        ICalendarEventService? calendar, Func<AppDbContext> open)
    {
        var group = config.GroupId;
        var now = DateTime.UtcNow;
        var result = Empty;
        try
        {
            if (calendar != null)
            {
                result = result with { Events = Upcoming(await calendar.GetEventsAsync(), group, now) };
                var plan = await PlanningAsync(config,cache,calendar,new PeopleRecords(open,group));
                if (plan.Slots.Count > 0) result = result with { Events = string.Join("\n",plan.Slots.Take(2)
                    .Select(s => $"{s.Start:ddd HH:mm}  {s.Status} · {s.Name}")) };
            }
        }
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
                var roster = await VerifiedRosterAsync(cache, group);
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
