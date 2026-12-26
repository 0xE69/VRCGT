using VRCGroupTools.Services;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.ViewModels;

public partial class SnapshotDisplay : ObservableObject
{
    public required string GroupId { get; init; }
    public required string SnapshotId { get; init; }
    public DateTime CreatedAt { get; init; }
    public int TotalUsers { get; init; }
    public int TotalRoles { get; init; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] private int _restoredCount;
    public string Summary => $"{Users(TotalUsers)}   ·   {Roles(TotalRoles)}   ·   {RestoredCount} restored";
    internal static string Users(int count) => count == 1 ? "1 user" : $"{count:N0} users";
    internal static string Roles(int count) => count == 1 ? "1 role" : $"{count:N0} roles";
}

public partial class SnapshotRoleItem(RoleSnapshotEntity row) : ObservableObject
{
    public int EntityId { get; } = row.Id;
    public string RoleId { get; } = row.RoleId;
    public string RoleName { get; } = string.IsNullOrWhiteSpace(row.RoleName) ? row.RoleId : row.RoleName;
    [ObservableProperty] private bool _isRestored = row.IsRestored;
    [ObservableProperty] private bool _isSelected;
}

public class SnapshotUserRoles : ObservableObject
{
    public string UserId { get; }
    public string DisplayName { get; }
    public SnapshotRoleItem[] Roles { get; }
    public bool HasPending => Roles.Any(r => !r.IsRestored);
    public int SelectedCount => Roles.Count(r => r.IsSelected && !r.IsRestored);
    private readonly Action _selectionChanged;
    private bool _selecting;

    // A mixed checkbox preserves the ability to restore only some of a person's roles.
    public bool? IsSelected
    {
        get => SelectedCount == 0 ? false : Roles.All(r => r.IsRestored || r.IsSelected) ? true : null;
        set
        {
            _selecting = true;
            foreach (var role in Roles) role.IsSelected = value == true && !role.IsRestored;
            _selecting = false;
            Refresh();
        }
    }

    public SnapshotUserRoles(IGrouping<string, RoleSnapshotEntity> rows, Action selectionChanged)
    {
        UserId = rows.Key;
        DisplayName = rows.First().DisplayName;
        if (string.IsNullOrWhiteSpace(DisplayName)) DisplayName = "Unknown user";
        _selectionChanged = selectionChanged;
        Roles = rows.Select(r => new SnapshotRoleItem(r)).OrderBy(r => r.RoleName).ToArray();
        foreach (var role in Roles) role.PropertyChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        if (_selecting) return;
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(HasPending));
        _selectionChanged();
    }
}

public record RestoreChoice(string UserId, string DisplayName, SnapshotRoleItem[] Roles)
{
    public string? Comparison { get; init; }
    public string RoleSummary => Comparison ?? string.Join(", ", Roles.Select(r => r.RoleName));
}

