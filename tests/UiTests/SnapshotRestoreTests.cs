using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class SnapshotRestoreTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Wait(Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed.TotalSeconds < 30) { Program.Pump(); Thread.Sleep(4); }
        Check(task.IsCompleted, "Snapshot restore timed out");
        task.GetAwaiter().GetResult();
        Program.Pump();
    }

    private static IEnumerable<CheckBox> Boxes(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is CheckBox box) yield return box;
            foreach (var nested in Boxes(child)) yield return nested;
        }
    }

    public static void Run(MainViewModel main, PreviewServices services, string output)
    {
        var group = main.GroupId;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(services.Root, "test-restore.db")};Pooling=False").Options;
        AppDbContext Open() => new(options);
        string Id(int i) => $"usr_{i:D8}-2222-2222-2222-{i:D12}";
        using (var db = Open())
        {
            db.Database.EnsureCreated();
            void Save(int i, string name, string role, bool restored = false, string snapshot = "recent", string? owner = null) =>
                db.RoleSnapshots.Add(new RoleSnapshotEntity
                {
                    SnapshotId = snapshot, GroupId = owner ?? group, UserId = Id(i), DisplayName = name,
                    RoleName = role, RoleId = "role-" + role, IsRestored = restored,
                    CreatedAt = new DateTime(2026, 12, snapshot == "recent" ? 14 : 10, 19, 25, 40, DateTimeKind.Utc)
                });
            Save(1, "Aster", "Event host");
            Save(1, "Aster", "Moderator");
            Save(2, "Echo", "Event host");
            Save(2, "Echo", "Support", true);
            Save(3, "Echo", "Moderator");
            Save(4, "Juniper", "Support", true);
            Save(5, "Maple", "Event host");
            Save(5, "Maple", "Support");
            Save(6, "Rin", "Moderator");
            Save(7, "Skylar", "Event host");
            Save(1, "Aster", "Event host", snapshot: "earlier");
            Save(1, "Someone else", "Event host", owner: "another-group");
            db.SaveChanges();
        }

        var api = DispatchProxy.Create<IVRChatApiService, RestoreApi>();
        var calls = (RestoreApi)api;
        calls.Group = group;
        var vm = new KillSwitchViewModel(api, main, (ICacheService)services.GetService(typeof(ICacheService))!, Open);
        var view = new KillSwitchView { DataContext = vm };
        var frame = new Border { Padding = new Thickness(18), Background = (Brush)Application.Current.FindResource("VrcCanvas"), Child = view };
        void Render(string name, int width = 1050, int height = 690) =>
            Program.Render(frame, width, height, Path.Combine(output, name + ".png"));
        CheckBox Box(object item) => Boxes(view).Single(b => ReferenceEquals(b.DataContext, item));
        void Toggle(object item, bool value)
        {
            var box = Box(item);
            Check(box.IsEnabled, "Expected an enabled checkbox");
            box.SetCurrentValue(CheckBox.IsCheckedProperty, (bool?)value);
            Program.Pump();
        }

        vm.RestoreTabActive = true;
        Wait(vm.LoadSnapshotsCommand.ExecutionTask!);
        Check(vm.Snapshots.Count == 2 && vm.Snapshots.First().TotalUsers == 7, "Snapshot grouping failed. " + vm.RestoreStatus);
        Render("RoleSnapshots");
        var recent = vm.Snapshots[0];
        Wait(vm.OpenRestorePanelCommand.ExecuteAsync(recent));
        Render("SnapshotEmpty", 850, 635);
        Check(vm.SnapshotUsers.Length == 7 && vm.RestoreRoleCount == 0 && !vm.ReviewRestoreCommand.CanExecute(null),
            "A fresh snapshot must have no selection");
        var aster = vm.SnapshotUsers[0];
        var echo = vm.SnapshotUsers[1];
        Check(!Box(vm.SnapshotUsers[3]).IsEnabled, "Already restored users should be read-only");
        Toggle(aster, true);
        Check(aster.SelectedCount == 2 && vm.RestoreUserCount == 1, "Selecting one user must select both remaining roles");
        Toggle(aster.Roles[1], false);
        Check(Box(aster).IsChecked == null && vm.RestoreRoleCount == 1, "Partial selection is not reflected on the user");
        Toggle(echo, true);
        Check(echo.SelectedCount == 1 && !echo.Roles.Single(r => r.IsRestored).IsSelected, "Restored role was selectable");
        Render("SnapshotUsers");
        Check(Box(aster).ActualWidth > frame.ActualWidth * 0.35, "Checklist should fill the available panel");
        Toggle(echo, false);
        Check(echo.SelectedCount == 0 && vm.RestoreUserCount == 1, "Unchecking a person must clear their roles");
        Toggle(echo, true);
        vm.RestoreSearch = "map";
        vm.SelectShownUsersCommand.Execute(null);
        Check(vm.VisibleUsers.Length == 1 && vm.RestoreUserCount == 3 && vm.RestoreRoleCount == 4, "Select shown crossed search boundary");
        vm.ClearRestoreSelectionCommand.Execute(null);
        Check(vm.RestoreUserCount == 0 && vm.RestoreRoleCount == 0, "Clear all must also clear hidden selections");
        vm.RestoreSearch = "";
        aster.IsSelected = true;
        aster.Roles[1].IsSelected = false;
        echo.IsSelected = true;
        vm.RestoreSearch = Id(3);
        Check(vm.VisibleUsers.Single().UserId == Id(3), "User ID filter did not match exactly");
        Wait(vm.RestoreRolesCommand.ExecuteAsync(null));
        vm.ReviewRestoreCommand.Execute(null);
        Check(vm.ReviewingRestore && vm.RestorePlan.Select(u => u.UserId).SequenceEqual([Id(1), Id(2)]) &&
            vm.RestorePlan.All(u => u.RoleSummary == "Event host"), "Review must include precisely the checked user and role pairs");
        Wait(vm.CompareRolesCommand.ExecuteAsync(null));
        Check(vm.RestorePlan.All(u => u.RoleSummary.Contains("Missing")) && calls.Writes.Count == 0, "Live comparison wrote roles or missed differences");
        Render("SnapshotReview", 850, 635);
        vm.EditRestoreCommand.Execute(null);
        Check(vm.RestoreUserCount == 2 && !vm.ReviewingRestore && calls.Writes.Count == 0, "Review must not write to VRChat");
        vm.ReviewRestoreCommand.Execute(null);
        calls.FailUser = Id(2);
        Wait(vm.RestoreRolesCommand.ExecuteAsync(null));
        Check(vm.RestoreReceipt.Contains("Restored") && vm.RestoreReceipt.Contains("Unconfirmed"), "Partial role receipts missing");
        Check(calls.Writes.SequenceEqual([(Id(1), "role-Event host"), (Id(2), "role-Event host")]) &&
              vm.RestoreUserCount == 1 && vm.RestoreRoleCount == 1 && recent.RestoredCount == 3,
            "A failed role should remain selected and a successful role should be disabled");
        using (var db = Open())
        {
            var saved = db.RoleSnapshots.Single(r => r.RestoredAt != null);
            Check(saved.GroupId == group && saved.SnapshotId == "recent" && saved.UserId == Id(1) && saved.RoleName == "Event host" &&
                  saved.IsRestored, "Success was recorded against the wrong group, snapshot, user or role");
        }
        vm.CloseRestorePanelCommand.Execute(null);
        Wait(vm.OpenRestorePanelCommand.ExecuteAsync(vm.Snapshots[1]));
        Check(vm.SnapshotUsers.Length == 1 && vm.SnapshotUsers.Single().HasPending && vm.RestoreUserCount == 0,
            "Selection or completion state leaked between snapshots");
        vm.CloseRestorePanelCommand.Execute(null);
        Wait(vm.OpenRestorePanelCommand.ExecuteAsync(recent));
        Check(vm.SnapshotUsers[0].Roles[0].IsRestored && vm.SnapshotUsers[1].HasPending && vm.RestoreRoleCount == 0,
            "Saved results did not survive reopening");
        vm.SelectShownUsersCommand.Execute(null);
        vm.ReviewRestoreCommand.Execute(null);
        calls.ChangeSession = true;
        Wait(vm.RestoreRolesCommand.ExecuteAsync(null));
        Check(calls.Writes.Count == 2 && !vm.ShowRestorePanel && vm.RestorePlan.Length == 0,
            "A changed session must cancel the batch before dispatch");
        // The first assignment was accepted before the group changed. Save it, stop the rest and clear the old selection.
        calls.ChangeSession = false;
        calls.FailUser = "";
        Wait(vm.OpenRestorePanelCommand.ExecuteAsync(recent));
        vm.SelectShownUsersCommand.Execute(null);
        vm.ReviewRestoreCommand.Execute(null);
        calls.AfterWrite = () =>
        {
            calls.Group = "another-group";
            vm.ResetRestore();
        };
        Wait(vm.RestoreRolesCommand.ExecuteAsync(null));
        Check(calls.Writes.Count == 3 && vm.Snapshots.Count == 0 && vm.RestoreUserCount == 0 &&
            vm.RestoreRoleCount == 0 && vm.RestorePlan.Length == 0 && !vm.IsBusy,
            "A group switch during restore must clear the previous checklist and stop all remaining writes");
        using (var db = Open())
            Check(db.RoleSnapshots.Count(r => r.RestoredAt != null && r.GroupId == group && r.SnapshotId == "recent") == 2,
                "The confirmed role should still be saved to the original group");
        Console.WriteLine("PASS snapshot user checklist, role overrides, filtering, review, SQLite persistence, group isolation and session change");
    }

    public class RestoreApi : DispatchProxy
    {
        public string Group = "";
        public string FailUser = "";
        public bool ChangeSession;
        public Action? AfterWrite;
        public long Session;
        public List<(string User, string Role)> Writes { get; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case "get_CurrentGroupId": return Group;
                case "get_IsLoggedIn": return true;
                case "get_InvitationSession": return Session;
                case "GetGroupMemberAsync":
                    return Task.FromResult(new GroupMemberApiResult { UserId = (string)args![1]!,
                        IsVerifiedMember = true, HasVerifiedRoles = true, RoleIds = [] });
                case "ChangeIncidentRoleAsync":
                    Check((string)args![0]! == Group && (bool)args[3]!, "Restore must only assign roles in the active group");
                    if (ChangeSession) Session++;
                    if (!((Func<bool>)args[4]!)()) return Task.FromResult(false);
                    Writes.Add(((string)args[1]!, (string)args[2]!));
                    AfterWrite?.Invoke();
                    return Task.FromResult((string)args[1]! != FailUser);
                default: throw new InvalidOperationException("Unexpected API call " + method?.Name);
            }
        }
    }
}
