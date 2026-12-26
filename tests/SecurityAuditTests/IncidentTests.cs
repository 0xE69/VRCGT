using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using System.Net.Http;
using System.Text.Json;

internal static class IncidentTests
{
    private const string Group = "grp_00000000-0000-0000-0000-000000000001";
    private const string Target = "usr_00000000-0000-0000-0000-000000000002";
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static async Task<Fixture> Recovery(string root)
    {
        var f = await Fixture.Create(root);
        f.CurrentGroupId = Group;
        f.Member = new() { UserId = Target, IsVerifiedMember = true, HasVerifiedRoles = true };
        using var db = f.Context();
        db.SecurityIncidents.Add(new SecurityIncidentEntity {
            GroupId = Group, IncidentId = "incident", ActorUserId = Target, ActorDisplayName = "Sample",
            RolesRemoved = true, RemovedRoleIds = $"{Fixture.RoleA},{Fixture.RoleB},{Fixture.RoleB}"
        });
        await db.SaveChangesAsync();
        return f;
    }

    public static IEnumerable<(string, Func<Task>)> All(string root)
    {
        yield return ("Role requests require verified membership and check context immediately before dispatch", async () =>
        {
            var handler = new MemberHandler();
            using var api = new VRChatApiService(new HttpClient(handler) { BaseAddress = new Uri("https://offline.invalid/") });
            foreach (var status in new[] { "member", "requested", "notMember" })
            {
                handler.Status = status;
                var member = await api.GetGroupMemberAsync(Group, Target);
                Check(member?.HasVerifiedRoles == (status == "member"), "Unverified member roles");
            }
            Check(!await api.ChangeIncidentRoleAsync(Group, Target, Fixture.RoleA, true, () => false) && handler.Writes.Count == 0, "Stale write");
            Check(await api.ChangeIncidentRoleAsync(Group, Target, Fixture.RoleB, true, () => true), "Restore transport failed");
            Check(handler.Writes.Single() == $"PUT /groups/{Group}/members/{Target}/roles/{Fixture.RoleB}", "Wrong role endpoint");
        });
        yield return ("Two member bans and one preemptive ban do not trigger the three-ban limit", async () =>
        {
            var f = await Fixture.Create(root);
            f.Authorize();
            f.Events = [
                f.Event("a", description: "User Sample One was preemptively banned by Actor.", data: new {}, targetId: "first"),
                f.Event("b", description: "User Sample Two was banned by Actor.", data: new {}, targetId: "second"),
                f.Event("c", description: "User Sample Three was banned by Actor.", data: new {}, targetId: "third"),
                f.Event("d", "group.instance.kick"),
                f.Event("e", "group.instance.kick"),
                f.Event("f", "group.instance.kick")
            ];
            using var audit = f.Audit();
            await audit.StartPollingAsync("group"); await audit.RefreshLogsAsync();
            using var db = f.Context();
            var actions = await db.SecurityActions.ToListAsync();
            Check(actions.Count == 6 && actions.Count(a => a.ActionType == "group_ban") == 2 &&
                actions.Single(a => a.ActionType == "preemptive_ban").TargetDisplayName == "Sample One", "Misclassified bans");
            Check(f.Alerts.Count == 0 && f.RoleRemovals == 0 && !db.SecurityIncidents.Any(), "False incident");
        });
        yield return ("Preemptive descriptions use the independent limit and structured membership wins", async () =>
        {
            var f = await Fixture.Create(root);
            f.Authorize();
            f.Events = Enumerable.Range(0, 3).Select(i => f.Event($"p{i}", data: new {},
                description: $"User Sample {i} was preemptively banned by Actor.")).ToList();
            f.Events.Add(f.Event("structured", data: new { wasMember = true }, description: "User Test was preemptively banned by Actor."));
            f.Events.Add(f.Event("name", description: "User Preemptively banned was banned by Actor."));
            using var audit = f.Audit(); await audit.StartPollingAsync("group");
            using var db = f.Context();
            Check(db.SecurityActions.Count(a => a.ActionType == "preemptive_ban") == 3 &&
                db.SecurityActions.Count(a => a.ActionType == "group_ban") == 2 && f.Alerts.Count == 0, "Wrong ban thresholds");
        });
        yield return ("Legacy flags, missing consent, protected accounts and changed groups never remove roles", async () =>
        {
            Check(!new AppSettings().SecurityAutoRemoveRoles && !new GroupConfiguration().SecurityAutoRemoveRoles, "Unsafe defaults");
            foreach (var mode in new[] { "legacy", "disabled", "self", "owner", "unknown", "nonowner", "late", "group-switch", "account-switch" })
            {
                var f = await Fixture.Create(root); f.Authorize();
                switch (mode)
                {
                    case "legacy": f.Group.SecurityRoleRemovalEnabledAtUtc = null; f.Group.SecurityRoleRemovalAccountId = null; break;
                    case "disabled": f.Group.SecurityMonitoringEnabled = false; break;
                    case "self": f.Account = "actor"; f.Authorize(); break;
                    case "owner": f.LiveOwner = "actor"; break;
                    case "unknown": f.LiveOwner = null; break;
                    case "nonowner": f.LiveOwner = "other"; f.Settings.SecurityRequireOwnerRole = true; break;
                    case "late": f.Group.SetRoleRemoval(f.Account); break;
                    case "group-switch": f.BeforeRoleChange = () => f.CurrentGroupId = "other"; break;
                    case "account-switch": f.BeforeRoleChange = () => f.Account = "other"; break;
                }
                f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
                using var audit = f.Audit(); await audit.StartPollingAsync("group");
                Check(f.Alerts.Count == 1 && f.RoleRemovals == 0, $"Wrong enforcement for {mode}");
            }
        });
        yield return ("Only matching automatic removals are excluded from security totals, even across restarts", async () =>
        {
            var f = await Fixture.Create(root); f.Authorize(); f.Settings.SecurityRoleRemovalThreshold = 1;
            f.Events = [f.Event("a"), f.Event("b"), f.Event("c")];
            using (var audit = f.Audit()) await audit.StartPollingAsync("group");
            f.Events = [f.Event("r1", "group.member.role.unassign", data: new { roleId = Fixture.RoleA }, actorId: "owner", targetId: "actor"),
                f.Event("r2", "group.member.role.unassign", data: new { roleId = Fixture.RoleB }, actorId: "owner", targetId: "actor")];
            using var restarted = f.Audit(); await restarted.StartPollingAsync("group"); await restarted.RefreshLogsAsync();
            using var db = f.Context();
            var evidence = db.AppSettings.Single(s => s.Key.StartsWith("mh.i."));
            Check(evidence.Key.EndsWith(db.SecurityIncidents.Single().IncidentId) &&
                JsonSerializer.Deserialize<string[]>(evidence.Value)!.Order().SequenceEqual(new[] { "a", "b", "c" }),
                "Incident lost its triggering audit IDs");
            Check(f.Alerts.Count == 1 && db.SecurityActions.Count(a => a.ActionType == "automatic_role_remove") == 2, "Removal feedback loop");
            f.Events.Add(f.Event("real", "group.member.role.unassign", data: new { roleId = Fixture.RoleA }, actorId: "owner", targetId: "actor"));
            await restarted.RefreshLogsAsync();
            Check(f.Alerts.Count == 2 && db.SecurityActions.Count(a => a.ActionType == "role_remove") == 1, "Later genuine event ignored");
        });
        yield return ("Restore reviews only missing recorded roles and cannot replay a completed incident", async () =>
        {
            var f = await Recovery(root); f.Member!.RoleIds = [Fixture.RoleA, "other"];
            var monitor = f.Monitor();
            var vm = new SecurityIncidentViewModel((await monitor.GetRecentIncidentsAsync(Group)).Single(), monitor);
            Check(vm.RestorePermissionsCommand.CanExecute(null), "Missing restore command");
            var result = await monitor.RestorePermissionsAsync(Group, "incident", review =>
                review.Contains(Target) && review.Contains("Admin") && !review.Contains("Moderator") && !review.Contains("Another role"));
            Check(result.Complete && f.Assignments.Single() == (Group, Target, Fixture.RoleB), "Restored unrelated roles");
            var saved = (await f.Monitor().GetRecentIncidentsAsync(Group)).Single();
            Check(saved.IsResolved && saved.RemovedRoleIds!.Contains(Fixture.RoleA) && !new SecurityIncidentViewModel(saved, monitor).CanRestore, "Lost history or enabled replay");
            Check((await f.Monitor().RestorePermissionsAsync(Group, "incident", _ => false)).Complete && f.Assignments.Count == 1, "Repeated assignments");
        });
        yield return ("Partial restoration persists progress and retries only the missing role", async () =>
        {
            var f = await Recovery(root); f.FailedRoles.Add(Fixture.RoleB);
            var partial = await f.Monitor().RestorePermissionsAsync(Group, "incident", _ => true);
            Check(!partial.Complete && partial.Message.Contains("Admin") && f.Assignments.Count == 2, "Incorrect partial status");
            using (var db = f.Context()) Check(!db.SecurityIncidents.Single().IsResolved && db.SecurityIncidents.Single().RestoredRoleIds == Fixture.RoleA, "Progress not saved");
            f.FailedRoles.Clear();
            var finish = await f.Monitor().RestorePermissionsAsync(Group, "incident", _ => true);
            Check(finish.Complete && f.Assignments.Count == 3 && f.Assignments.Last().Role == Fixture.RoleB, "Repeated successful role");
        });
        yield return ("No restoration after cancellation, stale identity, absent membership or missing records", async () =>
        {
            foreach (var mode in new[] { "cancel", "group", "account", "member", "wrong-user", "unverified", "missing", "dispatch", "no-roles" })
            {
                var f = await Recovery(root);
                if (mode == "member") f.Member = null;
                if (mode == "wrong-user") f.Member!.UserId = "other";
                if (mode == "unverified") f.Member!.HasVerifiedRoles = false;
                if (mode == "dispatch") f.BeforeRoleChange = () => f.CurrentGroupId = "other";
                if (mode == "no-roles")
                {
                    using var db = f.Context(); db.SecurityIncidents.Single().RolesRemoved = false; await db.SaveChangesAsync();
                }
                var result = await f.Monitor().RestorePermissionsAsync(Group, mode == "missing" ? "missing" : "incident", _ =>
                {
                    if (mode == "group") f.CurrentGroupId = "other";
                    if (mode == "account") f.Account = "other";
                    return mode != "cancel";
                });
                Check(!result.Complete && f.Assignments.Count == 0, $"Unsafe restoration: {mode}");
            }
        });
    }

    private sealed class MemberHandler : HttpMessageHandler
    {
        public string Status = "member";
        public List<string> Writes = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.RequestUri!.Host == "offline.invalid", "Unexpected endpoint");
            if (request.Method != HttpMethod.Get) Writes.Add($"{request.Method} {request.RequestUri.AbsolutePath}");
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new {
                    userId = Target, groupId = Group, membershipStatus = Status, roleIds = new[] { Fixture.RoleA }
                }))
            });
        }
    }
}
