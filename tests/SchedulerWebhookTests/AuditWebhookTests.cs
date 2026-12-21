using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

public static class AuditWebhookTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static async Task RunAsync(string folder)
    {
        const string member = "https://offline.invalid/member";
        const string invite = "https://offline.invalid/invite";
        var a = new GroupConfiguration { GroupId = "a", DiscordWebhookMemberEvents = member,
            DiscordWebhookInviteEvents = invite, DiscordNotifyUserJoins = true, DiscordNotifyJoinRequests = true,
            DiscordNotifyUserRoleAdd = true, DiscordNotifyUserRoleRemove = true, DiscordNotifyInviteCreate = true,
            DiscordNotifyInstanceCreate = true };
        var b = new GroupConfiguration { GroupId = "b" };
        var settings = DispatchProxy.Create<ISettingsService, AuditFixture>();
        var state = (AuditFixture)(object)settings;
        state.Groups.AddRange([a, b]);
        var handler = new Recorder();
        using var http = new HttpClient(handler);
        var discord = new DiscordWebhookService(settings, http);
        using var announcements = new OpenInstanceAnnouncementService(Path.Combine(folder, "announcements.db"),
            () => new("user", state.Current, true), (_, _) => throw new Exception("Unexpected discovery"), http, () => DateTime.UtcNow);
        var vm = new DiscordSettingsViewModel(settings, discord, announcements);
        Check(vm.StatusMessage.Contains("Add a webhook for Instance"), "missing category status");
        state.Current = "b";
        vm.RefreshGroup();
        Check(vm.WebhookMemberEvents == "" && !vm.NotifyUserJoins, "group switch retained another destination");
        vm.WebhookMemberEvents = "https://offline.invalid/b";
        vm.NotifyUserJoins = true;
        Check(b.DiscordNotifyUserJoins && string.IsNullOrEmpty(b.DiscordWebhookInviteEvents) && a.DiscordWebhookMemberEvents == member,
            "saving settings leaked across groups");
        state.Current = "a";
        vm.RefreshGroup();
        Check(vm.WebhookMemberEvents == member && vm.WebhookInviteEvents == invite, "saved destinations did not reload");

        var api = DispatchProxy.Create<IVRChatApiService, AuditFixture>();
        var cache = DispatchProxy.Create<ICacheService, AuditFixture>();
        var db = (AuditFixture)(object)cache;
        using var audit = new AuditLogService(api, cache, discord, settings);
        Check(!discord.IsConfigured && discord.IsConfiguredForGroup("a"), "fixture needs category-only configuration");
        await audit.StartPollingAsync("a");
        await audit.RefreshLogsAsync();
        audit.StopPolling();
        Check(handler.Paths.SequenceEqual(["/member", "/invite", "/member"]), "audit poll misrouted or repeated events");
        Check(db.Sent.SequenceEqual(["join", "accepted"]), "wrong success markers for failed or skipped events");

        handler.FailRole = false;
        a.DiscordWebhookRoleEvents = "https://offline.invalid/role";
        a.DiscordWebhookInstanceEvents = "https://offline.invalid/instance";
        a.DiscordWebhookGroupEvents = "https://offline.invalid/group";
        a.DiscordWebhookAnnouncementEvents = "https://offline.invalid/announcement";
        a.DiscordWebhookGalleryEvents = "https://offline.invalid/gallery";
        a.DiscordWebhookPostEvents = "https://offline.invalid/post";
        a.DiscordNotifyRoleCreate = a.DiscordNotifyGroupUpdate = a.DiscordNotifyAnnouncementCreate = true;
        a.DiscordNotifyGalleryCreate = a.DiscordNotifyPostCreate = true;
        foreach (var (eventType, path) in new[] {
            ("group.role.create", "/role"), ("group.instance.create", "/instance"),
            ("group.update", "/group"), ("group.announcement.create", "/announcement"),
            ("group.gallery.create", "/gallery"), ("group.post.create", "/post"),
            ("group.user.invite", "/invite"), ("group.joinRequest", "/invite"),
            ("group.request.unblock", "/invite"), ("group.member.role.assign", "/member"),
            ("group.member.role.unassign", "/member") })
        {
            Check(await discord.SendAuditEventAsync(eventType, "actor", null, null, "a")
                && handler.Paths.Last() == path, "wrong route for " + eventType);
        }
        a.DiscordWebhookInstanceEvents = null;
        state.Global.DiscordWebhookUrl = "https://offline.invalid/global";
        a.DiscordWebhookUrl = "https://offline.invalid/legacy";
        Check(discord.GetWebhookUrlForEventType("group.member.join", "a") == member
            && discord.GetWebhookUrlForEventType("group.instance.create", "a") == a.DiscordWebhookUrl
            && discord.GetWebhookUrlForEventType("group.role.create", "b") == state.Global.DiscordWebhookUrl,
            "category, group and global precedence");
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public List<string> Paths { get; } = new();
        public bool FailRole = true;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.Method == HttpMethod.Post && request.RequestUri?.Host == "offline.invalid", "unexpected request");
            Paths.Add(request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var title = body.RootElement.GetProperty("embeds")[0].GetProperty("title").GetString()!;
            return new HttpResponseMessage(FailRole && title.Contains("Role Added") ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent);
        }
    }
}

public class AuditFixture : DispatchProxy
{
    public string Current = "a";
    public List<GroupConfiguration> Groups = new();
    public AppSettings Global = new();
    public List<string> Sent = new();
    public JsonElement? Results;
    public int Saves;
    public bool SaveSucceeds = true;
    private readonly List<AuditLogEntry> _logs = new();

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_Settings": return Global;
            case "get_CurrentGroupId": return Current;
            case "GetCurrentGroupConfig": return Groups.Single(g => g.GroupId == Current);
            case "GetGroupConfig": return Groups.Single(g => g.GroupId == (string)args![0]!);
            case "Save": return null;
            case "TrySave": Saves++; return SaveSucceeds;
            case "GetAuditLogCountAsync": return Task.FromResult(_logs.Count);
            case "LoadAuditLogsAsync": return Task.FromResult(_logs.ToList());
            case "AppendAuditLogsAsync":
                var logs = (List<AuditLogEntry>)args![1]!;
                if (logs.DistinctBy(l => l.Id).Count() != logs.Count) throw new Exception("Duplicate cache insert");
                _logs.AddRange(logs);
                return Task.FromResult(logs.Count);
            case "MarkLogsAsSentToDiscordAsync":
                Sent.AddRange((IEnumerable<string>)args![0]!);
                return Task.CompletedTask;
            case "GetGroupAuditLogsAsync":
                if (Results.HasValue) return Task.FromResult(Results);
                var now = DateTimeOffset.UtcNow;
                object Event(string id, string eventType, int minutes = 0) =>
                    new { id, eventType, created_at = now.AddMinutes(minutes), data = (string?)null };
                var results = new[] { Event("join", "group.member.join"), Event("join", "group.member.join"),
                    Event("disabled", "group.member.leave"), Event("expired", "group.member.join", -60),
                    Event("missing", "group.instance.create"), Event("accepted", "group.request.accept"),
                    Event("failed", "group.member.role.assign") };
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { results }));
            default: throw new Exception("Unexpected call " + method.Name);
        }
    }
}
