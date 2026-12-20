using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class PeopleDeskTests
{
    public static void Run(MainViewModel main, PreviewServices services, string output)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(services.Root, "people.db")};Pooling=False").Options;
        AppDbContext Open() => new(options);
        string group = services.Groups[0].GroupId;
        const string subject = "usr_22222222-2222-2222-2222-222222222222";
        const string author = "usr_33333333-3333-3333-3333-333333333333";
        const string another = "grp_44444444-4444-4444-4444-444444444444";
        Task.Run(async () =>
        {
            using (var db = Open())
            {
                await db.Database.EnsureCreatedAsync();
                db.RoleSnapshots.Add(new() { UserId = subject, GroupId = group, RoleName = "Host" });
                db.RoleSnapshots.Add(new() { UserId = subject, GroupId = another, RoleName = "Moderator" });
                await db.SaveChangesAsync();
            }
            var store = new PeopleRecords(Open, group);
            var other = new PeopleRecords(Open, another);
            var entry = new PeopleRecord(subject, "Report", "Review evidence", author, Evidence: "Evidence sample");
            await store.SaveAsync(entry);
            if ((await other.EntriesAsync()).Count != 0 || (await store.TimelineAsync(subject)).Single().Detail != "Host")
                throw new Exception("People data crossed groups");
            await store.ReviewAsync(entry, author, "Reviewed");
            if ((await store.EntriesAsync()).Single().Reviewer != author) throw new Exception("Review lost");
            bool rejected = false;
            try { await store.ReviewAsync(entry, author, "Dismissed"); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) throw new Exception("Stale review accepted");
            var now = DateTime.UtcNow;
            var report = new StaffActivityReport([new StaffRow(subject, "Skylar", TimeSpan.FromHours(5),
                TimeSpan.FromHours(1), TimeSpan.Zero, [], [])], TimeSpan.FromHours(5));
            var goals = new TeamGoals(7, 3, 1);
            await store.PutAsync("goals.7", goals);
            if ((await store.GetAsync("goals.7", new TeamGoals(7, 0, 0))) != goals ||
                (await store.TeamAsync(report, goals, [], now.AddDays(-7), now)).Single().Progress != "Review" ||
                (await store.TeamAsync(report, goals, new() { [subject] = new(now.Date, now.Date) }, now.AddDays(-7), now)).Single().Progress != "Leave")
                throw new Exception("Staff goals or leave incorrect");
        }).GetAwaiter().GetResult();
        var view = new PeopleDesk(main, Open);
        view.FocusUser(subject);
        var load = view.Load();
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!load.IsCompleted && DateTime.UtcNow < until) { Program.Pump(); Thread.Sleep(5); }
        if (!load.IsCompleted) throw new Exception("People load timed out");
        load.GetAwaiter().GetResult();
        var frame = new Border { Child = view, Padding = new Thickness(12), Background = (Brush)Application.Current.FindResource("VrcCanvas") };
        Program.Render(frame, 980, 620, Path.Combine(output, "PeopleDesk.png"));
        var tabs = ((StackPanel)((ScrollViewer)((DockPanel)view.Content).Children[1]).Content).Children.OfType<TabControl>().Single();
        tabs.SelectedIndex = 1;
        Program.Render(frame, 910, 620, Path.Combine(output, "StaffGoals.png"));
        tabs.SelectedIndex = 2;
        Program.Render(frame, 910, 620, Path.Combine(output, "SafetyReports.png"));
        Console.WriteLine("PASS People records, isolation, case review, stale changes, staff goals and leave");
    }
}
