using System;
using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;
using VRCGroupTools.Helpers;
using VRCGroupTools.Models;
using Microsoft.Extensions.DependencyInjection;

namespace VRCGroupTools.ViewModels;

public partial class UserSearchViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly MainViewModel _mainViewModel;
    private readonly IModerationService _moderationService;
    private readonly IDiscordWebhookService _discordService;

    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private bool _hasSearched;  // True once user has performed at least one search

    [ObservableProperty]
    private bool _isLoadingUser;

    [ObservableProperty]
    private string _statusMessage = "Enter a username or User ID to search";

    [ObservableProperty]
    private ObservableCollection<UserSearchResultDisplay> _searchResults = new();

    [ObservableProperty]
    private UserSearchResultDisplay? _selectedUser;

    [ObservableProperty]
    private UserProfileDisplay? _selectedUserProfile;

    [ObservableProperty]
    private ObservableCollection<GroupRoleDisplay> _groupRoles = new();

    [ObservableProperty]
    private ObservableCollection<GroupRoleDisplay> _userRoles = new();

    [ObservableProperty]
    private GroupRoleDisplay? _selectedRoleToAssign;

    [ObservableProperty]
    private bool _showUserPanel;

    [ObservableProperty]
    private bool _isGroupMember;

    [ObservableProperty]
    private string? _memberJoinedAt;

    public UserSearchViewModel(IVRChatApiService apiService, MainViewModel mainViewModel)
    {
        ArgumentNullException.ThrowIfNull(apiService);
        ArgumentNullException.ThrowIfNull(mainViewModel);
        _apiService = apiService;
        _mainViewModel = mainViewModel;
        _moderationService = (App.Services.GetService(typeof(IModerationService)) as IModerationService)!;
        _discordService = (App.Services.GetService(typeof(IDiscordWebhookService)) as IDiscordWebhookService)!;
        Console.WriteLine("[USER-SEARCH] ViewModel initialized");
        Console.WriteLine($"[USER-SEARCH] API Service received: {apiService != null}");
        Console.WriteLine($"[USER-SEARCH] MainViewModel received: {mainViewModel != null}");
        Console.WriteLine($"[USER-SEARCH] Initial state: IsSearching={_isSearching}, HasSearched={_hasSearched}");
    }

    partial void OnSelectedUserChanged(UserSearchResultDisplay? value)
    {
        if (value != null)
        {
            _ = LoadUserProfileAsync(value.UserId);
        }
        else
        {
            ClearProfile();
        }
    }

    private int _searchVersion;

    [RelayCommand]

    private async Task SearchAsync()
    {
        var version = ++_searchVersion;
        var scope = GroupSession.Capture(_apiService,_mainViewModel.GroupId);
        bool Active() => version == _searchVersion && scope.Matches(_apiService);
        try
        {
            Console.WriteLine($"[USER-SEARCH] ========== SEARCH STARTED ==========");
            Console.WriteLine($"[USER-SEARCH] Query: '{SearchQuery}'");
            Console.WriteLine($"[USER-SEARCH] API Service null? {_apiService == null}");
            
            if (string.IsNullOrWhiteSpace(SearchQuery))
            {
                Console.WriteLine("[USER-SEARCH] Empty query - aborting");
                StatusMessage = "Please enter a username or User ID to search";
                return;
            }

            IsSearching = true;
            HasSearched = true;
            Console.WriteLine($"[USER-SEARCH] IsSearching={IsSearching}, HasSearched={HasSearched}");
            SearchResults.Clear();
            var directUserId = ModerationUserSearch.UserId(SearchQuery);
            var queryTrimmed = directUserId ?? SearchQuery.Trim();
            Console.WriteLine($"[USER-SEARCH] Trimmed query: '{queryTrimmed}'");

            // Check if it's a User ID (starts with "usr_")
            if (directUserId != null)
            {
                StatusMessage = $"Looking up User ID: {queryTrimmed}...";
                Console.WriteLine($"[USER-SEARCH] Mode: Direct User ID lookup");
                Console.WriteLine($"[USER-SEARCH] Calling API: GetUserAsync({queryTrimmed})");
                
                // Direct user lookup
                var user = await _apiService!.LookupUserByIdAsync(queryTrimmed);
                if (!Active()) return;
                Console.WriteLine($"[USER-SEARCH] API Response: {(user != null ? $"Found '{user.DisplayName}'" : "User not found")}");
                
                if (user != null)
                {
                    SearchResults.Add(new UserSearchResultDisplay
                    {
                        UserId = user.UserId,
                        DisplayName = user.DisplayName,
                        ProfilePicUrl = user.ProfilePicUrl,
                        StatusDescription = user.Bio?.Length > 50 ? user.Bio.Substring(0, 50) + "..." : user.Bio
                    });
                    StatusMessage = $"✓ Found user: {user.DisplayName}";
                }
                else
                {
                    StatusMessage = $"✗ User not found: {queryTrimmed}";
                }
            }
            else
            {
                StatusMessage = $"Searching for \"{queryTrimmed}\"...";
                Console.WriteLine($"[USER-SEARCH] Mode: Name/username search");
                Console.WriteLine($"[USER-SEARCH] Calling API: SearchUsersAsync({queryTrimmed})");
                
                // Search by name
                var results = await _apiService!.SearchUsersAsync(queryTrimmed);
                if (!Active()) return;
                Console.WriteLine($"[USER-SEARCH] API Response: {results.Count} users found");
                foreach (var r in results.Take(5))
                {
                    Console.WriteLine($"[USER-SEARCH]   - {r.DisplayName} ({r.UserId})");
                }
                if (results.Count > 5) Console.WriteLine($"[USER-SEARCH]   ... and {results.Count - 5} more");
                
                foreach (var result in results)
                {
                    SearchResults.Add(new UserSearchResultDisplay
                    {
                        UserId = result.UserId,
                        DisplayName = result.DisplayName,
                        ProfilePicUrl = result.ProfilePicUrl,
                        StatusDescription = result.StatusDescription
                    });
                }
                
                if (SearchResults.Count > 0)
                {
                    StatusMessage = $"✓ Found {SearchResults.Count} user{(SearchResults.Count == 1 ? "" : "s")} matching \"{queryTrimmed}\"";
                }
                else
                {
                    StatusMessage = $"✗ No users found matching \"{queryTrimmed}\"";
                }
            }
        }
        catch (Exception ex)
        {
            if (!Active()) return;
            StatusMessage = $"✗ Search error: {ex.Message}";
            Console.WriteLine($"[USER-SEARCH] ERROR: {ex.Message}");
            Console.WriteLine($"[USER-SEARCH] Stack: {ex.StackTrace}");
        }
        finally
        {
            if (version == _searchVersion) IsSearching = false;
            Console.WriteLine($"[USER-SEARCH] ========== SEARCH COMPLETE ==========");
            Console.WriteLine($"[USER-SEARCH] Results count: {SearchResults.Count}");
            Console.WriteLine($"[USER-SEARCH] Status: {StatusMessage}");
            Console.WriteLine($"[USER-SEARCH] IsSearching={IsSearching}, HasSearched={HasSearched}");
        }
    }

    private int _generation;
    private GroupSession _scope;
    internal RoleChangeJournal Journal { get; set; } = new(() => new());
    internal ICacheService? RosterCache { get; set; }

    private void ClearProfile()
    {
        _generation++;
        _scope = default;
        SelectedUserProfile = null;
        SelectedRoleToAssign = null;
        GroupRoles.Clear();
        UserRoles.Clear();
        MemberJoinedAt = "";
        IsGroupMember = ShowUserPanel = IsLoadingUser = false;
    }

    internal void ResetGroup()
    {
        _searchVersion++;
        IsSearching = false;
        ClearProfile();
        SelectedUser = null;
        SearchResults.Clear();
        HasSearched = false;
        StatusMessage = "Select a user in the current group.";
    }

    private bool ProfileCurrent(int version) => version == _generation && _scope.Group == _mainViewModel.GroupId && _scope.Matches(_apiService);

    private async Task LoadUserProfileAsync(string userId)
    {
        ClearProfile();
        var version = _generation;
        var group = _mainViewModel.GroupId;
        _scope = GroupSession.Capture(_apiService,group);
        IsLoadingUser = ShowUserPanel = true;
        try
        {
            var user = await _apiService.GetUserAsync(userId);
            if (!ProfileCurrent(version)) return;
            if (user == null || user.UserId != userId) { StatusMessage = "Could not verify this profile."; return; }
            SelectedUserProfile = new UserProfileDisplay
            {
                UserId=userId, DisplayName=user.DisplayName, Bio=user.Bio ?? "No bio",
                ProfilePicUrl=user.ProfilePicUrl, IsAgeVerified=user.IsAgeVerified, Tags=user.Tags
            };
            if (string.IsNullOrWhiteSpace(group)) return;
            var member = await _apiService.GetGroupMemberAsync(group,userId);
            if (!ProfileCurrent(version)) return;
            if (member is not { IsVerifiedMember:true, HasVerifiedRoles:true } || member.UserId != userId ||
                member.RoleIds == null || member.RoleIds.Any(id=>!VrcId.Is(id,"grol")))
            { StatusMessage = "Membership or roles unverified. Role changes unavailable."; return; }
            var roles = await _apiService.GetGroupRolesAsync(group);
            if (!ProfileCurrent(version)) return;
            GroupRoles = new(roles.Where(r=>VrcId.Is(r.RoleId,"grol")).Select(r=>new GroupRoleDisplay
            { RoleId=r.RoleId, Name=r.Name, Description=r.Description, Permissions=r.Permissions }));
            UserRoles = new(GroupRoles.Where(r=>member.RoleIds.Contains(r.RoleId)));
            MemberJoinedAt = member.JoinedAt;
            IsGroupMember = true;
            StatusMessage = $"Verified membership · {user.DisplayName}";
        }
        catch { if (ProfileCurrent(version)) StatusMessage = "Profile check failed. Select the user again."; }
        finally { if (version == _generation) IsLoadingUser = false; }
    }

    [RelayCommand]
    private Task AssignRoleAsync() => ChangeRoleAsync(SelectedRoleToAssign, true);

    [RelayCommand]
    private Task RemoveRoleAsync(GroupRoleDisplay role) => ChangeRoleAsync(role, false);

    private async Task ChangeRoleAsync(GroupRoleDisplay? role, bool add)
    {
        var version = _generation;
        var person = SelectedUserProfile;
        var group = _scope.Group;
        if (IsLoadingUser || person == null || role == null || string.IsNullOrEmpty(group)) return;
        var user = person.UserId;
        var id = role.RoleId;
        bool Valid() => ProfileCurrent(version) && SelectedUserProfile == person && person.UserId == user &&
            IsGroupMember && role.RoleId == id && GroupRoles.Contains(role) &&
            (add ? SelectedRoleToAssign == role && !UserRoles.Any(r=>r.RoleId==id) : UserRoles.Contains(role));
        if (!Valid()) { StatusMessage = "Check the current member and role before continuing."; return; }
        IsLoadingUser = true;
        try
        {
            var ok = await Journal.ChangeAsync(_apiService,group,user,id,add,Valid,
                RosterCache ?? App.Services.GetRequiredService<ICacheService>());
            if (!Valid()) return;
            if (!ok) { StatusMessage = "Unconfirmed. Use Members → Verify roles."; return; }
            if (add) UserRoles.Add(role); else UserRoles.Remove(role);
            StatusMessage = $"{(add ? "Assigned" : "Removed")} {role.Name} · {person.DisplayName}";
        }
        catch { if (ProfileCurrent(version)) StatusMessage = "Check Members → Verify roles before retrying."; }
        finally { if (version == _generation) IsLoadingUser = false; }
    }

    [RelayCommand]
    private async Task KickUserAsync()
    {
        if (SelectedUserProfile == null || !ProfileCurrent(_generation)) return;

        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            StatusMessage = "Please set a Group ID in the sidebar first";
            return;
        }

        IsLoadingUser = true;
        try
        {
            // Show moderation dialog to get reason and description
            var target = SelectedUserProfile;
            var session = _apiService.InvitationSession;
            var actor = _apiService.CurrentUserId;
            bool Current() => _mainViewModel.GroupId == groupId && SelectedUserProfile == target &&
                _apiService.CurrentUserId == actor && session == _apiService.InvitationSession;
            var request = await ModerationDialogHelper.ShowModerationDialogAsync(
                "kick",
                groupId,
                SelectedUserProfile.UserId,
                SelectedUserProfile.DisplayName);

            if (request == null || request.TargetUserId != target.UserId || !Current())
            {
                StatusMessage = "Kick cancelled";
                return;
            }

            StatusMessage = $"Kicking {SelectedUserProfile.DisplayName}...";
            var success = await ModerationDialogHelper.ExecuteModerationActionAsync(
                groupId,
                request,
                _apiService,
                _moderationService, Current);
            if (!Current()) return;

            if (success)
            {
                StatusMessage = $"Kicked {SelectedUserProfile.DisplayName} from the group";
                IsGroupMember = false;
                UserRoles.Clear();
            }
            else
            {
                StatusMessage = "Failed to kick user";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoadingUser = false;
        }
    }

    [RelayCommand]
    private async Task BanUserAsync()
    {
        if (SelectedUserProfile == null || !ProfileCurrent(_generation)) return;

        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            StatusMessage = "Please set a Group ID in the sidebar first";
            return;
        }

        IsLoadingUser = true;
        try
        {
            // Show moderation dialog to get reason, duration, and description
            var target = SelectedUserProfile;
            var session = _apiService.InvitationSession;
            var actor = _apiService.CurrentUserId;
            bool Current() => _mainViewModel.GroupId == groupId && SelectedUserProfile == target &&
                _apiService.CurrentUserId == actor && session == _apiService.InvitationSession;
            var request = await ModerationDialogHelper.ShowModerationDialogAsync(
                "ban",
                groupId,
                SelectedUserProfile.UserId,
                SelectedUserProfile.DisplayName);

            if (request == null || request.TargetUserId != target.UserId || !Current())
            {
                StatusMessage = "Ban cancelled";
                return;
            }

            StatusMessage = $"Banning {SelectedUserProfile.DisplayName}...";
            var success = await ModerationDialogHelper.ExecuteModerationActionAsync(
                groupId,
                request,
                _apiService,
                _moderationService, Current);
            if (!Current()) return;

            if (success)
            {
                StatusMessage = $"Banned {SelectedUserProfile.DisplayName} from the group";
                IsGroupMember = false;
                UserRoles.Clear();
            }
            else
            {
                StatusMessage = "Failed to ban user";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoadingUser = false;
        }
    }

    [RelayCommand]
    private async Task InviteUserAsync()
    {
        if (SelectedUserProfile == null)
        {
            StatusMessage = "Select a user first";
            return;
        }

        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            StatusMessage = "Set a Group ID in the sidebar first";
            return;
        }

        var generation = _generation;
        var recipient = SelectedUserProfile.UserId;
        bool ActiveRecipient() => ProfileCurrent(generation) && SelectedUserProfile?.UserId == recipient;
        if (!ActiveRecipient()) return;
        if (!GroupInvitePresentation.Confirm(groupId, new[] { $"{SelectedUserProfile.DisplayName} ({recipient})" })) { StatusMessage = "Cancelled"; return; }
        IsLoadingUser = true;
        try
        {
            var outcome = await _apiService.SendTrackedAsync(groupId, recipient, ActiveRecipient);
            if (ActiveRecipient()) StatusMessage = outcome.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoadingUser = false;
        }
    }

    [RelayCommand]
    private async Task WarnUserAsync()
    {
        if (SelectedUserProfile == null || !ProfileCurrent(_generation)) return;

        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            StatusMessage = "Please set a Group ID in the sidebar first";
            return;
        }

        IsLoadingUser = true;
        try
        {
            // Show moderation dialog to get reason and description
            var target = SelectedUserProfile;
            var session = _apiService.InvitationSession;
            var actor = _apiService.CurrentUserId;
            bool Current() => _mainViewModel.GroupId == groupId && SelectedUserProfile == target &&
                _apiService.CurrentUserId == actor && session == _apiService.InvitationSession;
            var request = await ModerationDialogHelper.ShowModerationDialogAsync(
                "warning",
                groupId,
                SelectedUserProfile.UserId,
                SelectedUserProfile.DisplayName);

            if (request == null || request.TargetUserId != target.UserId || !Current())
            {
                StatusMessage = "Warning cancelled";
                return;
            }

            StatusMessage = $"Issuing warning to {SelectedUserProfile.DisplayName}...";
            var success = await ModerationDialogHelper.ExecuteModerationActionAsync(
                groupId,
                request,
                _apiService,
                _moderationService, Current);
            if (!Current()) return;

            if (success)
            {
                StatusMessage = $"Warning issued to {SelectedUserProfile.DisplayName}";
            }
            else
            {
                StatusMessage = "Failed to issue warning";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoadingUser = false;
        }
    }

    [RelayCommand]
    private void CloseUserPanel()
    {
        ShowUserPanel = false;
        SelectedUser = null;
        SelectedUserProfile = null;
    }
}

public class UserSearchResultDisplay
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? ProfilePicUrl { get; set; }
    public string? StatusDescription { get; set; }
}

public class UserProfileDisplay
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Bio { get; set; } = "";
    public string? ProfilePicUrl { get; set; }
    public bool IsAgeVerified { get; set; }
    public List<string> Tags { get; set; } = new();
}

public class GroupRoleDisplay
{
    public bool CanEdit { get; set; } = true;
    public string RoleId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public List<string> Permissions { get; set; } = new();
}
