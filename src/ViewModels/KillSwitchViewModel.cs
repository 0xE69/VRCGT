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
    private bool _isSelected = true;
}

public partial class RoleSelectionItem : ObservableObject
{
    public string RoleId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected = true;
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
        Func<AppDbContext>? openDatabase = null)
    {
        _apiService = api;
        _mainViewModel = main;
        _cacheService = cache;
        _openDatabase = openDatabase ?? (() => new AppDbContext());
    }

    public IEnumerable<MemberWithRoles> SelectedMembers => MembersWithRoles.Where(m => m.IsSelected);

    [RelayCommand]
    private async Task LoadMembersFromCacheAsync()
    {
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            Status = "Set a Group ID first.";
            return;
        }

        IsBusy = true;
        Status = "Loading cached roles and members...";
        MembersWithRoles.Clear();
        AllRoles.Clear();
        RoleSelections.Clear();

        var cachedRoles = await _cacheService.LoadAsync<List<GroupRole>>($"group_roles_{groupId}") ?? new List<GroupRole>();
        foreach (var role in cachedRoles)
        {
            var roleName = role.Name ?? "Unknown";
            AllRoles.Add(new GroupRoleDisplay { RoleId = role.RoleId, Name = roleName });
            var roleSelection = new RoleSelectionItem { RoleId = role.RoleId, Name = roleName, IsSelected = true };
            roleSelection.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(RoleSelectionItem.IsSelected))
                {
                    UpdateSelectionStats();
                }
            };
            RoleSelections.Add(roleSelection);
        }

        var cachedMembers = await _cacheService.LoadAsync<List<GroupMember>>($"group_members_{groupId}");
        if (cachedMembers == null || cachedMembers.Count == 0)
        {
            Status = "No cached members found. Use Refresh to fetch from API.";
            IsBusy = false;
            return;
        }

        int totalAssignments = 0;
        foreach (var member in cachedMembers)
        {
            if (member.RoleIds == null || member.RoleIds.Count == 0)
                continue;

            var memberRoles = new ObservableCollection<GroupRoleDisplay>();
            foreach (var roleId in member.RoleIds)
            {
                var role = AllRoles.FirstOrDefault(r => r.RoleId == roleId);
                if (role != null)
                {
                    if (role.Name?.Equals("Member", StringComparison.OrdinalIgnoreCase) == true)
                        continue;
                    memberRoles.Add(new GroupRoleDisplay { RoleId = role.RoleId, Name = role.Name ?? "Unknown" });
                }
            }

            if (memberRoles.Count > 0)
            {
                var newMember = new MemberWithRoles
                {
                    UserId = member.UserId ?? string.Empty,
                    DisplayName = member.DisplayName ?? "Unknown",
                    Roles = memberRoles
                };
                newMember.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(MemberWithRoles.IsSelected))
                    {
                        UpdateSelectionStats();
                    }
                };
                MembersWithRoles.Add(newMember);
                totalAssignments += memberRoles.Count;
            }
        }

        TotalMembersWithRoles = MembersWithRoles.Count;
        TotalRoleAssignments = totalAssignments;
        UpdateSelectionStats();
        Status = MembersWithRoles.Count == 0
            ? "No members with special roles found in cache."
            : $"Loaded {MembersWithRoles.Count} members with {totalAssignments} role assignments from cache.";

        IsBusy = false;
    }

    [RelayCommand]
    private async Task LoadMembersWithRolesAsync()
    {
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            Status = "Set a Group ID first.";
            return;
        }

        IsBusy = true;
        Status = "Loading group roles...";
        MembersWithRoles.Clear();
        AllRoles.Clear();
        RoleSelections.Clear();

        try
        {
            // Load all roles for the group
            var roles = await _apiService.GetGroupRolesAsync(groupId);
            foreach (var role in roles)
            {
                var roleName = role.Name ?? "Unknown";
                AllRoles.Add(new GroupRoleDisplay { RoleId = role.RoleId, Name = roleName });
                var roleSelection = new RoleSelectionItem { RoleId = role.RoleId, Name = roleName, IsSelected = true };
                roleSelection.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(RoleSelectionItem.IsSelected))
                    {
                        UpdateSelectionStats();
                    }
                };
                RoleSelections.Add(roleSelection);
            }

            await _cacheService.SaveAsync($"group_roles_{groupId}", roles);
            
            Status = "Loading members...";
            
            // Load all members
            var members = await _apiService.GetGroupMembersAsync(groupId, (count, _) =>
            {
                Status = $"Loaded {count} members...";
            }, requireComplete: true);

            await _cacheService.SaveAsync($"group_members_{groupId}", members);

            // Filter to only members with roles (excluding the default "member" role if it's the only one)
            int totalAssignments = 0;
            foreach (var member in members)
            {
                if (member.RoleIds == null || member.RoleIds.Count == 0)
                    continue;

                // Get role details for this member
                var memberRoles = new ObservableCollection<GroupRoleDisplay>();
                foreach (var roleId in member.RoleIds)
                {
                    var role = AllRoles.FirstOrDefault(r => r.RoleId == roleId);
                    if (role != null)
                    {
                        // Skip the default member role (usually the last one or named "Member")
                        if (role.Name?.Equals("Member", StringComparison.OrdinalIgnoreCase) == true)
                            continue;
                            
                        memberRoles.Add(new GroupRoleDisplay { RoleId = role.RoleId, Name = role.Name ?? "Unknown" });
                    }
                }

                if (memberRoles.Count > 0)
                {
                    MembersWithRoles.Add(new MemberWithRoles
                    {
                        UserId = member.UserId ?? string.Empty,
                        DisplayName = member.DisplayName ?? "Unknown",
                        Roles = memberRoles
                    });
                    MembersWithRoles.Last().PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(MemberWithRoles.IsSelected))
                        {
                            UpdateSelectionStats();
                        }
                    };
                    totalAssignments += memberRoles.Count;
                }
            }

            TotalMembersWithRoles = MembersWithRoles.Count;
            TotalRoleAssignments = totalAssignments;
            UpdateSelectionStats();
            Status = MembersWithRoles.Count == 0 
                ? "No members with special roles found." 
                : $"Found {MembersWithRoles.Count} members with {totalAssignments} role assignments.";
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ShowConfirm()
    {
        if (MembersWithRoles.Count == 0)
        {
            Status = "No members with roles to remove. Load members first.";
            return;
        }
        
        ShowConfirmPanel = true;
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        ShowConfirmPanel = false;
    }

    [RelayCommand]
    private async Task ExecuteKillSwitchAsync()
    {
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            Status = "Set a Group ID first.";
            return;
        }

        var selectedMembers = SelectedMembers.ToList();
        if (selectedMembers.Count == 0)
        {
            Status = "No members selected.";
            return;
        }

        var selectedRoleIds = RoleSelections.Where(r => r.IsSelected).Select(r => r.RoleId).ToHashSet();
        var hasRoleFilter = selectedRoleIds.Count > 0;

        ShowConfirmPanel = false;
        IsRemoving = true;
        IsBusy = true;

        // Generate a unique snapshot ID
        var snapshotId = $"snapshot_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}".Substring(0, 50);
        
        try
        {
            await Task.Run(() => RecoveryService.Current.Run(beforeRemoval: true));
            if (_mainViewModel.GroupId != groupId || !_apiService.IsLoggedIn || _apiService.CurrentGroupId != groupId)
            {
                Status = "Group or login changed. No roles removed.";
                return;
            }
            // First, save all current role assignments to the database
            Status = "Creating role snapshot...";
            using (var db = _openDatabase())
            {
                foreach (var member in selectedMembers)
                {
                    foreach (var role in member.Roles)
                    {
                        db.RoleSnapshots.Add(new RoleSnapshotEntity
                        {
                            SnapshotId = snapshotId,
                            GroupId = groupId,
                            UserId = member.UserId,
                            DisplayName = member.DisplayName,
                            RoleId = role.RoleId,
                            RoleName = role.Name ?? "Unknown",
                            CreatedAt = DateTime.UtcNow,
                            IsRestored = false
                        });
                    }
                }
                await db.SaveChangesAsync();
            }
            
            Status = "Snapshot saved. Removing roles...";
            
            // Now remove all roles
            int totalRoles = selectedMembers.Sum(m => hasRoleFilter
                ? m.Roles.Count(r => selectedRoleIds.Contains(r.RoleId))
                : m.Roles.Count);
            ProgressTotal = totalRoles;
            ProgressCurrent = 0;
            
            int successCount = 0;
            int failCount = 0;
            
            foreach (var member in selectedMembers)
            {
                var rolesToRemove = hasRoleFilter
                    ? member.Roles.Where(r => selectedRoleIds.Contains(r.RoleId)).ToList()
                    : member.Roles.ToList();

                foreach (var role in rolesToRemove)
                {
                    ProgressText = $"Removing {role.Name} from {member.DisplayName}...";
                    
                    var success = await _apiService.RemoveGroupRoleAsync(groupId, member.UserId, role.RoleId);
                    
                    if (success)
                    {
                        successCount++;
                        member.Roles.Remove(role);
                    }
                    else
                    {
                        failCount++;
                    }
                    
                    ProgressCurrent++;
                    Status = $"Progress: {ProgressCurrent}/{ProgressTotal} ({successCount} success, {failCount} failed)";
                    
                    // Small delay to avoid rate limiting
                    await Task.Delay(100);
                }
            }

            // Remove members with no more roles from the list
            var emptyMembers = MembersWithRoles.Where(m => m.Roles.Count == 0).ToList();
            foreach (var member in emptyMembers)
            {
                MembersWithRoles.Remove(member);
            }

            TotalMembersWithRoles = MembersWithRoles.Count;
            TotalRoleAssignments = MembersWithRoles.Sum(m => m.Roles.Count);
            UpdateSelectionStats();
            
            Status = $"Kill Switch complete! Removed {successCount} roles. {failCount} failed. Snapshot saved for restoration.";
            ProgressText = string.Empty;
            
            // Refresh snapshots list
            ResetRestore();
            await LoadSnapshotsAsync();
        }
        catch (Exception ex)
        {
            Status = $"Error during kill switch: {ex.Message}";
        }
        finally
        {
            IsRemoving = false;
            IsBusy = false;
            ProgressCurrent = 0;
            ProgressTotal = 0;
        }
    }

    [RelayCommand]
    private void SelectAllRoles()
    {
        foreach (var role in RoleSelections)
        {
            role.IsSelected = true;
        }
        UpdateSelectionStats();
    }

    [RelayCommand]
    private void DeselectAllRoles()
    {
        foreach (var role in RoleSelections)
        {
            role.IsSelected = false;
        }
        UpdateSelectionStats();
    }

    private void UpdateSelectionStats()
    {
        SelectedMembersCount = MembersWithRoles.Count(m => m.IsSelected);

        var selectedRoleIds = RoleSelections.Where(r => r.IsSelected).Select(r => r.RoleId).ToHashSet();
        SelectedRolesCount = selectedRoleIds.Count;

        var hasRoleFilter = selectedRoleIds.Count > 0;
        SelectedRoleAssignmentsToRemove = MembersWithRoles
            .Where(m => m.IsSelected)
            .Sum(m => hasRoleFilter
                ? m.Roles.Count(r => selectedRoleIds.Contains(r.RoleId))
                : m.Roles.Count);
    }

    [RelayCommand]
    private void SelectAllMembers()
    {
        foreach (var member in MembersWithRoles)
        {
            member.IsSelected = true;
        }
        UpdateSelectionStats();
    }

    [RelayCommand]
    private void DeselectAllMembers()
    {
        foreach (var member in MembersWithRoles)
        {
            member.IsSelected = false;
        }
        UpdateSelectionStats();
    }
}
