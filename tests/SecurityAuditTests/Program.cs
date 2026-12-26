using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;
using VRCGroupTools.Models;

var root = Path.Combine(Path.GetTempPath(), "VRCGT-security-tests-" + Guid.NewGuid());
Directory.CreateDirectory(root);
var failures = 0;
var passed = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
async Task Test(string name, Func<Task> test)
{
    try { await test(); Console.WriteLine("PASS " + name); passed++; }
    catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex); failures++; }
}

await Test("Repeated and concurrent polls count two bans once across restart", async () =>
{
    var f = await Fixture.Create(root);
    f.Events = [f.Event("ban-a"), f.Event("ban-b"), f.Event("ban-a")];
    using (var audit = f.Audit())
    {
        await audit.StartPollingAsync("group");
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => audit.RefreshLogsAsync()));
    }
    using (var restarted = f.Audit()) { await restarted.StartPollingAsync("group"); }
    using var db = f.Context();
    Check(await db.SecurityActions.CountAsync() == 2, "Repeated bans inflated counter");
    Check(await db.SecurityIncidents.CountAsync() == 0 && f.RoleRemovals == 0 && f.Alerts.Count == 0, "False incident/action");
});

await Test("Server accepted removal with lost response keeps only uncertain evidence after restart", async () =>
{
    var f = await Fixture.Create(root);
    f.Authorize();
    f.Member!.RoleIds = [Fixture.RoleA];
    f.FailedRoles.Add(Fixture.RoleA); // Transport counted the write but returned no confirmation.
    bool recorded = false;
    f.BeforeRoleChange = () =>
    {
        using var before = f.Context();
        recorded = before.AppSettings.Any(x => x.Key.StartsWith("ps.group.") && x.Value.Contains(Fixture.RoleA));
    };
    f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
    using (var audit = f.Audit()) await audit.StartPollingAsync("group");
    using (var restarted = f.Audit()) await restarted.StartPollingAsync("group");
    using var db = f.Context();
    var incident = db.SecurityIncidents.Single();
    var evidence = db.AppSettings.Single(x => x.Key.StartsWith("ps.group."));
    Check(recorded && evidence.Value.Contains(incident.IncidentId) && !incident.RolesRemoved &&
        string.IsNullOrEmpty(incident.RemovedRoleIds) && f.RoleRemovals == 1 && f.Assignments.Count == 0,
        "Missing intent, false recovery or replay after restart");
});
await Test("Three genuine events enforce once; persisted and Discord role status agree", async () =>
{
    var f = await Fixture.Create(root);
    f.Authorize();
    f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
    using var audit = f.Audit(); await audit.StartPollingAsync("group");
    await audit.RefreshLogsAsync();
    using var db = f.Context(); var incident = await db.SecurityIncidents.SingleAsync();
    Check(incident.ActionCount == 3 && incident.RolesRemoved && incident.DiscordNotified, "Incident outcome incorrect");
    Check(f.RoleRemovals == 2 && f.Alerts.Count == 1, "Duplicate or missing enforcement");
    var fields = f.Alerts[0].GetProperty("embeds")[0].GetProperty("fields").EnumerateArray();
    Check(fields.Single(x => x.GetProperty("name").GetString() == "Roles Removed").GetProperty("value").GetString()!.Contains("Yes"), "Alert reports no removal");
});

await Test("Timestamp window is independent of Discord age; expired/future/missing times rejected", async () =>
{
    var f = await Fixture.Create(root);
    f.Settings.SecurityGroupBanThreshold = 20;
    f.Settings.AuditLogDiscordNotificationMaxAgeMinutes = 1;
    f.Events = [f.Event("recent", minutes: -5), f.Event("old", minutes: -11),
        f.Event("future", minutes: 5), f.Event("missing", missingTime: true)];
    using var audit = f.Audit(); await audit.StartPollingAsync("group");
    using var db = f.Context(); var action = await db.SecurityActions.SingleAsync();
    Check(action.AuditLogId == "recent" && action.ActionTime < DateTime.UtcNow.AddMinutes(-4), "Used poll time or Discord window");
});

await Test("History download does not enforce or track security", async () =>
{
    var f = await Fixture.Create(root);
    using var audit = f.Audit(); await audit.StartPollingAsync("group");
    f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
    await audit.FetchHistoricalLogsAsync(1);
    using var db = f.Context();
    Check(await db.SecurityActions.CountAsync() == 0 && f.RoleRemovals == 0, "History caused moderation");
    Check(f.Cached.Count == 3, "History was not saved");
});

