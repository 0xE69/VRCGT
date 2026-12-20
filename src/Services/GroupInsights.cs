using System.Globalization;

namespace VRCGroupTools.Services;

public sealed record DailyInsight(DateTime Day, int? Members, int Joins, int Leaves, int Kicks, int Bans,
    int Warnings, int Invites, int Visits, double StaffHours)
{
    public string Date => Day.ToString("dd MMM yy");
}

public sealed record PopularWorld(string Name, string WorldId, int Visits, int Rooms, string Peak);

public sealed record LiveInsight(HistoryRoom Room, int RecentStaff, DateTime AsOf)
{
    public string Name => Room.WorldName;
    public string Details => Room.Summary;
    public string Opener => Room.Opener;
    public string Population => $"{Room.Players?.ToString() ?? "?"} / {(Room.World is { Capacity: > 0 } w ? w.Capacity.ToString() : "?")}";
    public bool Full => Room.World is { Capacity: > 0 } w && Room.Players >= w.Capacity;
    public bool Older => Room.OpenedUtc <= AsOf.AddHours(-2);
    public string Age => Room.OpenedUtc is DateTime start && start <= AsOf
        ? $"{(int)(AsOf-start).TotalHours}h {(AsOf-start).Minutes}m" : "Unknown";
    public string Staff => RecentStaff > 0 ? $"{RecentStaff} seen" : "Unobserved";
    public bool Matches(int index) => index switch
    {
        1 => Full, 2 => RecentStaff == 0, 3 => Older, 4 => Room.Queue, _ => true
    };
}

