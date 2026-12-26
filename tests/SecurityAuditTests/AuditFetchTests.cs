using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using VRCGroupTools.Services;

static class AuditFetchTests
{
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static HttpResponseMessage Response(HttpStatusCode status = HttpStatusCode.OK, string body = "{\"results\":[]}")
        => new(status) { Content = new StringContent(body) };
    static async Task<Fixture> CachedFixture(string root)
    {
        var fixture = await Fixture.Create(root);
        fixture.Cached.Add(new AuditLogEntry { Id = "cached", CreatedAt = DateTime.UtcNow });
        return fixture;
    }
    public static IEnumerable<(string, Func<Task>)> All(string root)
    {
        yield return ("Group validation and dashboard reads preserve HTTP failures without leaking response text", async () =>
        {
            var status = HttpStatusCode.Forbidden;
            var id = "grp_11111111-1111-1111-1111-111111111111";
            var group = "/groups/" + id;
            using var handler = new Handler(() => Response(status, "{\"error\":\"PRIVATE\"}"),
                [group, group + "/instances", group + "/requests", group, group]);
            using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
            using var api = new VRChatApiService(http);
            foreach (Func<Task> read in new Func<Task>[] {
                () => api.GetGroupAsync(id, requireSuccess: true),
                () => api.GetGroupInstancesAsync(id),
                () => api.GetGroupJoinRequestsAsync(id) })
            {
                try { await read(); throw new Exception("Forbidden response swallowed"); }
                catch (HttpRequestException ex)
                {
                    var reason = GroupAccess.Explain(ex);
                    Check(reason.Contains("HTTP 403") && !reason.Contains("PRIVATE"), "Wrong group failure detail");
                }
            }
            Check(await api.GetGroupAsync(id) == null, "Optional lookup behavior changed");
            status = HttpStatusCode.OK;
            Check(await api.GetGroupAsync(id, requireSuccess: true) == null, "Missing response ID accepted");
        });
        yield return ("Join decision transport distinguishes refusal from uncertainty", async () =>
        {
            var status = HttpStatusCode.Forbidden;
            using var http = new HttpClient(new Handler(() => Response(status), Enumerable.Repeat("/groups/group/requests/member",3).ToArray(), HttpMethod.Put)) { BaseAddress = new("https://offline.invalid/") };
            using var api = new VRChatApiService(http);
            Check(await api.DecideJoinAsync("group","member","reject",()=>true) == JoinDecision.Rejected, "403 not recognized");
            status = HttpStatusCode.ServiceUnavailable;
            Check(await api.DecideJoinAsync("group","member","accept",()=>true) == JoinDecision.Unknown, "503 allowed retry");
            status = HttpStatusCode.OK;
            Check(await api.DecideJoinAsync("group","member","accept",()=>true) == JoinDecision.Confirmed, "200 unconfirmed");
        });
        yield return ("Stopped join decisions do not dispatch after the network wait", async () =>
        {
            var handler = new Handler(() => throw new Exception("Unexpected dispatch"));
            using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
            using var api = new VRChatApiService(http);
            var guards = 0;
            foreach (var action in new[] { "accept", "reject" })
                Check(!await api.RespondToGroupJoinRequestAsync("group", "member", action, () => { guards++; return false; }), "Stale decision accepted");
            Check(guards == 2 && handler.Calls == 0, "Decision guard was bypassed");
        });
        yield return ("Transport failure and timeout stay visible after startup and recover on the next poll", async () =>
        {
            foreach (var error in new Exception[] { new HttpRequestException("Send failed", new IOException("Connection reset")), new TaskCanceledException("Timeout") })
            {
                var fixture = await CachedFixture(root);
                using var handler = new Handler(() => throw error);
                using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
                using var api = new VRChatApiService(http);
                using var audit = fixture.Audit(api);
                var statuses = new List<string>(); audit.StatusChanged += (_, status) => statuses.Add(status);
                await audit.StartPollingAsync("group");
                Check(statuses[^1].Contains("Audit check failed") && statuses[^1].Contains(error is TaskCanceledException ? "timed out" : "Could not connect"), "Startup overwrote or misclassified failure");
                Check(audit.IsPolling && fixture.Cached.Count == 1 && audit.TotalLogCount == 1 && handler.Calls == 1, "Failure stopped polling, changed cache, or retried immediately");
                Check(!statuses.Any(s => s.Contains("No new logs")) && fixture.Alerts.Count == 0 && fixture.RoleRemovals == 0, "Failure claimed success or triggered actions");
                handler.Next = () => Response(body: JsonSerializer.Serialize(new { results = new[] { fixture.Event("recovered") } }));
                await audit.RefreshLogsAsync();
                Check(statuses[^1].Contains("Found 1 new") && audit.TotalLogCount == 2 && handler.Calls == 2, "Next poll did not recover");
                handler.Next = () => Response(); await audit.RefreshLogsAsync();
                Check(statuses[^1].Contains("No new logs") && audit.TotalLogCount == 2, "Real empty result was not recognized");
            }
        });
        yield return ("HTTP failures report session, permissions, rate limit or server error without clearing logs", async () =>
        {
            foreach (var (code, text) in new[] { (HttpStatusCode.Unauthorized, "Sign in again"), (HttpStatusCode.Forbidden, "permissions"),
                (HttpStatusCode.NotFound, "group ID"), (HttpStatusCode.TooManyRequests, "rate limited"), (HttpStatusCode.InternalServerError, "HTTP 500"), (HttpStatusCode.ServiceUnavailable, "HTTP 503") })
            {
                var fixture = await CachedFixture(root);
                using var handler = new Handler(() => Response(code));
                using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
                using var api = new VRChatApiService(http); using var audit = fixture.Audit(api);
                var status = ""; audit.StatusChanged += (_, value) => status = value;
                await audit.StartPollingAsync("group");
                Check(status.Contains("Audit check failed") && status.Contains(text) && audit.TotalLogCount == 1, "HTTP error reported as empty or lost cause: " + code);
                Check(audit.LastFailure?.Contains($"HTTP {(int)code}") == true, "Background audit error lost status");
                if (code == HttpStatusCode.TooManyRequests)
                {
                    await audit.RefreshLogsAsync();
                    Check(handler.Calls == 1 && status.Contains("requested a pause"), "Missing Retry-After header did not use conservative cooldown");
                }
            }
        });
        yield return ("Audit polling and history respect Retry-After delta and HTTP-date without another request", async () =>
        {
            foreach (var retry in new[] { new RetryConditionHeaderValue(TimeSpan.FromMinutes(5)), new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(5)) })
            {
                var fixture = await CachedFixture(root);
                using var handler = new Handler(() => { var response = Response(HttpStatusCode.TooManyRequests); response.Headers.RetryAfter = retry; return response; });
                using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") };
                using var api = new VRChatApiService(http); using var audit = fixture.Audit(api);
                await audit.StartPollingAsync("group"); await audit.RefreshLogsAsync();
                try { await audit.FetchHistoricalLogsAsync(1); throw new Exception("History swallowed cooldown"); }
                catch (AuditLogFetchException ex) { Check(ex.Message.Contains("requested a pause"), "Wrong history cooldown message"); }
                Check(handler.Calls == 1 && fixture.Cached.Count == 1, "Sent during Retry-After or changed cache");
            }
        });
        yield return ("Null, malformed and invalid audit pages cannot masquerade as an empty successful poll", async () =>
        {
            foreach (var body in new string?[] { null, "{}", "[]", "{\"results\":null}", "{\"results\":{}}", "{\"results\":[null]}" })
            {
                var fixture = await CachedFixture(root);
                fixture.Fetch = () => Task.FromResult(body == null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(body));
                using var audit = fixture.Audit(); var status = ""; audit.StatusChanged += (_, value) => status = value;
                await audit.StartPollingAsync("group");
                Check(status.Contains("Audit check failed") && audit.TotalLogCount == 1 && fixture.Cached.Count == 1, "Invalid page became empty success: " + body);
            }
            using var handler = new Handler(() => Response(body: "{unfinished"));
            using var http = new HttpClient(handler) { BaseAddress = new("https://offline.invalid/") }; using var api = new VRChatApiService(http);
            try { await api.GetGroupAuditLogsAsync("group"); throw new Exception("Bad JSON swallowed"); }
            catch (AuditLogFetchException ex) { Check(ex.InnerException is JsonException, "JSON diagnostic cause lost"); }
        });
        yield return ("History failure retains completed pages, updates cached totals and does not claim completion", async () =>
        {
            var fixture = await CachedFixture(root); using var audit = fixture.Audit(); await audit.StartPollingAsync("group");
            var statuses = new List<string>(); var receivedCount = 0;
            audit.StatusChanged += (_, value) => statuses.Add(value); audit.NewLogsReceived += (_, logs) => receivedCount = logs.Count;
            var calls = 0;
            fixture.Fetch = () => ++calls == 1
                ? Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { results = Enumerable.Range(0, 100).Select(i => fixture.Event("history-" + i)) }))
                : throw new AuditLogFetchException("Connection lost");
            try { await audit.FetchHistoricalLogsAsync(3); throw new Exception("History claimed completion"); } catch (AuditLogFetchException) { }
            Check(calls == 2 && fixture.Cached.Count == 101 && audit.TotalLogCount == 101 && receivedCount == 101, "Completed pages were lost or hidden");
            Check(statuses[^1].Contains("interrupted") && !statuses.Any(s => s.Contains("Complete!")) && fixture.RoleRemovals == 0, "History failure claimed success or enforced moderation");
        });
        yield return ("A failed request from the previous group cannot overwrite the new group's status", async () =>
        {
            var fixture = await CachedFixture(root); using var audit = fixture.Audit(); await audit.StartPollingAsync("group");
            var pending = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Fetch = () => { started.SetResult(); return pending.Task; };
            var refresh = audit.RefreshLogsAsync(); await started.Task;
            var statuses = new List<string>(); audit.StatusChanged += (_, value) => statuses.Add(value);
            var switching = audit.StartPollingAsync("new-group"); fixture.Fetch = null;
            pending.SetException(new AuditLogFetchException("Old group connection failed"));
            await Task.WhenAll(refresh, switching);
            Check(!statuses.Any(s => s.Contains("Old group connection")) && statuses[^1].Contains("No new logs"), "Stale request overwrote current status");
        });
    }
    private sealed class Handler(Func<HttpResponseMessage> next, string[]? expectedPaths = null, HttpMethod? expectedMethod = null) : HttpMessageHandler
    {
        public Func<HttpResponseMessage> Next = next;
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host != "offline.invalid" || request.Method != (expectedMethod ?? HttpMethod.Get) ||
                (expectedPaths == null ? !uri.AbsolutePath.EndsWith("/auditLogs") : uri.AbsolutePath != expectedPaths.ElementAtOrDefault(Calls)))
                throw new Exception("Unexpected endpoint");
            Calls++; return Task.FromResult(Next());
        }
    }
}
