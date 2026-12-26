using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

/// <summary>
/// Display model for a member with their assigned roles
/// </summary>
public partial class MemberWithRoles : ObservableObject
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public ObservableCollection<GroupRoleDisplay> Roles { get; set; } = new();
    
    public string RoleSummary => Roles.Count > 0 
        ? string.Join(", ", Roles.Select(r => r.Name)) 
        : "No roles";
        
    [ObservableProperty]
    private bool _isSelected;
}

public partial class RoleSelectionItem : ObservableObject
{
    public string RoleId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

public partial class KillSwitchViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly MainViewModel _mainViewModel;
    private readonly ICacheService _cacheService;

    [ObservableProperty] private ObservableCollection<MemberWithRoles> _membersWithRoles = new();
    [ObservableProperty] private ObservableCollection<GroupRoleDisplay> _allRoles = new();
    [ObservableProperty] private ObservableCollection<RoleSelectionItem> _roleSelections = new();
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isRemoving;
    [ObservableProperty] private bool _isRestoring;
    
    [ObservableProperty] private int _progressCurrent;
    [ObservableProperty] private int _progressTotal;
    [ObservableProperty] private string _progressText = string.Empty;
    
    [ObservableProperty] private bool _showConfirmPanel;
    [ObservableProperty] private int _totalMembersWithRoles;
    [ObservableProperty] private int _totalRoleAssignments;
    [ObservableProperty] private int _selectedMembersCount;
    [ObservableProperty] private int _selectedRoleAssignmentsToRemove;
    [ObservableProperty] private int _selectedRolesCount;

    private readonly Func<AppDbContext> _openDatabase;

    public KillSwitchViewModel(IVRChatApiService api, MainViewModel main, ICacheService cache,
        Func<AppDbContext>? openDatabase = null, Action? backup = null)
    {
        _backup = backup ?? (() => RecoveryService.Current.Run(beforeRemoval: true));
        _apiService = api;
        _mainViewModel = main;
        _cacheService = cache;
        _openDatabase = openDatabase ?? (() => new AppDbContext());
    }

    public IEnumerable<MemberWithRoles> SelectedMembers => MembersWithRoles.Where(m => m.IsSelected);

    private readonly Action _backup;
    private sealed record RemovalScope(string Group, string Actor, long Session, int Generation);
    private sealed record Target(string UserId, string DisplayName, string RoleId, string RoleName);
    private RemovalScope? _roster;
    private int _generation;
    private Target[] _review = [];
    private bool _changingSelection;
    [ObservableProperty] private string _removalPreview = "";
    [ObservableProperty] private string _removalGroup = "";

    private bool CurrentRemoval(RemovalScope scope) =>
        scope.Generation == _generation && scope.Group == _mainViewModel.GroupId &&
        _apiService.IsLoggedIn && scope.Group == _apiService.CurrentGroupId &&
        scope.Actor == _apiService.CurrentUserId && scope.Session == _apiService.InvitationSession;

    public void ResetRemoval()
    {
        ++_generation;
        _roster = null;
        MembersWithRoles.Clear();
        AllRoles.Clear();
        RoleSelections.Clear();
        TotalMembersWithRoles = TotalRoleAssignments = ProgressCurrent = ProgressTotal = 0;
        ProgressText = Status = "";
        UpdateSelectionStats();
    }

    [RelayCommand]
    private Task LoadMembersFromCacheAsync() => LoadRosterAsync(true);

    [RelayCommand]
    private Task LoadMembersWithRolesAsync() => LoadRosterAsync(false);

