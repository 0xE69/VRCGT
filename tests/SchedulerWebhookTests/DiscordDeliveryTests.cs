using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class DiscordDeliveryTests
{
    private const string Destination = "https://discord.com/api/webhooks/123456789012345678/offline-test-token-only";

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static ISettingsService Settings(out GroupConfiguration group)
    {
        var settings = DispatchProxy.Create<ISettingsService, AuditFixture>();
        group = new GroupConfiguration { GroupId = "a", DiscordWebhookInstanceEvents = Destination };
        ((AuditFixture)(object)settings).Groups.Add(group);
        return settings;
    }

    public static Task Shared(string folder)
    {
        var settings = Settings(out var group);
        var fixture = (AuditFixture)(object)settings;
        var other = new GroupConfiguration { GroupId = "b", DiscordWebhookMemberEvents = "other" };
        fixture.Groups.Add(other);
        using var client = new HttpClient(new Recorder());
        var discord = new DiscordWebhookService(settings, client);
        using var announcements = new OpenInstanceAnnouncementService(Path.Combine(folder, "announcements.db"),
            () => new("user", fixture.Current, true), (_, _) => throw new Exception("unexpected discovery"), client, () => DateTime.UtcNow);
        var vm = new DiscordSettingsViewModel(settings, discord, announcements);
        vm.NotifyInstanceKick = true;
        var saves = fixture.Saves;
        vm.UseForAllCommand.Execute(null);
        Check(fixture.Saves == saves + 1 && vm.ActiveAuditCategories == 1 && !vm.NotifyInstanceAnnouncement,
            "Applying the existing URL must save once and keep the selections");
        foreach (var type in new[] { "member.join", "role.update", "instance.kick", "update", "invite.accept",
                     "announcement.create", "gallery.delete", "post.create" })
            Check(discord.GetWebhookUrlForEventType("group." + type, "a") == Destination, type);
        Check(group.DiscordWebhookUrl == null && settings.Settings.DiscordWebhookUrl == null &&
            other.DiscordWebhookMemberEvents == "other" && other.DiscordWebhookInstanceEvents == null,
            "shared action escaped the selected group");
        vm.SharedWebhook = "https://example.org/invalid";
        vm.ApplySharedWebhook(() => throw new Exception("Invalid input reached confirmation"));
        Check(fixture.Saves == saves + 1, "saved invalid URL");
        vm.SharedWebhook = Destination + "2";
        vm.ApplySharedWebhook(() => false);
        Check(group.DiscordWebhookPostEvents == Destination, "cancelled replacement changed destination");
        fixture.SaveSucceeds = false;
        vm.ApplySharedWebhook(() => true);
        Check(vm.WebhookMemberEvents == Destination && group.DiscordWebhookPostEvents == Destination, "save failure changed routing");
        fixture.SaveSucceeds = true;
        vm.ApplySharedWebhook(() => true);
        Check(vm.SharedWebhook == "" && group.DiscordWebhookPostEvents == Destination + "2", "replacement failed");
        vm.SelectAllCommand.Execute(null);
        vm.SharedWebhook = Destination;
        fixture.Current = "b";
        vm.RefreshGroup();
        Check(vm.SharedWebhook == "" && !vm.NotifyInstanceKick && !vm.NotifyInstanceAnnouncement, "selection leaked across groups");
        fixture.Current = "a";
        vm.RefreshGroup();
        Check(vm.NotifyInstanceKick && vm.NotifyInstanceAnnouncement && vm.ActiveAuditCategories == 8, "select all or reload failed");
        vm.DeselectAllCommand.Execute(null);
        Check(!group.DiscordNotifyInstanceKick && !group.DiscordNotifyInstanceAnnouncement, "clear failed");
        return Task.CompletedTask;
    }

    public static async Task Manual(string folder)
    {
        var settings = Settings(out var group);
        var fixture = (AuditFixture)(object)settings;
        var recorder = new TestChannel();
        using var client = new HttpClient(recorder);
        var discord = new DiscordWebhookService(settings, client);
        using var announcements = new OpenInstanceAnnouncementService(Path.Combine(folder, "test.db"),
            () => new("user", fixture.Current, true), (_, _) => throw new Exception("unexpected discovery"), client, () => DateTime.UtcNow);
        var vm = new DiscordSettingsViewModel(settings, discord, announcements);
        Task Send(string source) => vm.TestWebhookCommand.ExecuteAsync(source);
        Check(recorder.Requests.Count == 0, "loading settings sent a message");
        await Send("Shared webhook");
        Check(recorder.Requests.Single() == Destination + "?wait=true" && vm.TestStatus.Contains("Discord confirmed")
            && !vm.IsTesting && fixture.Saves == 0 && !group.DiscordNotifyInstanceKick, "single shared destination or test isolation");

        vm.SharedWebhook = Destination + "2?thread_id=5678&wait=false";
        await Send("Shared webhook");
        Check(recorder.Requests.Last() == Destination + "2?thread_id=5678&wait=true" &&
            group.DiscordWebhookInstanceEvents == Destination && fixture.Saves == 0, "draft selection, wait or thread handling");
        vm.SharedWebhook = "https://discord.com.example.org/api/webhooks/123/invalid";
        await Send("Shared webhook");
        await Send("Posts");
        Check(recorder.Requests.Count == 2, "invalid or missing URL posted");
        vm.SharedWebhook = "";
        vm.WebhookPostEvents = Destination + "3";
        await Send("Shared webhook");
        Check(recorder.Requests.Count == 2, "ambiguous shared test chose a channel");
        await Send("Posts");
        Check(recorder.Requests.Last() == Destination + "3?wait=true" && vm.TestStatus.Contains("Discord confirmed"),
            "category test routed incorrectly");

        recorder.Next = new(HttpStatusCode.NotFound) { Content = new StringContent(Destination) };
        await Send("Instances");
        Check(vm.TestStatus.Contains("404") && !vm.TestStatus.Contains("offline-test-token"), "unsafe or missing failure status");
        recorder.Next = new(HttpStatusCode.NoContent);
        await Send("Instances");
        Check(vm.TestStatus.Contains("unconfirmed"), "reported success without receipt");
        recorder.Next = new(HttpStatusCode.OK) { Content = new StringContent("""{"id":"123","webhook_id":"987"}""") };
        await Send("Instances");
        Check(vm.TestStatus.Contains("unconfirmed"), "mismatched webhook receipt accepted");
        recorder.Next = Limited("0.01");
        await Send("Instances");
        Check(recorder.Requests.Count == 8 && vm.TestStatus.Contains("Discord confirmed"), "429 test retry");
        recorder.Next = Limited("60");
        var pending = Send("Instances");
        Check(vm.IsTesting && !vm.TestWebhookCommand.CanExecute("Posts"), "concurrent test allowed");
        fixture.Groups.Add(new GroupConfiguration { GroupId = "b" });
        fixture.Current = "b";
        vm.RefreshGroup();
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Check(!vm.IsTesting && vm.TestStatus == "" && recorder.Requests.Count == 9, "group change retained an old test");
    }

    private sealed class TestChannel : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public HttpResponseMessage? Next;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Check(request.Method == HttpMethod.Post && body.RootElement.GetProperty("embeds")[0].GetProperty("title").GetString() == "VRCGT webhook test"
                && body.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0, "test message or mentions");
            var result = Next;
            Next = null;
            return result ?? new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"id":"123456789","webhook_id":"123456789012345678"}""") };
        }
    }

    private static IVRChatApiService Api()
    {
        var api = DispatchProxy.Create<IVRChatApiService, AuditFixture>();
        ((AuditFixture)(object)api).Results = JsonSerializer.SerializeToElement(new { results = new object[] {
            new { id = "kick", eventType = "group.instance.kick", targetDisplayName = "Guest", created_at = DateTimeOffset.UtcNow },
            new { id = "notice", eventType = "group.instance.announcement", description = "Notice posted",
                data = new { title = "Welcome", message = "Doors open" }, created_at = DateTimeOffset.UtcNow }
        }});
        return api;
    }

    public static async Task Events()
    {
        var settings = Settings(out var group);
        group.DiscordNotifyInstanceKick = group.DiscordNotifyInstanceAnnouncement = true;
        group.DiscordWebhookMemberEvents = "https://offline.invalid/wrong-member";
        group.DiscordWebhookAnnouncementEvents = "https://offline.invalid/wrong-announcement";
        var recorder = new Recorder { Responses = [Limited("0.08"), Limited("0.01", "1")] };
        using var client = new HttpClient(recorder);
        var discord = new DiscordWebhookService(settings, client);
        var cache = DispatchProxy.Create<ICacheService, AuditFixture>();
        using var audit = new AuditLogService(Api(), cache, discord, settings);
        await audit.StartPollingAsync("a");
        await audit.RefreshLogsAsync();
        Check(recorder.Bodies.Count == 4 && recorder.Bodies.Take(3).Distinct().Count() == 1 &&
            recorder.Bodies[0].Contains("Instance Kick") && recorder.Bodies[0].Contains("Guest") &&
            recorder.Bodies[3].Contains("Instance Announcement") && recorder.Bodies[3].Contains("Welcome")
            && recorder.Bodies[3].Contains("Doors open"), "wrong retry payload or missing instance details");
        Check(recorder.Times[1] - recorder.Times[0] >= 75 && recorder.Times[2] - recorder.Times[1] >= 995,
            "ignored body or longer header delay");
        Check(((AuditFixture)(object)cache).Sent.SequenceEqual(["kick","notice"]) && audit.DeliveryFailures == 0,
            "accepted notification marked incorrectly");
        Check(!discord.ShouldSendAuditEvent("group.user.kick", "a") &&
            !discord.ShouldSendAuditEvent("group.announcement.create", "a"), "new toggles enabled unrelated events");
    }

    public static async Task Limits()
    {
        var settings = Settings(out var group);
        group.DiscordNotifyInstanceKick = true;
        var recorder = new Recorder { Responses = [Limited(), Limited(), Limited(), Limited(), new(HttpStatusCode.Forbidden)] };
        using var client = new HttpClient(recorder);
        var discord = new DiscordWebhookService(settings, client);
        Task<bool> Send() => discord.SendAuditEventAsync("group.instance.kick", "Actor", "Guest", null, "a");
        Check(!await Send() && recorder.Bodies.Count == 4, "expected three retries");
        Check(!await Send() && recorder.Bodies.Count == 5, "retried a 403");
        recorder.Responses.Add(Limited("0.08"));
        var changed = Send();
        group.DiscordWebhookInstanceEvents = Destination + "2";
        Check(!await changed && recorder.Bodies.Count == 6, "retried after the route changed");
        group.DiscordWebhookInstanceEvents = Destination;
        recorder.Responses.Add(Limited("60"));
        var cache = DispatchProxy.Create<ICacheService, AuditFixture>();
        using var audit = new AuditLogService(Api(), cache, discord, settings);
        var pending = audit.StartPollingAsync("a");
        Check(recorder.Bodies.Count == 7, "expected a rate limited send");
        await audit.RefreshLogsAsync().WaitAsync(TimeSpan.FromSeconds(2));
        audit.StopPolling();
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Check(recorder.Bodies.Count == 7 && ((AuditFixture)(object)cache).Sent.Count == 0, "pause did not cancel retry");
    }

    private static HttpResponseMessage Limited(string seconds = "0.01", string? header = null)
    {
        var result = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            { Content = new StringContent("{\"retry_after\":" + seconds + "}") };
        if (header != null) result.Headers.TryAddWithoutValidation("Retry-After", header);
        return result;
    }

    private sealed class Recorder : HttpMessageHandler
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        public List<long> Times { get; } = [];
        public List<string> Bodies { get; } = [];
        public List<HttpResponseMessage> Responses { get; init; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Times.Add(_clock.ElapsedMilliseconds);
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            Check(request.RequestUri!.AbsoluteUri == Destination, "wrong channel");
            if (Responses.Count == 0) return new(HttpStatusCode.NoContent);
            var next = Responses[0];
            Responses.RemoveAt(0);
            return next;
        }
    }
}
