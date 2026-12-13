using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class SecuritySettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly ISecurityMonitorService _securityMonitor;
    private readonly IVRChatApiService _apiService;
    private readonly IDiscordWebhookService _discordService;
    private string? _displayedGroupId;

    [ObservableProperty]
    private bool _securityMonitoringEnabled;

    [ObservableProperty]
    private bool _securityAutoRemoveRoles;

    [ObservableProperty]
    private string? _securityAlertWebhookUrl;

    // Instance kick settings
    [ObservableProperty]
    private bool _securityMonitorInstanceKicks;

    [ObservableProperty]
    private int _securityInstanceKickThreshold;

    [ObservableProperty]
    private int _securityInstanceKickTimeframeMinutes;

    // Group kick settings
    [ObservableProperty]
    private bool _securityMonitorGroupKicks;

    [ObservableProperty]
    private int _securityGroupKickThreshold;

    [ObservableProperty]
    private int _securityGroupKickTimeframeMinutes;

    // Instance ban settings
    [ObservableProperty]
    private bool _securityMonitorInstanceBans;

    [ObservableProperty]
    private int _securityInstanceBanThreshold;

    [ObservableProperty]
    private int _securityInstanceBanTimeframeMinutes;

    // Group ban settings
    [ObservableProperty]
    private bool _securityMonitorGroupBans;

    [ObservableProperty]
    private int _securityGroupBanThreshold;

    [ObservableProperty]
    private int _securityGroupBanTimeframeMinutes;

    // Role removal settings
    [ObservableProperty]
    private bool _securityMonitorRoleRemovals;

    [ObservableProperty]
    private int _securityRoleRemovalThreshold;

    [ObservableProperty]
    private int _securityRoleRemovalTimeframeMinutes;

    // Invite rejection settings
    [ObservableProperty]
    private bool _securityMonitorInviteRejections;

    [ObservableProperty]
    private int _securityInviteRejectionThreshold;

    [ObservableProperty]
    private int _securityInviteRejectionTimeframeMinutes;

    // Post deletion settings
    [ObservableProperty]
    private bool _securityMonitorPostDeletions;

    [ObservableProperty]
    private int _securityPostDeletionThreshold;

    [ObservableProperty]
    private int _securityPostDeletionTimeframeMinutes;

    // General settings
    [ObservableProperty]
    private bool _securityRequireOwnerRole;

    [ObservableProperty]
    private bool _securityNotifyDiscord;

    [ObservableProperty]
    private bool _securityLogAllActions;

    [ObservableProperty]
    private string _securityOwnerUserId = string.Empty;

    // Trusted users
    [ObservableProperty]
    private string _trustedUserIdsText = string.Empty;

    // Preemptive ban settings
    [ObservableProperty]
    private bool _securityMonitorPreemptiveBans;

    [ObservableProperty]
    private int _securityPreemptiveBanThreshold;

    [ObservableProperty]
    private int _securityPreemptiveBanTimeframeMinutes;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isLoadingIncidents;

    [ObservableProperty]
    private ObservableCollection<SecurityIncidentViewModel> _recentIncidents = new();

    public SecuritySettingsViewModel(
        ISettingsService settingsService,
        ISecurityMonitorService securityMonitor,
        IVRChatApiService apiService,
        IDiscordWebhookService discordService)
    {
        _settingsService = settingsService;
        _securityMonitor = securityMonitor;
        _apiService = apiService;
        _discordService = discordService;

        LoadSettings();
    }

    private void LoadSettings()
    {
        var settings = _settingsService.Settings;

        SecurityMonitoringEnabled = settings.SecurityMonitoringEnabled;
        RefreshGroup();
        SecurityAlertWebhookUrl = settings.SecurityAlertWebhookUrl;

        SecurityMonitorInstanceKicks = settings.SecurityMonitorInstanceKicks;
        SecurityInstanceKickThreshold = settings.SecurityInstanceKickThreshold;
        SecurityInstanceKickTimeframeMinutes = settings.SecurityInstanceKickTimeframeMinutes;

        SecurityMonitorGroupKicks = settings.SecurityMonitorGroupKicks;
        SecurityGroupKickThreshold = settings.SecurityGroupKickThreshold;
        SecurityGroupKickTimeframeMinutes = settings.SecurityGroupKickTimeframeMinutes;

        SecurityMonitorInstanceBans = settings.SecurityMonitorInstanceBans;
        SecurityInstanceBanThreshold = settings.SecurityInstanceBanThreshold;
        SecurityInstanceBanTimeframeMinutes = settings.SecurityInstanceBanTimeframeMinutes;

        SecurityMonitorGroupBans = settings.SecurityMonitorGroupBans;
        SecurityGroupBanThreshold = settings.SecurityGroupBanThreshold;
        SecurityGroupBanTimeframeMinutes = settings.SecurityGroupBanTimeframeMinutes;

        SecurityMonitorRoleRemovals = settings.SecurityMonitorRoleRemovals;
        SecurityRoleRemovalThreshold = settings.SecurityRoleRemovalThreshold;
        SecurityRoleRemovalTimeframeMinutes = settings.SecurityRoleRemovalTimeframeMinutes;

        SecurityMonitorInviteRejections = settings.SecurityMonitorInviteRejections;
        SecurityInviteRejectionThreshold = settings.SecurityInviteRejectionThreshold;
        SecurityInviteRejectionTimeframeMinutes = settings.SecurityInviteRejectionTimeframeMinutes;

        SecurityMonitorPostDeletions = settings.SecurityMonitorPostDeletions;
        SecurityPostDeletionThreshold = settings.SecurityPostDeletionThreshold;
        SecurityPostDeletionTimeframeMinutes = settings.SecurityPostDeletionTimeframeMinutes;

        SecurityRequireOwnerRole = settings.SecurityRequireOwnerRole;
        SecurityNotifyDiscord = settings.SecurityNotifyDiscord;
        SecurityLogAllActions = settings.SecurityLogAllActions;
        SecurityOwnerUserId = settings.SecurityOwnerUserId ?? "";
        
        // Trusted users (convert list to newline-separated text)
        TrustedUserIdsText = string.Join("\n", settings.SecurityTrustedUserIds ?? new List<string>());
        
        // Preemptive ban settings
        SecurityMonitorPreemptiveBans = settings.SecurityMonitorPreemptiveBans;
        SecurityPreemptiveBanThreshold = settings.SecurityPreemptiveBanThreshold;
        SecurityPreemptiveBanTimeframeMinutes = settings.SecurityPreemptiveBanTimeframeMinutes;
    }

    public void RefreshGroup()
    {
        _displayedGroupId = _settingsService.CurrentGroupId;
        SecurityAutoRemoveRoles = _settingsService.GetCurrentGroupConfig()?.CanRemoveRoles(_apiService.CurrentUserId) == true;
        RecentIncidents.Clear();
        StatusMessage = "";
    }

    [RelayCommand]
    private void SaveSettings()
    {
        try
        {
            var settings = _settingsService.Settings;

            var group = _settingsService.GetCurrentGroupConfig();
            var account = _apiService.CurrentUserId;
            var session = _apiService.InvitationSession;
            if (SecurityAutoRemoveRoles && SecurityMonitoringEnabled)
            {
                if (group == null || group.GroupId != _displayedGroupId || group.GroupId != _apiService.CurrentGroupId ||
                    !_apiService.IsLoggedIn || string.IsNullOrWhiteSpace(account))
                {
                    StatusMessage = "Sign in and select the group before enabling automatic role removal.";
                    return;
                }
                if (!group.CanRemoveRoles(account))
                {
                    var answer = MessageBox.Show(
                        $"Allow automatic role removal in {group.GroupName} ({group.GroupId}) while signed in as {_apiService.CurrentUserDisplayName}?\n\n" +
                        "Reaching a monitored limit can remove all roles from the responsible member. This applies only to new activity. The signed-in account and group owner are protected.",
                        "Enable automatic role removal?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (answer != MessageBoxResult.Yes || group != _settingsService.GetCurrentGroupConfig() ||
                        session != _apiService.InvitationSession || account != _apiService.CurrentUserId)
                    {
                        SecurityAutoRemoveRoles = false;
                        StatusMessage = "Automatic role removal was not enabled. Changes were not saved.";
                        return;
                    }
                    group.SetRoleRemoval(account);
                }
            }
            else
            {
                SecurityAutoRemoveRoles = false;
                group?.SetRoleRemoval(null);
                if (!SecurityMonitoringEnabled)
                    foreach (var managed in _settingsService.ManagedGroups) managed.SetRoleRemoval(null);
            }
            if (group != null) group.SecurityMonitoringEnabled = SecurityMonitoringEnabled;
            settings.SecurityMonitoringEnabled = SecurityMonitoringEnabled;
            settings.SecurityAutoRemoveRoles = false;
            settings.SecurityAlertWebhookUrl = SecurityAlertWebhookUrl;

            settings.SecurityMonitorInstanceKicks = SecurityMonitorInstanceKicks;
            settings.SecurityInstanceKickThreshold = SecurityInstanceKickThreshold;
            settings.SecurityInstanceKickTimeframeMinutes = SecurityInstanceKickTimeframeMinutes;

            settings.SecurityMonitorGroupKicks = SecurityMonitorGroupKicks;
            settings.SecurityGroupKickThreshold = SecurityGroupKickThreshold;
            settings.SecurityGroupKickTimeframeMinutes = SecurityGroupKickTimeframeMinutes;

            settings.SecurityMonitorInstanceBans = SecurityMonitorInstanceBans;
            settings.SecurityInstanceBanThreshold = SecurityInstanceBanThreshold;
            settings.SecurityInstanceBanTimeframeMinutes = SecurityInstanceBanTimeframeMinutes;

            settings.SecurityMonitorGroupBans = SecurityMonitorGroupBans;
            settings.SecurityGroupBanThreshold = SecurityGroupBanThreshold;
            settings.SecurityGroupBanTimeframeMinutes = SecurityGroupBanTimeframeMinutes;

            settings.SecurityMonitorRoleRemovals = SecurityMonitorRoleRemovals;
            settings.SecurityRoleRemovalThreshold = SecurityRoleRemovalThreshold;
            settings.SecurityRoleRemovalTimeframeMinutes = SecurityRoleRemovalTimeframeMinutes;

            settings.SecurityMonitorInviteRejections = SecurityMonitorInviteRejections;
            settings.SecurityInviteRejectionThreshold = SecurityInviteRejectionThreshold;
            settings.SecurityInviteRejectionTimeframeMinutes = SecurityInviteRejectionTimeframeMinutes;

            settings.SecurityMonitorPostDeletions = SecurityMonitorPostDeletions;
            settings.SecurityPostDeletionThreshold = SecurityPostDeletionThreshold;
            settings.SecurityPostDeletionTimeframeMinutes = SecurityPostDeletionTimeframeMinutes;

            settings.SecurityRequireOwnerRole = SecurityRequireOwnerRole;
            settings.SecurityNotifyDiscord = SecurityNotifyDiscord;
            settings.SecurityLogAllActions = SecurityLogAllActions;
            settings.SecurityOwnerUserId = SecurityOwnerUserId.Trim();
            
            // Parse trusted user IDs from text (newline or comma separated)
            settings.SecurityTrustedUserIds = TrustedUserIdsText
                .Split(new[] { '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(id => id.Trim())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToList();
            
            // Preemptive ban settings
            settings.SecurityMonitorPreemptiveBans = SecurityMonitorPreemptiveBans;
            settings.SecurityPreemptiveBanThreshold = SecurityPreemptiveBanThreshold;
            settings.SecurityPreemptiveBanTimeframeMinutes = SecurityPreemptiveBanTimeframeMinutes;

            if (!_settingsService.TrySave())
            {
                group?.SetRoleRemoval(null);
                SecurityAutoRemoveRoles = false;
                StatusMessage = "Settings could not be saved. Check file access before restarting. Automatic removal is off for this group in this session.";
                return;
            }

            StatusMessage = "✓ Security settings saved successfully!";
            LoggingService.Info("SECURITY-UI", "Security settings saved");

        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Failed to save settings: {ex.Message}";
            LoggingService.Error("SECURITY-UI", ex, "Failed to save security settings");
        }
    }

    [RelayCommand]
    private async Task LoadRecentIncidentsAsync()
    {
        try
        {
            IsLoadingIncidents = true;
            RecentIncidents.Clear();

            var groupId = _settingsService.CurrentGroupId;
            if (string.IsNullOrEmpty(groupId))
            {
                StatusMessage = "⚠ Please set a Group ID first";
                return;
            }

            var incidents = await _securityMonitor.GetRecentIncidentsAsync(groupId, 30); // Last 30 days
            if (groupId != _settingsService.CurrentGroupId) return;

            foreach (var incident in incidents)
            {
                RecentIncidents.Add(new SecurityIncidentViewModel(incident, _securityMonitor));
            }

            StatusMessage = $"Loaded {incidents.Count} recent incidents";
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Failed to load incidents: {ex.Message}";
            LoggingService.Error("SECURITY-UI", ex, "Failed to load recent incidents");
        }
        finally
        {
            IsLoadingIncidents = false;
        }
    }

    [RelayCommand]
    private void SetCurrentUserAsOwner()
    {
        try
        {
            var currentUserId = _apiService.CurrentUserId;
            if (!string.IsNullOrEmpty(currentUserId))
            {
                SecurityOwnerUserId = currentUserId;
                StatusMessage = $"✓ Owner set to current user: {currentUserId}";
            }
            else
            {
                StatusMessage = "⚠ Current user ID not available";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Failed to set owner: {ex.Message}";
            LoggingService.Error("SECURITY-UI", ex, "Failed to set current user as owner");
        }
    }

    [RelayCommand]
    private async Task TestWebhookAsync()
    {
        try
        {
            var webhookUrl = SecurityAlertWebhookUrl;
            if (string.IsNullOrEmpty(webhookUrl))
            {
                webhookUrl = _settingsService.Settings.DiscordWebhookUrl;
            }

            if (string.IsNullOrEmpty(webhookUrl))
            {
                StatusMessage = "⚠ Please enter a webhook URL first";
                return;
            }

            // Simple validation
            if (!webhookUrl.StartsWith("https://discord.com/api/webhooks/") &&
                !webhookUrl.StartsWith("https://discordapp.com/api/webhooks/"))
            {
                StatusMessage = "⚠ Invalid Discord webhook URL format";
                return;
            }

            StatusMessage = "Testing webhook...";
            var result = await _discordService.TestWebhookAsync(webhookUrl);

            if (result.Success)
            {
                StatusMessage = "✅ Webhook connected successfully!";
            }
            else
            {
                var status = result.StatusCode.HasValue ? $" (HTTP {result.StatusCode})" : "";
                var error = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "" : $" {result.ErrorMessage}";
                StatusMessage = $"❌ Failed to connect{status}.{error}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Error: {ex.Message}";
        }
    }
}

public partial class SecurityIncidentViewModel : ObservableObject
{
    private readonly SecurityIncidentEntity _incident;
    private readonly ISecurityMonitorService _securityMonitor;

    [ObservableProperty]
    private string _incidentId;

    [ObservableProperty]
    private string _actorDisplayName;

    [ObservableProperty]
    private string _actorUserId;

    [ObservableProperty]
    private string _incidentType;

    [ObservableProperty]
    private int _actionCount;

    [ObservableProperty]
    private int _threshold;

    [ObservableProperty]
    private int _timeframeMinutes;

    [ObservableProperty]
    private bool _rolesRemoved;

    [ObservableProperty]
    private bool _discordNotified;

    [ObservableProperty]
    private DateTime _detectedAt;

    [ObservableProperty]
    private bool _isResolved;

    [ObservableProperty]
    private string _details;

    public SecurityIncidentViewModel(SecurityIncidentEntity incident, ISecurityMonitorService securityMonitor)
    {
        _incident = incident;
        _securityMonitor = securityMonitor;

        IncidentId = incident.IncidentId;
        ActorDisplayName = incident.ActorDisplayName;
        ActorUserId = incident.ActorUserId;
        IncidentType = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(incident.IncidentType.Replace('_', ' '));
        ActionCount = incident.ActionCount;
        Threshold = incident.Threshold;
        TimeframeMinutes = incident.TimeframeMinutes;
        RolesRemoved = incident.RolesRemoved;
        DiscordNotified = incident.DiscordNotified;
        DetectedAt = incident.DetectedAt;
        IsResolved = incident.IsResolved;
        Details = incident.Details ?? "";
        var removed = SecurityMonitorService.RoleIds(incident.RemovedRoleIds);
        var restored = SecurityMonitorService.RoleIds(incident.RestoredRoleIds).Intersect(removed).Count();
        CanRestore = RolesRemoved && removed.Length > restored;
        if (restored > 0) RestoreStatus = $"{restored} of {removed.Length} roles restored or already present.";
        else if (RolesRemoved) RestoreStatus = CanRestore
            ? "Review missing roles before assigning them back to this member."
            : "No role IDs were saved for this incident.";
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestorePermissionsCommand))]
    private bool _canRestore;

    [ObservableProperty]
    private string _restoreStatus = "";

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestorePermissionsAsync()
    {
        RestoreStatus = "Checking current membership and roles…";
        var result = await _securityMonitor.RestorePermissionsAsync(_incident.GroupId, IncidentId, review =>
            MessageBox.Show(review, "Restore permissions for this incident?", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        RestoreStatus = result.Message;
        if (result.Complete)
        {
            CanRestore = false;
            IsResolved = true;
        }
    }

    [RelayCommand]
    private async Task ResolveIncidentAsync()
    {
        var success = await _securityMonitor.ResolveIncidentAsync(IncidentId);
        if (success)
        {
            IsResolved = true;
        }
    }
}
