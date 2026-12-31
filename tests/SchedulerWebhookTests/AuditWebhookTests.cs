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
        Check(audit.DeliveryPending == 0 && audit.DeliveryConfirmed == 2 && audit.DeliveryFailures == 1, "Incorrect delivery receipt");
        Check(db.Sent.SequenceEqual(["join", "accepted"]), "wrong success markers for failed or skipped events");

        await CheckLivePagingAsync(settings, discord);
        handler.FailRole = false;
        a.DiscordWebhookRoleEvents = "https://offline.invalid/role";
        a.DiscordWebhookInstanceEvents = "https://offline.invalid/instance";
        a.DiscordWebhookGroupEvents = "https://offline.invalid/group";
        a.DiscordWebhookAnnouncementEvents = "https://offline.invalid/announcement";
        a.DiscordWebhookGalleryEvents = "https://offline.invalid/gallery";
        a.DiscordWebhookPostEvents = "https://offline.invalid/post";
        a.DiscordNotifyRoleCreate = a.DiscordNotifyGroupUpdate = a.DiscordNotifyAnnouncementCreate = true;
        a.DiscordNotifyUserKicked = a.DiscordNotifyInstanceKick = true;
        a.DiscordNotifyGalleryCreate = a.DiscordNotifyPostCreate = true;
        foreach (var (eventType, path) in new[] {
            ("group.role.create", "/role"), ("group.instance.create", "/instance"),
            ("group.update", "/group"), ("group.announcement.create", "/announcement"),
            ("group.gallery.create", "/gallery"), ("group.post.create", "/post"),
            ("group.user.kick", "/member"), ("group.instance.kick", "/instance"),
            ("group.member.kick", "/member"), ("group.invite.create", "/invite"),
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

    private static async Task CheckLivePagingAsync(ISettingsService settings, IDiscordWebhookService discord)
    {
        var api = DispatchProxy.Create<IVRChatApiService, AuditFixture>();
        var cache = DispatchProxy.Create<ICacheService, AuditFixture>();
        var security = DispatchProxy.Create<ISecurityMonitorService, AuditFixture>();
        var requests = (AuditFixture)(object)api;
        var db = (AuditFixture)(object)cache;
        var tracked = ((AuditFixture)(object)security).Tracked;
        var offsets = new List<int>();
        var anchor = DateTimeOffset.UtcNow.AddSeconds(-30);
        object Row(string id, int seconds, string type = "group.member.leave") =>
            new { id, eventType = type, created_at = anchor.AddSeconds(seconds), actorId = "actor" };
        var rows = Enumerable.Range(0, 110).Select(i => Row($"base-{i}", -i)).ToList();
        var fail = false;
        requests.Page = (count, offset) =>
        {
            offsets.Add(offset);
            if (fail && offset == 100) throw new AuditLogFetchException("Page two unavailable");
            return JsonSerializer.SerializeToElement(new { results = rows.Skip(offset).Take(count) });
        };
        using var audit = new AuditLogService(api, cache, discord, settings, security);
        await audit.StartPollingAsync("a");
        Check(offsets.SequenceEqual([0]) && audit.TotalLogCount == 100, "bootstrap fetched unrequested history");
        rows.Insert(1, Row("historic", -1, "group.user.ban"));
        rows.Insert(0, Row("tie", 0, "group.user.ban"));
        rows.Insert(0, Row("late-join", 1, "group.member.join"));
        rows.InsertRange(0, Enumerable.Range(0, 505).Select(i => Row($"new-{i}", 2)));
        rows.Insert(0, Row("live", 3, "group.user.ban"));
        rows.Insert(100, rows[0]);

        offsets.Clear();
        fail = true;
        await audit.RefreshLogsAsync();
        Check(audit.CheckFailed && offsets.SequenceEqual([0, 100]) && audit.TotalLogCount == 100 &&
            tracked.Count == 0 && db.Sent.Count == 0, "failed live batch advanced checkpoint or dispatched events");
        fail = false;
        offsets.Clear();
        await audit.RefreshLogsAsync();
        Check(!audit.CheckFailed && offsets.SequenceEqual([0, 100, 200, 300, 400]) && tracked.SequenceEqual(["live"]),
            "live retry exceeded its bound or double-counted an overlapping event");
        audit.StopPolling();
        Check(db.Cursors.Count == 1 && db.Cursors.ContainsKey("audit_live_cursor_v1_a"), "missing per-group SQLite cursor");
        rows.Insert(0, Row("head", 4));
        offsets.Clear();
        using var restarted = new AuditLogService(api, cache, discord, settings, security);
        await restarted.StartPollingAsync("a");
        Check(offsets.SequenceEqual([0, 501]) && restarted.TotalLogCount == 609 && db.Cursors.Count == 0,
            "missed shifted continuation after restart, retained stale cursor or imported older history");
        await restarted.RefreshLogsAsync();
        Check(tracked.SequenceEqual(["live", "tie"]) && db.Sent.SequenceEqual(["late-join"]),
            "catch-up repeated an action, moderated history or lost a notification");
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
    public Func<int, int, JsonElement>? Page;
    public List<string> Tracked = new();
    public Dictionary<string, string> Cursors = new();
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
                var fresh = logs.Where(l => _logs.All(old => old.Id != l.Id)).ToList();
                _logs.AddRange(fresh);
                return Task.FromResult(fresh.Count);
            case "MarkLogsAsSentToDiscordAsync":
                Sent.AddRange((IEnumerable<string>)args![0]!);
                return Task.CompletedTask;
            case "SaveAsync":
                Cursors[(string)args![0]!] = JsonSerializer.Serialize(args[1]);
                return Task.CompletedTask;
            case "LoadAsync" when method.ReturnType == typeof(Task<JsonElement?>):
                return Task.FromResult<JsonElement?>(Cursors.TryGetValue((string)args![0]!, out var json)
                    ? JsonSerializer.Deserialize<JsonElement>(json) : null);
            case "DeleteAsync":
                Cursors.Remove((string)args![0]!);
                return Task.CompletedTask;
            case "TrackActionAsync":
                Tracked.Add((string)args![4]!);
                return Task.FromResult(true);
            case "GetGroupAuditLogsAsync":
                if (Page != null) return Task.FromResult<JsonElement?>(Page((int)args![1]!, (int)args[2]!));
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
