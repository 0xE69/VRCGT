using System.IO;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http;
using System.Text;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class ReviewSafetyTests
{
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private sealed class Offline : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Code,string Body)> Responses = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var next = Responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(next.Code) { Content = new StringContent(next.Body) });
        }
    }

    public static void Run(MainViewModel main, PreviewServices services)
    {
        const string user = "usr_11111111-1111-1111-1111-111111111111";
        var handler = new Offline();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://offline.invalid/") };
        var api = new VRChatApiService(http);
        var shiftNow = new DateTime(2026, 7, 3, 11, 0, 0, DateTimeKind.Utc);
        CalendarEvent Scheduled(string groupId, int hours) => new() { GroupId = groupId, Name = "Event" + hours,
            TimeZoneId = "UTC", StartTime = shiftNow.AddHours(hours) };
        var coverage = StaffActivityReport.Build("g", new Dictionary<string,string> { ["u"] = "Staff", ["v"] = "Host" },
            [new("u", "room:1", shiftNow.AddHours(-2), shiftNow, ""), new("v", "room:1", shiftNow.AddHours(-1), shiftNow, "")],
            [], shiftNow.AddDays(-1), shiftNow);
        Check(coverage.Present == 2 && coverage.Coverage == TimeSpan.FromHours(2), "Overlapping staff shifts double counted");
        var upcoming = ShiftHandover.Upcoming([Scheduled("g", 2), Scheduled("g", -1), Scheduled("other", 0),
            Scheduled("g", 1), Scheduled("g", 3)], "g", shiftNow);
        Check(upcoming.Contains("Event1") && upcoming.EndsWith("Event2") && upcoming.Split('\n').Length == 2 &&
            ShiftHandover.OpenCases([new("u", "Note", "", ""), new("u", "Report", "", ""),
            new("u", "Report", "", "", State: "Reviewed")]) == "1 open reports", "Shift handover scope and order");
        Task.Run(async () =>
        {
            var deliveryOptions = new DbContextOptionsBuilder<VRCGroupTools.Data.AppDbContext>()
                .UseSqlite($"Data Source={services.Root}/deliveries.db;Pooling=False").Options;
            using (var db = new VRCGroupTools.Data.AppDbContext(deliveryOptions)) await db.Database.EnsureCreatedAsync();
            var history = new DeliveryHistory(() => new(deliveryOptions));
            var config = services.Groups[0];
            var previousUrl = config.DiscordWebhookMemberEvents;
            bool previousJoins = config.DiscordNotifyUserJoins;
            try
            {
                config.DiscordWebhookMemberEvents = "https://discord.com/api/webhooks/123/private";
                config.DiscordNotifyUserJoins = true;
                var offline = new Offline();
                using var http = new HttpClient(offline);
                var discord = new DiscordWebhookService((ISettingsService)services.GetService(typeof(ISettingsService))!, http) { History = history };
                var item = new AuditLogEntry { Id = "gaul_123", ActorName = "private", EventType = "group.user.join" };
                offline.Responses.Enqueue((HttpStatusCode.Forbidden, "private"));
                await discord.DeliverAsync(item, config.GroupId, default);
                Check((await history.ReadAsync(config.GroupId)).Single().State == DeliveryState.Rejected, "Delivery category");
                var until = DateTimeOffset.UtcNow.AddMinutes(2);
                await history.RecordAsync(config.GroupId, item.Id, DeliveryState.CoolingDown, until);
                Check((await history.ReadAsync(config.GroupId)).Single().RetryUtc == until, "Cooldown lost");
                offline.Responses.Enqueue((HttpStatusCode.NoContent, ""));
                await discord.DeliverAsync(item, config.GroupId, default);
                using var check = new VRCGroupTools.Data.AppDbContext(deliveryOptions);
                Check((await history.ReadAsync(config.GroupId)).Single().State == DeliveryState.Delivered &&
                    !(await history.ReadAsync("other")).Any() && !(await check.AppSettings.SingleAsync()).Value.Contains("private"),
                    "Receipt isolation, redaction or event identity");
            }
            finally { config.DiscordWebhookMemberEvents = previousUrl; config.DiscordNotifyUserJoins = previousJoins; }
            handler.Responses.Enqueue((HttpStatusCode.OK, """
                [{"instanceId":"1","world":null,"owner":null,"worldName":"Fallback","ownerDisplayName":"Host"},
                 {"instanceId":"2","world":{"name":"Nested"},"owner":{"displayName":"Owner"}},
                 {"instanceId":"3"}]
                """));
            var rooms = await api.GetGroupInstancesAsync(main.GroupId);
            Check(rooms.Count == 3 && rooms[0].WorldName == "Fallback" && rooms[0].OwnerName == "Host"
                && rooms[1].WorldName == "Nested" && rooms[1].OwnerName == "Owner"
                && rooms[2].WorldName == "" && rooms[2].OwnerName == "", "Optional room metadata");
            handler.Responses.Enqueue((HttpStatusCode.OK, "[" + string.Join(",", Enumerable.Repeat("{\"userId\":\""+user+"\"}",100)) + "]"));
            handler.Responses.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
            try { await api.GetGroupBansAsync(main.GroupId); throw new Exception("Partial bans accepted"); }
            catch (HttpRequestException) { }
            handler.Responses.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
            try { await api.GetGroupPostsAsync(main.GroupId); throw new Exception("Post failure accepted"); }
            catch (HttpRequestException) { }
            handler.Responses.Enqueue((HttpStatusCode.OK, "{}"));
            try { await api.GetGroupPostsAsync(main.GroupId); throw new Exception("Missing posts accepted"); }
            catch (Newtonsoft.Json.JsonException) { }
            handler.Responses.Enqueue((HttpStatusCode.OK, "{\"posts\":[]}"));
            handler.Responses.Enqueue((HttpStatusCode.OK, "[]"));
            Check((await api.GetGroupPostsAsync(main.GroupId)).Count == 0 &&
                (await api.GetGroupBansAsync(main.GroupId)).Count == 0, "Valid empty list rejected");
        }).GetAwaiter().GetResult();

        var weekly = VRCGroupTools.Views.MemberHistoryChart.Breaks(
            [new(0, 1), new(604800, 2), new(1209600, 3), new(6048000, 4)], false);
        Check(weekly.SetEquals([0, 3]), "Weekly history cadence");
        var starts = VRCGroupTools.Views.MemberHistoryChart.Breaks(
            [new(1, 0), new(2, 5), new(3, null), new(4, 9), new(160000, 12)], false);
        Check(starts.SetEquals([0, 2, 3]), "Missing data or long gaps bridged");
        Check(VRCGroupTools.Views.MemberHistoryChart.Breaks([new(1, 5), new(8000, 6)], true).Count == 2,
            "Hourly gap bridged");
        Task.Run(async () =>
        {
            string identity = "{\"id\":\"" + user + "\"}";
            handler.Responses.Enqueue((HttpStatusCode.OK, identity));
            Check((await api.RestoreSessionAsync("fixture", null)).Success, "Session fixture");
            var row = new BulkInviteAccount(api, false);
            Check(row.VerifiedAt.HasValue, "Missing sign-in time");
            handler.Responses.Enqueue((HttpStatusCode.OK, identity));
            Check(await row.CheckAsync(default) == SessionCheck.Verified, "Valid account not verified");
            var last = row.VerifiedAt;
            handler.Responses.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
            Check(await row.CheckAsync(default) == SessionCheck.Unavailable && row.IsSignedIn &&
                row.VerifiedAt == last, "Outage incorrectly expired session");
            handler.Responses.Enqueue((HttpStatusCode.OK, identity.Replace('1', '2')));
            Check(await row.CheckAsync(default) == SessionCheck.AccountMismatch && !row.IsSignedIn &&
                !row.IsSelected && row.VerifiedAt == last, "Wrong account remained eligible");
            var expired = new BulkInviteAccount(api, false);
            handler.Responses.Enqueue((HttpStatusCode.Unauthorized, ""));
            Check(await expired.CheckAsync(default) == SessionCheck.SignInRequired && !expired.IsSelected, "Expired login eligible");
            var limited = new BulkInviteAccount(api, false);
            handler.Responses.Enqueue((HttpStatusCode.TooManyRequests, ""));
            Check(await limited.CheckAsync(default) == SessionCheck.RateLimited &&
                await limited.CheckAsync(default) == SessionCheck.RateLimited, "Cooldown not honored");
        }).GetAwaiter().GetResult();
        Console.WriteLine("PASS session identity, expiry, outage, throttling and chart gaps");

        var group = main.GroupId;
        var actorSession = 1L;
        var saves = 0;
        var writes = 0;
        bool fail = false, accept = false;
        TaskCompletionSource<List<GroupPost>>? pending = null;
        services.OverrideCall = (name,args) =>
        {
            switch (name)
            {
                case "get_CurrentGroupId": return group;
                case "get_InvitationSession": return actorSession;
                case "SaveAsync": saves++; return Task.CompletedTask;
                case "GetGroupBansAsync": return fail ? Task.FromException<List<GroupBanEntry>>(new IOException()) :
                    Task.FromResult(new List<GroupBanEntry>{ new() { UserId = user } });
                case "GetGroupPostsAsync": return pending?.Task ?? (fail ? Task.FromException<List<GroupPost>>(new IOException()) :
                    Task.FromResult(new List<GroupPost>{ new() { Id = "abc" } }));
                case "DeleteGroupPostGuardedAsync":
                case "UnbanGroupMemberGuardedAsync":
                    Check((string)args![0]! == group && ((Func<bool>)args[2]!)(), "Stale mutation");
                    writes++;
                    return Task.FromResult(accept);
            }
            return null;
        };
        try
        {
            var bans = new BansListViewModel();
            var posts = new GroupPostsViewModel();
            void Refresh()
            {
                posts.LoadPostsCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                bans.RefreshCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }
            Refresh();
            var post = posts.Posts.Single();
            var ban = bans.Bans.Single();
            fail = true;
            Refresh();
            Check(saves == 2 && posts.Posts.Single() == post && bans.Bans.Single() == ban,"Refresh overwrote good data");
            posts.Confirm = bans.Confirm = _ => false;
            void Apply()
            {
                posts.DeletePostCommand.ExecuteAsync(post).GetAwaiter().GetResult();
                bans.UnbanCommand.ExecuteAsync(ban).GetAwaiter().GetResult();
            }
            Apply();
            Check(writes == 0, "Declined action submitted");
            posts.Confirm = bans.Confirm = _ => true;
            Apply();
            Check(writes == 2 && posts.Status.Contains("failed") && bans.Status.Contains("failed"),"Rejection reported success");
            group = "grp_22222222-2222-2222-2222-222222222222";
            Apply();
            group = main.GroupId;
            actorSession++;
            Apply();
            Check(writes == 2,"Action survived group or login change");
            fail = false;
            Refresh();
            post = posts.Posts.Single();
            ban = bans.Bans.Single();
            accept = true;
            Apply();
            Check(writes == 4 && posts.Posts.Count == 0 && bans.Bans.Count == 0,"Confirmed action failed");
            pending = new();
            var load = posts.LoadPostsCommand.ExecuteAsync(null);
            posts.ResetGroup();
            pending.SetResult([new GroupPost { Id="late" }]);
            while (!load.IsCompleted) Program.Pump();
            load.GetAwaiter().GetResult();
            Check(posts.Posts.Count == 0, "Late completion repopulated posts");
        }
        finally { services.OverrideCall = null; }

        string[] markers = ["[Behaviour] OnJoinedRoom", "[Behaviour] Successfully joined room"];
        foreach (var first in markers)
        {
            using var log = new MemoryStream();
            log.Write(Encoding.UTF8.GetBytes(first+"\nold\n"+markers.Single(m=>m!=first)+"\nnew\nhttps://exam"));
            var read = CompanionLocal.ReadRoomMedia(log,0,true);
            Check(read.Clear && read.Text.Contains("new") && !read.Text.Contains("old") && !read.Text.Contains("https"),"Room boundary");
            log.Write(Encoding.UTF8.GetBytes("ple.org/\n"));
            var next = CompanionLocal.ReadRoomMedia(log,read.Offset,false);
            Check(next.Text == "https://example.org/\n","Split link");
            log.SetLength(0);
            Check(CompanionLocal.ReadRoomMedia(log,next.Offset,false).Clear,"Truncated log");
        }
        TestRoadmap(services, user);
        Console.WriteLine("PASS scoped ban and post actions, refresh failures and room boundaries");
    }
    private static void TestRoadmap(PreviewServices services, string user)
    {
        var library = new CompanionLibrary();
        var entry = library.Put(user, "Member");
        entry.Note = "Keep"; entry.Together = 10; entry.Activity = new int[168]; entry.Names.Add("Previous");
        library.ClearObservations(user);
        Check(entry.Activity == null && entry.Names.Count == 0 && entry.Together == 0 && entry.Note == "Keep", "Observation deletion");
        var valid = new CompanionExport(user, "Someone", "Memo", "", true, false);
        var preview = CompanionLibrary.ReviewImport([valid, valid, valid with { Id = "invalid" }]);
        Check(preview.Valid.Count == 1 && preview.Rejected.SequenceEqual([2,3]), "Rejected import rows");
        var now = DateTimeOffset.UtcNow;
        library.LastRecovery = now;
        Check(!library.CanRecover(now.AddMinutes(29)) && library.CanRecover(now.AddMinutes(30)), "Restart limiter");
        var room = new GroupInstanceInfo { Region = "us" };
        var rules = new AppSettings { AutoCloserRequireAgeGate = true, AutoCloserAllowedRegions = "", AutoCloserAllowedAccessTypes = "" };
        Check(AutoCloserService.Explain(room,rules).Contains("age-gated"), "Close explanation");
        room.AgeGated = true;
        Check(AutoCloserService.Explain(room,rules).Contains("Passes"), "Allowed room explanation");
        void Wait(Task task)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (!task.IsCompleted && DateTime.UtcNow < end) { Program.Pump(); Thread.Sleep(5); }
            Check(task.IsCompleted, "Timed out");
            task.GetAwaiter().GetResult();
        }
        var api = (IVRChatApiService)services.GetService(typeof(IVRChatApiService))!;
        var settings = (ISettingsService)services.GetService(typeof(ISettingsService))!;
        var options = new DbContextOptionsBuilder<VRCGroupTools.Data.AppDbContext>()
            .UseSqlite($"Data Source={services.Root}/joins.db;Pooling=False").Options;
        using (var db = new VRCGroupTools.Data.AppDbContext(options)) db.Database.EnsureCreated();
        GroupJoinRequestsViewModel NewRequests() => new(api, settings) { Journal = new(() => new(options)), Review = (_,_,_,_) => true };
        var joins = NewRequests();
        int writes = 0;
        string created = "first";
        var result = JoinDecision.Rejected;
        services.OverrideCall = (method,args) =>
        {
            if (method == "GetGroupJoinRequestsAsync") return Task.FromResult(new List<GroupJoinRequest> {
                new() { UserId = user, CreatedAt = created, DisplayName = "Test" } });
            if (method == "DecideJoinAsync")
            {
                if (((Func<bool>)args![3]!)()) writes++;
                return Task.FromResult(result);
            }
            return null;
        };
        try
        {
            void Approve()
            {
                joins.JoinRequests.Single().IsSelected = true;
                Wait(joins.ApproveSelectedCommand.ExecuteAsync(null));
            }
            Wait(joins.RefreshCommand.ExecuteAsync(null));
            Approve();
            Check(writes == 1 && joins.JoinRequests.Single().Outcome.Contains("refused"), "Missing refusal");
            created = "replacement"; Approve();
            Check(writes == 1, "Retried a different request");
            created = "first"; result = JoinDecision.Unknown; Approve(); Approve();
            Check(writes == 2, "Retried uncertain decision");
            Wait(joins.RefreshCommand.ExecuteAsync(null)); Approve();
            Check(writes == 2, "Refresh lost previous outcome");
            joins.ResetGroup();
            joins = NewRequests();
            Wait(joins.RefreshCommand.ExecuteAsync(null)); Approve();
            Check(writes == 2 && joins.JoinRequests.Single().Outcome.Contains("Unconfirmed"), "Restart replayed an uncertain request");
            joins.AutoAcceptEnabled = true;
            joins.IsMonitoring = true;
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (joins.IsLoading && DateTime.UtcNow < deadline) { Program.Pump(); Thread.Sleep(5); }
            joins.IsMonitoring = false;
            joins.AutoAcceptEnabled = false;
            Check(!joins.IsLoading && writes == 2 && joins.JoinRequests.Single().Outcome.Contains("Unconfirmed"),
                "Automatic approval replayed a pending decision");
            created = "second"; result = JoinDecision.Confirmed;
            Wait(joins.RefreshCommand.ExecuteAsync(null)); Approve(); Approve();
            Check(writes == 3, "Replayed confirmed action");
            joins.ResetGroup();
            var bulk = (BulkInviterViewModel)services.GetService(typeof(BulkInviterViewModel))!;
            bulk.UserIdsText = "bad " + user;
            Wait(bulk.PreviewListAsync());
            Check(bulk.Results.Count == 2 && bulk.Results.All(r => r.Outcome == "Hold") && !bulk.IsRunning,
                "Local invite preview");
            var file = Path.Combine(services.Root, "preview.db");
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "CREATE TABLE people(user_id TEXT); INSERT INTO people VALUES ($user), (upper($user)), (NULL), ('invalid')";
                cmd.Parameters.AddWithValue("$user", user);
                cmd.ExecuteNonQuery();
            }
            var original = File.ReadAllBytes(file);
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try
            {
                Wait(bulk.LoadDatabaseAsync(file));
                Wait(bulk.PreviewSqliteAsync());
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            Check(bulk.Results.Single().Outcome == "Hold" && !bulk.IsRunning &&
                bulk.StatusText.Contains("Invalid rows 2 · Duplicates 1") && original.SequenceEqual(File.ReadAllBytes(file)),
                "SQLite preview changed source or exclusions");
            bulk.Results.Clear(); bulk.UserIdsText = "";
        }
        finally { services.OverrideCall = null; }
        Console.WriteLine("PASS join decisions, safe retry, local invite preview, closer rules, observation deletion, imports and recovery limits");
    }
}