public partial class KillSwitchViewModel
{
    public ObservableCollection<SnapshotDisplay> Snapshots { get; } = new();
    public SnapshotUserRoles[] SnapshotUsers { get; private set; } = [];
    [ObservableProperty] private SnapshotUserRoles[] _visibleUsers = [];
    [ObservableProperty] private string _restoreSearch = "";
    [ObservableProperty] private string _restoreStatus = "";
    [ObservableProperty] private bool _restoreTabActive;
    [ObservableProperty] private SnapshotDisplay? _selectedSnapshot;
    [ObservableProperty] private bool _showRestorePanel;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RestoreSelectionSummary))] private int _restoreUserCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RestoreSelectionSummary))] private int _restoreRoleCount;
    public string RestoreSelectionSummary =>
        $"{SnapshotDisplay.Users(RestoreUserCount)} selected   ·   {SnapshotDisplay.Roles(RestoreRoleCount)}";
    [ObservableProperty] private RestoreChoice[] _restorePlan = [];
    [ObservableProperty] private bool _reviewingRestore;

    private int _restoreGeneration;
    private long _snapshotSession;
    private bool _batchSelecting;
    public string RestoreGroupName => _mainViewModel.SelectedGroup?.GroupName ?? _mainViewModel.GroupId;

    partial void OnRestoreTabActiveChanged(bool value)
    {
        if (value && !IsBusy && !ShowRestorePanel) _ = LoadSnapshotsCommand.ExecuteAsync(null);
        if (!value && !IsBusy && ReviewingRestore) EditRestore();
    }

    [ObservableProperty] private string _restoreReceipt = "";

    [RelayCommand]
    private async Task CompareRolesAsync()
    {
        var snapshot = SelectedSnapshot;
        if (snapshot == null || IsBusy || !ReviewingRestore) return;
        var plan = RestorePlan;
        var generation = _restoreGeneration;
        bool Current() => generation == _restoreGeneration && ReviewingRestore && RestorePlan == plan &&
            _mainViewModel.GroupId == snapshot.GroupId && _apiService.IsLoggedIn &&
            _apiService.CurrentGroupId == snapshot.GroupId && _snapshotSession == _apiService.InvitationSession;
        IsBusy = true;
        try
        {
            var compared = new List<RestoreChoice>();
            foreach (var user in plan)
            {
                if (!Current()) return;
                var member = await _apiService.GetGroupMemberAsync(snapshot.GroupId, user.UserId);
                if (!Current()) return;
                bool known = member is { IsVerifiedMember: true, HasVerifiedRoles: true } && member.UserId == user.UserId;
                compared.Add(user with { Comparison = string.Join("\n", user.Roles.Select(r =>
                    $"{r.RoleName} · {(!known ? "Unknown" : member!.RoleIds.Contains(r.RoleId) ? "Already assigned" : "Missing")}")) });
            }
            if (Current()) RestorePlan = compared.ToArray();
        }
        catch { if (Current()) RestoreStatus = "Comparison unavailable. No roles changed."; }
        finally { IsBusy = false; }
    }

    public void ResetRestore(bool reload = false)
    {
        RestoreReceipt = "";
        CloseSnapshot();
        Snapshots.Clear();
        RestoreStatus = "";
        if (reload && RestoreTabActive) _ = LoadSnapshotsAsync();
    }

    [RelayCommand]
    private async Task LoadSnapshotsAsync()
    {
        var groupId = _mainViewModel.GroupId;
        if (ShowRestorePanel) return;
        Snapshots.Clear();
        if (string.IsNullOrWhiteSpace(groupId))
        {
            RestoreStatus = "Select a group to see its snapshots.";
            return;
        }

        var generation = ++_restoreGeneration;
        RestoreStatus = "Loading snapshots…";
        try
        {
            using var db = _openDatabase();
            var groups = await db.RoleSnapshots.Where(s => s.GroupId == groupId)
                .GroupBy(s => s.SnapshotId)
                .Select(g => new
                {
                    SnapshotId = g.Key,
                    CreatedAt = g.Min(s => s.CreatedAt),
                    TotalUsers = g.Select(s => s.UserId).Distinct().Count(),
                    TotalRoles = g.Count(),
                    RestoredCount = g.Count(s => s.IsRestored)
                }).OrderByDescending(s => s.CreatedAt).ToListAsync();

            if (generation != _restoreGeneration) return;
            foreach (var snapshot in groups)
                Snapshots.Add(new SnapshotDisplay
                {
                    GroupId = groupId, SnapshotId = snapshot.SnapshotId,
                    CreatedAt = DateTime.SpecifyKind(snapshot.CreatedAt, DateTimeKind.Utc).ToLocalTime(),
                    TotalUsers = snapshot.TotalUsers, TotalRoles = snapshot.TotalRoles,
                    RestoredCount = snapshot.RestoredCount
                });
            RestoreStatus = groups.Count == 0 ? "No role snapshots for this group yet."
                : "Choose a snapshot to see its users and saved roles.";
        }
        catch (Exception ex)
        {
            if (generation == _restoreGeneration) RestoreStatus = $"Could not load snapshots. {ex.Message}";
        }
    }

    private bool CanOpen(SnapshotDisplay? snapshot) =>
        snapshot != null && !IsBusy && !ShowRestorePanel &&
        snapshot.GroupId == _mainViewModel.GroupId && Snapshots.Contains(snapshot);

    [RelayCommand]
    private async Task OpenRestorePanelAsync(SnapshotDisplay? snapshot)
    {
        if (snapshot == null || !CanOpen(snapshot)) return;
        var generation = ++_restoreGeneration;
        _snapshotSession = _apiService.InvitationSession;
        IsBusy = true;
        try
        {
            using var db = _openDatabase();
            var rows = await db.RoleSnapshots.AsNoTracking()
                .Where(s => s.GroupId == snapshot.GroupId && s.SnapshotId == snapshot.SnapshotId)
                .ToListAsync();
            if (generation != _restoreGeneration) return;
            if (rows.Count == 0)
            {
                Snapshots.Remove(snapshot);
                RestoreStatus = "This snapshot is no longer available.";
                return;
            }

            SnapshotUsers = rows.GroupBy(r => r.UserId)
                .Select(g => new SnapshotUserRoles(g, UpdateRestoreSelection))
                .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.UserId).ToArray();
            VisibleUsers = SnapshotUsers;
            snapshot.RestoredCount = rows.Count(r => r.IsRestored);
            SelectedSnapshot = snapshot;
            OnPropertyChanged(nameof(RestoreGroupName));
            RestoreStatus = snapshot.RestoredCount == rows.Count
                ? "All roles in this snapshot have already been restored."
                : "Check a user to select their remaining roles. You can also pick individual roles.";
            ShowRestorePanel = true;
        }
        catch (Exception ex)
        {
            if (generation == _restoreGeneration) RestoreStatus = $"Could not open snapshot. {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void CloseRestorePanel()
    {
        if (IsBusy) return;
        CloseSnapshot();
        RestoreStatus = "Choose a snapshot to see its users and saved roles.";
    }

    private void CloseSnapshot()
    {
        RestoreReceipt = "";
        ++_restoreGeneration;
        ShowRestorePanel = false;
        SelectedSnapshot = null;
        SnapshotUsers = [];
        VisibleUsers = [];
        RestoreSearch = "";
        EditRestore();
        RestoreUserCount = RestoreRoleCount = 0;
        ReviewRestoreCommand.NotifyCanExecuteChanged();
    }

    partial void OnRestoreSearchChanged(string value)
    {
        var term = value.Trim();
        VisibleUsers = term.Length == 0 ? SnapshotUsers : SnapshotUsers.Where(u =>
            u.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            u.UserId.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    [RelayCommand]
    private void SelectShownUsers() => SetUsers(VisibleUsers, true);

    [RelayCommand]
    private void ClearRestoreSelection() => SetUsers(SnapshotUsers, false);

    private void SetUsers(SnapshotUserRoles[] users, bool selected)
    {
        if (IsBusy || ReviewingRestore) return;
        _batchSelecting = true;
        foreach (var user in users) user.IsSelected = selected;
        _batchSelecting = false;
        UpdateRestoreSelection();
    }

    private void UpdateRestoreSelection()
    {
        if (_batchSelecting || IsRestoring) return;
        if (ReviewingRestore) EditRestore();
        RestoreUserCount = SnapshotUsers.Count(u => u.SelectedCount > 0);
        RestoreRoleCount = SnapshotUsers.Sum(u => u.SelectedCount);
        ReviewRestoreCommand.NotifyCanExecuteChanged();
    }

    private bool CanReviewRestore() => RestoreRoleCount > 0 && !ReviewingRestore && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanReviewRestore))]
    private void ReviewRestore()
    {
        if (!CanReviewRestore()) return;
        RestorePlan = SnapshotUsers.Where(u => u.SelectedCount > 0)
            .Select(u => new RestoreChoice(u.UserId, u.DisplayName,
                u.Roles.Where(r => r.IsSelected && !r.IsRestored).ToArray())).ToArray();
        ReviewingRestore = true;
    }

    [RelayCommand]
    private void EditRestore()
    {
        ReviewingRestore = false;
        RestorePlan = [];
    }

    [RelayCommand]
    private async Task RestoreRolesAsync()
    {
        var snapshot = SelectedSnapshot;
        var plan = RestorePlan;
        if (IsBusy || !ReviewingRestore || snapshot == null || plan.Length == 0) return;
        var generation = _restoreGeneration;
        bool Current() => generation == _restoreGeneration && _mainViewModel.GroupId == snapshot.GroupId
            && _apiService.IsLoggedIn && _apiService.CurrentGroupId == snapshot.GroupId
            && _snapshotSession == _apiService.InvitationSession;

        IsBusy = IsRestoring = true;
        ProgressCurrent = 0;
        ProgressTotal = RestoreRoleCount;
        var restored = 0;
        var failed = 0;
        var receipts = new List<string>();
        RestoreReceipt = "";
        try
        {
            using var db = _openDatabase();
            var rows = await db.RoleSnapshots.AsNoTracking()
                .Where(s => s.GroupId == snapshot.GroupId && s.SnapshotId == snapshot.SnapshotId)
                .ToDictionaryAsync(s => s.Id);

            foreach (var user in plan)
            {
                foreach (var role in user.Roles)
                {
                    if (!Current()) return;
                    if (!rows.TryGetValue(role.EntityId, out var row) ||
                        row.UserId != user.UserId || row.RoleId != role.RoleId)
                    {
                        RestoreStatus = "Snapshot changed. Reopen it to review the remaining roles.";
                        return;
                    }
                    ProgressText = $"Restoring {ProgressCurrent + 1} of {ProgressTotal}  ·  {user.DisplayName}";
                    if (!row.IsRestored)
                    {
                        var journal = new RoleChangeJournal(_openDatabase);
                        if ((await journal.PendingAsync(snapshot.GroupId)).Contains(user.UserId) &&
                            await journal.VerifyAsync(_apiService,snapshot.GroupId,user.UserId,Current) == null)
                        {
                            receipts.Add($"{user.DisplayName} · {role.RoleName} · Verify roles in Members before retrying");
                            failed++;
                            ProgressCurrent++;
                            continue;
                        }
                        if (await journal.ChangeAsync(_apiService,snapshot.GroupId,user.UserId,role.RoleId,true,Current,_cacheService))
                        {
                            row.IsRestored = true;
                            row.RestoredAt = DateTime.UtcNow;
                            // Save each confirmed assignment even if a later request fails or the group changes.
                            var saved = await db.RoleSnapshots.Where(s => s.Id == row.Id && s.GroupId == snapshot.GroupId &&
                                    s.SnapshotId == snapshot.SnapshotId && s.UserId == user.UserId && s.RoleId == role.RoleId)
                                .ExecuteUpdateAsync(update => update.SetProperty(s => s.IsRestored, true)
                                    .SetProperty(s => s.RestoredAt, row.RestoredAt));
                            if (saved != 1)
                            {
                                if (Current()) RestoreStatus = "Role assigned but the snapshot changed. Reopen it before continuing.";
                                return;
                            }
                            restored++;
                        }
                        else failed++;
                    }

                    receipts.Add($"{user.DisplayName} ({user.UserId}) · {role.RoleName} ({role.RoleId}) · {(row.IsRestored ? "Restored" : "Unconfirmed")}");
                    if (row.IsRestored)
                    {
                        role.IsRestored = true;
                        role.IsSelected = false;
                    }
                    ProgressCurrent++;
                }
            }
            snapshot.RestoredCount = rows.Values.Count(r => r.IsRestored);
            if (Current())
            {
                RestoreSearch = "";
                RestoreReceipt = string.Join("\n", receipts);
                RestoreStatus = $"Restored {SnapshotDisplay.Roles(restored)}."
                    + (failed > 0 ? $" Failed to restore {SnapshotDisplay.Roles(failed)}. Review the remaining selection." : "")
                    + (restored + failed < ProgressTotal ? " Skipped previously restored roles." : "");
            }
        }
        catch (Exception ex)
        {
            if (Current()) RestoreStatus = $"Restore stopped. Check current roles before retrying. {ex.Message}";
        }
        finally
        {
            IsBusy = IsRestoring = false;
            if (generation == _restoreGeneration)
            {
                if (!Current())
                {
                    CloseSnapshot();
                    RestoreStatus = "Session changed. Reopen the snapshot before restoring roles.";
                }
                else
                {
                    EditRestore();
                    UpdateRestoreSelection();
                }
            }
        }
    }

    [RelayCommand]
    private async Task DeleteSnapshotAsync(SnapshotDisplay? snapshot)
    {
        if (snapshot == null || !CanOpen(snapshot)) return;
        IsBusy = true;
        var generation = _restoreGeneration;
        try
        {
            using var db = _openDatabase();
            await db.RoleSnapshots.Where(s => s.GroupId == snapshot.GroupId && s.SnapshotId == snapshot.SnapshotId)
                .ExecuteDeleteAsync();
            if (generation != _restoreGeneration) return;
            Snapshots.Remove(snapshot);
            RestoreStatus = "Snapshot deleted.";
        }
        catch (Exception ex)
        {
            if (generation == _restoreGeneration) RestoreStatus = $"Could not delete snapshot. {ex.Message}";
        }
        finally { IsBusy = false; }
    }
}
