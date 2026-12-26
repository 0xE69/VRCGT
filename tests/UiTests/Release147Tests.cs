using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Data;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.IO;
using System.Text.Json;
using static System.Console;
internal static class Release147Tests
{
    static void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); WriteLine("PASS " + label); }
    public static async Task Run(string root)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString())).FullName;
        var dbfile = Path.Combine(dir, "temp.db");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbfile};Pooling=False").Options;
        AppDbContext Open() => new(options);
        using (var db = Open()) await db.Database.EnsureCreatedAsync();
        var api = DispatchProxy.Create<IVRChatApiService, Fake>();
        var settings = DispatchProxy.Create<ISettingsService, Fake>();
        string g = Fake.G, u = Fake.U, b = Fake.B;
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var main = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        void Group(string group) { Fake.Current = group; main.GetType().GetField("_groupId", flags)!.SetValue(main, group); }
        Group(g);

        var search = new UserSearchViewModel(api, main) { Journal = new(Open), RosterCache = new CacheService(DispatchProxy.Create<IDatabaseService, Fake>()) { Roster = new GroupInviteLedger(dbfile) } };
        Task Profile(string user) => (Task)search.GetType().GetMethod("LoadUserProfileAsync", flags)!.Invoke(search, [user])!;
        var delayed = Profile(u); await Profile(b); Fake.Profile.SetResult(new() { UserId = u, DisplayName = "first" });
        await delayed;
        Check(search.SelectedUserProfile?.UserId == b, "Stale profile ignored");
        Check(!search.IsGroupMember && search.UserRoles.Count == 0, "Unverified roles hidden");
        Fake.Verified = true;
        await Profile(u);
        search.SelectedRoleToAssign = search.GroupRoles.Single();
        var roles = new RoleChangeJournal(Open);
        await roles.ChangeAsync(api, g, u, Fake.R, true, () => true);
        await search.AssignRoleCommand.ExecuteAsync(null);
        Check(Fake.Attempts == 1, "Search respects pending member role change");
        await roles.VerifyAsync(api, g, u, () => true);
        Fake.Grant = true;
        var assign = search.AssignRoleCommand.ExecuteAsync(null);
        search.SelectedUser = new() { UserId = b, DisplayName = "second" };
        Fake.Assigned.SetResult(true); await assign;
        Check(Fake.Attempts == 2 && search.UserRoles.Count == 0 && search.SelectedUserProfile?.UserId == b, "Late assignment does not update another profile");
        Group(Fake.Second); await Profile(b);
        Check(search.GroupRoles.Single().Name == "second-role", "Search refreshes role catalog across groups");
        Group(g);
        var scope = GroupSession.Capture(api, g);
        Fake.Session++;
        Check(!scope.Matches(api), "Reauthentication invalidates old confirmation");
        Fake.Session--;
        search.ResetGroup();
        Check(search.SelectedUserProfile == null && !search.GroupRoles.Any() && !search.IsGroupMember, "Group change clears actionable Search state");
        var journal = new JoinDecisionJournal(Open);
        var reminders = new PendingActions(Open, g);
        var running = journal.SendAsync(g, u, "abc", "accept", () => true, api);
        await Fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!(await reminders.ReadAsync()).Any(x => x.Key.StartsWith("pj.")), "Active join excluded from review");
        Fake.Finished.SetResult(JoinDecision.Confirmed);
        await running;
        var history = await new JoinDecisionJournal(Open).HistoryAsync(g, u);
        Check(history.Single().State == "Approved" && (await journal.HistoryAsync("other")).Count == 0,
            "Join receipt persists after restart and stays group scoped");
        using (var db = Open()) { db.AppSettings.Add(new() { Key = "pj." + g + ".test", Value = u + "|accept|lost", LastUpdated = DateTime.UtcNow }); await db.SaveChangesAsync(); }
        var pending = (await reminders.ReadAsync()).Single(x => x.Key.StartsWith("pj."));
        Check(await reminders.ReviewAsync(pending, Fake.Me, "Investigated"), "Review interrupted join");
        var reviewed = (await reminders.ReadAsync(true)).Single();
        await reminders.ReopenAsync(reviewed);
        var old = (await reminders.ReadAsync()).Single(x => x.Key.StartsWith("pj."));
        await reminders.VerifyAsync(old, api, () => true);
        Check((await reminders.ReadAsync()).Single(x => x.Key.StartsWith("pj.")).LastCheck.Contains("Investigated"), "Rechecking retains review note");
        using (var db = Open())
        {
            for (int index = 0; index < 525; ++index)
                db.AppSettings.Add(new() { Key = $"reviewed.pj.{g}.archive{index}", Value = u + "|accept|reviewed" });
            await db.SaveChangesAsync();
        }
        Check((await reminders.ReadAsync(true, u, 20)).Count == 20 && (await reminders.ReadAsync(true, u)).Count == 525 &&
              (await reminders.ReadAsync(false, u, 20)).Any(x => x.Key == old.Key), "Member history pages reviewed items without hiding open actions or deleting evidence");
        var one = new GroupJoinRequest { UserId = u, RequestId = "one", CreatedAt = "2026-01-01T01:00:00Z" };
        var two = new GroupJoinRequest { UserId = u, RequestId = "two", CreatedAt = one.CreatedAt };
        await journal.SendAsync(g, u, one.Identity, "accept", () => true, api);
        Check((await journal.ReadAsync(g, [two])).Count == 0, "Distinct requests with equal timestamps");
        var joins = new GroupJoinRequestsViewModel(api, settings) { Journal = journal, AutoAcceptEnabled = true };
        void Set(string field, object value) => joins.GetType().GetField(field, flags)!.SetValue(joins, value);
        Set("_rosterActor", Fake.Me); Set("_rosterGroup", g); Set("_rosterSession", 1L); Set("_isMonitoring", true);
        Fake.Writes = 0;
        for (int i = 0; i < 2; i++)
        {
            joins.JoinRequests.Clear(); joins.FilteredJoinRequests.Clear();
            foreach (var req in Fake.Live) { var row = new JoinRequestItemViewModel(req, joins); joins.JoinRequests.Add(row); joins.FilteredJoinRequests.Add(row); }
            await (Task)joins.GetType().GetMethod("AutoAcceptPendingAsync", flags)!.Invoke(joins, [0, g])!;
        }
        Check(Fake.Writes == 1, "Invalid request does not block later valid requests");
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var workspace = new WorkspaceDatabase(dir); workspace.Prepare();
        using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={workspace.DatabasePath};Pooling=False").Options)) db.Database.EnsureCreated();
        workspace.Migrate();
        using var cal = new CalendarEventService(api, null!, dir, () => now, workspace);
        var evt = new CalendarEvent { GroupId = g, TimeZoneId = "UTC", Name = "Test", StartTime = now.AddHours(1), EndTime = now.AddHours(2), Recurrence = new() { Enabled = true, Type = "None" } };
        await cal.AddOrUpdateEventAsync(evt); await cal.GenerateRecurringEventsAsync(30);
        Check((await cal.GetEventsAsync()).Count == 1, "No frequency creates no occurrences");
        var weekly = new CalendarEvent { GroupId = g, TimeZoneId = "UTC", Name = "Weekly", StartTime = now.AddHours(1), EndTime = now.AddHours(2), Recurrence = new() { Enabled = true, Type = "Weekly", DaysOfWeek = [DayOfWeek.Thursday] } };
        await cal.AddOrUpdateEventAsync(weekly); await cal.GenerateRecurringEventsAsync(30);
        var slotId = (await cal.GetEventsAsync()).Single(e => e.SeriesId == weekly.Id && e.StartTime.Day == 8).Id;
        var exception = (await cal.GetEventsAsync()).Single(e => e.SeriesId == weekly.Id && e.StartTime.Day == 15);
        exception.Name = "Manual"; await cal.AddOrUpdateEventAsync(exception);
        weekly.StartTime = weekly.StartTime.AddHours(3); weekly.EndTime = weekly.EndTime.AddHours(3);
        await cal.AddOrUpdateEventAsync(weekly); await cal.GenerateRecurringEventsAsync(30);
        Check((await cal.GetEventsAsync()).Single(x => x.Name == "Weekly" && x.StartTime.Day == 8).StartTime.Hour == 4, "Weekly reschedule replaces unchanged occurrence");
        var planned = ShiftHandover.Plan(await cal.GetEventsAsync(), g, now, new() { { u, "Host" } }, new(), new() { { slotId, u } });
        Check(planned.Single(x => x.Id == slotId).Host == u && (await cal.GetEventsAsync()).Single(x => x.Id == exception.Id).StartTime.Hour == 1, "Series keeps host and protects exceptions");
        var address = "wrld_77777777-7777-7777-7777-777777777777:1234~group(" + g + ")~region(us)";
        AuditLogEntry Log(string kind, int min) => new() { Id = kind, EventType = "group.instance." + kind, TargetId = address, CreatedAt = now.AddMinutes(min), ActorId = u };
        var rooms = InstanceHistory.Build(g, [Log("create", 0), Log("close", 10), Log("delete", 11)], new(), [], now.AddHours(1));
        Check(rooms.Count == 1, "Close and delete merge");
        var room = rooms.Single();
        var timeline = room.Timeline([new(u, room.Address.Key, now, now.AddMinutes(12), "test")],
            [new(room.Address.Key,now.AddMinutes(2),"whitelisted",u),new("other",now,"wrong",u),
            new(room.Address.Key,now.AddMinutes(25),"wrong",u)], now.AddHours(1));
        Check(new[] { "whitelisted", "deleted", "closed", "10 min" }.All(s => timeline.Any(l => l.Contains(s))) &&
            !timeline.Any(l => l.Contains("wrong")), "Timeline isolates room and clips visits");
        var ledger = new GroupInviteLedger(dbfile);
        var t = DateTime.UtcNow;
        await ledger.CommitRosterAsync(new(g, [u], t, true), new() { new() { UserId = u, RoleIds = [] } });
        var earlier = DateTime.UtcNow;
        await ledger.CommitRosterAsync(new(g, [u, b], earlier.AddSeconds(1), true), new() { new() { UserId = u, RoleIds = [] }, new() { UserId = b, RoleIds = [] } }, 1);
        try { await ledger.CommitRosterAsync(new(g, [u], earlier, true), new() { new() { UserId = u, RoleIds = [] } }, 1); } catch (InvalidOperationException) { }
        Check((await ledger.ReadMembershipAsync(g))?.MemberIds.Count == 2, "Late roster rejected");
        var health = await new DashboardHealth(Open).ReadAsync(g);
        Check(health.Single(x => x.Title == "Roster conflicts").Rows.Count == 1 && health.Single(x => x.Title == "Invitation holds").Label.EndsWith("0") &&
            (await new DashboardHealth(Open).ReadAsync("other")).First().Error != null, "Scoped dashboard health distinguishes missing and empty");
        Group(g);
        using (var db = Open())
        {
            db.RoleSnapshots.Add(new() { UserId = b, RoleId = Fake.R, RoleName = "Host", GroupId = g, SnapshotId = "demo", DisplayName = "Second", CreatedAt = now });
            await db.SaveChangesAsync();
        }
        var cache = new CacheService(DispatchProxy.Create<IDatabaseService, Fake>()) { Roster = ledger };
        var kill = new KillSwitchViewModel(api, main, cache, Open, () => { });
        await kill.LoadSnapshotsCommand.ExecuteAsync(null);
        await kill.OpenRestorePanelCommand.ExecuteAsync(kill.Snapshots.Single());
        kill.SnapshotUsers.Single().Roles.Single().IsSelected = true;
        kill.ReviewRestoreCommand.Execute(null);
        Fake.Grant = true;
        var before = (await ledger.ReadMembershipAsync(g))!.Revision;
        await kill.RestoreRolesCommand.ExecuteAsync(null);
        using (var db = Open())
        {
            var raw = (await db.AppSettings.SingleAsync(x => x.Key == "group_members_" + g)).Value;
            var target = JsonSerializer.Deserialize<List<GroupMember>>(raw)!.Single(m => m.UserId == b);
            var snapshot = await ledger.ReadMembershipAsync(g);
            Check(!(await roles.PendingAsync(g)).Contains(b), "Verified restoration clears the shared intent");
            Check((await db.RoleSnapshots.SingleAsync()).IsRestored && target.RoleIds.Contains(Fake.R) && snapshot!.Revision > before, "Snapshot restore updates roster revision");
        }
    }
    public class Fake : DispatchProxy
    {
        public const string G = "grp_11111111-1111-1111-1111-111111111111", U = "usr_22222222-2222-2222-2222-222222222222", B = "usr_33333333-3333-3333-3333-333333333333", Me = "usr_44444444-4444-4444-4444-444444444444", R = "grol_66666666-6666-6666-6666-666666666666";
        public static long Session = 1;
        public static int Lookups, Writes, Attempts; public static bool Verified, Grant;
        public static string Current = G, Second = "grp_55555555-5555-5555-5555-555555555555";
        public static TaskCompletionSource<UserDetails?> Profile = new();
        public static TaskCompletionSource<bool> Assigned = new(), Started = new();
        public static TaskCompletionSource<JoinDecision> Finished = new();
        public static List<GroupJoinRequest> Live = [new() { UserId = U }, new() { UserId = B, RequestId = "valid" }];
        protected override object? Invoke(MethodInfo? m, object?[]? a)
        {
            switch (m!.Name)
            {
                case "get_IsLoggedIn": return true;
                case "get_InvitationSession": return Session;
                case "get_CurrentUserId": return Me;
                case "get_CurrentGroupId": return Current;
                case "GetUserAsync": return (string)a![0]! == U ? Profile.Task : Task.FromResult<UserDetails?>(new() { UserId = B, DisplayName = "second" });
                case "ChangeIncidentRoleAsync": Attempts++; return Grant && ((Func<bool>)a![4]!)() ? Assigned.Task : Task.FromResult(false);
                case "GetGroupMemberAsync": if (Verified) return Task.FromResult(new GroupMemberApiResult { UserId = (string)a![1]!, RoleIds = [], IsVerifiedMember = true, HasVerifiedRoles = true }); return Task.FromResult(new GroupMemberApiResult { UserId = Me, RoleIds = [R], IsVerifiedMember = false, HasVerifiedRoles = false });
                case "GetGroupRolesAsync": Lookups++; return Task.FromResult(new List<GroupRole> { new() { RoleId = R, Name = (string)a![0]! == G ? "first-role" : "second-role" } });
                case "GetGroupJoinRequestsAsync": return Task.FromResult(Live);
                case "DecideJoinAsync": Writes++; Started.TrySetResult(true); return Finished.Task;
                default: throw new Exception(m.Name);
            }
        }
    }

}