await Test("Concurrent services and database index enforce durable event identity", async () =>
{
    var f = await Fixture.Create(root);
    var now = DateTime.UtcNow.AddSeconds(-2);
    var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => f.Monitor().TrackActionAsync("group", "actor", "Actor", "group_ban", "same", now)));
    Check(results.Count(x => x) == 1, "Concurrent duplicate accepted");
    Check(await f.Monitor().TrackActionAsync("other-group", "actor", "Actor", "group_ban", "same", now), "ID leaked across groups");
    using var db = f.Context();
    db.SecurityActions.Add(new SecurityActionEntity { GroupId = "group", AuditLogId = "same" });
    try { await db.SaveChangesAsync(); throw new Exception("Unique constraint missing"); }
    catch (DbUpdateException) { }
});

await Test("Upgrade migration is repeatable and preserves legacy records without counting them", async () =>
{
    var f = await Fixture.Create(root);
    using (var db = f.Context())
    {
        for (int i = 0; i < 20; i++) db.SecurityActions.Add(new SecurityActionEntity { GroupId = "group", ActorUserId = "actor", ActionType = "group_ban" });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("DROP INDEX IX_SecurityActions_GroupId_AuditLogId");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityActions DROP COLUMN AuditLogId");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityIncidents DROP COLUMN RoleRemoverUserId");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityIncidents DROP COLUMN RestoredRoleIds");
        await SecurityAuditSchema.EnsureAsync(db); await SecurityAuditSchema.EnsureAsync(db);
    }
    await f.Monitor().TrackActionAsync("group", "actor", "Actor", "group_ban", "new", DateTime.UtcNow.AddSeconds(-1));
    using var verify = f.Context();
    Check(await verify.SecurityActions.CountAsync() == 21 && await verify.SecurityIncidents.CountAsync() == 0, "Legacy data lost or enforced");
});

await Test("Member, instance and preemptive aliases classified; invites and unbans ignored", async () =>
{
    var f = await Fixture.Create(root);
    f.Settings.SecurityAutoRemoveRoles = false; f.Settings.SecurityNotifyDiscord = false;
    f.Events = [f.Event("ban", "group.member.ban"), f.Event("role", "group.member.role.unassign"),
        f.Event("instance", "group.instance.kick"), f.Event("nested", "group.user.ban", data: new { instanceId = "instance" }),
        f.Event("preemptive", "group.member.ban", data: new { member = false }),
        f.Event("unban", "group.user.unban"), f.Event("invite", "group.invite.create")];
    using var audit = f.Audit(); await audit.StartPollingAsync("group");
    using var db = f.Context(); var actions = await db.SecurityActions.ToDictionaryAsync(a => a.AuditLogId!, a => a.ActionType);
    Check(actions.Count == 5 && actions["ban"] == "group_ban" && actions["role"] == "role_remove"
        && actions["instance"] == "instance_kick" && actions["nested"] == "instance_ban" && actions["preemptive"] == "preemptive_ban", "Wrong mapping");
});

await Test("Disabled, trusted and unmonitored actors never enforce", async () =>
{
    var f = await Fixture.Create(root); var monitor = f.Monitor(); var now = DateTime.UtcNow.AddSeconds(-1);
    f.Settings.SecurityMonitoringEnabled = false;
    Check(!await monitor.TrackActionAsync("group", "actor", "Actor", "group_ban", "a", now), "Disabled tracking");
    f.Settings.SecurityMonitoringEnabled = true; f.Settings.SecurityTrustedUserIds.Add("actor");
    Check(!await monitor.TrackActionAsync("group", "actor", "Actor", "group_ban", "b", now), "Trusted tracking");
    f.Settings.SecurityTrustedUserIds.Clear(); f.Settings.SecurityMonitorGroupBans = false;
    Check(!await monitor.TrackActionAsync("group", "actor", "Actor", "group_ban", "c", now), "Unmonitored tracking");
});

await Test("Group change during API fetch discards response without enforcement", async () =>
{
    var f = await Fixture.Create(root);
    using var audit = f.Audit(); await audit.StartPollingAsync("group");
    var gate = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    f.Fetch = () => { started.TrySetResult(); return gate.Task; };
    var pending = audit.RefreshLogsAsync(); await started.Task;
    var switching = audit.StartPollingAsync("other-group");
    f.Fetch = null;
    gate.SetResult(JsonSerializer.SerializeToElement(new { results = new[] { f.Event("a"), f.Event("b"), f.Event("c") } }));
    await Task.WhenAll(pending, switching);
    using var db = f.Context(); Check(await db.SecurityActions.CountAsync() == 0, "Stale group response enforced");
});

