using System.Net;
using System.Net.Http;
using System.Text.Json;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

static class AutoCloserTests
{
    private const string Group = "grp_11111111-1111-1111-1111-111111111111";
    private const string Me = "usr_11111111-1111-1111-1111-111111111111";
    private const string Friend = "usr_22222222-2222-2222-2222-222222222222";
    private const string Other = "usr_33333333-3333-3333-3333-333333333333";
    private const string World = "wrld_11111111-1111-1111-1111-111111111111";
    private static string Location(int i) => $"{World}:{i}~group({Group})~groupAccessType(public)~region(eu)";
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    private sealed class Offline : HttpMessageHandler
    {
        public List<string> Locations = [Location(1)];
        public List<string> Closed = [];
        public List<object> Audit = [];
        public int Lookups;
        public Action? BeforeAudit;
        public bool Denied;
        public void Created(string target, string actor, string group = Group, string type = "group.instance.create")
            => Audit.Add(new { groupId = group, actorId = actor, actorDisplayName = "Same name", eventType = type,
                targetId = target, created_at = DateTime.UtcNow, id = Guid.NewGuid().ToString() });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (request.Method == HttpMethod.Delete)
            {
                Closed.Add(uri.AbsolutePath.Split('/').Last());
                return Reply(new { });
            }
            if (uri.AbsolutePath == $"/groups/{Group}/instances")
                return Reply(Locations.Select(location => new { location, instanceId = location.Split(':')[1],
                    ownerId = Me, world = new { name = "Test world", authorId = Me } }));
            if (uri.AbsolutePath == $"/groups/{Group}/members/{Other}")
                return Reply(new { userId = Other, groupId = Group, membershipStatus = "member", user = new { displayName = "New member" } });
            if (uri.AbsolutePath == $"/groups/{Group}/auditLogs" && uri.Query.Contains("eventTypes=group.instance.create"))
            {
                Lookups++;
                BeforeAudit?.Invoke();
                return Denied ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)) : Reply(new { results = Audit });
            }
            throw new InvalidOperationException("Unexpected API call");
        }
        private static Task<HttpResponseMessage> Reply(object body) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
    }

    private sealed class Scenario : IDisposable
    {
        public Offline Http = new();
        public Fixture State;
        public VRChatApiService Api;
        public AutoCloserService Closer;
        public List<string> Events = [];
        public List<string> Status = [];
        public Scenario(Fixture f)
        {
            State = f;
            f.Settings.AutoCloserEnabled = true;
            f.Settings.AutoCloserNotifyDiscord = false;
            f.Settings.AutoCloserCheckIntervalSeconds = 3600;
            f.Group.GroupId = f.CurrentGroupId = Group;
            f.Group.AutoCloserWhitelist = new() { [Me] = "Me", [Friend] = "Friend" };
            Api = new VRChatApiService(new HttpClient(Http) { BaseAddress = new("https://offline.invalid/") });
            typeof(VRChatApiService).GetProperty("CurrentUserId")!.SetValue(Api, Me);
            typeof(VRChatApiService).GetProperty("IsLoggedIn")!.SetValue(Api, true);
            Api.CurrentGroupId = Group;
            Closer = new(Api, f.Proxy<ISettingsService>(), f.Proxy<IDiscordWebhookService>(), f.Proxy<ICacheService>());
            Closer.InstanceClosed += (_, e) => Events.Add(e.InstanceId);
            Closer.StatusChanged += (_, status) => Status.Add(status);
        }
        public AutoCloserViewModel Model() => new(Closer, State.Proxy<ISettingsService>(), Api, State.Proxy<ICacheService>());
        public void Dispose() { Closer.Dispose(); Api.Dispose(); }
    }

    public static IEnumerable<(string, Func<Task>)> All(string root)
    {
        yield return ("Auto Closer protects two exact openers while applying the rules to the third", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.Http.Locations = [Location(1), Location(2), Location(3), Location(4) + "~ageGate"];
            s.Http.Created(Location(1), Me);
            s.Http.Created(Location(2), Friend);
            s.Http.Created(Location(3), Other);
            s.Http.Created(s.Http.Locations[3], Other);
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Lookups == 1 && s.Http.Closed.SequenceEqual([Location(3)]), "Wrong opener or duplicate fetch");
            Check(s.Events.Count == 1 && s.Closer.ClosedInstanceCount == 1 && s.Status.Last().Contains("Whitelisted 2"), "Incorrect closure report");
        });
        yield return ("Auto Closer ignores unrelated, ambiguous, stale and unavailable opener records", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.Http.Locations = Enumerable.Range(1, 5).Select(Location).ToList();
            s.Http.Created(Location(1), Other, "different-group");
            s.Http.Created(Location(2), Other, type: "group.instance.kick");
            s.Http.Created(Location(3).Replace(World, "wrld_different"), Other);
            s.Http.Created(Location(4), Friend); s.Http.Created(Location(4), Other);
            s.State.Cached.Add(new() { EventType = "group.instance.create", TargetId = Location(5), ActorId = Other, CreatedAt = DateTime.UtcNow.AddDays(-4) });
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Closed.Count == 0 && s.Status.Last().Contains("5 awaiting"), "Uncertain attribution closed an instance");
            s.Http.Denied = true;
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Lookups == 2 && s.Http.Closed.Count == 0 && s.Status.Last().Contains("5 awaiting"), "Access denied allowed a close");
        });
        yield return ("Auto Closer reads cached creation events and permits intentional manual closure", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.State.Settings.AutoCloserAllowedAccessTypes = "members";
            s.State.Settings.AutoCloserAllowedRegions = "jp";
            s.State.Cached.Add(new() { EventType = "group.instance.create", TargetId = Location(1), ActorId = Friend, CreatedAt = DateTime.UtcNow });
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Lookups == 0 && s.Http.Closed.Count == 0 && s.Status.Last().Contains("Whitelisted 1"), "Cached opener missed");
            await s.Closer.CloseInstanceAsync(World, Location(1).Split(':')[1]);
            Check(s.Http.Closed.SequenceEqual([Location(1)]), "Manual closure blocked");
        });
        yield return ("Auto Closer without a whitelist skips the audit lookup and still enforces rules", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.State.Group.AutoCloserWhitelist.Clear();
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Lookups == 0 && s.Http.Closed.SequenceEqual([Location(1)]), "Empty whitelist disabled existing rules");
        });
        yield return ("Auto Closer discards a stopped or switched group check", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.Http.Created(Location(1), Other);
            s.Http.BeforeAudit = () => s.Closer.StopMonitoring();
            await s.Closer.StartMonitoringAsync(Group);
            s.Http.BeforeAudit = () => s.Api.CurrentGroupId = "different";
            await s.Closer.StartMonitoringAsync(Group);
            Check(s.Http.Lookups == 2 && s.Http.Closed.Count == 0, "An obsolete check closed an instance");
        });
        yield return ("Opener whitelist saves multiple IDs, survives reload, isolates groups and rolls back on failure", async () =>
        {
            using var s = new Scenario(await Fixture.Create(root));
            s.State.Group.AutoCloserWhitelist.Clear();
            s.State.Roster.Add(new() { DisplayName = "Other host", UserId = Friend });
            var vm = s.Model();
            vm.AddMeCommand.Execute(null); vm.AddMeCommand.Execute(null);
            vm.MemberQuery = "host";
            await vm.FindMembersCommand.ExecuteAsync(null);
            var friend = vm.MemberMatches.Single();
            vm.AddMemberCommand.Execute(friend);
            Check(vm.WhitelistedMembers.Count == 2, "Duplicates or missing members");
            vm.MemberQuery = Other;
            await vm.FindMembersCommand.ExecuteAsync(null);
            Check(vm.MemberMatches.Single().UserId == Other, "Member ID lookup failed without role-management access");
            s.State.Group = Newtonsoft.Json.JsonConvert.DeserializeObject<GroupConfiguration>(
                Newtonsoft.Json.JsonConvert.SerializeObject(s.State.Group))!;
            vm.RefreshGroup(Group);
            Check(vm.WhitelistedMembers.Count == 2, "Persisted list unavailable");
            s.State.CanSave = false;
            vm.RemoveMemberCommand.Execute(friend);
            Check(s.State.Group.AutoCloserWhitelist.ContainsKey(Friend), "Failed save removed protection");
            s.State.CanSave = true;
            vm.RemoveMemberCommand.Execute(friend);
            Check(vm.WhitelistedMembers.Single().UserId == Me, "Wrong account removed");
            s.Api.CurrentGroupId = s.State.Group.GroupId = s.State.CurrentGroupId = "other";
            s.State.Group.AutoCloserWhitelist = new();
            vm.RefreshGroup("other");
            vm.AddMemberCommand.Execute(friend);
            Check(vm.WhitelistedMembers.Count == 0 && s.State.Group.AutoCloserWhitelist.Count == 0, "Cross-group leak");
        });
    }
}
