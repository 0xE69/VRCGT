using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Data;
using VRCGroupTools.Models;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.IO;
using System.Text.Json;
internal static class Release146Tests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
    public static async Task Run(string root)
    {
        var path = Path.Combine(root, Guid.NewGuid() + ".db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        AppDbContext Open() => new(opts);
        using (var db = Open()) await db.Database.EnsureCreatedAsync();
        string g = Fake.Group, u = "usr_22222222-2222-2222-2222-222222222222", r = Fake.Role;
        var api = DispatchProxy.Create<IVRChatApiService, Fake>();
        var settings = DispatchProxy.Create<ISettingsService, Fake>();
        var mod = new ModerationService(null!) { Open = Open };
        var req = new ModerationActionRequest { ActionType = "ban", TargetUserId = u, TargetDisplayName = "Synthetic", Reason = "Test" };
        foreach (var result in new[] { ModerationOutcome.Confirmed, ModerationOutcome.Confirmed, ModerationOutcome.Uncertain })
            await mod.ExecuteAsync(g, req, Fake.Me, "Staff", () => Task.FromResult(result));
        var people = new PeopleRecords(Open, g);
        foreach (var id in new[] { u, Fake.Me })
        {
            var history = await people.TimelineAsync(id);
            Check(history.Count(x => x.Detail.Contains("Outcome · Confirmed")) == 2 && history.Count(x => x.Detail.Contains("· Uncertain")) == 1, "Participant evidence " + id);
        }
        var snap = typeof(RecoveryService).GetMethod("Inspect", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [path])!;
        Check((long)snap.GetType().GetProperty("Pending")!.GetValue(snap)! == 1, "Uncertain moderation in recovery");
        using (var db = Open())
        {
            for (int i = 0; i < 501; i++)
            {
                var m = new ModerationReceipt(Guid.NewGuid().ToString(), g, Fake.Me, u, "kick", DateTime.UtcNow, ModerationOutcome.Refused);
                db.AppSettings.Add(new() { Key = m.Key, Value = m.Json(), LastUpdated = m.At });
            }
            await db.SaveChangesAsync();
        }
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var later = await people.TimelineAsync(u);
        Console.WriteLine($"501+ receipt history took {timer.ElapsedMilliseconds} ms");
        using (var db = Open())
        {
            db.AuditLogs.Add(new() { GroupId = g, AuditLogId = "linked-test", ActorId = Fake.Me, TargetId = u, EventType = "group.member.ban", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var decisions = later.Where(x => x.Detail.Contains("Outcome · Confirmed")).Select(x => x.DecisionId!).ToArray();
        await people.SetDecisionLinkAsync(u, "linked-test", decisions[0], false);
        var evidence = await people.LookupAsync(u, decisions[0]);
        Check(evidence?.Contains("linked-test") == true && evidence == await people.LookupAsync(Fake.Me, "linked-test") &&
         await people.LookupAsync("unrelated", decisions[0]) == null && evidence != await people.LookupAsync(u, decisions[1]), "Exact actor, member and reviewed audit lookup");
        Check(later.Count(x => x.Detail.Contains("· Uncertain")) == 1 && later.Count(x => x.Detail.Contains("Outcome · Confirmed")) == 2, "Evidence beyond 500 receipts");
        var pending = new PendingActions(Open, g);
        var reminder = (await pending.ReadAsync()).Single();
        int sends = 0;
        await mod.ExecuteAsync(g, req, Fake.Me, "Staff", () => { sends++; return Task.FromResult(ModerationOutcome.Confirmed); });
        Check(sends == 0 && !await pending.ReviewAsync(reminder, Fake.Me, "") && await pending.ReviewAsync(reminder, Fake.Me, "Checked with staff"), "Uncertain retry blocked until documented review");
        var reviewed = (await new PendingActions(Open, g).ReadAsync(true)).Single();
        Check(reviewed.LastCheck.Contains("Checked with staff") && !(await pending.ReadAsync()).Any() &&
         await pending.ReopenAsync(reviewed) && (await pending.ReadAsync()).Count == 1 && sends == 0, "Durable review and reopen without replay");
        var joinKey = JoinDecisionJournal.Key(g, u, "missing");
        using (var db = Open())
        {
            db.AppSettings.Add(new() { Key = joinKey, Value = "accept|unknown", LastUpdated = DateTime.UtcNow });
            db.AppSettings.Add(new() { Key = "pj." + joinKey[8..], Value = u + "|accept|unknown", LastUpdated = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var gone = (await pending.ReadAsync()).Single(x => x.Key.StartsWith("pj."));
        Check((await pending.VerifyAsync(gone, api, () => true)).Contains("does not prove") &&
         !await pending.AcknowledgeAsync(gone) && await pending.ReviewAsync(gone, Fake.Me, "Checked absence") &&
         await new JoinDecisionJournal(Open).SendAsync(g, u, "missing", "accept", () => true, api) == JoinDecision.Unknown &&
         Fake.Writes == 0, "Missing join archived only with note and replay still blocked");
        var vm = new GroupJoinRequestsViewModel(api, settings) { Journal = new(Open), Review = (_, _, _, _) => true };
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        void Set(string name, object val) => vm.GetType().GetField(name, flags)!.SetValue(vm, val);
        Set("_rosterActor", Fake.Me); Set("_rosterSession", 1L); Set("_rosterGroup", g);
        foreach (var deselect in new[] { true, false })
        {
            var row = new JoinRequestItemViewModel(new() { UserId = u, RequestId = deselect ? "replacement" : "old" }, vm);
            vm.JoinRequests.Clear(); vm.FilteredJoinRequests.Clear(); vm.JoinRequests.Add(row); vm.FilteredJoinRequests.Add(row); row.IsSelected = true;
            Fake.Reads = Fake.Writes = 0; Fake.Before = () => { if (deselect) row.IsSelected = false; };
            await vm.ApproveSelectedCommand.ExecuteAsync(null);
            Check(Fake.Reads == 1 && Fake.Writes == 0, "Manual join guard " + (deselect ? "deselection" : "replacement"));
        }
        Set("_isMonitoring", true);
        vm.AutoAcceptEnabled = true;
        vm.JoinRequests.Single().Outcome = "";
        Fake.Reads = 0;
        await (Task)vm.GetType().GetMethod("AutoAcceptPendingAsync", flags)!.Invoke(vm, [0, g])!;
        Check(Fake.Reads == 1 && Fake.Writes == 0 && vm.JoinRequests.Single().Outcome.Contains("Changed"),
            "Automatic decision refuses a replacement request");
        Set("_isMonitoring", false);
        vm.AutoAcceptEnabled = false;
        foreach (var reject in new[] { true, false })
        {
            var row = new JoinRequestItemViewModel(new() { UserId = u, RequestId = "replacement" }, vm);
            vm.JoinRequests.Clear(); vm.FilteredJoinRequests.Clear();
            vm.JoinRequests.Add(row); vm.FilteredJoinRequests.Add(row); row.IsSelected = true;
            Fake.Before = () => vm.StopRemainingCommand.Execute(null);
            if (reject) await vm.RejectSelectedCommand.ExecuteAsync(null); else await vm.ApproveSelectedCommand.ExecuteAsync(null);
            Check(Fake.Writes == 0 && !vm.Reviewing && row.Outcome.Contains("Stopped"), "Stop before dispatch " + reject);
        }
        var first = new JoinRequestItemViewModel(new() { UserId = u, RequestId = "replacement" }, vm);
        var waiting = new JoinRequestItemViewModel(new() { UserId = Fake.Me, RequestId = "next" }, vm);
        vm.JoinRequests.Clear(); vm.FilteredJoinRequests.Clear();
        foreach (var row in new[] { first, waiting }) { vm.JoinRequests.Add(row); vm.FilteredJoinRequests.Add(row); row.IsSelected = true; }
        Fake.Before = () => { };
        Fake.After = () => vm.StopRemainingCommand.Execute(null);
        await vm.ApproveSelectedCommand.ExecuteAsync(null);
        Check(first.Outcome == "Approved" && waiting.Outcome.Contains("Stopped") && Fake.Writes == 1, "Submitted result retained while second request stops");
        Check(!await GroupBanWorkflow.CanBanAsync(api, new(g, u, "Test", Fake.Me)), "Unverified ban authority rejected");
        Fake.Verified = true;
        Check((await GroupBanWorkflow.InspectAsync(api, new(g, u, "Test", Fake.Me))).Allowed, "Verified role permission");
        Fake.Mismatch = true;
        Check(!await GroupBanWorkflow.CanBanAsync(api, new(g, u, "Test", Fake.Me)), "Mismatched staff identity denied");
        Fake.Mismatch = false;
        Fake.ChangeSession = true;
        Check(!await GroupBanWorkflow.CanBanAsync(api, new(g, u, "Test", Fake.Me)), "Changed session denied after role lookup");
        Fake.ChangeSession = false;
        Fake.Verified = false; Fake.Owner = true;
        Check((await GroupBanWorkflow.InspectAsync(api, new(g, u, "Test", Fake.Me))).Reason.Contains("owner"), "Verified group owner");
        Fake.Owner = false;
        var ledger = new GroupInviteLedger(path);
        var store = DispatchProxy.Create<IDatabaseService, Fake>();
        Fake.Open = Open;
        var cache = new CacheService(store) { Roster = ledger };
        var before = DateTime.UtcNow;
        await ledger.CommitRosterAsync(new(g, [u], before, true), new() { new() { UserId = u, RoleIds = [r] } });
        var began = DateTime.UtcNow;
        await cache.EditCachedMemberAsync(g, u, r, false);
        var key = "group_members_" + g;
        async Task<int> RoleCount() => (await cache.LoadAsync<List<GroupMember>>(key))!.Single().RoleIds.Count;
        var afterEdit = await RoleCount();
        try { await ledger.CommitRosterAsync(new(g, [u], began, true), new() { new() { UserId = u, RoleIds = [r] } }); } catch (InvalidOperationException) { }
        Check(afterEdit == 0 && await RoleCount() == 0, "Concurrent edit survives older refresh");
        await cache.EditCachedMemberAsync(g, u);
        var current = await ledger.ReadMembershipAsync(g);
        Check((await cache.LoadAsync<List<GroupMember>>(key))!.Count == 0 && current != null && !current.MemberIds.Contains(u) && GroupInviteEligibility.Membership(u, current) == GroupMembershipState.Unknown, "Removed member held for eligibility review");
        var restarted = new GroupInviteLedger(path);
        Check(current?.Revision == 3 && current.ConflictUtc != null && current.RecentChanges?.Length == 4 &&
         !await restarted.TryClaimAutomaticAsync(g, u) && await restarted.TryClaimAutomaticAsync("other", u), "Durable revision, conflict and isolated invitation hold");
        await cache.ReplaceCachedRolesAsync(g, u, [r]);
        var edited = await restarted.ReadMembershipAsync(g);
        try { await restarted.CommitRosterAsync(new(g, [u], DateTime.UtcNow, true), new() { new() { UserId = u, RoleIds = [r] } }, 3); } catch (InvalidOperationException) { }
        Check(edited?.Revision == 4 && (await restarted.ReadMembershipAsync(g))?.Revision == 4, "Revision rejects late roster even with a later timestamp");
        await restarted.CommitRosterAsync(new(g, [], DateTime.UtcNow, true), new(), 4);
        Check(await restarted.OnHoldAsync(g, u) && !await restarted.TryClaimAsync(g, u), "Refresh absence does not release a removed member");
        await restarted.CommitRosterAsync(new(g, [u], DateTime.UtcNow, true), new() { new() { UserId = u, RoleIds = [] } }, 5);
        Check(!await restarted.OnHoldAsync(g, u) && GroupInviteEligibility.Membership(u, await restarted.ReadMembershipAsync(g)) == GroupMembershipState.CachedMember, "Verified rejoin ends removal hold");
        var rejoined = await restarted.ReadMembershipAsync(g);
        await cache.EditCachedMemberAsync(g, u, r, true);
        try { await restarted.CommitRosterAsync(new(g, [u], DateTime.UtcNow, true), new() { new() { UserId = u, RoleIds = [] } }, rejoined!.Revision); }
        catch (InvalidOperationException) { }
        Check(await RoleCount() == 1, "Newly assigned role survives stale refresh");
        await cache.ReplaceCachedRolesAsync(g, u, []);
        Check(await RoleCount() == 0 && (await restarted.ReadMembershipAsync(g))?.Revision == 8, "Restored role set advances the same revision");
        var delivery = new DeliveryHistory(Open);
        await delivery.RecordAsync(g, "interrupted", DeliveryState.Interrupted);
        await delivery.RecordAsync(g, "noresponse", DeliveryState.Unconfirmed);
        Check((await delivery.PageAsync(g)).Summary.Contains("2 unconfirmed"), "Account for interrupted and uncertain deliveries");
        await delivery.RecordAsync(g, "wait", DeliveryState.CoolingDown, DateTimeOffset.UtcNow.AddMinutes(-1));
        await delivery.RecordAsync(g, "active", DeliveryState.Sending);
        using (var db = Open())
        {
            var old = new DeliveryReceipt("prior", DateTime.UtcNow, DeliveryState.Sending, null) { Owner = Guid.NewGuid() };
            db.AppSettings.Add(new() { Key = $"delivery.{g}.prior", Value = JsonSerializer.Serialize(old), LastUpdated = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var counts = (await delivery.PageAsync(g)).Summary;
        Check(counts.Contains("4 unconfirmed") && counts.Contains("1 pending"), "Expired and active Discord receipts classified");
        var folder = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString())).FullName;
        var workspace = new WorkspaceDatabase(folder); workspace.Prepare();
        using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={workspace.DatabasePath};Pooling=False").Options)) db.Database.EnsureCreated();
        workspace.Migrate();
        workspace.Write(("events.json", "[]"), ("event_templates.json", "{"));
        using (var cal = new CalendarEventService(api, null!, folder, () => DateTime.UtcNow, workspace))
        {
            bool failed = false;
            try { await cal.AddOrUpdateEventAsync(new() { Name = "Unsaved", GroupId = g }); } catch (InvalidDataException) { failed = true; }
            Check(failed && (await cal.GetEventsAsync()).Count == 0 && workspace.Read("events.json") == "[]", "Rejected calendar write stays invisible");
        }
        workspace.Write(("event_templates.json", "[]"));
        using (var cal = new CalendarEventService(api, null!, folder, () => DateTime.UtcNow, workspace))
        {
            await cal.AddOrUpdateEventAsync(new() { Name = "Saved", GroupId = g });
            var detached = (await cal.GetEventsAsync()).Single();
            detached.Name = "Not saved"; detached.Tags.Add("nested");
            Check((await cal.GetEventsAsync()).Single().Tags.Count == 0, "Detached nested event lists");
            Check((await cal.GetEventsAsync()).Single().Name == "Saved", "Detached calendar snapshots");
            var saved = (await cal.GetEventsAsync()).Single();
            var status = new CalendarEvidence(Open);
            Check((await status.DescribeAsync(g, saved.Id, cal)).Contains("No publication receipt"), "Draft has no implied publication");
            saved.ExternalId = "event-1";
            saved.PublishedFields=saved.FieldHashes(); saved.PublishedFingerprint=saved.Fingerprint();
            await cal.AddOrUpdateEventAsync(saved);
            using (var db = Open())
            {
                await db.Database.ExecuteSqlRawAsync("CREATE TABLE PublicationEffects(EffectKey TEXT PRIMARY KEY,State TEXT,TargetId TEXT)");
                var keyEvent = $"{g}:{saved.Id}:event:create";
                await db.Database.ExecuteSqlAsync($"INSERT INTO PublicationEffects VALUES ({keyEvent},'Confirmed','event-1')");
                db.AuditLogs.Add(new() { GroupId = g, TargetId = "event-1", AuditLogId = "audit-event", EventType = "group.calendar.event.create", CreatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
            }
            await delivery.RecordAsync(g, "audit-event", DeliveryState.ServerError);
            saved.Name+=" edited";
            await cal.AddOrUpdateEventAsync(saved);
            var summary = await status.DescribeAsync(g, saved.Id, cal);
            Check(summary.Contains("saved draft changed · title"),"Identify changed publication fields");
            Check(summary.Contains("Confirmed") && summary.Contains("Server error") &&
              await status.ForAuditAsync(g, "audit-event", cal) == summary && await status.ForAuditAsync("other", "audit-event", cal) == null,
              "Confirmed publication independent of failed Discord delivery");
            saved.Name="Saved"; await cal.AddOrUpdateEventAsync(saved);
        }
        workspace.Write(("event_templates.json", "{"));
        using (var broken = new CalendarEventService(api, null!, folder, () => DateTime.UtcNow, workspace))
        {
            var original = (await broken.GetEventsAsync()).Single();
            original.Name = "Should not persist";
            foreach (Func<Task> attempt in new Func<Task>[] { () => broken.AddOrUpdateEventAsync(original), () => broken.DeleteEventAsync(original.Id), () => broken.DuplicateEventAsync(original.Id, DateTime.Now, DateTime.Now.AddHours(1)) })
            {
                try { await attempt(); throw new Exception("Unexpected calendar write"); } catch (InvalidDataException) { }
            }
            Check((await broken.GetEventsAsync()).Single().Name == "Saved", "Failed update, deletion and duplication leave saved event intact");
        }
    }
    public class Fake : DispatchProxy
    {
        public const string Group = "grp_11111111-1111-1111-1111-111111111111", Me = "usr_44444444-4444-4444-4444-444444444444", Role = "grol_33333333-3333-3333-3333-333333333333";
        public static bool Verified, Owner;
        public static int Writes, Reads;
        public static bool Mismatch, ChangeSession;
        public static long Session = 1;
        public static Action? Before, After;
        public static Func<AppDbContext> Open = null!;
        protected override object? Invoke(MethodInfo? m, object?[]? a)
        {
            if (m!.Name == "GetGroupJoinRequestsAsync") { Reads++; return Task.FromResult(new List<GroupJoinRequest> { new() { UserId = "usr_22222222-2222-2222-2222-222222222222", RequestId = "replacement" } }); }
            if (m.Name == "DecideJoinAsync") { Before!(); if (!((Func<bool>)a![3]!)()) return Task.FromResult(JoinDecision.Stopped); Writes++; After?.Invoke(); return Task.FromResult(JoinDecision.Confirmed); }
            if (m.Name == "GetSettingAsync" || m.Name == "SaveSettingAsync")
            {
                using var db = Open(); var key = (string)a![0]!; var row = db.AppSettings.Single(x => x.Key == key);
                if (m.Name == "GetSettingAsync") return Task.FromResult(row.Value);
                row.Value = (string)a[1]!; row.LastUpdated = DateTime.UtcNow; db.SaveChanges(); return Task.CompletedTask;
            }
            if (m.Name == "GetGroupRolesAsync" && ChangeSession) Session++;
            return m.Name switch
            {
                "get_IsLoggedIn" => true,
                "get_CurrentGroupId" => Group,
                "get_CurrentUserId" => Me,
                "get_InvitationSession" => Session,
                "GetGroupAsync" => Task.FromResult(new GroupInfo { Id = Group, OwnerId = Owner ? Me : "different" }),
                "GetGroupMemberAsync" => Task.FromResult(new GroupMemberApiResult { UserId = Mismatch ? "other" : Me, IsVerifiedMember = Verified, HasVerifiedRoles = Verified, RoleIds = [Role] }),
                "GetGroupRolesAsync" => Task.FromResult(new List<GroupRole> { new() { RoleId = Role, Permissions = ["group-bans-manage"] } }),
                _ => throw new Exception(m.Name)
            };
        }
    }


}
