using System.Collections;
using System.IO;
using System.Net.Http;
using System.Reflection;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

public sealed class PreviewServices : IServiceProvider, IDisposable
{
    private readonly Dictionary<Type, object> _instances = new();
    public readonly string Root = Path.Combine(Path.GetTempPath(), "vrcgt-ui-" + Guid.NewGuid());
    public AppSettings Settings = new();
    public List<GroupConfiguration> Groups = new() { new GroupConfiguration { GroupId = "grp_11111111-1111-1111-1111-111111111111", GroupName = "Aurora Collective" } };
    public PreviewServices() { Directory.CreateDirectory(Root); }
    public Func<string,object?[]?,object?>? OverrideCall;
    public bool DenyRequests;
    public System.Net.HttpStatusCode? GroupFailure;
    public bool FailSettingsSave;
    public Func<WorldCategory, CancellationToken, Task<IReadOnlyList<WorldSuggestion>>>? Discover;
    public int ModerationCalls;
    public bool Polling;
    public TaskCompletionSource<List<GroupJoinRequest>>? PendingRequests;
    public TaskCompletionSource<List<GroupInstanceDetails>>? PendingInstances;
    public object? GetService(Type type)
    {
        if (_instances.TryGetValue(type, out var instance)) return instance;
        if (type == typeof(VRCGroupTools.Data.WorkspaceDatabase)) instance = new VRCGroupTools.Data.WorkspaceDatabase(Root);
        else if (type == typeof(GroupInviteLedger)) instance = new GroupInviteLedger(Path.Combine(Root, "invites.db"));
        else if (type == typeof(BulkInviterViewModel)) instance = new BulkInviterViewModel((IVRChatApiService)GetService(typeof(IVRChatApiService))!,
            () => Groups[0].GroupId, (GroupInviteLedger)GetService(typeof(GroupInviteLedger))!, cache: (ICacheService)GetService(typeof(ICacheService))!);
        else if (type == typeof(OpenInstanceAnnouncementService)) instance = new OpenInstanceAnnouncementService(Path.Combine(Root, "announcements.db"),
            () => new("usr_11111111-1111-1111-1111-111111111111", Groups[0].GroupId, true),
            (_, _) => Task.FromResult(new AnnouncementSnapshot(true, Array.Empty<AnnounceableInstance>())), new HttpClient(new DenyNetwork()), () => DateTime.UtcNow);
        else if (type.IsInterface)
        {
            instance = DispatchProxy.Create(type, typeof(PreviewProxy)); ((PreviewProxy)instance).Owner = this;
        }
        else if (type == typeof(Func<string>) || type == typeof(Func<string?>)) instance = (Func<string>)(() => Groups[0].GroupId);
        else if (type == typeof(Func<List<string>>)) instance = (Func<List<string>>)(() => Groups.Select(g => g.GroupId).ToList());
        else if (type == typeof(string)) return "";
        else if (type.Namespace == "VRCGroupTools.ViewModels")
        {
            var constructor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
            instance = constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType == typeof(GroupInviteLedger)
                ? GetService(p.ParameterType) : p.Name == "logDirectory" ? Root : p.HasDefaultValue ? p.DefaultValue : GetService(p.ParameterType)).ToArray());
        }
        else return FixtureData.Create(type);
        if (instance is DashboardViewModel dashboard) dashboard.OpenHistory = () => throw new InvalidOperationException("Offline");
        if (instance is MembersListViewModel or GroupJoinRequestsViewModel)
        {
            var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VRCGroupTools.Data.AppDbContext>();
            Microsoft.EntityFrameworkCore.SqliteDbContextOptionsBuilderExtensions.UseSqlite(options, $"Data Source={Root}/members.db;Pooling=False");
            using var db = new VRCGroupTools.Data.AppDbContext(options.Options);
            db.Database.EnsureCreated();
            if (instance is MembersListViewModel members) members.Journal = new(() => new(options.Options));
            if (instance is GroupJoinRequestsViewModel requests) requests.Journal = new(() => new(options.Options));
        }
        _instances[type] = instance; return instance;
    }
    public void Dispose() { foreach (var value in _instances.Values.OfType<IDisposable>()) value.Dispose(); }
    private sealed class DenyNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => throw new InvalidOperationException("UI tests must never send a network request.");
    }
}
public class PreviewProxy : DispatchProxy
{
    public PreviewServices Owner = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var name = method!.Name;
        if (Owner.OverrideCall?.Invoke(name,args) is {} response) return response;
        if (name.StartsWith("add_") || name.StartsWith("remove_") || name.StartsWith("set_")) return null;
        if (name == "get_Settings") return Owner.Settings;
        if (name == "get_ManagedGroups") return Owner.Groups;
        if (name == "get_CurrentGroupId") return Owner.Groups[0].GroupId;
        if (name == "GetGroupConfig") return Owner.Groups.FirstOrDefault(g => g.GroupId == (string)args![0]!);
        if (name == "TrySave") return !Owner.FailSettingsSave;
        if (name == "DiscoverWorldsAsync")
            return Owner.Discover!((WorldCategory)args![0]!, (CancellationToken)args[1]!);
        if (name == "get_IsPolling") return Owner.Polling;
        if (name == "StartPollingAsync") Owner.Polling = true;
        if (name == "StopPolling") Owner.Polling = false;
        if (name == "GetGroupJoinRequestsAsync" && Owner.PendingRequests != null) return Owner.PendingRequests.Task;
        if (Owner.GroupFailure is { } code && name is "GetGroupAsync" or "GetGroupInstancesAsync" or "GetGroupJoinRequestsAsync")
            throw new HttpRequestException("PRIVATE", null, code);
        if (name == "GetGroupAsync")
            return Task.FromResult(new GroupInfo { Id = (string)args![0]!, Name = "Aurora Collective", MemberCount = 9805, OnlineCount = 248 });
        if (name == "GetGroupInstancesAsync")
            return Owner.PendingInstances?.Task ?? Task.FromResult(new List<GroupInstanceDetails> { new() { UserCount = 41 }, new() { UserCount = 19 } });
        if (name == "GetGroupJoinRequestsAsync" && Owner.DenyRequests)
            return Task.FromException<List<GroupJoinRequest>>(new HttpRequestException("Access unavailable", null, System.Net.HttpStatusCode.Forbidden));
        if (name == "RespondToGroupJoinRequestAsync") Owner.ModerationCalls++;
        if (name == "GetGroupRolesAsync")
            return Task.FromResult(new List<GroupRole> { new() { RoleId = "grol_11111111-1111-1111-1111-111111111111", Name = "Event host" } });
        if (name == "LoadAsync" && method.ReturnType == typeof(Task<List<GroupMember>>))
            return Task.FromResult(new List<GroupMember>
            {
                new() { UserId = "usr_22222222-2222-2222-2222-222222222222", DisplayName = "LunaEcho" },
                new() { UserId = "usr_33333333-3333-3333-3333-333333333333", DisplayName = "LunaRiver" }
            });
        if (name == "get_CurrentUserId") return "usr_11111111-1111-1111-1111-111111111111";
        if (name == "get_CurrentUserDisplayName") return "Alex";
        if (name == "get_IsLoggedIn") return true;
        if (name == "get_CurrentUserProfilePicUrl") return null;
        if (method.DeclaringType == typeof(IVrcSearchService))
            return Task.FromResult(new VrcGroupStats((string)args![0]!, 9805, 248, 16, 2.4, DateTimeOffset.UtcNow,
                new VrcMemberHistory(new() { new(1780000000, 8400), new(1781000000, 8900), new(1781500000, 8725), new(1790000000, 9805) })));
        var result = method.ReturnType;
        if (name == "LoadAsync" && result == typeof(Task<List<MemberScanResult>>))
        {
            string[] names = ["LunaEcho", "PixelWillow", "NeonKestrel", "MapleVox", "RiverNine", "Lyra",
                "MoonlitFox", "Skylar", "Milo", "EchoBloom", "Rin", "Solstice", "Juno", "Nova", "Avery", "Orion"];
            return Task.FromResult(Enumerable.Range(0, 9805).Select(i => new MemberScanResult
            {
                DisplayName = i < names.Length ? names[i] : $"Member {i + 1}",
                UserId = $"usr_22222222-2222-2222-2222-{i + 1:000000000000}",
                IsAgeVerified = (i % 11) switch { 2 or 5 or 8 => false, 4 => null, _ => true },
                WasKicked = i == 10,
                IsSelected = i == 2
            }).ToList());
        }
        if (result == typeof(void)) return null;
        if (result == typeof(Task)) return Task.CompletedTask;
        if (result.IsGenericType && result.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var valueType = result.GenericTypeArguments[0];
            return typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(valueType).Invoke(null, new[] { FixtureData.Create(valueType) });
        }
        return FixtureData.Create(result);
    }
}
static class FixtureData
{
    public static object? Create(Type type)
    {
        if (type == typeof(string)) return "";
        if (type == typeof(bool)) return false;
        if (type.IsValueType) return Activator.CreateInstance(type);
        if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
        if (type.IsGenericType && type.IsInterface && type.GenericTypeArguments.Length == 1) return Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GenericTypeArguments));
        if (type.GetConstructor(Type.EmptyTypes) != null) return Activator.CreateInstance(type);
        return null;
    }
    public static void Populate(object? model)
    {
        if (model == null) return;
        if (model is ActivityCentreViewModel centre)
        {
            ServiceActivity Row(string key) => centre.Services.Single(r => r.Key == key);
            Row("audit").Update("Running", "4,588 saved entries. Pausing also stops security checks and audit webhooks.", DateTime.Now.AddMinutes(1).ToString("HH:mm:ss"), true, "Pause");
            Row("security").Update("Listening", "Checks new audit events using the saved security rules.", "On audit");
            Row("discord").Update("Listening", "Checks enabled audit events.", "On event");
            Row("staff").Update("Running", "Reads saved visits.", "Every 60s", true, "Pause");
            Row("requests").Update("Error", "Check failed. Verify request access.", DateTime.Now.AddSeconds(30).ToString("HH:mm:ss"), true, "Stop");
            Row("drafts").Update("Paused", "Local checks are paused.", "—");
            Row("previews").Update("Paused", "Preview checks are paused.", "—");
            Row("backup").Update("Manual", "Manual actions only.", "Manual");
            Row("dashboard").Update("Standby", "Checks every five minutes on the Dashboard.", "On return", false, "Pause");
            centre.Selected = Row("requests");
            centre.Summary = $"3 active  ·  2 paused  ·  1 error  ·  Updated {DateTime.Now:HH:mm:ss}";
            return;
        }
        if (model is DashboardViewModel dashboard)
        {
            dashboard.NextEvents = "Fri 18 Dec 21:00  Community night";
            dashboard.StaffCoverage = "4 staff · 08:20:00 covered";
            dashboard.OpenCases = "3 open reports";
            dashboard.Members = "9,805"; dashboard.Online = "248"; dashboard.Rooms = "4";
            dashboard.Requests = "17"; dashboard.Incidents = "2"; dashboard.Change = "+43 since yesterday";
            dashboard.Occupancy = "86 in instances"; dashboard.Connection = "Connected";
            dashboard.LastContact = "Last success 20:32:15"; dashboard.Status = "Checked 20:32:15";
            dashboard.Background = "4 running"; dashboard.BackgroundNote = "View activity";
            dashboard.History = new(new[] { 9560, 9601, 9682, 9664, 9708, 9762, 9805 }
                .Select((v, i) => new MemberHistoryPoint(1790000000 + 86400 * i, v)).ToList());
            dashboard.Source = "Membership  ·  Public history and local readings";
            return;
        }
        if (model is InstanceHistoryViewModel timeline)
        {
            var at = new DateTime(2026, 12, 13, 19, 20, 0, DateTimeKind.Utc);
            timeline.Status = "Checked 20:32   ·   12 local files   ·   Local time";
            var names = new[] { "Aurora Station", "The Glasshouse", "Afterglow Arcade", "Coastal Hideaway", "Tokyo Night", "Summit Lodge", "Velvet Sky" };
            var rooms = names.Select((name, i) => new HistoryRoom(new RoomAddress($"wrld_11111111-1111-1111-1111-11111111111{i}:20{48 + i}:hash", i % 2 == 0 ? "eu" : "use", i % 3 == 0 ? "members" : "public", i == 2))
            {
                World = new WorldInfo { Name = name, AuthorName = "Northlight", Capacity = 60 },
                OpenedUtc = at.AddHours(-i * 3), Opener = new[] { "LunaEcho", "Alex", "SkyRiver" }[i % 3],
                Live = i == 0, ClosedUtc = i == 0 || i == 4 ? null : at.AddHours(-i * 3 + 2),
                Joins = Enumerable.Range(0, 9 + i).Select(j => new InstanceJoin(at.AddHours(-i * 3).AddMinutes(35 - j),
                    new[] { "SkyRiver", "Alex", "LunaEcho", "Maple", "Nova" }[j % 5], $"usr_22222222-2222-2222-2222-22222222222{j % 5}")).ToList()
            }).ToList();
            timeline.SetRows(rooms);
            timeline.Selected = rooms[1];
            return;
        }
        if (model is StaffActivityViewModel activity)
        {
            var start = new DateTime(2026, 10, 6, 18, 0, 0, DateTimeKind.Utc);
            activity.Roles = [new("one", "Manager", true), new("two", "Moderator", true), new("three", "Event host", true), new("four", "Member", false)];
            activity.RosterStatus = "2,691 saved members. Use Members → Refresh after role changes.";
            activity.Individuals.Add(new("usr_11111111-1111-1111-1111-111111111111", "Alex"));
            activity.Status = "Updated 20:32:15  ·  Every 60s  ·  4 staff  ·  12 local logs";
            activity.Report = new(new[] { "Morgan", "Skyler", "Nova", "Rowan" }.Select((name, i) =>
            {
                var length = TimeSpan.FromMinutes(52 - i * 10);
                return new StaffRow("id" + i, name, length + length, length, TimeSpan.FromMinutes(100 - i * 15),
                    [new("#2048", start, start.AddMinutes(100 - i * 15))],
                    [new(start, start + length, length, "Host", "Player left", "#2048"),
                     new(start.AddDays(-1), start.AddDays(-1) + length, TimeSpan.Zero, "Staff", "Observer left", "#1618")]);
            }).ToList(), TimeSpan.FromMinutes(104));
            activity.SelectedStaff = activity.Report.Rows[0];
            activity.Avatars = [new("avtr_11111111-1111-1111-1111-111111111111", "Review at next event", 3, start),
                new("avtr_22222222-2222-2222-2222-222222222222", null, 1, start.AddMinutes(-15))];
            activity.AvatarStatus = "12 logs read · 2 IDs · 1 watchlist match";
            return;
        }
        if (model is AutoCloserViewModel closer)
        {
            closer.AddMeCommand.Execute(null);
            closer.MemberQuery = "Luna";
            closer.FindMembersCommand.Execute(null);
            closer.AddMemberCommand.Execute(closer.MemberMatches.First());
            closer.MemberQuery = "";
            return;
        }
        if (model is BadgeScannerViewModel scanner)
        {
            scanner.GroupId = "grp_11111111-1111-1111-1111-111111111111";
            scanner.LoadFromCacheCommand.Execute(null);
            return;
        }
        var values = new Dictionary<string, object>
        {
            ["Name"] = "Aurora Collective", ["MemberCount"] = 9805, ["OnlineCount"] = 248,
            ["Description"] = "A welcoming community for discovering new worlds, sharing experiences and making lasting connections. Join our weekly meetups and help shape what comes next.",
            ["Status"] = "Ready. Select an action to get started.", ["StatusText"] = "Ready. Your existing invitation history is preserved.",
            ["GroupId"] = "grp_11111111-1111-1111-1111-111111111111", ["CreatedAt"] = "12 May 2023", ["JoinedAt"] = "08 September 2024",
            ["Username"] = "alex.community", ["WelcomeMessage"] = "Alex · Group manager"
        };
        foreach (var pair in values)
        {
            var prop = model.GetType().GetProperty(pair.Key);
            if (prop?.CanWrite == true && prop.PropertyType.IsInstanceOfType(pair.Value)) prop.SetValue(model, pair.Value);
        }
        var collections = new HashSet<string> { "Posts", "Members", "Bans", "SearchResults", "JoinRequests", "FilteredJoinRequests", "Friends", "FilteredFriends", "SeenUsers", "FilteredUsers", "AllResults", "FilteredResults", "FilteredLogs", "Results", "GeneratedLinks", "Instances", "Backups", "RecentIncidents" };
        foreach (var prop in model.GetType().GetProperties().Where(p => collections.Contains(p.Name)))
        {
            if (prop.GetValue(model) is not IList list || list.Count != 0 || !prop.PropertyType.IsGenericType) continue;
            var rowType = prop.PropertyType.GenericTypeArguments[0];
            for (var i = 0; i < 4; i++)
            {
                try { var row = Row(rowType, i, model); if (row != null) list.Add(row); }
                catch (Exception ex) { Console.WriteLine("FIXTURE " + prop.Name + ": " + ex.GetBaseException().Message); break; }
            }
        }
        if (model is AuditLogViewModel audit)
        {
            audit.HasLoadedLogs = true;
            audit.TotalLogCount = audit.FilteredLogs.Count;
            audit.StatusMessage = "Audit logs are up to date.";
        }
        if (model is FriendInviterViewModel friends) friends.StatusMessage = $"Loaded {friends.Friends.Count} friends";
        if (model is GameLogViewModel game) game.TotalUsersFound = game.SeenUsers.Count;
        if (model is UserSearchViewModel search) search.HasSearched = true;
        if (model is GroupPostsViewModel posts) { posts.CanLoadMore = false; posts.Status = "4 posts · Group announcements"; }
        if (model is GroupJoinRequestsViewModel requests) { requests.TotalRequests = requests.JoinRequests.Count; }
    }
    private static object? Row(Type type, int index, object? parent = null)
    {
        if (type.IsInterface || type == typeof(string) || type.IsValueType) return Create(type);
        var constructor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault();
        if (constructor == null) return null;
        var row = constructor.Invoke(constructor.GetParameters().Select(p => parent != null && p.ParameterType.IsInstanceOfType(parent) ? parent
            : p.ParameterType == typeof(SeenUser) || p.ParameterType.Namespace?.StartsWith("VRCGroupTools.Data.Models") == true || p.ParameterType.Namespace == "VRCGroupTools.Services" && !p.ParameterType.IsInterface ? Row(p.ParameterType, index)
            : Create(p.ParameterType)).ToArray());
        string[] names = ["Morgan", "Skyler", "Nova", "Rowan"];
        foreach (var prop in type.GetProperties().Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
        {
            object? value = null;
            if (prop.PropertyType == typeof(string)) value = prop.Name switch
            {
                "EventType" when parent is AuditLogViewModel => new[] { "group.user.join", "group.role.update", "group.instance.create", "group.user.leave" }[index % 4],
                "Description" when parent is AuditLogViewModel => new[] { "Joined the group", "Updated a member’s role", "Opened an instance", "Left the group" }[index % 4],
                "FormattedTime" when parent is AuditLogViewModel => $"14:{54 - index * 12:00}",
                "Name" when parent is InstanceCreatorViewModel => new[] { "Aurora Observatory", "Moonlit Arcade", "Rainy Rooftop", "Orchard Cafe" }[index % 4],
                "Id" or "WorldId" when parent is InstanceCreatorViewModel => $"wrld_33333333-3333-3333-3333-{index:000000000000}",
                "DisplayName" or "Name" or "ActorName" or "ActorDisplayName" or "TargetName" or "UserName" => names[index % names.Length],
                "Title" => new[] { "Friday world discovery", "Welcome to Aurora", "Community guidelines", "This week's meetups" }[index % 4],
                "Text" or "Description" or "Body" or "Summary" => "Come explore with the community. Meet familiar faces, discover a new favorite world and share the experience together.",
                "Id" or "UserId" or "TargetUserId" or "ActorId" => $"usr_22222222-2222-2222-2222-{index:000000000000}",
                "GroupId" => "grp_11111111-1111-1111-1111-111111111111",
                "Visibility" => "group", "Status" => "Ready", "RoleSummary" => index == 0 ? "Moderator" : "Member",
                "CreatedAt" or "JoinedAt" => "12 Dec 2026", "EventType" => "group.user.join", "Reason" => "Community rules",
                _ => null
            };
            else if (prop.PropertyType == typeof(DateTime)) value = DateTime.UtcNow.AddMinutes(-12 * (index + 1));
            else if (prop.PropertyType == typeof(bool) && prop.Name is "IsAgeVerified" or "IsVerified" or "Is18Plus") value = index % 2 == 0;
            if (value != null) prop.SetValue(row, value);
        }
        return row;
    }
}
