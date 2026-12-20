using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

public static class OfflineChecks
{
 public static async Task RunAsync()
 {
 var root = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), "vrcgt-scheduler-tests-" + Guid.NewGuid());
 Directory.CreateDirectory(root);
 int count = 0; var failures = new List<string>();
 void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
 async Task Test(string name, Func<Task> test) { try { await test(); count++; Console.WriteLine("PASS " + name); } catch (Exception e) { failures.Add(name + ": " + e.Message); Console.WriteLine("FAIL " + name + ": " + e.Message); } }
 string Folder() { var p = Path.Combine(root, Guid.NewGuid().ToString()); Directory.CreateDirectory(p); return p; }
 var group = "grp_11111111-1111-1111-1111-111111111111"; var group2 = "grp_22222222-2222-2222-2222-222222222222";
 var world = "wrld_11111111-1111-1111-1111-111111111111";
 var instanceId = "12345~group(" + group + ")~groupAccessType(public)~region(eu)";
 var now = new DateTime(2026, 11, 7, 12, 0, 0, DateTimeKind.Utc);
 var api = DispatchProxy.Create<IVRChatApiService, NoNetwork>(); var discord = DispatchProxy.Create<IDiscordWebhookService, NoNetwork>();
 CalendarEventService Calendar(string p) => new(api, discord, p, () => now);
 CalendarEvent Event(string g) => new() { Name = "Event", GroupId = g, TimeZoneId = "UTC", StartTime = now.AddHours(1), EndTime = now.AddHours(2) };
 EventAutomationRule Rule() => new() { Enabled = true, PostTitle = "Hello {EventName}", PostBody = "body {Description}", TimeOffset = TimeSpan.FromHours(1) };
 await Test("audit category routing, filtering and group switching", () => AuditWebhookTests.RunAsync(Folder()));
 await Test("shared webhook, per-group isolation and event selection", () => DiscordDeliveryTests.Shared(Folder()));
 await Test("manual webhook test confirms one message, redacts errors and cancels stale requests", () => DiscordDeliveryTests.Manual(Folder()));
 await Test("instance kick and announcement routing, 429 delay and success deduplication", DiscordDeliveryTests.Events);
 await Test("Discord retry limits, non-429 failures and cancellation", DiscordDeliveryTests.Limits);
 await Test("constructor has no generation, save or background work", async () => { var p = Folder(); await Calendar(p).GetEventsAsync(); Check(Directory.GetFiles(p).Length == 0, "constructor rewrote schedules"); });
 await Test("post exact due boundary, durable restart, zero external calls", async () => {
  var p = Folder(); var c = Calendar(p); var e = Event(group); e.Description = "Description"; await c.AddOrUpdateEventAsync(e); await c.AddOrUpdateAutomationRuleAsync(Rule());
  now = now.AddTicks(-1); await c.RunAutomationChecksAsync(); Check((await c.GetPendingPostsAsync()).Count == 0, "early draft"); now = now.AddTicks(1);
  await c.RunAutomationChecksAsync(); var drafts = await c.GetPendingPostsAsync(); Check(drafts.Count == 1 && drafts[0].Title == "Hello Event" && drafts[0].Body == "body Description", "missing exact due draft");
  await Calendar(p).RunAutomationChecksAsync(); Check((await Calendar(p).GetPendingPostsAsync()).Count == 1, "restart duplicated");
 });
 await Test("concurrent post checks single draft and group filter", async () => { var p = Folder(); var c = Calendar(p); var r = Rule(); r.FilterGroupId = group; await c.AddOrUpdateAutomationRuleAsync(r); await c.AddOrUpdateEventAsync(Event(group)); await c.AddOrUpdateEventAsync(Event(group2)); await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => c.RunAutomationChecksAsync())); Check((await c.GetPendingPostsAsync()).Count == 1, "overlap/group filter"); });
 await Test("old after-event schedules cannot flood restart", async () => { var c = Calendar(Folder()); var r = Rule(); r.TriggerType = AutomationTriggerType.AfterEventEnd; r.TimeOffset = TimeSpan.Zero; var e = Event(group); e.StartTime = now.AddDays(-4); e.EndTime = now.AddDays(-3); await c.AddOrUpdateEventAsync(e); await c.AddOrUpdateAutomationRuleAsync(r); await c.RunAutomationChecksAsync(); Check((await c.GetPendingPostsAsync()).Count == 0, "old after-event flood"); });
 await Test("selected timezone and DST gap/fold/invalid zone", () => { Check(ScheduleTime.TryUtc(new(2026, 1, 10, 12, 0, 0), "Eastern Standard Time", out var utc) && utc.Hour == 17, "selected timezone ignored"); Check(!ScheduleTime.TryUtc(new(2026, 3, 8, 2, 30, 0), "Eastern Standard Time", out _), "gap accepted"); Check(!ScheduleTime.TryUtc(new(2026, 11, 1, 1, 30, 0), "Eastern Standard Time", out _), "fold accepted"); Check(!ScheduleTime.TryUtc(new(2026, 1, 1), "Not A Zone", out _), "invalid zone accepted"); return Task.CompletedTask; });
 await Test("recurrence exact-group dedup and no clone explosion", async () => { var c = Calendar(Folder()); var a = Event(group); var b = Event(group2); foreach (var e in new[] { a, b }) { e.Recurrence = new() { Enabled = true, Type = "SpecificDates", SpecificDates = new() { now.AddDays(1), now.AddDays(1), now.AddDays(2) } }; await c.AddOrUpdateEventAsync(e); } await c.GenerateRecurringEventsAsync(5); var first = await c.GetEventsAsync(); Check(first.Count == 6, "cross-group/date dedup failed: " + first.Count); await c.GenerateRecurringEventsAsync(5); Check((await c.GetEventsAsync()).Count == 6, "recurrence clones spawned seeds"); });
 await Test("corrupt pending history fails closed without overwrite", async () => { var p = Folder(); File.WriteAllText(Path.Combine(p, "events.json.pending-posts.json"), "INVALID"); try { await Calendar(p).RunAutomationChecksAsync(); throw new Exception("invalid history silently overwritten"); } catch (JsonException) { } Check(File.ReadAllText(Path.Combine(p, "events.json.pending-posts.json")) == "INVALID", "invalid history lost"); });
 var url = "https://discord.com/api/webhooks/123456789012345678/" + new string('x', 64);
 AnnounceableInstance Candidate() => new(group, world, instanceId, "groupPublic", true, false, now);
 await Test("webhook URL rejects arbitrary hosts, SSRF, query and credentials", () => { Check(OpenInstanceAnnouncementService.ValidWebhook(url), "valid URL rejected"); foreach (var bad in new[] { url.Replace("https:", "http:"), url.Replace("discord.com", "discord.com.evil.test"), url.Replace("discord.com", "127.0.0.1"), url.Replace("discord.com", "discordapp.com"), url + "?wait=false", url + "#fragment", url.Replace("discord.com", "user@discord.com"), url.Replace("discord.com", "discord.com:8443"), url + "/messages/1" }) Check(!OpenInstanceAnnouncementService.ValidWebhook(bad), "unsafe URL accepted"); return Task.CompletedTask; });
 await Test("privacy stale/closed/unknown/member/plus/wrong-group fail closed", () => { var i = Candidate(); Check(OpenInstanceAnnouncementService.Eligible(i, group, now), "public candidate rejected"); foreach (var denied in new[] { i with { Access = "members" }, i with { Access = "plus" }, i with { Access = "private" }, i with { Active = null }, i with { Closed = null }, i with { Closed = true }, i with { GroupId = group2 }, i with { ObservedUtc = now.AddMinutes(-3) }, i with { ObservedUtc = now.AddMinutes(1) }, i with { InstanceId = instanceId + "~private(usr_private)" }, i with { InstanceId = instanceId + "~groupAccessType(members)" }, i with { InstanceId = instanceId + "~group(" + group2 + ")" } }) Check(!OpenInstanceAnnouncementService.Eligible(denied, group, now), "restricted/unknown disclosed"); return Task.CompletedTask; });
 await Test("authoritative parser requires details, owner, active, closure and roles", () => { var item = new JObject { ["location"] = world + ":" + instanceId, ["worldId"] = world, ["ownerId"] = group, ["type"] = "group", ["groupAccessType"] = "public", ["accessType"] = "groupPublic", ["active"] = true, ["closedAt"] = JValue.CreateNull(), ["roleRestricted"] = false }; Check(VRChatApiService.ParseAnnouncementInstance(item, group, world, instanceId, now) != null, "public detail rejected"); foreach (var field in new[] { "active", "closedAt", "roleRestricted", "ownerId", "location" }) { var clone = (JObject)item.DeepClone(); clone.Remove(field); Check(VRChatApiService.ParseAnnouncementInstance(clone, group, world, instanceId, now) == null, "missing field admitted: " + field); } item["roleRestricted"] = true; Check(VRChatApiService.ParseAnnouncementInstance(item, group, world, instanceId, now) == null, "role restriction leaked"); return Task.CompletedTask; });
 AnnouncementContext context = new("offline-actor", group, true);
 string Database() => Path.Combine(Folder(), "test.db");
 OpenInstanceAnnouncementService Service(string db, FakeDiscord handler, Func<string, CancellationToken, Task<AnnouncementSnapshot>>? discover = null) => new(db, () => context, discover ?? ((_, _) => Task.FromResult(new AnnouncementSnapshot(true, new[] { Candidate() }))), new HttpClient(handler), () => now);
 await Test("preview status tracks attempted checks, backoff, incomplete results and recovery", async () =>
 {
   var calls = 0;
   using var s = Service(Database(), new FakeDiscord(), (_, _) =>
   {
     if (++calls == 1) throw new HttpRequestException("offline");
     return Task.FromResult(new AnnouncementSnapshot(calls > 2, Array.Empty<AnnounceableInstance>()));
   });
   s.Configure(group, url, true);
   s.Start(group, false);
   var first = now;
   await s.PollOnceAsync(group);
   Check(s.CheckFailed && s.LastCheckUtc == first && s.NextCheckUtc == first.AddMinutes(5), "failure did not set a retry");
   now = first.AddMinutes(2);
   await s.PollOnceAsync(group);
   Check(s.CheckFailed && calls == 1 && s.LastCheckUtc == first, "cooldown counted as a check");
   now = first.AddMinutes(5);
   await s.PollOnceAsync(group);
   Check(s.CheckFailed && s.LastCheckUtc == now && s.NextCheckUtc == now.AddMinutes(2), "incomplete result reported healthy");
   now = first.AddMinutes(7);
   await s.PollOnceAsync(group);
   Check(!s.CheckFailed && s.LastCheckUtc == now && calls == 3, "recovered preview remained in error");
   s.Stop();
   Check(!s.CheckFailed && s.NextCheckUtc == null && s.LastCheckUtc == null, "stopped session retained status");
 });
 await Test("a cancelled discovery cannot overwrite the next group's state", async () =>
 {
   var pending = new TaskCompletionSource<AnnouncementSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
   using var s = Service(Database(), new FakeDiscord(), (_, _) => pending.Task);
   s.Configure(group, url, true);
   s.Configure(group2, url, true);
   s.Start(group, false);
   var old = s.PollOnceAsync(group);
   Check(!old.IsCompleted, "expected an outstanding discovery");
   context = context with { GroupId = group2 };
   try
   {
     s.Start(group2, false);
     var status = s.Status;
     var due = s.NextCheckUtc;
     pending.SetException(new HttpRequestException("old session"));
     await old;
     Check(s.IsRunning && !s.CheckFailed && s.LastCheckUtc == null && s.NextCheckUtc == due && s.Status == status,
        "stale failure modified the new run");
   }
   finally { context = context with { GroupId = group }; }
 });
 string State(string db) { using var c = new SqliteConnection("Data Source=" + db); c.Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT State || ':' || COALESCE(MessageId,'') FROM Delivery LIMIT 1"; return (string?)q.ExecuteScalar() ?? ""; }
 await Test("background checks never publish without per-item approval", async () => { var h = new FakeDiscord(); using var s = new OpenInstanceAnnouncementService(Database(), () => context, (_, _) => Task.FromResult(new AnnouncementSnapshot(true, new[] { Candidate() })), new HttpClient(h), () => now); s.Configure(group,url,true); s.Start(group,false); await s.PollOnceAsync(group); Check(h.Posts==0 && s.Ready.Count==1,"background monitoring published without per-item approval or failed to expose ready draft"); });
 await Test("Discord per-item preview cancellation account-change expiry and closure fail closed", async () => {
  foreach (var mode in new[] { "cancel", "account", "expiry", "closed" }) {
   context = new("offline-actor", group, true); var h = new FakeDiscord(); var reads = 0;
   using var s = Service(Database(), h, (_, _) => { reads++; return Task.FromResult(new AnnouncementSnapshot(true, new[] { Candidate() with { Closed = mode == "closed" && reads > 1 } })); });
   s.Configure(group,url,true); s.Start(group,false);
   await s.PollOnceAsync(group, approve: preview => { Check(preview.AccountId == "offline-actor" && preview.GroupId == group && preview.ChannelId == "111111111111111111" && !preview.Summary.Contains(new string('x',40)), "wrong/secret preview"); if (mode == "account") context = context with { AccountId = "changed" }; if (mode == "expiry") now = now.AddMinutes(6); return Task.FromResult(mode != "cancel"); });
   Check(h.Posts == 0, mode + " sent without valid approval");
  } context = new("offline-actor",group,true);
 });
 await Test("disabled by default; construction/configuration never sends", async () => { var h = new FakeDiscord(); using var s = Service(Database(), h); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 0 && !s.IsRunning, "unconfigured sent"); s.Configure(group, url, true); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 0 && !s.IsRunning, "config auto-started"); });
 await Test("DPAPI secret, exact-group opt-in, readback ID and restart dedup", async () => { var db = Database(); var h = new FakeDiscord(); using (var s = Service(db, h)) { s.Configure(group, url, true); Check(s.GetConfiguration(group).Enabled && !s.GetConfiguration(group2).Enabled, "configuration leaked group"); using (var secretDb = new SqliteConnection("Data Source=" + db)) { secretDb.Open(); using var secretQuery = secretDb.CreateCommand(); secretQuery.CommandText = "SELECT Secret FROM Configuration"; var encrypted = (byte[])secretQuery.ExecuteScalar()!; Check(!System.Text.Encoding.UTF8.GetString(encrypted).Contains(new string('x', 40)), "plaintext token persisted"); var clear = System.Security.Cryptography.ProtectedData.Unprotect(encrypted, System.Text.Encoding.UTF8.GetBytes("VRCGT-open-instances:" + group), System.Security.Cryptography.DataProtectionScope.CurrentUser); Check(System.Text.Encoding.UTF8.GetString(clear) == url, "DPAPI roundtrip failed"); } s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1 && h.Gets == 1 && State(db) == "Confirmed:123", "missing confirmed message ID: " + State(db)); Check(h.LastUri!.Query == "?wait=true", "no wait confirmation"); using var payload = JsonDocument.Parse(h.LastBody!); Check(payload.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength() == 0, "mentions allowed"); } using var restarted = Service(db, h); restarted.Start(group, false); await restarted.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1, "restart reannounced"); });
 await Test("overlapping services atomic claim prevents duplicate send", async () => { var db = Database(); var h = new FakeDiscord(); using var a = Service(db, h); a.Configure(group, url, true); using var b = Service(db, h); a.Start(group, false); b.Start(group, false); await Task.WhenAll(a.PollOnceAsync(group, approve: _ => Task.FromResult(true)), b.PollOnceAsync(group, approve: _ => Task.FromResult(true))); Check(h.Posts == 1, "concurrent duplicate"); });
 await Test("uncertain send never retried across restart", async () => { var db = Database(); var h = new FakeDiscord { Mode = "timeout" }; using (var s = Service(db, h)) { s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(State(db) == "Unknown:", "uncertainty lost"); } using var retry = Service(db, h); retry.Start(group, false); await retry.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1, "unknown retried"); });
 await Test("failed readback retains accepted ID without resend", async () => { var db = Database(); var h = new FakeDiscord { Mode = "readback-fail" }; using var s = Service(db, h); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); now = now.AddMinutes(3); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1 && State(db) == "SentUnverified:123", "readback failure resent/lost ID"); });
 await Test("429 backoff persists restart; only proven rejection retries", async () => { var db = Database(); var h = new FakeDiscord { Mode = "429" }; using (var s = Service(db, h)) { s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); } using var restart = Service(db, h); restart.Start(group, false); now = now.AddMinutes(3); await restart.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1, "rate limit ignored after restart"); now = now.AddMinutes(3); h.Mode = "ok"; await restart.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 2 && State(db) == "Confirmed:123", "proven 429 could not recover"); });
 await Test("pause/logout/group change during discovery prevents dispatch", async () => { foreach (var change in new[] { "pause", "logout", "group" }) { context = new("offline-actor", group, true); var h = new FakeDiscord(); OpenInstanceAnnouncementService? s = null; s = Service(Database(), h, (_, _) => { if (change == "pause") s!.Stop(); else context = change == "logout" ? context with { LoggedIn = false } : context with { GroupId = group2 }; return Task.FromResult(new AnnouncementSnapshot(true, new[] { Candidate() })); }); using (s) { s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 0, change + " did not block"); } } context = new("offline-actor", group, true); });
 await Test("incomplete discovery and polling pace cannot announce", async () => { var calls = 0; var h = new FakeDiscord(); using var s = Service(Database(), h, (_, _) => { calls++; return Task.FromResult(new AnnouncementSnapshot(false, new[] { Candidate() })); }); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(calls == 1 && h.Posts == 0, "incomplete sent or pacing ignored"); });
 await Test("redirect rejection, no replay, no sensitive error", async () => { var db = Database(); var h = new FakeDiscord { Mode = "redirect" }; using var s = Service(db, h); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1 && h.Gets == 0 && !s.Status.Contains("xxxxx") && State(db) == "Rejected:", "redirect/error leak"); });
 await Test("full group/world/instance/destination identity and conservative closure lifecycle", async () => { var db = Database(); var h = new FakeDiscord(); var candidate = Candidate(); using var s = Service(db, h, (_, _) => Task.FromResult(new AnnouncementSnapshot(true, new[] { candidate with { ObservedUtc = now } }))); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); candidate = candidate with { Closed = true }; now = now.AddMinutes(3); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); candidate = candidate with { Closed = false }; now = now.AddMinutes(3); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1, "same identity reannounced after closure"); candidate = candidate with { WorldId = "wrld_22222222-2222-2222-2222-222222222222" }; now = now.AddMinutes(3); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 2, "world identity collapsed"); s.Configure(group, url.Replace(new string('x',64), new string('y',64)), true); s.Start(group, false); now = now.AddMinutes(3); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 3, "changed destination did not get its own delivery scope"); });
 await Test("start/pause toggling cannot bypass discovery pacing", async () => { var n = 0; using var s = Service(Database(), new FakeDiscord(), (_, _) => { n++; return Task.FromResult(new AnnouncementSnapshot(true, Array.Empty<AnnounceableInstance>())); }); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); s.Stop(); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(n == 1, "restart button bypassed polling interval"); });
 await Test("deleted webhook disables destination before another instance can send", async () => { var db = Database(); var h = new FakeDiscord { Mode = "deleted" }; using var s = Service(db, h, (_, _) => Task.FromResult(new AnnouncementSnapshot(true, new[] { Candidate(), Candidate() with { InstanceId = "54321" + instanceId[5..] } }))); s.Configure(group, url, true); s.Start(group, false); await s.PollOnceAsync(group, approve: _ => Task.FromResult(true)); Check(h.Posts == 1 && !s.GetConfiguration(group).Enabled && !s.IsRunning, "deleted webhook kept receiving attempts"); });
 await Test("calendar VM supports isolated UI and explicit publication approval", () => { Check(typeof(CalendarEventViewModel).GetConstructor(new[] { typeof(ICalendarEventService), typeof(IVRChatApiService), typeof(Func<string>), typeof(Func<List<string>>) }) != null, "Cannot exercise calendar save without production session/DI"); return Task.CompletedTask; });
 await Test("saving calendar draft never publishes or uploads", async () => { var p = Folder(); var vm = new CalendarEventViewModel(Calendar(p), api, () => group, () => new() { group }); vm.Draft = Event(group); vm.Draft.Name = "Save offline"; vm.DraftPlatformWindows = true; var calls = NoNetwork.Calls; await vm.SaveEventCommand.ExecuteAsync(null); Check(NoNetwork.Calls == calls, "Save Event caused external publication without per-item preview approval"); Check((await Calendar(p).GetEventsAsync()).Count == 1, "draft not persisted"); });
 await Test("calendar persistence failure resets busy and reports failure without publishing", async () => { var p = Folder(); Directory.CreateDirectory(Path.Combine(p, "events.json")); var c = Calendar(p); var vm = new CalendarEventViewModel(c, api, () => group, () => new() { group }) { Draft = Event(group) }; try { await vm.SaveEventCommand.ExecuteAsync(null); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } Check(!vm.IsBusy, "failed save leaves calendar permanently busy"); Check(!vm.StatusMessage.Contains("saved locally"), "false success after persistence failure"); });
 await Test("cancelled draft check and corrupt schedule storage fail closed", async () => { var p = Folder(); using var ct = new CancellationTokenSource(); ct.Cancel(); try { await Calendar(p).RunAutomationChecksAsync(ct.Token); throw new Exception("cancellation ignored"); } catch (OperationCanceledException) { } Check(!File.Exists(Path.Combine(p, "events.json.pending-posts.json")), "cancelled check persisted output"); File.WriteAllText(Path.Combine(p, "events.json"), "CORRUPT"); try { await Calendar(p).AddOrUpdateEventAsync(Event(group)); throw new Exception("corrupt schedule overwritten"); } catch (InvalidDataException) { } Check(File.ReadAllText(Path.Combine(p, "events.json")) == "CORRUPT", "lost schedule data"); });
 await Test("current group GET plus instance-detail GET, not legacy incomplete DTO", async () => { var transport = new FakeVrchat { Group = group, World = world, Instance = instanceId }; using var http = new HttpClient(transport) { BaseAddress = new("https://offline.invalid/") }; var concrete = new VRChatApiService(http, new GroupInviteLedger(Path.Combine(Folder(), "ledger.db"))); typeof(VRChatApiService).GetProperty("IsLoggedIn")!.SetValue(concrete, true); typeof(VRChatApiService).GetProperty("CurrentUserId")!.SetValue(concrete, "offline-actor"); var snapshot = await concrete.DiscoverAnnouncementInstancesAsync(group, CancellationToken.None); Check(snapshot.Complete && snapshot.Instances.Count == 1 && transport.Calls == 2, "authoritative discovery path failed"); transport.Failed = true; snapshot = await concrete.DiscoverAnnouncementInstancesAsync(group, CancellationToken.None); Check(!snapshot.Complete, "HTTP error misreported as closed/complete empty"); });
 await Test("compiled calendar/post scheduler and Discord WPF bindings, masked secret, group switch", () => {
  Exception? error = null;
  var thread = new Thread(() => { try {
    var settings = DispatchProxy.Create<ISettingsService, TestSettings>(); ((TestSettings)(object)settings).Group = group;
    using var service = Service(Database(), new FakeDiscord());
    SchedulerUiTests.Run(Calendar(Folder()), api, discord, settings, service, group);
  } catch (Exception e) { error = e; } });
  thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); if (error != null) throw error; return Task.CompletedTask;
 });
 Console.WriteLine($"RESULT {count} passed; {failures.Count} failed. Temporary fixtures: {root}");
 if (failures.Count > 0) throw new Exception(string.Join("\n", failures));
 SqliteConnection.ClearAllPools(); Directory.Delete(root, true);
 }
}
public class NoNetwork : DispatchProxy { public static int Calls; protected override object? Invoke(MethodInfo? method, object?[]? args) { Calls++; throw new Exception("Unexpected external API call: " + method?.Name); } }
public class TestSettings : DispatchProxy { public string? Group; protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch { "get_CurrentGroupId" => Group, "get_Settings" => new AppSettings(), "GetCurrentGroupConfig" => null, _ => throw new Exception("Unexpected settings access: " + method?.Name) }; }
public sealed class FakeDiscord : HttpMessageHandler
{
 public int Posts, Gets; public string Mode = "ok"; public string? LastBody; public Uri? LastUri;
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
 {
  if (r.Method == HttpMethod.Post) { Interlocked.Increment(ref Posts); LastUri = r.RequestUri; LastBody = await r.Content!.ReadAsStringAsync(ct); if (Mode == "timeout") throw new HttpRequestException("SYNTHETIC secret must never appear in status"); if (Mode == "deleted") return new(HttpStatusCode.NotFound); if (Mode == "429") return Json(HttpStatusCode.TooManyRequests, "{\"retry_after\":300}"); if (Mode == "redirect") return new(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new("https://evil.invalid/") } }; return Json(HttpStatusCode.OK, "{\"id\":\"123\"}"); }
  if (!r.RequestUri!.AbsolutePath.Contains("/messages/")) return Json(HttpStatusCode.OK, "{\"id\":\"123456789012345678\",\"channel_id\":\"111111111111111111\",\"guild_id\":\"222222222222222222\"}");
  Interlocked.Increment(ref Gets); if (Mode == "readback-fail") return new(HttpStatusCode.ServiceUnavailable);
  using var sent = JsonDocument.Parse(LastBody!); return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { id = "123", content = sent.RootElement.GetProperty("content").GetString(), channel_id = "111111111111111111", webhook_id = "123456789012345678" }));
 }
 private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };
}
