namespace VRCGroupTools.Services;

public sealed record GroupSample(DateTimeOffset At, int? Members, int? Online);

public static class DashboardHistory
{
    // Retain the latest reading of each metric per UTC hour with its actual timestamp.
    public static List<GroupSample> Merge(IEnumerable<GroupSample> saved, GroupSample? sample, DateTimeOffset now) =>
        saved.Append(sample).OfType<GroupSample>()
            .Where(s => s.At <= now && s.At >= now.AddDays(-31) && (s.Members >= 0 || s.Online >= 0))
            .GroupBy(s => s.At.ToUnixTimeSeconds() / 3600)
            .SelectMany(Hour).OrderBy(s => s.At).ToList();

    private static IEnumerable<GroupSample> Hour(IEnumerable<GroupSample> samples)
    {
        var members = samples.Where(s => s.Members >= 0).MaxBy(s => s.At);
        var online = samples.Where(s => s.Online >= 0).MaxBy(s => s.At);
        if (members != null && members.At == online?.At)
        {
            yield return new(members.At, members.Members, online.Online);
            yield break;
        }
        if (members != null) yield return members with { Online = null };
        if (online != null) yield return online with { Members = null };
    }

    public static List<MemberHistoryPoint> Members(IEnumerable<GroupSample> samples, VrcMemberHistory? history, DateTimeOffset now) =>
        (history?.Points ?? []).Where(p => p.Timestamp >= now.AddDays(-31).ToUnixTimeSeconds() &&
            p.Timestamp <= now.ToUnixTimeSeconds() && p.Members >= 0)
        .Concat(samples.Where(s => s.Members >= 0).Select(s => new MemberHistoryPoint(s.At.ToUnixTimeSeconds(), s.Members)))
        .GroupBy(p => p.Timestamp).Select(g => g.Last()).OrderBy(p => p.Timestamp).ToList();

    public static string Change(List<MemberHistoryPoint> points, int? current, DateTime today)
    {
        var prior = points.LastOrDefault(p => DateTimeOffset.FromUnixTimeSeconds(p.Timestamp).LocalDateTime.Date == today.AddDays(-1));
        return current is int count && prior?.Members is int last
            ? (count - last).ToString("+#,0;-#,0;0") + " since yesterday" : "No prior day saved";
    }

    public static VrcMemberHistory Events(IEnumerable<AuditLogEntry> entries, string type, DateTime start, DateTime now)
    {
        var days = entries.Where(e => e.EventType == type && e.CreatedAt != default && e.CreatedAt.ToLocalTime() >= start &&
                e.CreatedAt.ToLocalTime() <= now)
            .DistinctBy(e => string.IsNullOrEmpty(e.Id) ? $"{e.CreatedAt.Ticks}:{e.TargetId}:{e.ActorId}" : e.Id)
            .GroupBy(e => e.CreatedAt.ToLocalTime().Date).ToDictionary(g => g.Key, g => g.Count());
        if (days.Count == 0) return new([]);
        return new(Enumerable.Range(0, (now.Date - start).Days + 1).Select(i => start.AddDays(i))
            .Select(d => new MemberHistoryPoint(new DateTimeOffset(d).ToUnixTimeSeconds(), days.GetValueOrDefault(d))).ToList());
    }
}
