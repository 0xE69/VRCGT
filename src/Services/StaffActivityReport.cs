using System.Text;

namespace VRCGroupTools.Services;

public sealed record VisitDetail(DateTime StartUtc, DateTime EndUtc, TimeSpan Hosting, string Role, string Boundary, string Number)
{
    public string When => StartUtc.ToLocalTime().ToString("dd MMM HH:mm");
    public string Until => EndUtc.ToLocalTime().ToString("dd MMM HH:mm");
    public string Duration => StaffActivityReport.Clock(EndUtc - StartUtc);
    public string HostTime => Role == "Host" ? StaffActivityReport.Clock(Hosting) : Role;
}

public sealed record HostedRoom(string Number, DateTime CreatedUtc, DateTime? ClosedUtc)
{
    public string When => CreatedUtc.ToLocalTime().ToString("dd MMM HH:mm");
    public string Until => ClosedUtc?.ToLocalTime().ToString("dd MMM HH:mm") ?? "No close record";
    public string Duration => ClosedUtc.HasValue ? StaffActivityReport.Clock(ClosedUtc.Value - CreatedUtc) : "—";
}

public sealed record StaffRow(string Id, string Name, TimeSpan Observed, TimeSpan Hosting, TimeSpan RoomLifetime,
    IReadOnlyList<HostedRoom> Rooms, IReadOnlyList<VisitDetail> Visits)
{
    public int Opened => Rooms.Count;
    public int Timed => Rooms.Count(r => r.ClosedUtc.HasValue);
    public string ObservedText => StaffActivityReport.Clock(Observed);
    public string HostingText => Hosting == TimeSpan.Zero && Visits.Any(v => v.Role == "Unknown")
        ? "Unknown" : StaffActivityReport.Clock(Hosting);
    public string LifetimeText => Timed == 0 ? "—" : StaffActivityReport.Clock(RoomLifetime);
    public string RoomCount => $"{Timed} / {Opened}";
}

