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
    public object? GetService(Type type)
    {
        if (_instances.TryGetValue(type, out var instance)) return instance;
        if (type == typeof(GroupInviteLedger)) instance = new GroupInviteLedger(Path.Combine(Root, "invites.db"));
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
        if (name.StartsWith("add_") || name.StartsWith("remove_") || name.StartsWith("set_")) return null;
        if (name == "get_Settings") return Owner.Settings;
        if (name == "get_ManagedGroups") return Owner.Groups;
        if (name == "get_CurrentGroupId") return Owner.Groups[0].GroupId;
        if (name == "get_CurrentUserId") return "usr_11111111-1111-1111-1111-111111111111";
        if (name == "get_CurrentUserDisplayName") return "Alex";
        if (name == "get_IsLoggedIn") return true;
        if (name == "get_CurrentUserProfilePicUrl") return null;
        var result = method.ReturnType;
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
