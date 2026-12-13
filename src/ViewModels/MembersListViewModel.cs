using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class MembersListViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly MainViewModel _mainViewModel;
    private readonly ICacheService _cacheService;

    [ObservableProperty] private ObservableCollection<GroupMember> _members = new();
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _filter = string.Empty;
    [ObservableProperty] private ObservableCollection<string> _roleFilters = new();
    [ObservableProperty] private string _selectedRole = "(All)";
    
    // Member editing panel
    [ObservableProperty] private bool _showMemberPanel;
    [ObservableProperty] private bool _isLoadingMember;
    [ObservableProperty] private GroupMember? _selectedMember;
    [ObservableProperty] private ObservableCollection<GroupRoleDisplay> _groupRoles = new();
    [ObservableProperty] private ObservableCollection<GroupRoleDisplay> _memberRoles = new();
    [ObservableProperty] private GroupRoleDisplay? _selectedRoleToAssign;

    public MembersListViewModel()
    {
        _apiService = App.Services.GetRequiredService<IVRChatApiService>();
        _mainViewModel = App.Services.GetRequiredService<MainViewModel>();
        _cacheService = App.Services.GetRequiredService<ICacheService>();
    }

    public IEnumerable<GroupMember> FilteredMembers => Members.Where(m =>
        (string.IsNullOrWhiteSpace(Filter) ||
            (m.DisplayName ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
            (m.UserId ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase)) &&
        (SelectedRole == "(All)" || m.RoleIds?.Contains(SelectedRole) == true));

    private List<GroupRole>? _rolesForCurrentGroup;
    private string? _loadedGroup;
    private int _loadVersion;

    public void ResetGroup()
    {
        _loadVersion++;
        _loadedGroup = null;
        _rolesForCurrentGroup = null;
        CloseMemberPanel();
        Filter = "";
        SelectedRole = "(All)";
        Status = "";
        IsBusy = false;
        ReplaceMembers(new());
    }

    public Task EnsureRosterAsync(string groupId) =>
        _loadedGroup == groupId || IsBusy ? Task.CompletedTask : LoadRosterAsync(false, true);

    [RelayCommand]
    private Task LoadFromCacheAsync() => LoadRosterAsync(false, false);

    [RelayCommand]
    private Task RefreshAsync() => LoadRosterAsync(true, false);

    private async Task LoadRosterAsync(bool refresh, bool fetchIfMissing)
    {
        var group = _mainViewModel.GroupId;
        if (IsBusy || string.IsNullOrWhiteSpace(group)) return;
        var version = ++_loadVersion;
        IsBusy = true;
        try
        {
            var key = $"group_members_{group}";
            var rows = refresh ? null : await _cacheService.LoadAsync<List<GroupMember>>(key);
            if (version != _loadVersion) return;
            if (rows == null && (refresh || fetchIfMissing))
            {
                Status = "Refreshing members…";
                rows = await _apiService.GetGroupMembersAsync(group, (count, _) =>
                {
                    if (version == _loadVersion) Status = $"Fetched {count:N0} members…";
                }, requireComplete: true);
                if (version != _loadVersion) return;
                await _cacheService.SaveAsync(key, rows);
                if (version != _loadVersion) return;
                _rolesForCurrentGroup = null;
                Status = $"Refreshed {rows.Count:N0} members and saved them locally.";
            }
            else Status = rows == null ? "No saved roster. Choose Refresh." : $"Loaded {rows.Count:N0} members from SQLite.";
            if (rows == null) return;
            CloseMemberPanel();
            ReplaceMembers(rows);
            _loadedGroup = group;
        }
        catch (Exception ex) { if (version == _loadVersion) Status = ex.Message; }
        finally { if (version == _loadVersion) IsBusy = false; }
    }

    private async Task<string> SaveMemberChangeAsync(string groupId, string userId, string? roleId = null, bool add = false)
    {
        try
        {
            await _cacheService.EditCachedMemberAsync(groupId, userId, roleId, add);
            return "";
        }
        catch (Exception ex)
        {
            LoggingService.Error("Members", ex, "Could not update the saved roster");
            return " The SQLite copy could not be updated. Choose Refresh to sync it.";
        }
    }

    private void ReplaceMembers(List<GroupMember> rows)
    {
        Members = new(rows);
        RoleFilters = new(new[] { "(All)" }.Concat(rows.SelectMany(m => m.RoleIds ?? new())
            .Where(role => !string.IsNullOrWhiteSpace(role)).Distinct().OrderBy(role => role)));
        if (!RoleFilters.Contains(SelectedRole)) SelectedRole = "(All)";
        OnPropertyChanged(nameof(FilteredMembers));
    }

    [RelayCommand]
    private async Task LookupUuidAsync()
    {
        if (IsBusy) return;
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) { Status = "Select a group first."; return; }
        try
        {
            var userId = ModerationUserSearch.UserId(Filter);
            if (userId == null) { Status = "Enter an exact usr_<UUID> or a bare dashed user UUID."; return; }
            IsBusy = true;
            var user = await _apiService.LookupUserByIdAsync(userId);
            if (_mainViewModel.GroupId != groupId) { Status = "Group changed; lookup cancelled."; return; }
            if (user == null) { Status = $"User not found: {Filter}"; return; }
            var knownMember = Members.FirstOrDefault(member => member.UserId == userId);
            await SelectMemberAsync(knownMember ?? new GroupMember { UserId = userId, DisplayName = user.DisplayName });
            Status = $"Resolved {user.DisplayName} ({userId}) for {groupId}. Membership not established; ban does not require membership.";
        }
        catch (ArgumentException ex) { Status = ex.Message; }
        catch (Exception ex) { Status = $"User lookup API error (not not-found): {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SelectMemberAsync(GroupMember? member)
    {
        if (member == null) return;
        
        SelectedMember = member;
        ShowMemberPanel = true;
        IsLoadingMember = true;
        MemberRoles.Clear();
        GroupRoles.Clear();
        
        try
        {
            var groupId = _mainViewModel.GroupId;
            if (string.IsNullOrWhiteSpace(groupId)) return;
            
            // Load group roles
            var roles = _rolesForCurrentGroup ?? await _apiService.GetGroupRolesAsync(groupId);
            if (groupId != _mainViewModel.GroupId || SelectedMember != member) return;
            if (roles.Count > 0) _rolesForCurrentGroup = roles;
            foreach (var role in roles)
            {
                var display = new GroupRoleDisplay { RoleId = role.RoleId, Name = role.Name };
                GroupRoles.Add(display);
                
                // Check if member has this role
                if (member.RoleIds?.Contains(role.RoleId) == true)
                {
                    MemberRoles.Add(display);
                }
            }
        }
        catch (Exception ex)
        {
            Status = $"Error loading member: {ex.Message}";
        }
        finally
        {
            IsLoadingMember = false;
        }
    }

    [RelayCommand]
    private void CloseMemberPanel()
    {
        ShowMemberPanel = false;
        SelectedMember = null;
        SelectedRoleToAssign = null;
        MemberRoles.Clear();
    }

    [RelayCommand]
    private async Task AssignRoleAsync()
    {
        if (IsBusy || SelectedMember == null || SelectedRoleToAssign == null) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        IsBusy = true;
        var target = SelectedMember;
        var role = SelectedRoleToAssign;
        Status = $"Assigning role {role.Name}...";
        try
        {
            var success = await _apiService.AssignGroupRoleAsync(groupId, target.UserId, role.RoleId);
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId, role.RoleId, true);
                if (groupId != _mainViewModel.GroupId) return;
                target.RoleIds ??= new();
                if (!target.RoleIds.Contains(role.RoleId)) target.RoleIds.Add(role.RoleId);
                if (SelectedMember == target && !MemberRoles.Any(r => r.RoleId == role.RoleId)) MemberRoles.Add(role);
                ReplaceMembers(Members.ToList());
                Status = $"Role {role.Name} assigned.{cacheStatus}";
            }
            else
            {
                Status = "Failed to assign role.";
            }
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
    private async Task RemoveRoleAsync(GroupRoleDisplay? role)
    {
        if (IsBusy || SelectedMember == null || role == null) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        IsBusy = true;
        var target = SelectedMember;
        Status = $"Removing role {role.Name}...";
        
        try
        {
            var success = await _apiService.RemoveGroupRoleAsync(groupId, SelectedMember.UserId, role.RoleId);
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId, role.RoleId);
                if (groupId != _mainViewModel.GroupId) return;
                if (SelectedMember == target) MemberRoles.Remove(role);
                target.RoleIds?.Remove(role.RoleId);
                ReplaceMembers(Members.ToList());
                Status = $"Role {role.Name} removed.{cacheStatus}";
            }
            else
            {
                Status = "Failed to remove role.";
            }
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
    private async Task KickMemberAsync()
    {
        if (SelectedMember == null) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        var target = SelectedMember;
        // Show moderation dialog
        var request = await Helpers.ModerationDialogHelper.ShowModerationDialogAsync(
            "kick",
            groupId,
            SelectedMember.UserId,
            SelectedMember.DisplayName
        );
        
        if (request == null) return; // User cancelled
        
        IsBusy = true;
        if (groupId != _mainViewModel.GroupId || target != SelectedMember) { IsBusy = false; return; }
        Status = $"Kicking {target.DisplayName}...";
        
        try
        {
            var moderationService = App.Services.GetRequiredService<IModerationService>();
            
            // Log the moderation action
            await moderationService.LogModerationActionAsync(
                groupId,
                request,
                _apiService.CurrentUserId ?? "unknown",
                _apiService.CurrentUserDisplayName ?? "Unknown"
            );
            
            // Execute the kick
            var success = await _apiService.KickGroupMemberAsync(groupId, target.UserId, request.Reason, request.Description);
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId);
                if (_mainViewModel.GroupId != groupId) return;
                ReplaceMembers(Members.Where(m => m.UserId != target.UserId).ToList());
                ShowMemberPanel = false;
                SelectedMember = null;
                Status = $"Member kicked: {request.Reason}.{cacheStatus}";
            }
            else
            {
                Status = "Failed to kick member.";
            }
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
    private async Task BanMemberAsync()
    {
        if (SelectedMember == null || IsBusy) return;
        var target = SelectedMember;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        var pinned = new GroupBanTarget(groupId, target.UserId, target.DisplayName, _apiService.CurrentUserId ?? "");
        if (!await GroupBanWorkflow.CanBanAsync(_apiService, pinned)) { Status = "Ban permission unavailable."; return; }
        if (System.Windows.MessageBox.Show($"Ban {target.DisplayName} ({target.UserId}) from {groupId}?", "Confirm group ban", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
        // Show moderation dialog
        var request = await Helpers.ModerationDialogHelper.ShowModerationDialogAsync(
            "ban",
            groupId,
            target.UserId,
            target.DisplayName
        );
        
        if (request == null) return; // User cancelled
        if (_mainViewModel.GroupId != groupId || SelectedMember != target || _apiService.CurrentUserId != pinned.ActingUserId || request.TargetUserId != target.UserId || !await GroupBanWorkflow.CanBanAsync(_apiService, pinned)) { Status = "Group/user/account/permission changed; ban not sent."; return; }
        
        IsBusy = true;
        Status = $"Banning {target.DisplayName}...";
        
        try
        {
            var moderationService = App.Services.GetRequiredService<IModerationService>();
            
            // Log the moderation action
            await moderationService.LogModerationActionAsync(
                groupId,
                request,
                _apiService.CurrentUserId ?? "unknown",
                _apiService.CurrentUserDisplayName ?? "Unknown"
            );
            
            if (_mainViewModel.GroupId != groupId || SelectedMember != target || _apiService.CurrentUserId != pinned.ActingUserId) { Status = "Context changed; ban not sent."; return; }
            // Execute the ban
            var success = await _apiService.BanGroupMemberAsync(groupId, target.UserId, request.Reason, request.Description);
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId);
                if (_mainViewModel.GroupId != groupId) return;
                ReplaceMembers(Members.Where(m => m.UserId != target.UserId).ToList());
                ShowMemberPanel = false;
                var bannedUserName = target.DisplayName;
                var bannedUserId = target.UserId;
                SelectedMember = null;
                Status = $"Member banned: {request.Reason}.{cacheStatus}";
                
                // Send Discord notification
                try
                {
                    var discordService = App.Services.GetService<IDiscordWebhookService>();
                    if (discordService != null && discordService.IsConfigured)
                    {
                        var history = await moderationService.GetInfractionHistoryAsync(groupId, bannedUserId);
                        await discordService.SendModerationActionAsync(
                            "ban",
                            bannedUserId,
                            bannedUserName,
                            _apiService.CurrentUserDisplayName ?? "Unknown",
                            request.Reason,
                            request.Description,
                            DateTime.UtcNow,
                            null,
                            history.TotalBans
                        );
                    }
                }
                catch { /* Discord notification failed, but ban was successful */ }
            }
            else
            {
                Status = "Failed to ban member.";
            }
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
    private async Task WarnMemberAsync()
    {
        if (SelectedMember == null) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        // Show moderation dialog
        var request = await Helpers.ModerationDialogHelper.ShowModerationDialogAsync(
            "warning",
            groupId,
            SelectedMember.UserId,
            SelectedMember.DisplayName
        );
        
        if (request == null) return; // User cancelled
        
        IsBusy = true;
        Status = $"Warning {SelectedMember.DisplayName}...";
        
        try
        {
            var moderationService = App.Services.GetRequiredService<IModerationService>();
            
            // Log the warning
            await moderationService.LogModerationActionAsync(
                groupId,
                request,
                _apiService.CurrentUserId ?? "unknown",
                _apiService.CurrentUserDisplayName ?? "Unknown"
            );
            
            // Send warning notification via API (this just logs locally)
            var success = await _apiService.WarnUserAsync(groupId, SelectedMember.UserId, request.Reason, request.Description);
            if (success)
            {
                Status = $"Warning issued: {request.Reason}";
                
                // Optionally send Discord notification
                try
                {
                    var discordService = App.Services.GetService<IDiscordWebhookService>();
                    if (discordService != null && discordService.IsConfigured)
                    {
                        var history = await moderationService.GetInfractionHistoryAsync(groupId, SelectedMember.UserId);
                        await discordService.SendModerationActionAsync(
                            "warning",
                            SelectedMember.UserId,
                            SelectedMember.DisplayName,
                            _apiService.CurrentUserDisplayName ?? "Unknown",
                            request.Reason,
                            request.Description,
                            DateTime.UtcNow,
                            null,
                            history.TotalWarnings
                        );
                    }
                }
                catch { /* Discord notification failed, but warning was logged */ }
            }
            else
            {
                Status = "Failed to issue warning.";
            }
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

    partial void OnFilterChanged(string value)
    {
        OnPropertyChanged(nameof(FilteredMembers));
    }

    partial void OnSelectedRoleChanged(string value)
    {
        OnPropertyChanged(nameof(FilteredMembers));
    }

    [RelayCommand]
    private void ViewFullProfile()
    {
        if (SelectedMember == null) return;
        
        try
        {
            var vm = new UserProfileViewModel(SelectedMember.UserId, _apiService);
            var window = new VRCGroupTools.Views.UserProfileWindow(vm);
            window.Show();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Failed to open profile: {ex.Message}");
        }
    }
}