public sealed record StaffActivityReport(IReadOnlyList<StaffRow> Rows, TimeSpan Coverage)
{
    public int Present => Rows.Count(s => s.Observed > TimeSpan.Zero);
    public int Opened => Rows.Sum(s => s.Opened);
    public string TotalTime => Clock(TimeSpan.FromTicks(Rows.Sum(s => s.Observed.Ticks)));
    public string CoverageText => Clock(Coverage);
    public static string Clock(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";

    private sealed record Room(string Number, string? Opener, DateTime Created, DateTime? Closed, DateTime Until);
    private static string Number(string key) => "#" + key.Split(':').ElementAtOrDefault(1);

    public static List<StaffVisit> Merge(IEnumerable<StaffVisit> previous, IEnumerable<StaffVisit> latest,
        DateTime floor, DateTime now)
    {
        // A growing log replaces its previous unfinished visit. A real end marker
        // wins if two snapshots of the same session disagree.
        return previous.Concat(latest).Where(v => v.EndUtc > floor && v.StartUtc < v.EndUtc && v.EndUtc <= now)
            .Select(v => v.StartUtc < floor ? v with { StartUtc = floor } : v)
            .GroupBy(v => (v.UserId, v.Room, v.StartUtc))
            .Select(g => g.OrderByDescending(v => v.Boundary != "Last log entry").ThenByDescending(v => v.EndUtc).First())
            .OrderBy(v => v.StartUtc).ToList();
    }

    public static StaffActivityReport Build(string groupId, IReadOnlyDictionary<string, string> staff,
        IEnumerable<StaffVisit> visits, IEnumerable<AuditLogEntry> logs, DateTime fromUtc, DateTime now)
    {
        var rooms = new Dictionary<string, List<Room>>();
        foreach (var events in logs.Where(e => e.CreatedAt != default && e.CreatedAt <= now &&
                     e.EventType is "group.instance.create" or "group.instance.close" or "group.instance.delete")
                 .GroupBy(e => GroupActivityReader.RoomKey(e.TargetId, groupId)))
        {
            if (events.Key == null) continue;
            var history = rooms[events.Key] = [];
            var timeline = events.OrderBy(e => e.CreatedAt).GroupBy(e => e.CreatedAt).ToArray();
            for (int i = 0; i < timeline.Length; i++)
            {
                var entries = timeline[i];
                if (entries.Any(e => e.EventType != "group.instance.create")) continue;
                var creators = entries.Select(e => e.ActorId?.ToLowerInvariant()).Distinct().ToArray();
                var opener = creators.Length == 1 && InstanceOpeners.IsUserId(creators[0]) ? creators[0] : null;
                var next = timeline.ElementAtOrDefault(i + 1);
                DateTime? closed = next != null && next.All(e => e.EventType != "group.instance.create") ? next.Key : null;
                history.Add(new(Number(events.Key), opener, entries.Key, closed, next?.Key ?? now));
            }
        }

        var openings = rooms.Values.SelectMany(list => list)
            .Where(r => r.Opener != null && r.Created >= fromUtc).ToLookup(r => r.Opener!);
        var attendance = visits.Where(v => staff.ContainsKey(v.UserId) && v.EndUtc > fromUtc && v.StartUtc < now)
            .Select(v => v with { StartUtc = Max(v.StartUtc, fromUtc), EndUtc = Min(v.EndUtc, now) })
            .Where(v => v.EndUtc > v.StartUtc).ToLookup(v => v.UserId);
        var result = new List<StaffRow>();
        foreach (var (id, name) in staff)
        {
            var details = new List<VisitDetail>();
            var hosting = new List<(DateTime, DateTime)>();
            foreach (var visit in attendance[id].OrderByDescending(v => v.StartUtc))
            {
                var candidates = rooms.GetValueOrDefault(visit.Room)?.Where(r =>
                    r.Created < visit.EndUtc && r.Until > visit.StartUtc).ToList();
                var room = candidates?.Count == 1 ? candidates[0] : null;
                var role = room?.Opener == null ? "Unknown" : room.Opener == id ? "Host" : "Staff";
                var duration = TimeSpan.Zero;
                if (room?.Opener == id)
                {
                    var start = Max(room.Created, visit.StartUtc);
                    var end = Min(room.Until, visit.EndUtc);
                    hosting.Add((start, end));
                    duration = end - start;
                }
                details.Add(new(visit.StartUtc, visit.EndUtc, duration, role, visit.Boundary, Number(visit.Room)));
            }
            var opened = openings[id].OrderByDescending(r => r.Created)
                .Select(r => new HostedRoom(r.Number, r.Created, r.Closed)).ToList();
            result.Add(new(id, name, Union(details.Select(v => (v.StartUtc, v.EndUtc))), Union(hosting),
                TimeSpan.FromTicks(opened.Where(r => r.ClosedUtc.HasValue).Sum(r => (r.ClosedUtc!.Value - r.CreatedUtc).Ticks)), opened, details));
        }
        return new(result.OrderByDescending(s => s.Observed).ThenBy(s => s.Name).ToList(),
            Union(result.SelectMany(r => r.Visits).Select(v => (v.StartUtc, v.EndUtc))));
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static TimeSpan Union(IEnumerable<(DateTime Start, DateTime End)> intervals)
    {
        var end = DateTime.MinValue;
        var sum = TimeSpan.Zero;
        foreach (var interval in intervals.OrderBy(i => i.Start))
        {
            if (interval.End <= end) continue;
            sum += interval.End - Max(interval.Start, end);
            end = interval.End;
        }
        return sum;
    }

    public string Csv()
    {
        static string Cell(string text)
        {
            var s = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        var csv = new StringBuilder("Staff,VRChat ID,Observed seconds,Host seconds,Visits,Unknown opener visits,Rooms opened,Timed rooms,Room lifetime seconds\r\n");
        foreach (var row in Rows)
            csv.AppendLine(string.Join(",", Cell(row.Name), Cell(row.Id), (long)row.Observed.TotalSeconds,
                (long)row.Hosting.TotalSeconds, row.Visits.Count, row.Visits.Count(v => v.Role == "Unknown"),
                row.Opened, row.Timed, (long)row.RoomLifetime.TotalSeconds));
        return csv.ToString();
    }
}
