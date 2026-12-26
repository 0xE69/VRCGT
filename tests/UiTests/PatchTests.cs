using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Data;
using VRCGroupTools.Models;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.IO;
using System.Net.Http;
using System.Text.Json;
internal static class PatchTests
{
static void Check(bool ok,string name)
{
    if(!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS "+name);
}
public static async Task Run(string root)
{
var file=Path.Combine(root,Guid.NewGuid()+".db");
var opts=new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options;
AppDbContext Open()=>new(opts);
using(var db=Open())await db.Database.EnsureCreatedAsync();
string g=Fake.Group,u="usr_22222222-2222-2222-2222-222222222222",r="grol_33333333-3333-3333-3333-333333333333";
var api=DispatchProxy.Create<IVRChatApiService,Fake>();
var settings=DispatchProxy.Create<ISettingsService,Fake>();
var vm=new GroupJoinRequestsViewModel(api,settings){Journal=new(Open),AutoAcceptEnabled=true};
var flags=BindingFlags.NonPublic|BindingFlags.Instance;
void Set(string name,object val)=>vm.GetType().GetField(name,flags)!.SetValue(vm,val);
Set("_rosterActor",api.CurrentUserId!);Set("_rosterSession",1L);Set("_rosterGroup",g);Set("_isMonitoring",true);
foreach(var id in new[]{u,Fake.Me}){var row=new JoinRequestItemViewModel(new(){UserId=id,RequestId="pending",IsAgeVerified=false},vm);vm.JoinRequests.Add(row);vm.FilteredJoinRequests.Add(row);}
Fake.BeforeDispatch=()=>vm.Only18Plus=true;
await (Task)vm.GetType().GetMethod("AutoAcceptPendingAsync",flags)!.Invoke(vm,new object[]{0,g})!;
Check(vm.FilteredJoinRequests.Count==0 && Fake.Writes==0,"Cancel filtered dispatch");
Check(vm.ReviewSummary.Contains("Paused") && !vm.AutoAcceptEnabled,"Pause shared with activity centre");
var example = new JoinRequestItemViewModel(new(){ UserId=u, ConflictingAge=true },null);
example.UpdatedUserDetails(new(){UserId=u,IsAgeVerified=true});
Check(!example.Is18Plus && example.Eligibility.Contains("Conflicting"),"Negative evidence cannot be overridden");
var handler=new Offline();
using var http=new HttpClient(handler){BaseAddress=new Uri("https://offline.invalid/")};
var ledger=new GroupInviteLedger(file);
using var client=new VRChatApiService(http,ledger);
handler.Body=JsonSerializer.Serialize(new[]{new {user=new{id=u,ageVerified=false,ageVerificationStatus="unverified",tags=new[]{"not_age_verified"}}}});
Check(!(await client.GetGroupJoinRequestsAsync(g)).Single().IsAgeVerified,"Contradictory age evidence");
handler.Body=JsonSerializer.Serialize(Enumerable.Range(1,100).Select(i=>new{user=new{id=$"usr_99999999-9999-9999-9999-{i:D12}"}}));
handler.Next="[]";
Check((await client.GetGroupJoinRequestsAsync(g)).Count==100 && handler.Offset,"Complete join paging");
handler.Body=JsonSerializer.Serialize(new[]{new {userId=u,groupId=g,user=new{id=Fake.Me,displayName="Other"}}});
try { await client.GetGroupMembersAsync(g,requireComplete:true); throw new Exception("Accepted wrong identity"); }
catch(InvalidOperationException){}
Check((await ledger.ReadMembershipAsync(g))?.IsComplete==false,"Reject conflicting roster identity");
var journal=new RoleChangeJournal(Open);
await journal.ChangeAsync(api,g,u,r,true,()=>true);
handler.Body=JsonSerializer.Serialize(new{userId=u,groupId=g,membershipStatus="member",roleIds=new[]{"bad-role"}});
var roles=await journal.VerifyAsync(client,g,u,()=>true);
Check(roles==null && (await journal.PendingAsync(g)).Count==1,"Invalid role proof keeps pending edit");
using(var db=Open()){
 db.AppSettings.Add(new(){Key=$"ps.{g}.test",Value=$"{u}|{r}|case|{Fake.Me}",LastUpdated=DateTime.UtcNow});
 await db.SaveChangesAsync();
}
var pending=new PendingActions(Open,g);
var item=(await pending.ReadAsync()).Single(x=>x.Incident=="case");
handler.Body="null";
await pending.VerifyAsync(item,client,()=>true); Check(!await pending.AcknowledgeAsync(item),"Inconclusive review stays pending");
handler.Body=JsonSerializer.Serialize(new{userId=u,groupId=g,membershipStatus="member",roleIds=new[]{r}});
await pending.VerifyAsync(item,client,()=>true);
var countBefore=handler.Count;
Check(await pending.AcknowledgeAsync(item),"Verified reminder moves to archive");
var afterRestart=new PendingActions(Open,g);
var archived=(await afterRestart.ReadAsync(true)).Single();
Check(archived.LastCheck.Contains("currently held") && await afterRestart.ReopenAsync(archived) &&
    (await afterRestart.ReadAsync()).Any(x=>x.Key==item.Key) && handler.Count==countBefore,"Reopen keeps evidence without replay");
var delivery=new DeliveryHistory(Open);
await delivery.RecordAsync(g,"ok",DeliveryState.Delivered);
using(var db=Open()){
 db.AppSettings.Add(new(){Key=$"delivery.{g}.bad",Value="{",LastUpdated=DateTime.UtcNow});
 await db.SaveChangesAsync();
}
Check((await delivery.ReadAsync(g)).Single().EventId=="ok","Damaged delivery isolation");
using(var db=Open())
{
    db.AuditLogs.Add(new(){GroupId=g,AuditLogId="ok",ActorId=u,EventType="group.user.ban",Description="private body",CreatedAt=DateTime.UtcNow});
    await db.SaveChangesAsync();
}
var page=await delivery.PageAsync(g);
var eventInfo=await delivery.EventAsync(g,"ok");
Check(page.Skipped==1 && page.Summary.Contains("1 delivered") && eventInfo.Contains(u) &&
    !eventInfo.Contains("private body") && !(await delivery.EventAsync("other","ok")).Contains(u),
    "Delivery count, event link, group and message isolation");
var start=DateTime.UtcNow.AddDays(4);
var events=new[]{"A","B"}.Select(name=>new CalendarEvent{GroupId=g,Name=name,StartTime=start,EndTime=start.AddHours(1),TimeZoneId="UTC"}).ToArray();
var slots=ShiftHandover.Plan(events,g,DateTime.UtcNow,new(){{u,"Host"}},[],events.ToDictionary(e=>e.Id,e=>u));
Check(slots.All(s=>s.Status.Contains("Overlap")),"Overlapping hosts");
var slot=slots[0];
Check(!ShiftHandover.Overlaps(slot,slots[1] with {Start=slot.End,End=slot.End.AddHours(1)}) &&
    ShiftHandover.Observation(slot,[],start.AddHours(2),null).Contains("observed 00:00:00") &&
    ShiftHandover.Observation(slot,[new(u,"room",start.AddMinutes(-2),start.AddMinutes(15),"left")],start.AddHours(2),null)
        .Contains("observed 00:15:00"),"Adjacent shifts and observed time separate from plan");
vm.Only18Plus=false; vm.JoinRequests[0].IsSelected=true; vm.Only18Plus=true;
Check(vm.SelectedCount==0,"Hidden selection disabled");
var sentBefore=handler.Count;
int guards=0;
Check(await client.DispatchModerationAsync(g,u,"ban",()=>++guards==1)==ModerationOutcome.Cancelled &&
    handler.Count==sentBefore,"Context changed during moderation wait cancels HTTP");
handler.Status=System.Net.HttpStatusCode.Forbidden;
Check(await client.DispatchModerationAsync(g,u,"kick",()=>true)==ModerationOutcome.Refused &&
    handler.Count==sentBefore+1,"Explicit moderation refusal");
handler.Status=System.Net.HttpStatusCode.OK;
Check(await client.DispatchModerationAsync(g,u,"warning",()=>true)==ModerationOutcome.Confirmed &&
    handler.Count==sentBefore+1,"Warning remains local");
var moderation = new ModerationService(null!) { Open=Open };
var req = new ModerationActionRequest { ActionType="ban", TargetUserId=u, Reason="sample", TargetDisplayName="Test" };
foreach(var state in new[]{ModerationOutcome.Confirmed,ModerationOutcome.Confirmed,ModerationOutcome.Refused,
    ModerationOutcome.Cancelled,ModerationOutcome.Uncertain})
    await moderation.ExecuteAsync(g,req,Fake.Me,"Reviewer",()=>state==ModerationOutcome.Uncertain ?
        Task.FromException<ModerationOutcome>(new IOException()) : Task.FromResult(state));
var history=await new PeopleRecords(Open,g).TimelineAsync(u);
Check((await moderation.GetInfractionHistoryAsync(g,u)).TotalBans==2 &&
    history.Count(e=>e.Detail.Contains("excluded from totals"))==3 &&
    history.Count(e=>e.Detail.Contains("Outcome · Confirmed"))==2,"One receipt per decision, only confirmed count");
await ledger.CommitRosterAsync(new(g,[u,Fake.Me],DateTime.UtcNow,true),new(){new(){UserId=u},new(){UserId=Fake.Me}});
var started=DateTime.UtcNow;
await ledger.CommitRosterAsync(new(g,[u],started,true),new(){new(){UserId=u,RoleIds=[r]}});
await ledger.MarkIncompleteAsync(g,"Late",[],started.AddDays(-1));
var delta=await ledger.ReadMembershipAsync(g);
Check(delta is {RolesComplete:true,Removed:1,RoleChanges:1,IsComplete:true},"Shared role and membership preview ignores stale failure");
try { await ledger.CommitRosterAsync(new(g,[Fake.Me],started.AddMinutes(-1),true),new()); throw new Exception("Stale roster accepted"); }
catch(InvalidOperationException){}
using(var db=Open())Check(db.AppSettings.Single(x=>x.Key=="group_members_"+g).Value.Contains(r),"Late roster cannot replace role cache");
var old=new GroupMembershipSnapshot(g,[u],DateTime.UtcNow.AddMinutes(-3),true);
await ledger.SaveMembershipAsync(new(g,[Fake.Me],DateTime.UtcNow,true));
await ledger.SaveMembershipAsync(old);
Check((await ledger.ReadMembershipAsync(g))!.MemberIds.SetEquals([Fake.Me]),"Ignore older roster");
}
public class Fake:DispatchProxy{
 public const string Group="grp_11111111-1111-1111-1111-111111111111",Me="usr_44444444-4444-4444-4444-444444444444";
 public static int Writes;
 public static Action? BeforeDispatch;
 protected override object? Invoke(MethodInfo? m,object?[]? a){
 if(m!.Name=="GetGroupJoinRequestsAsync")return Task.FromResult(new List<GroupJoinRequest>{new(){UserId="usr_22222222-2222-2222-2222-222222222222",RequestId="pending"}});
 if(m.Name=="DecideJoinAsync"){BeforeDispatch!();if(!((Func<bool>)a![3]!)())return Task.FromResult(JoinDecision.Stopped);Writes++;return Task.FromResult(JoinDecision.Confirmed);}
 return m.Name switch{
 "get_IsLoggedIn"=>true,"get_CurrentGroupId"=>Group,"get_CurrentUserId"=>Me,
 "get_InvitationSession"=>1L,"ChangeIncidentRoleAsync"=>Task.FromResult(false),_=>throw new Exception(m.Name)};}
}
public class Offline:HttpMessageHandler{
 public string? Next; public bool Offset; public string Body="[]"; public int Count; public System.Net.HttpStatusCode Status=System.Net.HttpStatusCode.OK;
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken t){
 Offset=r.RequestUri!.Query.Contains("offset=100");
 if(Offset && Next!=null){Body=Next;Next=null;}
 Count++;return Task.FromResult(new HttpResponseMessage(Status){Content=new StringContent(Body)});}
}


}
