using System.Net;
using System.IO;
using System.Net.Http;
using System.Reflection;
using VRCGroupTools.Services;

static class ApiTests
{
    public static IEnumerable<(string,Func<Task>)> All()
    {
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
            typeof(VRChatApiService).GetField("_lastRequestTime",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(api,DateTime.Now);
            var valid=true;var task=api.SendAutomaticGroupInviteAsync("g","u",()=>valid,CancellationToken.None);valid=false;await Suppressed(task,GroupInviteState.NotSent);Check(handler.Calls==0&&await ledger.GetStateAsync("g","u")==GroupInviteState.NotSent,"Off during pacing still sent");});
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
            await api.SendAutomaticGroupInviteAsync("g","u",()=>true,CancellationToken.None);
            var prop=typeof(VRChatApiService).GetProperty("GroupInviteRetryAfterUtc");Check(prop!=null&&((DateTimeOffset)prop.GetValue(api)!)>DateTimeOffset.UtcNow.AddSeconds(110),"Retry-After lost; re-enable can bypass server backoff");});
    }
    static VRChatApiService Api(HttpMessageHandler handler,GroupInviteLedger ledger){var api=new VRChatApiService(new HttpClient(handler){BaseAddress=new Uri("https://offline.invalid/")},ledger);typeof(VRChatApiService).GetProperty("IsLoggedIn")!.SetValue(api,true);return api;}
    static async Task Suppressed(Task<bool> task,GroupInviteState state){try{await task;}catch(GroupInviteSuppressedException e){Check(e.State==state,$"Expected {state}, got {e.State}");return;}throw new Exception("Request not suppressed");}
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    sealed class Transport(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler {public int Calls;protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken c){Calls++;return send(r,c);}}
}
