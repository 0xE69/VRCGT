using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class KillSafetyTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Wait(Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed.TotalSeconds < 20) { Program.Pump(); Thread.Sleep(4); }
        Check(task.IsCompleted, "Role removal timed out");
        task.GetAwaiter().GetResult();
    }

    public static void Run(MainViewModel main, PreviewServices services)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(services.Root, "test-kill.db")};Pooling=False").Options;
        AppDbContext Open() => new(options);
        using (var db = Open()) db.Database.EnsureCreated();
        var api = DispatchProxy.Create<IVRChatApiService, KillSafetyApi>();
        var calls = (KillSafetyApi)api;
        calls.Group = main.GroupId;
        int backups = 0;
        var vm = new KillSwitchViewModel(api, main, (ICacheService)services.GetService(typeof(ICacheService))!,
            Open, () => backups++);
        void Load()
        {
            Wait(vm.LoadMembersWithRolesCommand.ExecuteAsync(null));
            Check(vm.RoleSelections.Count == 2 && vm.SelectedRolesCount == 0 && vm.MembersWithRoles.Count == 2,
                "Unexpected removal roster or defaults. " + vm.Status);
            vm.SelectAllMembersCommand.Execute(null);
            vm.RoleSelections[0].IsSelected = true;
            vm.ShowConfirmCommand.Execute(null);
            Check(vm.ShowConfirmPanel && vm.SelectedRoleAssignmentsToRemove == 2 && vm.RemovalGroup.Contains(main.GroupId) &&
                vm.RemovalPreview.Contains("Alice") && !vm.RemovalPreview.Contains("Support"), "Incorrect removal preview");
        }
        Load();
        vm.DeselectAllRolesCommand.Execute(null);
        vm.ShowConfirmCommand.Execute(null);
        Check(!vm.ShowConfirmPanel && vm.SelectedRoleAssignmentsToRemove == 0, "Cleared filter expanded removal scope");
        Wait(vm.ExecuteKillSwitchCommand.ExecuteAsync(null));
        Load();
        calls.Session++;
        Wait(vm.ExecuteKillSwitchCommand.ExecuteAsync(null));
        Check(backups == 0 && calls.Removed.Count == 0 && vm.MembersWithRoles.Count == 0, "Stale review was actionable");
        Load();
        calls.SwitchAfterFirst = true;
        Wait(vm.ExecuteKillSwitchCommand.ExecuteAsync(null));
        Check(backups == 1 && calls.Removed.SequenceEqual(new[] { "a/host" }) && vm.MembersWithRoles.Count == 0,
            "Group switch did not stop removal. " + vm.Status);
        using (var db = Open())
        {
            var row = db.RoleSnapshots.Single();
            Check(row.GroupId == main.GroupId && row.UserId == "a" && row.RoleId == "host", "Unrelated snapshot roles");
        }
        calls.Group = main.GroupId;
        calls.SwitchAfterFirst = false;
        calls.CancelDuringWait = true;
        Load();
        Wait(vm.ExecuteKillSwitchCommand.ExecuteAsync(null));
        using (var db = Open())
            Check(calls.Removed.Count == 1 && db.RoleSnapshots.Count() == 1 && vm.MembersWithRoles.Count == 0,
                "Session change during rate-limit wait left an actionable snapshot");
        calls.CancelDuringWait = false;
        calls.LostAssignment = true;
        Load();
        Wait(vm.ExecuteKillSwitchCommand.ExecuteAsync(null));
        using (var db = Open())
            Check(calls.Removed.Count == 1 && db.RoleSnapshots.Count() == 1 && vm.Status.Contains("0 of 2"),
                "An assignment missing from live membership was acted on. " + vm.Status);
    }
}

public class KillSafetyApi : DispatchProxy
{
    public string Group = "";
    public long Session;
    public bool SwitchAfterFirst, LostAssignment, CancelDuringWait;
    public List<string> Removed = [];
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_CurrentGroupId": return Group;
            case "get_IsLoggedIn": return true;
            case "get_CurrentUserId": return "tester";
            case "get_InvitationSession": return Session;
            case "GetGroupRolesAsync":
                return Task.FromResult(new List<GroupRole>
                {
                    new() { RoleId = "host", Name = "Host" }, new() { RoleId = "support", Name = "Support" }
                });
            case "GetGroupMembersAsync":
                return Task.FromResult(new List<GroupMember>
                {
                    new() { UserId = "a", DisplayName = "Alice", RoleIds = ["host", "support"] },
                    new() { UserId = "b", DisplayName = "Bob", RoleIds = ["host"] }
                });
            case "GetGroupMemberAsync":
                return Task.FromResult(new GroupMemberApiResult
                {
                    UserId = (string)args![1]!, IsVerifiedMember = true, HasVerifiedRoles = true,
                    RoleIds = LostAssignment ? ["support"] : ["host", "support"]
                });
            case "ChangeIncidentRoleAsync":
                if (CancelDuringWait) Session++;
                if (!((Func<bool>)args![4]!)()) return Task.FromResult(false);
                if ((bool)args[3]!) throw new InvalidOperationException("Unexpected role request");
                Removed.Add($"{args[1]}/{args[2]}");
                if (SwitchAfterFirst) Group = "other";
                return Task.FromResult(true);
            default: throw new NotSupportedException(method.Name);
        }
    }
}
