using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class RulesDeskTests
{
    public static void Run(MainViewModel main, PreviewServices services, string output)
    {
        var group = main.GroupId;
        const string other = "grp_77777777-7777-7777-7777-777777777777";
        const string actor = "usr_99999999-9999-9999-9999-999999999999";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(services.Root,"rules-test.db")};Pooling=False").Options;
        AppDbContext Open() => new(options);
        var now = DateTime.UtcNow;
        var book = new LocalRuleBook(Open);
        static void Check(bool value) { if (!value) throw new Exception("Unexpected automation state"); }
        using (var db = Open())
        {
            db.Database.EnsureCreated();
            for (int i = 0; i < 6; i++)
                db.SecurityActions.Add(new() { GroupId = i == 4 ? other : group, ActorUserId = actor, ActorDisplayName = "Rin",
                    ActionType = i == 5 ? "automatic_role_remove" : "group_ban", AuditLogId = "test-" + i,
                    ActionTime = i == 3 ? now.AddHours(-3) : now.AddMinutes(-i), TargetDisplayName = "Visitor " + i });
            db.SecurityIncidents.Add(new() { GroupId = group, IncidentId = "fixture", ActorUserId = actor, ActorDisplayName = "Rin",
                IncidentType = "excessive_group_bans", ActionCount = 3, Threshold = 3, TimeframeMinutes = 10, DetectedAt = now });
            db.AuditLogs.Add(new() { GroupId = group, AuditLogId = "join", EventType = "group.user.join", CreatedAt = now });
            db.AppSettings.Add(new() { Key = "group_members_" + group, Value = System.Text.Json.JsonSerializer.Serialize(
                new[] { new GroupMember { UserId = actor, RoleIds = ["moderator"] } }) });
            db.SaveChanges();
        }
        var rule = new AuditRule("Review rapid bans","group_ban",3,10,5,"",true,now.AddMinutes(-5));
        Check(book.Simulate(group,rule,now).Single().Count == 3);
        Check(book.Simulate(group,rule with { Exclude = actor },now).Length == 0);
        Check(book.Simulate(group,rule with { Trigger = "role_remove" },now).Length == 0);
        Check(book.Simulate(group,rule with { RoleId = "moderator" },now).Single().Count == 3);
        Check(book.Simulate(group,rule with { RoleId = "host" },now).Length == 0);
        Check(book.Read(group).State.Rules.Count == 0);
        rule = rule with { PauseInvites = true };
        book.Save(group,rule);
        var joins = new AuditRule("Welcome new members","group.user.join",1,10,5,"",false,now.AddMinutes(-3),true);
        book.Save(group,joins);
        var first = book.Poll(group,now).Single();
        Check(!first.TaskOnly && first.Actor == actor && book.Poll(group,now.AddMinutes(1)).Length == 0);
        Check(book.Poll(group,now.AddMinutes(6)).Length == 0 && book.Read(other).State.History.Count == 0);
        book.Save(group,joins with { Enabled = true });
        Check(book.Poll(group,now.AddMinutes(1)).Single().TaskOnly);
        Check(first.PauseInvites && book.Read(group).State.History.Single(x => x.Rule == rule.Id).PauseInvites);
        book.Review(group,first);
        var overview = book.Read(group);
        Check(overview.State.History.Count == 2 && overview.State.History.Last().Done && overview.Incidents.Length == 1);
        var desk = new RulesDesk(main,book);
        desk.ShowOverview(overview);
        Program.Render(new Border { Background = (Brush)Application.Current.FindResource("VrcCanvas"), Padding = new Thickness(14), Child = desk },
            1040,690,Path.Combine(output,"RulesDesk.png"));
        book.Delete(group,rule.Id);
        Check(book.Read(group).State.Rules.Count == 1);
        Console.WriteLine("PASS local rule simulation, exclusions, activation, cooldown, task history, group isolation and incident timeline");
    }
}