await Test("Stop blocks late enforcement and keeps paused reads free of moderation", async () =>
{
    var f = await Fixture.Create(root);
    f.Authorize();
    using var audit = f.Audit();
    var pending = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    f.Fetch = () => { started.TrySetResult(); return pending.Task; };
    var loading = audit.StartPollingAsync("group");
    await started.Task;
    audit.StopPolling();
    pending.SetResult(JsonSerializer.SerializeToElement(new { results = new[] { f.Event("1"), f.Event("2"), f.Event("3") } }));
    await loading;
    Check(!audit.IsPolling && audit.NextCheckUtc == null && audit.LastCheckUtc == null, "Late poll survived stop");
    await audit.LoadPausedGroupAsync("group");
    await audit.RefreshLogsAsync();
    using var db = f.Context();
    Check(!audit.IsPolling && await db.SecurityActions.CountAsync() == 0 && f.RoleRemovals == 0 && f.Alerts.Count == 0,
        "Paused refresh triggered a security action");
    f.Fetch = null;
    await audit.StartPollingAsync("group");
    Check(audit.IsPolling && audit.LastCheckUtc != null && audit.NextCheckUtc != null, "Explicit resume failed");
});

await Test("Stop during enforcement blocks later role changes and security alerts without losing recovery data", async () =>
{
    foreach (var stopAt in new[] { 1, 2 })
    {
        var f = await Fixture.Create(root);
        f.Authorize();
        f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
        using var audit = f.Audit();
        var attempts = 0;
        f.BeforeRoleChange = () => { if (++attempts == stopAt) audit.StopPolling(); };
        await audit.StartPollingAsync("group");
        Check(attempts == stopAt && !audit.IsPolling, "Stop did not interrupt enforcement");
        Check(f.RoleRemovals == stopAt - 1 && f.Alerts.Count == 0, "Dispatched another role change or alert after Stop");
        using var db = f.Context();
        var incident = await db.SecurityIncidents.SingleAsync();
        Check(!incident.DiscordNotified && SecurityMonitorService.RoleIds(incident.RemovedRoleIds).Length == stopAt - 1,
            "Incorrect record of completed changes after Stop");
    }
});

foreach (var (name, test) in AuditFetchTests.All(root)) await Test(name, test);
foreach (var (name, test) in IncidentTests.All(root)) await Test(name, test);
foreach (var (name, test) in AutoCloserTests.All(root)) await Test(name, test);

Console.WriteLine($"{passed} passed; {failures} failed. Isolated fixtures: {root}");
return failures == 0 ? 0 : 1;