    private async Task LoadRosterAsync(bool cached)
    {
        if (IsBusy) return;
        ResetRemoval();
        var scope = new RemovalScope(_mainViewModel.GroupId, _apiService.CurrentUserId ?? "",
            _apiService.InvitationSession, _generation);
        var group = scope.Group;
        if (string.IsNullOrWhiteSpace(group) || string.IsNullOrWhiteSpace(scope.Actor) || !CurrentRemoval(scope))
        {
            Status = "Sign in and select a group first.";
            return;
        }

        IsBusy = true;
        Status = "Loading roles and members…";
        try
        {
            var roles = cached ? await _cacheService.LoadAsync<List<GroupRole>>($"group_roles_{group}")
                : await _apiService.GetGroupRolesAsync(group);
            if (!CurrentRemoval(scope)) return;
            var members = cached ? await _cacheService.LoadAsync<List<GroupMember>>($"group_members_{group}")
                : await _apiService.GetGroupMembersAsync(group, (count, _) =>
                {
                    if (CurrentRemoval(scope)) Status = $"Loaded {count} members…";
                }, requireComplete: true);
            if (!CurrentRemoval(scope)) return;
            if (roles is not { Count: > 0 } || members is not { Count: > 0 })
            {
                Status = "No roles or members available. Refresh the group and try again.";
                return;
            }
            if (!cached)
            {
                await _cacheService.SaveAsync($"group_roles_{group}", roles);
                if (!CurrentRemoval(scope)) return;
                await _cacheService.SaveAsync($"group_members_{group}", members);
                if (!CurrentRemoval(scope)) return;
            }

            var map = roles.Where(r => !string.IsNullOrWhiteSpace(r.RoleId) && !string.IsNullOrWhiteSpace(r.Name)
                    && !r.Name.Equals("Member", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(r => r.RoleId, r => new GroupRoleDisplay { RoleId = r.RoleId, Name = r.Name });
            foreach (var role in map.Values)
            {
                AllRoles.Add(role);
                var choice = new RoleSelectionItem { RoleId = role.RoleId, Name = role.Name };
                choice.PropertyChanged += (_, _) => UpdateSelectionStats();
                RoleSelections.Add(choice);
            }
            foreach (var member in members.DistinctBy(m => m.UserId))
            {
                if (string.IsNullOrWhiteSpace(member.UserId) || member.RoleIds == null) continue;
                var row = new MemberWithRoles { UserId = member.UserId, DisplayName = member.DisplayName };
                foreach (var id in member.RoleIds.Distinct())
                    if (map.TryGetValue(id, out var role)) row.Roles.Add(role);
                if (row.Roles.Count == 0) continue;
                row.PropertyChanged += (_, _) => UpdateSelectionStats();
                MembersWithRoles.Add(row);
            }
            _roster = scope;
            TotalMembersWithRoles = MembersWithRoles.Count;
            TotalRoleAssignments = MembersWithRoles.Sum(m => m.Roles.Count);
            Status = "Check members and roles to review changes.";
        }
        catch (Exception ex)
        {
            if (CurrentRemoval(scope))
            {
                ResetRemoval();
                Status = $"Could not load roles. {ex.Message}";
            }
        }
        finally
        {
            if (_generation == scope.Generation && !CurrentRemoval(scope)) ResetRemoval();
            IsBusy = false;
        }
    }

    private IEnumerable<Target> Targets()
    {
        var roles = RoleSelections.Where(r => r.IsSelected).Select(r => r.RoleId).ToHashSet();
        if (roles.Count == 0) yield break;
        foreach (var member in SelectedMembers)
            foreach (var role in member.Roles)
                if (roles.Contains(role.RoleId))
                    yield return new(member.UserId, member.DisplayName, role.RoleId, role.Name);
    }

    [RelayCommand]
    private void ShowConfirm()
    {
        if (IsBusy) return;
        CancelConfirm();
        if (_roster is not { } scope || !CurrentRemoval(scope))
        {
            ResetRemoval();
            Status = "Load members for the current group and account first.";
            return;
        }
        _review = Targets().ToArray();
        if (_review.Length == 0)
        {
            Status = "Select at least one member and a role they hold.";
            return;
        }
        var selected = _mainViewModel.SelectedGroup;
        RemovalGroup = (selected?.GroupId == scope.Group ? selected.GroupName + " · " : "") + scope.Group;
        RemovalPreview = string.Join(Environment.NewLine, _review.Select(t =>
            $"{t.DisplayName}  ·  {t.UserId}\n    Remove {t.RoleName}  ·  {t.RoleId}\n"));
        ShowConfirmPanel = true;
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        ShowConfirmPanel = false;
        _review = [];
        RemovalPreview = RemovalGroup = "";
    }

    [RelayCommand]
    private async Task ExecuteKillSwitchAsync()
    {
        if (IsBusy || !ShowConfirmPanel) return;
        var plan = _review;
        CancelConfirm();
        if (_roster is not { } scope || !CurrentRemoval(scope) || plan.Length == 0 || !plan.SequenceEqual(Targets()))
        {
            ResetRemoval();
            Status = "Group, account or selection changed. Reload and review again.";
            return;
        }

        bool Current() => CurrentRemoval(scope);
        IsRemoving = IsBusy = true;
        ProgressTotal = plan.Length;
        ProgressCurrent = 0;
        var removed = 0;
        var snapshot = $"snapshot_{Guid.NewGuid():N}";
        var created = DateTime.UtcNow;
        try
        {
            Status = "Preparing backup…";
            await Task.Run(_backup);
            foreach (var target in plan)
            {
                if (!Current()) return;
                Status = ProgressText = $"Checking assignment {++ProgressCurrent} of {ProgressTotal}…";
                var member = await _apiService.GetGroupMemberAsync(scope.Group, target.UserId);
                if (!Current()) return;
                if (member is not { IsVerifiedMember: true, HasVerifiedRoles: true } ||
                    member.UserId != target.UserId || !member.RoleIds.Contains(target.RoleId)) continue;

                // Persist only this verified assignment before issuing its guarded request.
                using var db = _openDatabase();
                var row = new RoleSnapshotEntity
                {
                    SnapshotId = snapshot, GroupId = scope.Group, UserId = target.UserId,
                    DisplayName = target.DisplayName, RoleId = target.RoleId, RoleName = target.RoleName,
                    CreatedAt = created, IsRestored = false
                };
                db.RoleSnapshots.Add(row);
                await db.SaveChangesAsync();
                // Discard the entry if the rate-limit wait ended in cancellation before dispatch.
                // Keep it after an ambiguous network failure so recovery remains possible.
                var dispatched = false;
                bool Guard() => dispatched = Current();
                if (Current() && await new RoleChangeJournal(_openDatabase).ChangeAsync(_apiService, scope.Group, target.UserId, target.RoleId, false, Guard, _cacheService))
                {
                    removed++;
                }
                else if (!dispatched)
                {
                    db.RoleSnapshots.Remove(row);
                    await db.SaveChangesAsync();
                }
                if (!Current()) return;
                if (ProgressCurrent < ProgressTotal) await Task.Delay(100);
            }
            if (!Current()) return;
            ResetRestore();
            await LoadSnapshotsAsync();
            if (!Current()) return;
            ResetRemoval();
            Status = $"Removed {removed} of {plan.Length} assignments. Reload members to verify.";
        }
        catch (Exception ex)
        {
            if (Current())
            {
                ResetRemoval();
                Status = $"Stopped after {removed} confirmed removals. Reload to verify. {ex.Message}";
            }
        }
        finally
        {
            if (_generation == scope.Generation && !Current()) ResetRemoval();
            IsRemoving = IsBusy = false;
        }
    }

    [RelayCommand] private void SelectAllRoles() => SelectMany(true, true);
    [RelayCommand] private void DeselectAllRoles() => SelectMany(true, false);
    [RelayCommand] private void SelectAllMembers() => SelectMany(false, true);
    [RelayCommand] private void DeselectAllMembers() => SelectMany(false, false);

    private void SelectMany(bool roles, bool value)
    {
        if (IsBusy) return;
        _changingSelection = true;
        try
        {
            if (roles)
                foreach (var role in RoleSelections) role.IsSelected = value;
            else
                foreach (var member in MembersWithRoles) member.IsSelected = value;
        }
        finally
        {
            _changingSelection = false;
            UpdateSelectionStats();
        }
    }

    private void UpdateSelectionStats()
    {
        if (_changingSelection) return;
        CancelConfirm();
        SelectedRolesCount = RoleSelections.Count(r => r.IsSelected);
        var targets = Targets().ToArray();
        SelectedMembersCount = targets.Select(t => t.UserId).Distinct().Count();
        SelectedRoleAssignmentsToRemove = targets.Length;
    }
}
