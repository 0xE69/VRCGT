using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Data;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.IO;
using Microsoft.Data.Sqlite;
internal static class IntegrationTests
{
static void Check(bool ok,string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
public static async Task Run(string root)
{
var path=Path.Combine(root,Guid.NewGuid()+".db");
var opts=new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
AppDbContext Open()=>new(opts);
string g=Fake.Group,u="usr_22222222-2222-2222-2222-222222222222",r="grol_33333333-3333-3333-3333-333333333333";
var api=DispatchProxy.Create<IVRChatApiService,Fake>();
var settings=DispatchProxy.Create<ISettingsService,Fake>();
using(var db=Open()){
 await db.Database.EnsureCreatedAsync();
 db.SecurityIncidents.Add(new(){IncidentId="test",GroupId=g,ActorUserId=u,RemovedRoleIds=r,RestoredRoleIds=r,RolesRemoved=true,IsResolved=false});
 await db.SaveChangesAsync();
}
var monitor=new SecurityMonitorService(null!,settings,api,null!,Open);
var outcome=await monitor.RestorePermissionsAsync(g,"test",_=>false);
using(var db=Open()){
 var item=await db.SecurityIncidents.SingleAsync();
 Check(outcome.Complete && item.IsResolved && !new SecurityIncidentViewModel(item,monitor).CanRestore,"Incident reconciliation");
}
var ledger=new GroupInviteLedger(path);
await ledger.TryClaimAsync(g,u);await ledger.CompleteAsync(g,u,GroupInviteState.Failed);
var file=path+".source";
using(var db=new SqliteConnection($"Data Source={file};Pooling=False")){
 db.Open();using var cmd=db.CreateCommand();cmd.CommandText=$"CREATE TABLE people(user_id TEXT); INSERT INTO people VALUES ('{u}')";cmd.ExecuteNonQuery();
}
var bulk=new BulkInviterViewModel(api,()=>g,ledger);
await bulk.LoadDatabaseAsync(file);await bulk.PreviewSqliteAsync();
Check(bulk.Results.Single().Outcome=="Hold" && !await ledger.TryClaimAutomaticAsync(g,u),"Preview exclusions");
var journal=new RoleChangeJournal(Open);
int calls=0;
var ok=await journal.ChangeAsync(api,g,u,r,true,()=>++calls==1);
Check(!ok && Fake.Writes==0 && (await journal.PendingAsync(g)).Count==0,"No pending write on cancellation");
using(var db=Open())
{
    db.AppSettings.Add(new(){ Key=$"ps.{g}.test", Value=$"{u}|{r}|test|operator" });
    db.AppSettings.Add(new(){ Key="ps.other.test", Value=$"{u}|{r}|test|operator" });
    await db.SaveChangesAsync();
}
var pending=new PendingActions(Open,g);
var row=(await pending.ReadAsync()).Single();
Check((await pending.VerifyAsync(row,api,()=>true)).Contains("absent") && Fake.Writes==0 &&
    await pending.AcknowledgeAsync(row) && !(await pending.ReadAsync()).Any(),"Pending review isolation and no writes");
var join=new JoinDecisionJournal(Open);
var first=await join.SendAsync(g,u,null,"accept",()=>true,api);
var later=await join.SendAsync(g,u,null,"accept",()=>true,api);
Check(first==JoinDecision.Confirmed && later==JoinDecision.Unknown && new GroupJoinRequest{RequestId="next"}.Identity=="request:next","Join identity fallback");
var url="https://github.com/0xE69/VRCGT/releases/download/v1.4.4/VRCGroupTools-v1.4.4-win-x64.zip";
var pick=UpdateCatalog.Select([new("v1.4.4",false,false,[new("VRCGroupTools-v1.4.4-win-x64.zip",url)])],"1.4.3");
Check(pick==null,"Update requires checksum");
using (var db=Open())
{
    foreach (string id in new[]{"audit-1","audit-2"})
        db.AuditLogs.Add(new(){AuditLogId=id, GroupId=g, ActorId=u, EventType="group.user.ban", CreatedAt=DateTime.UtcNow});
    await db.SaveChangesAsync();
}
var delivery=new DeliveryHistory(Open);
await delivery.RecordAsync(g,"audit-1",DeliveryState.Delivered);
await delivery.RecordAsync("other","audit-2",DeliveryState.Delivered);
var timeline=await new PeopleRecords(Open,g).TimelineAsync(u);
Check(timeline.Single(e=>e.AuditId=="audit-1").Detail.Contains("Discord · Delivered") &&
    timeline.Single(e=>e.AuditId=="audit-2").Detail.Contains("No matching local receipt"),"Exact delivery link and isolation");
var start=DateTime.UtcNow.AddDays(1);
var scheduled=new CalendarEvent{GroupId=g,Name="Night",StartTime=start,EndTime=start.AddHours(2),TimeZoneId="UTC"};
var staff=new Dictionary<string,string>{{u,"Host"}};
var assigned=new Dictionary<Guid,string>{{scheduled.Id,u}};
var scheduleRows=ShiftHandover.Plan([scheduled],g,DateTime.UtcNow,staff,
    new(){{u,new(start.ToLocalTime().Date,start.ToLocalTime().Date)}},assigned);
Check(scheduleRows.Single().Available==0 && scheduleRows.Single().Status.Contains("On leave") &&
    ShiftHandover.Plan([scheduled],g,DateTime.UtcNow,staff,[],assigned).Single().Status=="Host · Host" &&
    ShiftHandover.Plan([scheduled],"other",DateTime.UtcNow,staff,[],assigned).Count==0,"Host planning and leave conflicts");
var handler = new Offline();
using var http=new System.Net.Http.HttpClient(handler){BaseAddress=new Uri("https://offline.invalid/")};
using var client=new VRChatApiService(http,ledger);
try { await client.GetGroupMembersAsync(g, requireComplete:true); throw new Exception("Accepted invalid roster"); }
catch (InvalidOperationException) { }
var snapshot=await ledger.ReadMembershipAsync(g);
Check(snapshot?.IsComplete==false && GroupInviteEligibility.Membership(u,snapshot)==GroupMembershipState.Unknown,"Malformed roster rejection");
await ledger.SaveMembershipAsync(new(g,new HashSet<string>{u},DateTime.UtcNow,true));handler.Fail=true;
try{await client.GetGroupMembersAsync(g,requireComplete:true);}catch(InvalidOperationException){}
snapshot=await ledger.ReadMembershipAsync(g);
Check(snapshot?.IsComplete==false && snapshot.MemberIds.Contains(u) && snapshot.Failure=="HTTP 403","Last good roster retained");
var summary=VRCGroupTools.Views.RosterHealthText.Describe(snapshot,DateTime.UtcNow);
Check(summary.Contains("Stale") && summary.Contains("403") && summary.Contains("Last success") &&
    GroupInviteEligibility.Membership("absent",snapshot)==GroupMembershipState.Unknown, "Shared roster freshness");
handler.Fail=false;
await client.GetGroupJoinRequestsAsync(g);
handler.Times.Clear();
await Task.WhenAll(Enumerable.Range(0,6).Select(_=>client.GetGroupJoinRequestsAsync(g)));
Check(handler.Times.Count==6 && (handler.Times.Max()-handler.Times.Min()).TotalMilliseconds>=450,"Concurrent read spacing");
var schedule = new RequestSchedule(100);
using var throttled = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
throttled.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(15));
schedule.Observe(throttled);
using var cts=new CancellationTokenSource();
var waiting=schedule.WaitAsync(cts.Token);
Check(schedule.Queued==1 && schedule.Summary().Contains("Cooldown") && schedule.Summary().Contains("1 unsuccessful"),"Shared API health");
cts.Cancel();
try { await waiting; throw new Exception("Cooldown bypass"); } catch(OperationCanceledException){}
Check(schedule.Queued==0 && schedule.Remaining.TotalSeconds>10,"Cancelled queue retains cooldown");
var record = new DeliveryReceipt("test",DateTime.UtcNow.AddDays(-1),DeliveryState.CoolingDown, DateTimeOffset.UtcNow.AddHours(-23));
Check(record.Outcome.Contains("unconfirmed"),"Interrupted cooldown");
}
public class Fake:DispatchProxy {
 public const string Group="grp_11111111-1111-1111-1111-111111111111";
 public static int Writes;
 protected override object? Invoke(MethodInfo? m,object?[]? a)=>m!.Name switch{
 "get_IsLoggedIn"=>true,"get_CurrentGroupId"=>Group,"get_CurrentUserId"=>"usr_44444444-4444-4444-4444-444444444444",
 "GetGroupMemberAsync"=>Task.FromResult(new GroupMemberApiResult { UserId=(string)a![1]!, HasVerifiedRoles=true, IsVerifiedMember=true }),
 "get_InvitationSession"=>1L, "DecideJoinAsync"=>Task.FromResult(JoinDecision.Confirmed),
 "ChangeIncidentRoleAsync"=>Task.FromResult(++Writes>0),_=>throw new Exception(m.Name)};
}

public sealed class Offline : System.Net.Http.HttpMessageHandler{
 public bool Fail;
 public readonly System.Collections.Concurrent.ConcurrentBag<TimeSpan> Times=new();
 readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
 protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req,CancellationToken token){
  Times.Add(clock.Elapsed);
  return Task.FromResult(new System.Net.Http.HttpResponseMessage(Fail?System.Net.HttpStatusCode.Forbidden:System.Net.HttpStatusCode.OK){
   Content=new System.Net.Http.StringContent(req.RequestUri!.AbsolutePath.EndsWith("members")?"[{}]":"[]")});
 }
}


}
