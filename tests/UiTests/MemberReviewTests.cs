using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class MemberReviewTests
{
    private const string Host = "grol_11111111-1111-1111-1111-111111111111";
    private const string Mod = "grol_22222222-2222-2222-2222-222222222222";
    private const string Extra = "grol_33333333-3333-3333-3333-333333333333";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Wait(Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed.TotalSeconds < 35) { Program.Pump(); Thread.Sleep(4); }
        Check(task.IsCompleted, "Member view timed out");
        task.GetAwaiter().GetResult();
        Program.Pump();
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var item = VisualTreeHelper.GetChild(root, i);
            if (item is T found) yield return found;
            foreach (var child in Find<T>(item)) yield return child;
        }
    }

    public static void Run(MainViewModel main, PreviewServices services, string output)
    {
        var group = services.Groups[0].GroupId;
        Check(group == main.GroupId, "Unexpected preview group");
        var store = DispatchProxy.Create<IDatabaseService, RosterDatabase>();
        ((RosterDatabase)store).FileName = Path.Combine(services.Root, "review-cache.db");
        var cache = new CacheService(store);
        var api = DispatchProxy.Create<IVRChatApiService, MemberApi>();
        var calls = (MemberApi)api;
        calls.Roles = [new() { RoleId = Host, Name = "Event host" }, new() { RoleId = Mod, Name = "Moderator" }];
        string[] names = ["Morgan", "LunaEcho", "SkyRiver", "Orion", "MapleVox", "Rin", "Nova", "PixelWillow", "RiverNine", "NeonKestrel", "Solstice", "Skylar"];
        var rows = Enumerable.Range(0, 10000).Select(i => new GroupMember
        {
            UserId = $"usr_22222222-2222-2222-2222-{i:D12}",
            DisplayName = i < names.Length ? names[i] : $"Visitor {i:D5}",
            JoinedAt = new DateTime(2025, 3, 22).AddDays(i % 360).ToString("dd MMM yyyy"),
            RoleIds = (i % 4) switch { 0 => [Host, Mod], 1 => [Host], 2 => [Mod], _ => [] }
        }).ToList();
        calls.Members = rows.Take(12).ToList();
        Wait(cache.SaveAsync($"group_members_{group}", calls.Members));
        var journalOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(
            $"Data Source={Path.Combine(services.Root, "journal.db")};Pooling=False").Options;
        using (var journalDb = new AppDbContext(journalOptions)) journalDb.Database.EnsureCreated();
        RoleChangeJournal Journal() => new(() => new AppDbContext(journalOptions));
        var roster = new MembersListViewModel(api, main, cache) { Journal = Journal(), ReviewRemoval = (_,_,_,_) => true };
        Wait(roster.EnsureRosterAsync(group));
        Check(calls.Lists == 0 && calls.RoleRequests == 1 && roster.Members[0].RoleSummary == "Event host, Moderator",
            "Existing member cache should use one role lookup without fetching members");
        var view = new MembersListView { DataContext = roster };
        Border Frame(UserControl page) => new() { Padding = new Thickness(18), Background = (Brush)Application.Current.FindResource("VrcCanvas"), Child = page };
        var frame = Frame(view);
        void Render(FrameworkElement target, string file, int width = 1050, int height = 670) =>
            Program.Render(target, width, height, Path.Combine(output, file + ".png"));
        Render(frame, "MemberList");
        var picker = Find<ComboBox>(view).First(c => c.ItemsSource == roster.RoleFilters);
        picker.SelectedValue = Host;
        Program.Pump();
        Check(roster.SelectedRole == Host && roster.FilteredMembers.Count() == 6 &&
            roster.RoleFilters.Select(r => r.Name).SequenceEqual(["All roles", "Event host", "Moderator"]), "Role filter must use names and select IDs");
        Wait(roster.SelectMemberCommand.ExecuteAsync(roster.Members[0]));
        Check(calls.RoleRequests == 1 && roster.MemberRoles.Count == 2, "Member selection should reuse the loaded directory");
        Render(frame, "MemberRoles", 1220, 715);
        Check(!Find<TextBlock>(view).Any(t => t.Text.Contains("grol_")), "Raw role ID visible");
        var membership = new ProfileMembership("Aurora Collective", rows[0].JoinedAt, roster.MemberRoles.Select(r => r.Name).ToArray(), rows[0].DisplayName);
        var user = new UserDetails { UserId = rows[0].UserId, DisplayName = rows[0].DisplayName, Tags = ["system_trust_veteran"] };
        var profile = new UserProfileWindow(new UserProfileViewModel(user, membership));
        var content = (FrameworkElement)profile.Content;
        content.DataContext = profile.DataContext;
        profile.Content = null;
        content.Measure(new Size(profile.Width, double.PositiveInfinity));
        Render(content, "MemberProfile", (int)profile.Width, (int)Math.Ceiling(content.DesiredSize.Height));
        Check(Find<TextBlock>(content).Any(t => t.Text == "No public bio.") &&
              Find<TextBlock>(content).Any(t => t.Text == "Moderator") &&
              Find<TextBlock>(content).Single(t => t.Text == user.UserId).Foreground == Application.Current.FindResource("VrcText"),
              "Profile must show roles, readable ID and missing bio");
        profile.Close();
        Wait(roster.RemoveRoleCommand.ExecuteAsync(roster.MemberRoles.Single(r => r.RoleId == Host)));
        Check(calls.LastRole == Host && !roster.FilteredMembers.Contains(roster.SelectedMember!) &&
            roster.SelectedMember!.RoleSummary == "Moderator" && picker.SelectedValue as string == Host, "Role removal lost active filter or name");
        roster.SelectedRoleToAssign = roster.GroupRoles.Single(r => r.RoleId == Host);
        Wait(roster.AssignRoleCommand.ExecuteAsync(null));
        Check(calls.LastRole == Host && roster.FilteredMembers.Count() == 6, "Role assignment lost ID");
        calls.Fail = true;
        Wait(roster.RemoveRoleCommand.ExecuteAsync(roster.MemberRoles.Single(r => r.RoleId == Host)));
        roster.Journal = Journal();
        Wait(roster.VerifyRolesCommand.ExecuteAsync(null));
        Wait(roster.RemoveRoleCommand.ExecuteAsync(roster.MemberRoles.Single(r => r.RoleId == Host)));
        Check(calls.Writes == 3 && roster.Status.Contains("Verify roles"), "Restart or failed check allowed duplicate write");
        calls.Fail = false;
        Wait(roster.VerifyRolesCommand.ExecuteAsync(null));
        Check(calls.Writes == 3 && roster.Status.Contains("verified") && Task.Run(() => Journal().PendingAsync(group)).Result.Count == 0,
            "Verification sent a write or retained the block");
        roster.ResetGroup();
        Wait(roster.LoadFromCacheCommand.ExecuteAsync(null));
        Check(calls.RoleRequests == 1 && roster.Members[0].RoleSummary == "Moderator, Event host", "Saved role names should work offline");
        calls.Roles.Add(new() { RoleId = Extra, Name = "Event host" });
        calls.Members[3].RoleIds = [Extra, "grol_deleted"];
        Wait(roster.RefreshCommand.ExecuteAsync(null));
        Check(roster.RoleFilters.Count == 5 && roster.RoleFilters.Select(r => r.Name).Distinct().Count() == 5 &&
            roster.Members[3].RoleSummary.Contains("Unavailable role"), "Missing or duplicate roles were merged");
        roster.SelectedRole = Extra;
        Check(roster.FilteredMembers.Single().UserId == rows[3].UserId, "Duplicate names must stay independently filterable");
        calls.Roles = [];
        Wait(roster.RefreshCommand.ExecuteAsync(null));
        Wait(roster.SelectMemberCommand.ExecuteAsync(roster.Members[3]));
        Check(roster.MemberRoles.Count == 2 && roster.MemberRoles.All(r => !r.CanEdit) && roster.GroupRoles.Count == 0, "Offline role fallback allowed an edit");
        roster.ResetGroup();
        Check(!roster.Members.Any() && !roster.MemberRoles.Any() && !roster.GroupRoles.Any() && roster.RoleFilters.Count == 1, "Old group roles retained");
        Console.WriteLine("PASS member role names, ID filters and edits, SQLite reuse, unavailable roles and profile");

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(
            $"Data Source={Path.Combine(services.Root, "backup-review.db")};Pooling=False").Options;
        var service = new MemberBackupService(api, cache, () => new AppDbContext(options));
        Wait(cache.SaveAsync($"group_roles_{group}", new List<GroupRole> { new() { RoleId = Host, Name = "Event host" } }));
        using (var db = new AppDbContext(options))
        {
            db.Database.EnsureCreated();
            var time = new DateTime(2026, 12, 14, 11, 30, 0, DateTimeKind.Utc);
            var snapshots = new[] { "Winter meetup", "Before role changes", "Community night", "November archive" };
            for (var i = 0; i < snapshots.Length; i++)
            {
                foreach (var batch in rows.Take(i == 0 ? 10000 : 12 - i).Select((row, j) => new MemberBackupEntity
                {
                    GroupId = group, BackupId = $"saved-{i}", BackupCreatedAt = time.AddDays(-i * 7),
                    BackupDescription = snapshots[i], UserId = row.UserId, DisplayName = row.DisplayName,
                    JoinedAt = new DateTime(2025, 3, 22).AddDays(j % 360), RoleIds = string.Join(",", row.RoleIds),
                    RoleNames = (j % 4) switch { 0 => $"Moderator, {Host}", 1 => "Original host", 2 => "Moderator", _ => "" }
                }).Chunk(250))
                {
                    db.MemberBackups.AddRange(batch);
                    db.SaveChanges();
                    db.ChangeTracker.Clear();
                }
            }
        }
        var settings = (ISettingsService)services.GetService(typeof(ISettingsService))!;
        var backup = new MemberBackupViewModel(service, settings, cache);
        var backupView = new MemberBackupView { DataContext = backup };
        var backupFrame = Frame(backupView);
        var before = (calls.Lists, calls.RoleRequests);
        Wait(backup.InitializeAsync());
        Check(backup.Backups.Count == 4, "SQLite backup list failed: " + backup.StatusMessage);
        Render(backupFrame, "BackupList", 850, 565);
        var open = Find<Button>(backupView).First(b => b.Command == backup.LoadBackupMembersCommand && b.CommandParameter == backup.Backups[0]);
        Check(open.IsEnabled && open.ActualWidth > 70, "No usable View members action");
        open.Command.Execute(open.CommandParameter);
        Wait(backup.LoadBackupMembersCommand.ExecutionTask!);
        Check(backup.IsBrowsing && backup.VisibleMembers.Count == 10000 && backup.ComparisonResult == null && before == (calls.Lists, calls.RoleRequests),
            "Opening a saved backup must stay local. " + backup.StatusMessage);
        Render(backupFrame, "BackupMembers");
        Check(Find<DataGridRow>(backupView).Count() < 100, "Backup grid isn't virtualized");
        backup.MemberSearch = "MODERATOR";
        Check(backup.VisibleMembers.Count == 5000, "Role search failed");
        backup.MemberSearch = "Original host";
        Check(backup.VisibleMembers.Count == 2500, "Archived role names changed");
        backup.MemberSearch = "  lunaecho ";
        Check(backup.VisibleMembers.Single().DisplayName == "LunaEcho", "Search by name failed");
        backup.MemberSearch = rows[0].UserId;
        Check(backup.VisibleMembers.Single().Roles == "Moderator, Event host", "User ID search or legacy role resolution failed");
        backup.MemberSearch = "";
        calls.Members = rows.Skip(1).ToList();
        Wait(backup.CompareWithCurrentCommand.ExecuteAsync(null));
        backup.ShowMissingOnly = true;
        Check(backup.VisibleMembers.Single().DisplayName == "Morgan" && backup.ComparisonResult?.MissingMemberCount == 1 && calls.RequireComplete,
            "Explicit comparison did not require a complete live roster");
        Render(backupFrame, "BackupComparison", 850, 635);
        backup.BackToListCommand.Execute(null);
        Check(!backup.IsBrowsing && !backup.ShowMissingOnly && backup.Backups.Count == 4 && backup.VisibleMembers.Count == 0, "Back didn't clear snapshot");
        var pending = backup.LoadBackupMembersCommand.ExecuteAsync(backup.Backups[0]);
        backup.ResetGroup();
        Wait(pending);
        Check(backup.Backups.Count == 0 && backup.VisibleMembers.Count == 0 && backup.SelectedBackup == null, "Late snapshot crossed group boundary");
        Console.WriteLine("PASS SQLite backup viewer, 10,000 saved rows, filters, explicit comparison and group reset");
    }

    public class MemberApi : DispatchProxy
    {
        public int RoleRequests, Lists, Writes;
        public bool Fail;
        public string? LastRole;
        public bool RequireComplete;
        public List<GroupRole> Roles = [];
        public List<GroupMember> Members = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method!.Name)
            {
                case "GetGroupRolesAsync": RoleRequests++; return Task.FromResult(Roles);
                case "GetGroupMembersAsync": Lists++; RequireComplete = args![2] is true; return Task.FromResult(Members);
                case "get_InvitationSession": return 1L;
                case "GetGroupMemberAsync": return Task.FromResult(new GroupMemberApiResult { UserId = (string)args![1]!,
                    HasVerifiedRoles = !Fail, IsVerifiedMember = true, RoleIds = [Mod, Host] });
                case "ChangeIncidentRoleAsync":
                    Writes++;
                    if (Fail) return Task.FromResult(false);
                    if (!((Func<bool>)args![4]!)()) return Task.FromResult(false);
                    LastRole = (string)args[2]!;
                    return Task.FromResult(true);
                case "RemoveGroupRoleAsync":
                case "AssignGroupRoleAsync": LastRole = (string)args![2]!; return Task.FromResult(true);
                default: throw new InvalidOperationException("Unexpected API call " + method.Name);
            }
        }
    }
}
