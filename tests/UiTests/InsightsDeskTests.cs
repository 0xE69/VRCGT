using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class InsightsDeskTests
{
    public static void Run(MainViewModel main, PreviewServices services, string output)
    {
        var now = new DateTime(2026, 12, 15, 14, 30, 0, DateTimeKind.Utc);
        const string user = "usr_11111111-1111-1111-1111-111111111111";
        var room = new HistoryRoom(new("wrld_11111111-1111-1111-1111-111111111111:12345", "eu", "public", false))
        {
            Title = "Lakeside", World = new WorldInfo { Name = "Lakeside", Capacity = 32 },
            OpenedUtc = now.AddHours(-3), Opener = "Skylar", Live = true, Players = 32,
            Joins = [new(now.AddHours(-2), "River", user), new(now.AddDays(-42), "Aster", user)]
        };
        AuditLogEntry Event(string id, string kind, int ago) =>
            new() { Id = id, EventType = kind, TargetId = user, CreatedAt = now.AddDays(-ago) };
        var report = GroupInsights.Build(now, 30, [Event("invite","group.invite.create", 12),
            Event("first","group.member.join", 11), Event("first","group.user.join", 11), Event("leave","group.user.leave", 2),
            Event("old","group.user.ban", 42)], [room], [new(user, room.Address.Key, now.AddHours(-2), now, "Last log entry")],
            new(Enumerable.Range(0, 30).Select(i => new MemberHistoryPoint(
                new DateTimeOffset(now.AddDays(-i)).ToUnixTimeSeconds(), 1300 - i * 4 + i % 4)).ToList()));
        if (report.Days.Count != 30 || report.Days.Sum(d => d.Joins) != 1 || report.Days.Sum(d => d.Bans) != 0 ||
            report.Days.Sum(d => d.StaffHours) != 2 || report.Worlds.Single().Visits != 1 ||
            !report.Retention.Contains("7d 1/1") || report.FollowThrough != "1/1" || report.Growth != "+115" ||
            report.Csv().Split("\r\n").Length != 31 || report.Csv().Contains(user))
            throw new Exception("Analytics aggregation or aggregate-only CSV failed");
        var live = report.Live.Single();
        if (!live.Matches(1) || live.Matches(2) || !live.Matches(3) || live.Matches(4))
            throw new Exception("Room filters failed");
        var desk = new InsightsDesk(main);
        desk.Present(report);
        var frame = new Border { Padding = new Thickness(14), Child = desk, Background = (Brush)Application.Current.FindResource("VrcCanvas") };
        Program.Render(frame, 1000, 630, Path.Combine(output, "GroupInsights.png"));
        ((DockPanel)desk.Content).Children.OfType<TabControl>().Single().SelectedIndex = 2;
        Program.Render(frame, 900, 530, Path.Combine(output, "LiveInsights.png"));
        Console.WriteLine("PASS daily activity, invite association, cohort windows, CSV, live filters and local staff evidence");
    }
}
