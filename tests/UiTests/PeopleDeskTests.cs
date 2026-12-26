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
            using (var db = Open())
            {
                foreach (var id in new[] { "audit-1", "audit-2" })
                    db.AuditLogs.Add(new() { GroupId = group, AuditLogId = id, ActorId = author, TargetId = subject,
                        EventType = "group.user.ban", CreatedAt = now, Description = "Member banned", RawData = "secret" });
                foreach (var id in new[] { "decision", "wrong", "other" })
                    db.ModerationActions.Add(new() { GroupId = id == "other" ? another : group, ActionId = id,
                        ActorUserId = author, TargetUserId = subject, ActionTime = now.AddMinutes(-1),
                        ActionType = id == "wrong" ? "kick" : "ban", Reason = "Repeated disruption" });
                db.SecurityIncidents.Add(new() { GroupId = group, IncidentId = "case1", ActorUserId = author,
                    IncidentType = "Excessive bans", DetectedAt = now, RemovedRoleIds = "role1,role2",
                    RestoredRoleIds = "role1", RolesRemoved = true });
                db.SecurityIncidents.Local.Single().RoleRemoverUserId = subject;
                db.AuditLogs.Add(new() { GroupId = group, AuditLogId = "removal", ActorId = subject,
                    TargetId = author, EventType = "group.member.role.unassign", CreatedAt = now.AddSeconds(-1) });
                db.SecurityActions.Add(new() { GroupId = group, ActorUserId = subject, TargetUserId = author,
                    ActionType = "automatic_role_remove", AuditLogId = "removal",
                    AdditionalData = """{"IncidentId":"case1","RoleId":"role1"}""" });
                db.ModerationActions.Local.Single(d => d.ActionId == "wrong").RevokedAt = now.AddSeconds(-2);
                db.AppSettings.Add(new() { Key = $"mh.i.{group}.case1", Value = "[\"audit-2\"]" });
                await db.SaveChangesAsync();
            }
            var before = await store.TimelineAsync(subject);
            if (!before.Single(e => e.AuditId == "removal").Detail.Contains("case1") ||
                !before.Any(e => e.Source == "Revoked")) throw new Exception("Missing moderation history");
            if (before.Any(e => e.Detail.Contains("secret")) || before.Count(e => e.Choices.Length == 1) != 2 ||
                before.Any(e => e.AuditId != null && e.DecisionId != null)) throw new Exception("Unsafe match");
            async Task Reject(string audit, string decision, bool remove = false)
            {
                try { await store.SetDecisionLinkAsync(subject, audit, decision, remove); }
                catch (ArgumentException) { return; }
                throw new Exception("Invalid decision link accepted");
            }
            await Reject("audit-2", "wrong");
            await Reject("audit-2", "other");
            await store.SetDecisionLinkAsync(subject, "audit-2", "decision", false);
            await Reject("audit-1", "decision");
            await Reject("audit-1", "decision", true);
            var after = await new PeopleRecords(Open, group).TimelineAsync(author);
            var linked = after.Single(e => e.DecisionId == "decision");
            if (linked.AuditId != "audit-2" || !linked.Detail.Contains("Verified restored  1/2") ||
                after.Single(e => e.AuditId == "audit-1").Detail.Contains("case1") ||
                (await other.TimelineAsync(subject)).Any(e => e.Detail.Contains("case1")))
                throw new Exception("Receipt mismatch");
            await store.SetDecisionLinkAsync(subject, "audit-2", "decision", true);
            if ((await store.TimelineAsync(subject)).Count(e => e.Choices.Length == 1) != 2)
                throw new Exception("Unlink lost original records");
            await store.SetDecisionLinkAsync(subject, "audit-2", "decision", false);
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
        var panel = (StackPanel)((TabItem)tabs.Items[0]).Content;
        var search = panel.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<TextBox>())
            .Single(t => t.ToolTip?.ToString() == "Event ID, name or reason");
        search.Text = "audit-2";
        var events = panel.Children.OfType<DataGrid>().Single();
        if (events.Items.Count != 1 || events.SelectedItem is not PeopleEvent { DecisionId: "decision" })
            throw new Exception("Audit ID search did not return the original decision");
        Program.Render(frame, 980, 910, Path.Combine(output, "ModerationHistory.png"));
        tabs.SelectedIndex = 1;
        Program.Render(frame, 910, 620, Path.Combine(output, "StaffGoals.png"));
        tabs.SelectedIndex = 2;
        Program.Render(frame, 910, 620, Path.Combine(output, "SafetyReports.png"));
        Console.WriteLine("PASS People records, isolation, case review, stale changes, staff goals and leave");
    }
}