public sealed class Fixture
{
    public AppSettings Settings = new() { SecurityMonitoringEnabled = true, SecurityAutoRemoveRoles = true,
        SecurityNotifyDiscord = true, SecurityRequireOwnerRole = false, SecurityGroupBanThreshold = 3,
        SecurityGroupBanTimeframeMinutes = 10, SecurityAlertWebhookUrl = "https://offline.invalid/security", AuditLogPollingIntervalSeconds = 3600 };
    public List<object> Events = new();
    public List<AuditLogEntry> Cached = new();
    public List<JsonElement> Alerts = new();
    public int RoleRemovals;
    public string CurrentGroupId = "group";
    public string Account = "owner";
    public string? LiveOwner = "owner";
    public GroupConfiguration Group = new() { GroupId = "group", SecurityMonitoringEnabled = true };
    public const string RoleA = "grol_11111111-1111-1111-1111-111111111111";
    public const string RoleB = "grol_22222222-2222-2222-2222-222222222222";
    public GroupMemberApiResult? Member = new() { UserId = "actor", HasVerifiedRoles = true, RoleIds = [RoleA, RoleB] };
    public List<(string Group, string User, string Role)> Assignments = new();
    public List<string> FailedRoles = new();
    public Action? BeforeRoleChange;
    public void Authorize()
    {
        Group.SetRoleRemoval(Account);
        Group.SecurityRoleRemovalEnabledAtUtc = DateTime.UtcNow.AddMinutes(-15);
    }
    public Func<Task<JsonElement?>>? Fetch;
    private DbContextOptions<AppDbContext> _options = null!;
    public AppDbContext Context() => new(_options);
    public static async Task<Fixture> Create(string root)
    {
        var f = new Fixture { _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=" + Path.Combine(root, Guid.NewGuid() + ".db")).Options };
        using var db = f.Context(); await db.Database.EnsureCreatedAsync(); return f;
    }
    public object Event(string id, string eventType = "group.user.ban", int minutes = 0, bool missingTime = false, object? data = null,
        string? description = null, string actorId = "actor", string targetId = "target")
    {
        var item = new Dictionary<string, object?> { ["id"] = id, ["eventType"] = eventType,
            ["actorId"] = actorId, ["actorDisplayName"] = "Actor", ["targetId"] = targetId, ["data"] = data,
            ["description"] = description };
        if (!missingTime) item["created_at"] = DateTime.UtcNow.AddMinutes(minutes).AddSeconds(-2);
        return item;
    }
    public T Proxy<T>() where T : class { var p = DispatchProxy.Create<T, Stub>(); ((Stub)(object)p).State = this; return p; }
    public bool CanSave = true;
    public List<GroupMember> Roster = [];
    public SecurityMonitorService Monitor() => new(Proxy<ICacheService>(), Proxy<ISettingsService>(), Proxy<IVRChatApiService>(), Proxy<IDiscordWebhookService>(), Context);
    public AuditLogService Audit(IVRChatApiService? api = null) => new(api ?? Proxy<IVRChatApiService>(), Proxy<ICacheService>(), Proxy<IDiscordWebhookService>(), Proxy<ISettingsService>(), Monitor());
}

public class Stub : DispatchProxy
{
    public Fixture State = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_Settings": return State.Settings;
            case "TrySave": return State.CanSave;
            case "LoadAsync" when method.ReturnType == typeof(Task<JsonElement?>): return Task.FromResult<JsonElement?>(null);
            case "LoadAsync" when method.ReturnType == typeof(Task<List<GroupMember>>): return Task.FromResult(State.Roster);
            case "SearchAuditLogsAsync": return Task.FromResult(State.Cached.ToList());
            case "get_CurrentUserId": return State.Account;
            case "get_IsLoggedIn": return true;
            case "get_InvitationSession": return 1L;
            case "get_CurrentGroupId": return State.CurrentGroupId;
            case "GetGroupConfig": return (string)args![0]! == State.Group.GroupId ? State.Group : null;
            case "GetGroupAsync": return Task.FromResult(new GroupInfo { Id = State.CurrentGroupId, OwnerId = State.LiveOwner });
            case "GetGroupMemberRolesAsync": return Task.FromResult(new List<string> { Fixture.RoleA, Fixture.RoleB });
            case "GetGroupMemberAsync": return Task.FromResult(State.Member);
            case "GetGroupRolesAsync": return Task.FromResult(new List<GroupRole> {
                new() { RoleId = Fixture.RoleA, Name = "Moderator" }, new() { RoleId = Fixture.RoleB, Name = "Admin" },
                new() { RoleId = "unrelated", Name = "Another role" } });
            case "ChangeIncidentRoleAsync":
                State.BeforeRoleChange?.Invoke();
                if (!((Func<bool>)args![4]!)()) return Task.FromResult(false);
                var role = (string)args[2]!;
                if ((bool)args[3]!) State.Assignments.Add(((string)args[0]!, (string)args[1]!, role));
                else State.RoleRemovals++;
                return Task.FromResult(!State.FailedRoles.Contains(role));
            case "EditCachedMemberAsync": return Task.CompletedTask;
            case "SendWebhookAsync": State.Alerts.Add(JsonSerializer.SerializeToElement(args![1])); return Task.FromResult(true);
            case "IsConfiguredForGroup": return false;
            case "GetAuditLogCountAsync": return Task.FromResult(State.Cached.Count);
            case "LoadAuditLogsAsync": return Task.FromResult(State.Cached.ToList());
            case "AppendAuditLogsAsync":
                var fresh = ((List<AuditLogEntry>)args![1]!).DistinctBy(l => l.Id).Where(l => State.Cached.All(c => c.Id != l.Id)).ToList();
                State.Cached.AddRange(fresh); return Task.FromResult(fresh.Count);
            case "GetGroupAuditLogsAsync": return State.Fetch?.Invoke() ?? Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new { results = State.Events }));
            default: throw new Exception("Unexpected external call: " + method.Name);
        }
    }
}
