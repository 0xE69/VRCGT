using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    internal string ApiActivity => (_apiService as VRChatApiService)?.Schedule.Summary() ?? "API · No live metrics";
    private readonly ISettingsService _settingsService;
    private readonly ICacheService _cacheService;

    [ObservableProperty]
    private string _welcomeMessage = "Welcome!";

    [ObservableProperty]
    private string? _userProfilePicUrl;

    [ObservableProperty]
    private string _groupId = "";

    [ObservableProperty]
    private ObservableCollection<GroupConfiguration> _managedGroups = new();

    [ObservableProperty]
    private GroupConfiguration? _selectedGroup;

    [ObservableProperty]
    private bool _isAddingNewGroup;

    [ObservableProperty]
    private string _newGroupId = "";

    [ObservableProperty]
    private string _newGroupName = "";

    [ObservableProperty] private string _addGroupError = "";
    partial void OnNewGroupIdChanged(string value) => AddGroupError = "";

    [ObservableProperty]
    private bool _isDiscoveringGroups;

    [ObservableProperty]
    private string _currentModule = "Dashboard";

    [ObservableProperty]
    private DashboardViewModel? _dashboardVM;

    [ObservableProperty]
    private ActivityCentreViewModel? _activityCentreVM;

    [ObservableProperty]
    private BadgeScannerViewModel? _badgeScannerVM;

    [ObservableProperty]
    private UserSearchViewModel? _userSearchVM;

    [ObservableProperty]
    private AuditLogViewModel? _auditLogVM;

    [ObservableProperty]
    private DiscordSettingsViewModel? _discordSettingsVM;

    [ObservableProperty]
    private SecuritySettingsViewModel? _securitySettingsVM;

    [ObservableProperty]
    private InstanceCreatorViewModel? _instanceCreatorVM;

    [ObservableProperty]
    private CalendarEventViewModel? _calendarEventVM;

    [ObservableProperty]
    private AppSettingsViewModel? _appSettingsVM;

    [ObservableProperty]
    private GroupInfoViewModel? _groupInfoVM;

    [ObservableProperty]
    private GroupPostsViewModel? _groupPostsVM;

    [ObservableProperty]
    private InviteToGroupViewModel? _inviteToGroupVM;

    [ObservableProperty]
    private MembersListViewModel? _membersListVM;

    [ObservableProperty]
    private BansListViewModel? _bansListVM;

    [ObservableProperty]
    private MemberBackupViewModel? _memberBackupVM;

    [ObservableProperty]
    private KillSwitchViewModel? _killSwitchVM;

    [ObservableProperty]
    private InstanceInviterViewModel? _instanceInviterVM;

    [ObservableProperty]
    private InviterHubViewModel? _inviterHubVM;

    [ObservableProperty]
    private GroupJoinRequestsViewModel? _groupJoinRequestsVM;

    [ObservableProperty]
    private AutoCloserViewModel? _autoCloserVM;

    [ObservableProperty]
    private StaffActivityViewModel? _staffActivityVM;

    [ObservableProperty]
    private InstanceHistoryViewModel? _instanceHistoryVM;

    public string AppVersion => $"v{App.Version}";

    public event Action? LogoutRequested;

    public MainViewModel()
    {
        Console.WriteLine("[DEBUG] MainViewModel constructor starting...");
        _apiService = App.Services.GetRequiredService<IVRChatApiService>();
        _settingsService = App.Services.GetRequiredService<ISettingsService>();
        _cacheService = App.Services.GetRequiredService<ICacheService>();

        // Load managed groups
        foreach (var group in _settingsService.ManagedGroups)
        {
            ManagedGroups.Add(group);
        }
        
        // Set current group
        if (!string.IsNullOrEmpty(_settingsService.CurrentGroupId))
        {
            SelectedGroup = ManagedGroups.FirstOrDefault(g => g.GroupId == _settingsService.CurrentGroupId);
            GroupId = _settingsService.CurrentGroupId;
        }
        
        Console.WriteLine("[DEBUG] MainViewModel constructor completed");
    }

    private void RefreshAccountHeader()
    {
        WelcomeMessage = $"Welcome, {_apiService.CurrentUserDisplayName}!";
        UserProfilePicUrl = _apiService.CurrentUserProfilePicUrl;
    }

    public void Initialize()
    {
        Console.WriteLine("[DEBUG] MainViewModel.Initialize() starting...");
        RefreshAccountHeader();
        DashboardVM?.ChangeGroup(null);
        ActivityCentreVM?.ChangeGroup(null);
        CurrentModule = "Dashboard";
        BadgeScannerVM = App.Services.GetRequiredService<BadgeScannerViewModel>();
        UserSearchVM = App.Services.GetRequiredService<UserSearchViewModel>();
        AuditLogVM = App.Services.GetRequiredService<AuditLogViewModel>();
        DiscordSettingsVM = App.Services.GetRequiredService<DiscordSettingsViewModel>();
        SecuritySettingsVM = App.Services.GetRequiredService<SecuritySettingsViewModel>();
        CalendarEventVM = App.Services.GetRequiredService<CalendarEventViewModel>();
        InstanceCreatorVM = App.Services.GetRequiredService<InstanceCreatorViewModel>();
        GroupInfoVM = App.Services.GetRequiredService<GroupInfoViewModel>();
        DashboardVM = App.Services.GetRequiredService<DashboardViewModel>();
        GroupInfoVM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GroupInfoViewModel.Statistics)) DashboardVM.Plot();
        };
        GroupPostsVM = App.Services.GetRequiredService<GroupPostsViewModel>();
        InviteToGroupVM = App.Services.GetRequiredService<InviteToGroupViewModel>();
        MembersListVM = App.Services.GetRequiredService<MembersListViewModel>();
        BansListVM = App.Services.GetRequiredService<BansListViewModel>();
        MemberBackupVM = App.Services.GetRequiredService<MemberBackupViewModel>();
        KillSwitchVM = App.Services.GetRequiredService<KillSwitchViewModel>();
        AppSettingsVM = App.Services.GetRequiredService<AppSettingsViewModel>();
        InviterHubVM = App.Services.GetRequiredService<InviterHubViewModel>();
        InstanceInviterVM = InviterHubVM.InstanceInviterVM;
        ActivityCentreVM = App.Services.GetRequiredService<ActivityCentreViewModel>();
        GroupJoinRequestsVM = App.Services.GetRequiredService<GroupJoinRequestsViewModel>();
        AutoCloserVM = App.Services.GetRequiredService<AutoCloserViewModel>();
        StaffActivityVM?.ChangeGroup(null);
        InstanceHistoryVM?.ChangeGroup(null);
        StaffActivityVM = App.Services.GetRequiredService<StaffActivityViewModel>();
        InstanceHistoryVM = App.Services.GetRequiredService<InstanceHistoryViewModel>();
        
        // Sync group ID to badge scanner and API service
        _ = GroupInfoVM.LoadStatisticsAsync(GroupId);
        BadgeScannerVM!.GroupId = GroupId;
        _apiService.CurrentGroupId = GroupId;
        StaffActivityVM.ChangeGroup(GroupId);
        InstanceHistoryVM.ChangeGroup(GroupId);
        DashboardVM.ChangeGroup(GroupId);
        ActivityCentreVM.ChangeGroup(GroupId);
        
        // The dashboard refresh also populates Group info.
        if (!string.IsNullOrWhiteSpace(GroupId))
        {
            // Start audit log polling automatically (for Discord webhooks)
            Console.WriteLine("[DEBUG] Auto-starting audit log polling for Discord webhooks...");
            _ = AuditLogVM!.InitializeAsync();
        }
        
        Console.WriteLine("[DEBUG] MainViewModel.Initialize() completed");
    }

    partial void OnSelectedGroupChanged(GroupConfiguration? value)
    {
        GroupJoinRequestsVM?.ResetGroup();
        MemberBackupVM?.ResetGroup();
        InstanceCreatorVM?.ResetGroup();
        InstanceInviterVM?.StopAutoInvite();
        ActivityCentreVM?.ChangeGroup(null);
        AutoCloserVM?.RefreshGroup(value?.GroupId);
        StaffActivityVM?.ChangeGroup(null);
        InstanceHistoryVM?.ChangeGroup(null);
        DiscordSettingsVM?.ResetWebhookTest();
        DiscordSettingsVM?.OpenInstances.PauseCommand.Execute(null);
        DashboardVM?.ChangeGroup(null);
        CalendarEventVM?.PauseDraftChecksCommand.Execute(null);
        if (value == null && AuditLogVM != null)
        {
            GroupId = "";
            _apiService.CurrentGroupId = null;
            AuditLogVM.ClearGroup();
        }
        if (value != null)
        {
            GroupId = value.GroupId;
            _settingsService.CurrentGroupId = value.GroupId;
            _settingsService.Settings.GroupId = value.GroupId; // Sync legacy setting
            if (CurrentModule == "MemberBackup" && MemberBackupVM != null) _ = MemberBackupVM.InitializeAsync();
            DiscordSettingsVM?.RefreshGroup();
            _settingsService.Save();
            
            // Update API service
            _apiService.CurrentGroupId = GroupId;
            StaffActivityVM?.ChangeGroup(GroupId);
            InstanceHistoryVM?.ChangeGroup(GroupId);
            if (CurrentModule == "InstanceHistory" && InstanceHistoryVM != null)
                _ = InstanceHistoryVM.OpenAsync();
            DashboardVM?.ChangeGroup(GroupId);
            if (CurrentModule == "StaffActivity" && StaffActivityVM != null)
                _ = StaffActivityVM.OpenAsync();
            SecuritySettingsVM?.RefreshGroup();
            if (CurrentModule == "Security" && SecuritySettingsVM != null)
                _ = SecuritySettingsVM.LoadRecentIncidentsCommand.ExecuteAsync(null);
            
            // Update badge scanner if initialized
            if (BadgeScannerVM != null)
            {
                BadgeScannerVM.GroupId = GroupId;
            }
            
            // Auto-refresh group info
            if (GroupInfoVM != null && (CurrentModule != "Dashboard" || DashboardVM?.Automatic != true))
            {
                _ = GroupInfoVM.RefreshCommand.ExecuteAsync(null);
            }
            
            // Restart audit log polling for new group
            if (AuditLogVM != null)
            {
                _ = AuditLogVM.InitializeAsync();
            }
            ActivityCentreVM?.ChangeGroup(GroupId);

            // Refresh join requests
            if (GroupJoinRequestsVM != null && CurrentModule == "GroupJoinRequests")
            {
                _ = GroupJoinRequestsVM.RefreshCommand.ExecuteAsync(null);
            }
            
            Console.WriteLine($"[DEBUG] Switched to group: {value.GroupName} ({value.GroupId})");
        }
    }

    // Update in place so selection and per-group webhook/security settings survive.
    public void UpdateManagedGroupMetadata(string groupId, string name, string? iconUrl)
    {
        var existing = ManagedGroups.FirstOrDefault(g => g.GroupId == groupId);
        if (existing == null || string.IsNullOrWhiteSpace(name)) return;
        if (existing.GroupName == name && existing.GroupIconUrl == iconUrl) return;
        existing.GroupName = name;
        existing.GroupIconUrl = iconUrl;
        _settingsService.Save();
    }

    [RelayCommand]
    private void ShowAddGroupDialog()
    {
        AddGroupError = "";
        IsAddingNewGroup = true;
        NewGroupId = "";
        NewGroupName = "";
    }

    [RelayCommand]
    private void CancelAddGroup()
    {
        IsAddingNewGroup = false;
        NewGroupId = "";
        NewGroupName = "";
    }

    [RelayCommand]
    private async Task AddNewGroupAsync()
    {
        var input = NewGroupId;
        var id = GroupAccess.ParseId(input);
        if (id == null)
        {
            AddGroupError = "Enter the full grp_ ID or paste the group's vrchat.com/home/group link.";
            return;
        }
        if (ManagedGroups.Any(g => g.GroupId == id))
        {
            AddGroupError = "This group is already in your list. Select it under Active group.";
            return;
        }

        AddGroupError = "";
        GroupInfo? groupInfo;
        try { groupInfo = await _apiService.GetGroupAsync(id, requireSuccess: true); }
        catch (Exception ex)
        {
            if (IsAddingNewGroup && NewGroupId == input) AddGroupError = GroupAccess.Explain(ex);
            return;
        }
        if (!IsAddingNewGroup || NewGroupId != input || ManagedGroups.Any(g => g.GroupId == id)) return;
        if (groupInfo?.Id != id)
        {
            AddGroupError = "VRChat did not return the requested group. Check its ID before adding it.";
            return;
        }

        var config = new GroupConfiguration
        {
            GroupId = id,
            GroupName = string.IsNullOrWhiteSpace(NewGroupName) ? groupInfo.Name : NewGroupName.Trim(),
            GroupIconUrl = groupInfo.IconUrl,
            AddedAt = DateTime.UtcNow,
            LastAccessed = DateTime.UtcNow
        };

        _settingsService.AddOrUpdateGroup(config);
        ManagedGroups.Add(config);
        SelectedGroup = config;
        
        IsAddingNewGroup = false;
        Console.WriteLine($"[DEBUG] Added new group: {config.GroupName} ({config.GroupId})");
    }

    [RelayCommand]
    private void RemoveSelectedGroup()
    {
        if (SelectedGroup == null)
            return;

        var groupToRemove = SelectedGroup;
        _settingsService.RemoveGroup(groupToRemove.GroupId);
        ManagedGroups.Remove(groupToRemove);
        
        // Select first group if available
        SelectedGroup = ManagedGroups.FirstOrDefault();
        
        Console.WriteLine($"[DEBUG] Removed group: {groupToRemove.GroupName} ({groupToRemove.GroupId})");
    }

    [RelayCommand]
    private async Task DiscoverMyGroupsAsync()
    {
        IsDiscoveringGroups = true;
        
        try
        {
            Console.WriteLine("[MainVM] Starting group discovery...");
            LoggingService.Info("MainVM", "Discovering manageable groups...");
            
            var manageableGroups = await _apiService.GetMyManageableGroupsAsync();
            Console.WriteLine($"[MainVM] API returned {manageableGroups.Count} groups");
            
            if (manageableGroups.Count == 0)
            {
                Console.WriteLine("[MainVM] No manageable groups found - discovery complete");
                LoggingService.Info("MainVM", "No manageable groups found");
                return;
            }

            var addedCount = 0;
            foreach (var groupInfo in manageableGroups)
            {
                Console.WriteLine($"[MainVM] Processing group: {groupInfo.Name} ({groupInfo.Id})");
                
                // Skip if already exists
                if (ManagedGroups.Any(g => g.GroupId == groupInfo.Id))
                {
                    UpdateManagedGroupMetadata(groupInfo.Id, groupInfo.Name, groupInfo.IconUrl);
                    continue;
                }

                var config = new GroupConfiguration
                {
                    GroupId = groupInfo.Id,
                    GroupName = groupInfo.Name,
                    GroupIconUrl = groupInfo.IconUrl,
                    AddedAt = DateTime.UtcNow,
                    LastAccessed = DateTime.UtcNow
                };

                _settingsService.AddOrUpdateGroup(config);
                ManagedGroups.Add(config);
                addedCount++;
                Console.WriteLine($"[MainVM]   Added to list");
            }

            Console.WriteLine($"[MainVM] Discovery complete: added {addedCount} new groups (total found: {manageableGroups.Count})");
            LoggingService.Info("MainVM", $"Discovered and added {addedCount} new manageable groups (total found: {manageableGroups.Count})");
            
            // If no group selected, select the first one
            if (SelectedGroup == null && ManagedGroups.Count > 0)
            {
                Console.WriteLine($"[MainVM] Auto-selecting first group");
                SelectedGroup = ManagedGroups.FirstOrDefault();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MainVM] ERROR in group discovery: {ex.Message}");
            Console.WriteLine($"[MainVM] Stack trace: {ex.StackTrace}");
            LoggingService.Error("MainVM", $"Error discovering groups: {ex.Message}");
        }
        finally
        {
            IsDiscoveringGroups = false;
            Console.WriteLine("[MainVM] IsDiscoveringGroups set to false");
        }
    }

    [RelayCommand]
    private void SaveGroupId()
    {
        // No longer needed - handled by OnSelectedGroupChanged
        // Keeping for compatibility
    }

    [RelayCommand]
    private void SelectModule(string module)
    {
        Console.WriteLine($"[DEBUG] SelectModule called: {module}");
        Console.WriteLine($"[DEBUG] Current CurrentModule value: {CurrentModule}");
        Console.WriteLine($"[DEBUG] AppSettingsVM null? {AppSettingsVM == null}");
        
        CurrentModule = module;
        if (module == "InstanceHistory" && InstanceHistoryVM != null)
            _ = InstanceHistoryVM.OpenAsync();
        if (module == "StaffActivity" && StaffActivityVM != null)
            _ = StaffActivityVM.OpenAsync();
        if (module == "Security" && SecuritySettingsVM != null)
            _ = SecuritySettingsVM.LoadRecentIncidentsCommand.ExecuteAsync(null);
        
        Console.WriteLine($"[DEBUG] CurrentModule now set to: {CurrentModule}");
        
        // Initialize the Audit Log VM when switching to that module
        if (module == "AuditLogs" && AuditLogVM != null && !AuditLogVM.IsPollingActive && !AuditLogVM.IsLoading)
        {
            Console.WriteLine("[DEBUG] Initializing AuditLogVM...");
            _ = AuditLogVM.InitializeAsync();  // Fire and forget
        }

        // Initialize GroupJoinRequests when switching to it
        if (module == "GroupJoinRequests" && GroupJoinRequestsVM != null)
        {
            Console.WriteLine("[DEBUG] Refreshing GroupJoinRequestsVM...");
            _ = GroupJoinRequestsVM.RefreshCommand.ExecuteAsync(null);
        }

        // Load GroupPosts when switching to it
        if (module == "GroupPosts" && GroupPostsVM != null && GroupPostsVM.Posts.Count == 0)
        {
            Console.WriteLine("[DEBUG] Loading GroupPostsVM...");
            _ = GroupPostsVM.LoadPostsCommand.ExecuteAsync(null);
        }

        if (module == "Members" && MembersListVM != null)
            _ = MembersListVM.EnsureRosterAsync(GroupId);

        // Load Bans from cache when switching to Ban Management
        if (module == "BanManagement" && BansListVM != null && BansListVM.Bans.Count == 0)
        {
            Console.WriteLine("[DEBUG] Loading BansListVM from cache...");
            _ = BansListVM.LoadFromCacheCommand.ExecuteAsync(null);
        }


        // Load Bans from cache when switching to Ban Management
        if (module == "Bans" && BansListVM != null && BansListVM.Bans.Count == 0)
        {
            Console.WriteLine("[DEBUG] Loading BansListVM from cache...");
            _ = BansListVM.LoadFromCacheCommand.ExecuteAsync(null);
        }
    }

    partial void OnCurrentModuleChanged(string value) => DashboardVM?.SetVisible(value == "Dashboard");

    partial void OnGroupIdChanged(string value)
    {
        UserSearchVM?.ResetGroup();
        KillSwitchVM?.ResetRemoval();
        BadgeScannerVM?.InvalidateScan();
        BansListVM?.ResetGroup();
        GroupPostsVM?.ResetGroup();
        KillSwitchVM?.ResetRestore(reload: true);
        InviterHubVM?.BulkInviterVM?.StopCommand.Execute(null);
        GroupInfoVM?.ResetProfile();
        if (GroupInfoVM != null) _ = GroupInfoVM.LoadStatisticsAsync(value);
        MembersListVM?.ResetGroup();
        if (CurrentModule == "Members" && MembersListVM != null) _ = MembersListVM.EnsureRosterAsync(value);
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        UserSearchVM?.ResetGroup();
        MembersListVM?.ResetGroup();
        KillSwitchVM?.ResetRemoval();
        BadgeScannerVM?.InvalidateScan();
        BansListVM?.ResetGroup();
        GroupPostsVM?.ResetGroup();
        KillSwitchVM?.ResetRestore();
        ActivityCentreVM?.ChangeGroup(null);
        GroupJoinRequestsVM?.ResetGroup();
        MemberBackupVM?.ResetGroup();
        InstanceCreatorVM?.ResetGroup();
        DashboardVM?.ChangeGroup(null);
        AutoCloserVM?.RefreshGroup(null);
        StaffActivityVM?.ChangeGroup(null);
        InstanceHistoryVM?.ChangeGroup(null);
        InviterHubVM?.BulkInviterVM?.StopCommand.Execute(null);
        DiscordSettingsVM?.ResetWebhookTest();
        DiscordSettingsVM?.OpenInstances.PauseCommand.Execute(null);
        CalendarEventVM?.PauseDraftChecksCommand.Execute(null);
        InstanceInviterVM?.Dispose();
        App.Services.GetRequiredService<IAuditLogService>().StopPolling();
        _apiService.Logout();
        WelcomeMessage = "Welcome!";
        UserProfilePicUrl = null;
        await _cacheService.DeleteAsync("session");
        LogoutRequested?.Invoke();
    }
}