public sealed record GroupInsights(List<DailyInsight> Days, List<PopularWorld> Worlds, List<LiveInsight> Live,
    VrcMemberHistory History, string Retention, string Growth, string Peak, string FollowThrough)
{
    private static string PeakHour(IEnumerable<DateTime> times) => times.GroupBy(t => t.ToLocalTime().Hour)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => $"{g.Key:00}:00").FirstOrDefault() ?? "—";

    public static GroupInsights Build(DateTime now, int days, IEnumerable<AuditLogEntry> logs, List<HistoryRoom> rooms,
        List<StaffVisit> visits, VrcMemberHistory? history)
    {
        var first = now.ToLocalTime().Date.AddDays(1 - days);
        var start = first.ToUniversalTime();
        var dedup = new HashSet<string>();
        var events = logs.Where(e => e.CreatedAt >= start && e.CreatedAt <= now &&
                (string.IsNullOrEmpty(e.Id) || dedup.Add(e.Id)))
            .Select(e => (Kind: e.EventType.Replace("group.member.", "group.user."), Id: e.TargetId, Time: e.CreatedAt))
            .OrderBy(e => e.Time).ToList();
        var daily = events.ToLookup(e => e.Time.ToLocalTime().Date);
        var samples = (history?.Points ?? []).Where(p => p.Members >= 0 &&
            p.Timestamp >= new DateTimeOffset(start).ToUnixTimeSeconds() && p.Timestamp <= new DateTimeOffset(now).ToUnixTimeSeconds())
            .OrderBy(p => p.Timestamp).ToList();
        var counts = samples.GroupBy(p => DateTimeOffset.FromUnixTimeSeconds(p.Timestamp).LocalDateTime.Date)
            .ToDictionary(g => g.Key, g => g.Last().Members);
        var joins = rooms.SelectMany(r => r.Joins.Where(j => j.AtUtc >= start && j.AtUtc <= now)
            .Select(j => (Room:r, Join:j))).ToList();
        var attendance = joins.ToLookup(j => j.Join.AtUtc.ToLocalTime().Date);
        var worlds = joins.GroupBy(x => x.Room.Address.WorldId)
            .Select(g => new PopularWorld(g.First().Room.WorldName, g.Key, g.Count(), g.Select(j => j.Room).Distinct().Count(),
                PeakHour(g.Select(j => j.Join.AtUtc))))
            .OrderByDescending(w => w.Visits).ToList();
        var staffHours = new Dictionary<DateTime, double>();
        foreach (var visit in visits)
        {
            var cursor = visit.StartUtc < start ? start : visit.StartUtc;
            var end = visit.EndUtc > now ? now : visit.EndUtc;
            while (cursor < end)
            {
                var day = cursor.ToLocalTime().Date;
                var until = day.AddDays(1).ToUniversalTime();
                if (until > end) until = end;
                if (until <= cursor) break;
                staffHours[day] = staffHours.GetValueOrDefault(day) + (until - cursor).TotalHours;
                cursor = until;
            }
        }

        var result = new List<DailyInsight>();
        for (var date = first; date <= now.ToLocalTime().Date; date = date.AddDays(1))
        {
            var rows = daily[date];
            int Count(string kind) => rows.Count(e => e.Kind == kind);
            result.Add(new(date, counts.GetValueOrDefault(date), Count("group.user.join"), Count("group.user.leave"),
                Count("group.user.kick") + Count("group.instance.kick"), Count("group.user.ban"),
                Count("group.instance.warn") + Count("group.user.warn"), Count("group.invite.create") + Count("group.user.invite"),
                attendance[date].Count(), Math.Round(staffHours.GetValueOrDefault(date), 2)));
        }

        var known = events.Where(e => e.Id?.StartsWith("usr_", StringComparison.Ordinal) == true).ToLookup(e => e.Id!);
        var cohort = known.Select(g => new { Rows = g, Joined = g.Where(e => e.Kind == "group.user.join")
            .Select(e => (DateTime?)e.Time).FirstOrDefault() }).Where(x => x.Joined.HasValue).ToList();
        string RetentionAt(int n)
        {
            var eligible = cohort.Where(c => c.Joined <= now.AddDays(-n)).ToList();
            var retained = eligible.Count(c => !c.Rows.Any(e => e.Time >= c.Joined && e.Time <= c.Joined!.Value.AddDays(n) &&
                e.Kind is "group.user.leave" or "group.user.kick" or "group.user.ban"));
            return eligible.Count == 0 ? $"{n}d —" : $"{n}d {retained}/{eligible.Count}";
        }
        var invited = known.Where(g => g.Any(e => e.Kind is "group.invite.create" or "group.user.invite")).ToList();
        int later = invited.Count(g => g.Any(e => e.Kind == "group.user.join" &&
            e.Time > g.First(x => x.Kind is "group.invite.create" or "group.user.invite").Time));
        var current = visits.Where(v => v.Boundary == "Last log entry" && v.EndUtc >= now.AddMinutes(-5) && v.EndUtc <= now)
            .ToLookup(v => v.Room);
        var live = rooms.Where(r => r.Live).Select(r => new LiveInsight(r,
            current[r.Address.Key].Where(v => r.OpenedUtc == null || v.EndUtc >= r.OpenedUtc)
                .Select(v => v.UserId).Distinct().Count(), now)).OrderByDescending(x => x.Room.Players).ToList();
        return new(result, worlds, live, new(samples), string.Join("   ·   ", new[] { 7, 30, 90 }.Select(RetentionAt)),
            samples.Count > 1 ? (samples[^1].Members!.Value - samples[0].Members!.Value).ToString("+#,0;-#,0;0") : "—",
            PeakHour(joins.Select(j => j.Join.AtUtc)), invited.Count == 0 ? "—" : $"{later}/{invited.Count}");
    }

    public string Csv() => "Local date,Members,Joins,Leaves,Kicks,Bans,Warnings,Invitations,Recorded visits,Observed staff hours\r\n" +
        string.Join("\r\n", Days.Select(d => FormattableString.Invariant(
            $"{d.Day:yyyy-MM-dd},{d.Members},{d.Joins},{d.Leaves},{d.Kicks},{d.Bans},{d.Warnings},{d.Invites},{d.Visits},{d.StaffHours}")));
}
