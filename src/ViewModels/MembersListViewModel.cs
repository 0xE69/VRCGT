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
    [ObservableProperty] private List<GroupRoleDisplay> _roleFilters = [new() { RoleId = "(All)", Name = "All roles" }];
    [ObservableProperty] private string _selectedRole = "(All)";
    
    // Member editing panel
    [ObservableProperty] private bool _showMemberPanel;
    [ObservableProperty] private bool _isLoadingMember;
    [ObservableProperty] private GroupMember? _selectedMember;
    [ObservableProperty] private ObservableCollection<GroupRoleDisplay> _groupRoles = new();
    [ObservableProperty] private ObservableCollection<GroupRoleDisplay> _memberRoles = new();
    [ObservableProperty] private GroupRoleDisplay? _selectedRoleToAssign;

    public MembersListViewModel(IVRChatApiService api, MainViewModel main, ICacheService cache)
    {
        _apiService = api;
        _mainViewModel = main;
        _cacheService = cache;
    }

    public IEnumerable<GroupMember> FilteredMembers => Members.Where(m =>
        (string.IsNullOrWhiteSpace(Filter) ||
            (m.DisplayName ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
            (m.UserId ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase)) &&
        (SelectedRole == "(All)" || m.RoleIds?.Contains(SelectedRole) == true));

    private MemberRoleDirectory _directory = new([]);
    private bool _liveRoles;
    private static GroupRoleDisplay Role(MemberRoleDirectory directory, string id) =>
        new() { RoleId = id, Name = directory.Name(id), CanEdit = directory.IsKnown(id) };
    private string? _loadedGroup;
    private int _loadVersion;

    internal Func<string,string,string[],string,bool> ReviewRemoval { get; set; } = Views.ActionReview.Confirm;
    internal RoleChangeJournal Journal { get; set; } = new(() => new VRCGroupTools.Data.AppDbContext());
    public void ResetGroup()
    {
        _loadVersion++;
        _loadedGroup = null;
        _directory = new([]);
        _liveRoles = false;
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
                Status = $"Refreshed {rows.Count:N0} members and saved them locally.";
            }
            else Status = rows == null ? "No saved roster. Choose Refresh." : $"Loaded {rows.Count:N0} members from SQLite.";
            if (rows == null) return;
            var cached = await MemberRoleDirectory.ReadCacheAsync(_cacheService, group);
            if (version != _loadVersion) return;
            var names = new MemberRoleDirectory(cached);
            var needRoles = refresh || (fetchIfMissing &&
                rows.Any(m => MemberRoleDirectory.Assigned(m.RoleIds).Any(id => !names.IsKnown(id))));
            var fresh = needRoles ? await MemberRoleDirectory.FetchAsync(_apiService, _cacheService, group) : [];
            if (version != _loadVersion || group != _mainViewModel.GroupId) return;
            _liveRoles = fresh.Count > 0;
            _directory = _liveRoles ? new MemberRoleDirectory(fresh) : names;
            if (needRoles && !_liveRoles && cached.Count > 0) Status += " Showing saved role names.";
            CloseMemberPanel();
            var pending = await Journal.PendingAsync(group);
            if (version != _loadVersion || group != _mainViewModel.GroupId) return;
            foreach (var row in rows.Where(r => pending.Contains(r.UserId))) row.RoleOutcome = "Unconfirmed · Verify roles";
            if (pending.Count > 0) Status += $"  {pending.Count} members need role verification.";
            ReplaceMembers(rows);
            if (RoleFilters.Any(role => !role.CanEdit))
                Status += " Some role names are unavailable. Choose Refresh to retry.";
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
        var selected = SelectedRole;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in rows)
        {
            member.RoleSummary = _directory.Summary(member.RoleIds);
            ids.UnionWith(MemberRoleDirectory.Assigned(member.RoleIds));
        }
        Members = new(rows);
        RoleFilters = [new() { RoleId = "(All)", Name = "All roles" },
            .. ids.Select(id => Role(_directory, id)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
        SelectedRole = ids.Contains(selected) ? selected : "(All)";
        OnPropertyChanged(nameof(SelectedRole));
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
            await ShowMemberAsync(knownMember ?? new GroupMember { UserId = userId, DisplayName = user.DisplayName });
            Status = $"Resolved {user.DisplayName} ({userId}) for {groupId}. Membership not established; ban does not require membership.";
        }
        catch (ArgumentException ex) { Status = ex.Message; }
        catch (Exception ex) { Status = $"User lookup API error (not not-found): {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task SelectMemberAsync(GroupMember? member) =>
        member == null || IsBusy ? Task.CompletedTask : ShowMemberAsync(member);

    private async Task ShowMemberAsync(GroupMember member)
    {
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        var version = _loadVersion;
        SelectedMember = member;
        ShowMemberPanel = true;
        SelectedRoleToAssign = null;
        GroupRoles.Clear();
        MemberRoles.Clear();
        IsLoadingMember = true;
        try
        {
            if (!_liveRoles)
            {
                var roles = await MemberRoleDirectory.FetchAsync(_apiService, _cacheService, groupId);
                if (version != _loadVersion || groupId != _mainViewModel.GroupId || SelectedMember != member) return;
                if (roles.Count > 0)
                {
                    _liveRoles = true;
                    _directory = new(roles);
                    ReplaceMembers(Members.ToList());
                }
                else Status = "Live roles unavailable. Showing saved information. Role changes are disabled.";
            }
            if (_liveRoles)
                GroupRoles = new(_directory.Ids.Select(id => Role(_directory, id)).OrderBy(r => r.Name));
            MemberRoles = new(MemberRoleDirectory.Assigned(member.RoleIds)
                .Select(id => new GroupRoleDisplay { RoleId = id, Name = _directory.Name(id), CanEdit = _liveRoles && _directory.IsKnown(id) }));
        }
        finally
        {
            if (SelectedMember == member) IsLoadingMember = false;
        }
    }

    [RelayCommand]
    private async Task VerifyRolesAsync()
    {
        var group = _mainViewModel.GroupId;
        if (IsBusy || SelectedMember is not { } target || string.IsNullOrWhiteSpace(group)) return;
        var version = _loadVersion;
        var session = _apiService.InvitationSession;
        bool Current() => group == _mainViewModel.GroupId && session == _apiService.InvitationSession && SelectedMember == target;
        IsBusy = true;
        try
        {
            var roles = await Journal.VerifyAsync(_apiService, group, target.UserId, Current);
            if (!Current()) return;
            if (roles == null) { Status = "Roles could not be verified. Pending changes remain blocked."; return; }
            target.RoleIds = roles;
            target.RoleOutcome = "Verified";
            MemberRoles = new(roles.Select(id => new GroupRoleDisplay { RoleId = id, Name = _directory.Name(id),
                CanEdit = _liveRoles && _directory.IsKnown(id) }));
            ReplaceMembers(Members.ToList());
            Status = "Live roles verified. No changes were sent.";
            var cached = await _cacheService.LoadAsync<List<GroupMember>>($"group_members_{group}");
            if (Current() && cached?.FirstOrDefault(m => m.UserId == target.UserId) is { } saved)
            {
                saved.RoleIds = roles;
                saved.RoleOutcome = "";
                await _cacheService.SaveAsync($"group_members_{group}", cached);
            }
        }
        catch { if (Current()) Status = "Could not complete role verification or update local storage. Verify again."; }
        finally { if (version == _loadVersion) IsBusy = false; }
    }

    [RelayCommand]
    private void CloseMemberPanel()
    {
        ShowMemberPanel = false;
        IsLoadingMember = false;
        GroupRoles.Clear();
        SelectedMember = null;
        SelectedRoleToAssign = null;
        MemberRoles.Clear();
    }

    [RelayCommand]
    private async Task AssignRoleAsync()
    {
        if (IsBusy || !_liveRoles || SelectedMember == null || SelectedRoleToAssign == null || !GroupRoles.Contains(SelectedRoleToAssign)) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        IsBusy = true;
        var target = SelectedMember;
        var role = SelectedRoleToAssign;
        Status = $"Assigning role {role.Name}...";
        try
        {
            var session = _apiService.InvitationSession;
            bool Valid() => _mainViewModel.GroupId == groupId && SelectedMember == target &&
                _apiService.InvitationSession == session && Members.Contains(target);
            var success = await Journal.ChangeAsync(_apiService, groupId, target.UserId, role.RoleId, true, Valid);
            if (!Valid()) return;
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId, role.RoleId, true);
                if (groupId != _mainViewModel.GroupId) return;
                target.RoleIds ??= new();
                if (!target.RoleIds.Contains(role.RoleId)) target.RoleIds.Add(role.RoleId);
                if (SelectedMember == target && !MemberRoles.Any(r => r.RoleId == role.RoleId)) MemberRoles.Add(role);
                target.RoleOutcome = $"{role.Name} · assigned";
                ReplaceMembers(Members.ToList());
                Status = $"Role {role.Name} assigned.{cacheStatus}";
            }
            else
            {
                target.RoleOutcome = $"{role.Name} · unconfirmed";
                ReplaceMembers(Members.ToList());
                Status = $"{target.DisplayName} · {role.Name} · Change unconfirmed. Choose Verify roles before retrying.";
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
        if (IsBusy || SelectedMember == null || role is not { CanEdit: true } || !MemberRoles.Contains(role)) return;
        
        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId)) return;
        
        IsBusy = true;
        var target = SelectedMember;
        Status = $"Removing role {role.Name}...";
        
        try
        {
            var session = _apiService.InvitationSession;
            bool Valid() => _mainViewModel.GroupId == groupId && SelectedMember == target &&
                _apiService.InvitationSession == session && Members.Contains(target);
            if (!Valid() || !ReviewRemoval("Remove role", groupId, [$"{target.DisplayName} · {target.UserId}"],
                $"Remove {role.Name} ({role.RoleId}) from this member?") || !Valid()) return;
            var success = await Journal.ChangeAsync(_apiService, groupId, target.UserId, role.RoleId, false, Valid);
            if (!Valid()) return;
            if (success)
            {
                var cacheStatus = await SaveMemberChangeAsync(groupId, target.UserId, role.RoleId);
                if (groupId != _mainViewModel.GroupId) return;
                if (SelectedMember == target) MemberRoles.Remove(role);
                target.RoleIds?.Remove(role.RoleId);
                target.RoleOutcome = $"{role.Name} · removed";
                ReplaceMembers(Members.ToList());
                Status = $"Role {role.Name} removed.{cacheStatus}";
            }
            else
            {
                target.RoleOutcome = $"{role.Name} · unconfirmed";
                ReplaceMembers(Members.ToList());
                Status = $"{target.DisplayName} · {role.Name} · Change unconfirmed. Choose Verify roles before retrying.";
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
            var vm = new UserProfileViewModel(SelectedMember.UserId, _apiService,
                Members.Contains(SelectedMember) ? new ProfileMembership(_mainViewModel.SelectedGroup?.GroupName ?? "Group", SelectedMember.JoinedAt,
                    MemberRoles.Select(role => role.Name).ToList(), SelectedMember.DisplayName) : null);
            var window = new VRCGroupTools.Views.UserProfileWindow(vm);
            window.Show();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Failed to open profile: {ex.Message}");
        }
    }
}
