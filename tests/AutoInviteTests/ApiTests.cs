using System.Net;
using System.IO;
using System.Net.Http;
using System.Reflection;
using VRCGroupTools.Services;

static class ApiTests
{
    public static IEnumerable<(string,Func<Task>)> All()
    {
        yield return ("Changing accounts drops every old cookie and refreshes authenticated identity", async () =>
        {
            using var temp = new Temp();
            const string first = "usr_11111111-1111-1111-1111-111111111111";
            const string second = "usr_22222222-2222-2222-2222-222222222222";
            var handler = new Transport((request,_) =>
            {
                bool manual = request.Headers.Authorization?.Scheme == "Basic";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent(manual
                        ? $"{{\"id\":\"{second}\",\"displayName\":\"Second\",\"userIcon\":\"second.png\"}}"
                        : $"{{\"id\":\"{first}\",\"displayName\":\"First\",\"userIcon\":\"first.png\"}}")
                });
            });
            var api = Api(handler, new(temp.Db));
            Check((await api.RestoreSessionAsync("old", "old2fa")).UserId == first, "Fixture not signed in");
            var jar = (CookieContainer)typeof(VRChatApiService).GetField("_cookieContainer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(api)!;
            jar.Add(new Cookie("auth","old-path","/api/1/auth","api.vrchat.cloud"));
            api.Logout();
            Check(!api.IsLoggedIn && api.CurrentUserId == null && api.CurrentUserDisplayName == null &&
                jar.GetCookies(new Uri("https://api.vrchat.cloud/api/1/auth/user")).Count == 0, "Old session survived logout");
            jar.Add(new Cookie("auth", "partial", "/", ".vrchat.cloud"));
            var login = await api.LoginAsync("second","fixture");
            Check(login.Success && api.CurrentUserId == second && api.CurrentUserDisplayName == "Second" &&
                api.CurrentUserProfilePicUrl == "second.png" && api.GetAuthCookie() == null && api.GetTwoFactorCookie() == null, "Stale identity after switch");
        });
        yield return ("Reject unverified identity after 2FA", async () =>
        {
            using var temp = new Temp();
            var api = Api(new Transport((req,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(req.Method == HttpMethod.Post ? "{\"verified\":true}" : "{}")
            })), new(temp.Db));
            Check(!(await api.Verify2FAAsync("000000","totp")).Success && !api.IsLoggedIn, "Accepted missing user identity");
        });
        yield return ("Fresh login is blank and Remember Me off removes only the saved login", async () =>
        {
            var calls = new List<string>();
            var cache = Proxy.Make<ICacheService>((m,args) => { calls.Add($"{m.Name}:{args![0]}"); return Task.CompletedTask; });
            var api = Proxy.Make<IVRChatApiService>((m,_) => m.Name == "LoginAsync" ? Task.FromResult(new LoginResult { Success = true }) : null);
            var vm = new VRCGroupTools.ViewModels.LoginViewModel(api, cache);
            Check(vm.Username == "" && vm.Password == "" && !vm.ShowTwoFactor && calls.Count == 0, "Old form state reused");
            vm.RememberMe = false;
            vm.Username = "second";
            vm.Password = "fixture";
            await vm.LoginCommand.ExecuteAsync(null);
            Check(calls.SequenceEqual(new[]{"DeleteSecureAsync:credentials","DeleteAsync:session"}), "Login data retained or unrelated keys changed");
        });
        foreach (var permission in new[] { "*", "group-invites-manage", "group-members-viewall" })
        {
            yield return ($"Ambiguous 403 verifies the current account and group before continuing ({permission})", async () => {
                using var f = new Temp();
                const string group = "grp_11111111-1111-1111-1111-111111111111";
                const string account = "usr_22222222-2222-2222-2222-222222222222";
                int writes = 0;
                var handler = new Transport((request,_) => {
                    if (request.Method == HttpMethod.Post) { writes++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)); }
                    Check(request.RequestUri!.AbsolutePath == $"/users/{account}/groups/permissions" && request.RequestUri.Query.Contains($"groupIds={group}"),"Wrong permission scope");
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"{group}\":[\"{permission}\"]}}") });
                });
                var ledger = new GroupInviteLedger(f.Db);
                var api = Api(handler,ledger);
                typeof(VRChatApiService).GetProperty("CurrentUserId")!.SetValue(api,account);
                bool stopped = false;
                try { Check(!await api.SendAutomaticGroupInviteAsync(group,"u",()=>true,CancellationToken.None),"Refusal counted as sent"); }
                catch(GroupInviteSuppressedException ex) { stopped=ex.AccessDenied; }
                Check(stopped==(permission=="group-members-viewall") && handler.Calls==2 && writes==1 && await ledger.GetStateAsync(group,"u")==GroupInviteState.Failed,"Permission or refusal handling failed");
            });
        }
        yield return ("Recipient-specific 403 records failure once and permits the next distinct recipient",async()=>{
            using var f=new Temp();
            var ledger=new GroupInviteLedger(f.Db);
            var handler=new Transport((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                {Content=new StringContent("""{"error":{"message":"You can't invite that user․","status_code":403}}""")}));
            var api=Api(handler,ledger);
            Check(!await api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None),"Refusal accepted");
            await Suppressed(api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None),GroupInviteState.Failed);
            Check(handler.Calls==1,"Repeated refused invite");
        });
        yield return ("Automatic guard rechecks off/context after central API pacing before HTTP",async()=>{
            using var f=new Temp();var ledger=new GroupInviteLedger(f.Db);var handler=new Transport((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));var api=Api(handler,ledger);
            // Block dispatch explicitly. A future wall-clock timestamp can expire during SQLite initialization.
            var gate = (SemaphoreSlim)typeof(VRChatApiService).GetField("_groupInviteDispatchGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(api)!;
            await gate.WaitAsync();
            bool valid = true;
            Task<bool> task;
            try
            {
                task = api.SendAutomaticGroupInviteAsync("g", "u", () => valid, CancellationToken.None);
                Check(!task.IsCompleted && handler.Calls == 0, "Request bypassed the dispatch gate");
                valid = false;
                typeof(VRChatApiService).GetField("_lastRequestTime", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(api, DateTime.Now);
            }
            finally { gate.Release(); }
            await Suppressed(task, GroupInviteState.NotSent);
            Check(handler.Calls == 0 && await ledger.GetStateAsync("g","u") == GroupInviteState.NotSent, "Off during pacing still sent");
        });
        yield return ("Automatic and manual overlapping claims share exact durable ledger",async()=>{
            using var f=new Temp();var ledger=new GroupInviteLedger(f.Db);var pending=new TaskCompletionSource<HttpResponseMessage>();var handler=new Transport((_,_)=>pending.Task);var api=Api(handler,ledger);
            var first=api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None);await Suppressed(api.SendGroupInviteAsync("g","u"),GroupInviteState.InFlight);pending.SetResult(new(HttpStatusCode.OK));await first;
            var reloaded=Api(handler,new GroupInviteLedger(f.Db));await Suppressed(reloaded.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None),GroupInviteState.Sent);Check(handler.Calls==1,"Cross-path/restart duplicate HTTP");});
        yield return ("Automatic uncertain/cancelled dispatched request remains Unknown across reload",async()=>{
            using var f=new Temp();var ledger=new GroupInviteLedger(f.Db);var handler=new Transport((_,_)=>throw new IOException("fixture timeout"));var api=Api(handler,ledger);
            await Suppressed(api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None),GroupInviteState.Unknown);await Suppressed(Api(handler,new GroupInviteLedger(f.Db)).SendGroupInviteAsync("g","u"),GroupInviteState.Unknown);Check(handler.Calls==1,"Unknown retry reached HTTP");});
        yield return ("Automatic known rejection persists Failed and cannot hammer every poll/restart",async()=>{
            using var f=new Temp();var ledger=new GroupInviteLedger(f.Db);var handler=new Transport((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));var api=Api(handler,ledger);
            try { await api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None); throw new Exception("Access denied did not stop session"); } catch (GroupInviteSuppressedException ex) { Check(ex.AccessDenied && ex.State==GroupInviteState.Failed,"Permission failure misclassified"); }await Suppressed(Api(handler,new GroupInviteLedger(f.Db)).SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None),GroupInviteState.Failed);Check(handler.Calls==1,"Failed auto retry reached HTTP");});
        yield return ("Cancellation during in-flight request prevents further sends and preserves uncertainty",async()=>{
            using var f=new Temp();var ledger=new GroupInviteLedger(f.Db);var began=new TaskCompletionSource();var handler=new Transport(async(_,token)=>{began.SetResult();await Task.Delay(10000,token);return new(HttpStatusCode.OK);});var api=Api(handler,ledger);using var c=new CancellationTokenSource();
            var request=api.SendAutomaticGroupInviteAsync("g","u",()=>true,c.Token);await began.Task;c.Cancel();await Suppressed(request,GroupInviteState.Unknown);Check(handler.Calls==1,"Wrong cancellation outcome");});
        yield return ("429 Retry-After is retained at shared group HTTP boundary",async()=>{
            using var f=new Temp();var handler=new Transport((_,_)=>{var r=new HttpResponseMessage(HttpStatusCode.TooManyRequests);r.Headers.RetryAfter=new(TimeSpan.FromMinutes(2));return Task.FromResult(r);});var api=Api(handler,new(f.Db));
            try
            {
                await api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None);
                throw new Exception("Automatic delivery continued after rate limit");
            }
            catch (GroupInviteSuppressedException ex)
            {
                Check(ex.RateLimited && ex.State == GroupInviteState.NotSent && !ex.AccessDenied, "Wrong rate-limit outcome");
                Check(await new GroupInviteLedger(f.Db).GetStateAsync("g","u") == GroupInviteState.NotSent && handler.Calls == 1, "Rate limit consumed recipient or retried");
            }
            var prop=typeof(VRChatApiService).GetProperty("GroupInviteRetryAfterUtc");Check(prop!=null&&((DateTimeOffset)prop.GetValue(api)!)>DateTimeOffset.UtcNow.AddSeconds(110),"Retry-After lost; re-enable can bypass server backoff");});
    }
    static VRChatApiService Api(HttpMessageHandler handler,GroupInviteLedger ledger){var api=new VRChatApiService(new HttpClient(handler){BaseAddress=new Uri("https://offline.invalid/")},ledger);typeof(VRChatApiService).GetProperty("IsLoggedIn")!.SetValue(api,true);return api;}
    static async Task Suppressed(Task<bool> task,GroupInviteState state){try{await task;}catch(GroupInviteSuppressedException e){Check(e.State==state,$"Expected {state}, got {e.State}");return;}throw new Exception("Request not suppressed");}
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    sealed class Transport(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler {public int Calls;protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken c){Calls++;return send(r,c);}}
}
