using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;
using VRCGroupTools.Models;

namespace VRCGroupTools.ViewModels;

public partial class DiscordSettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IDiscordWebhookService _discordService;
    private string? _loadedGroupId;
    [ObservableProperty] private string _deliverySummary = "Load the latest 500 audit deliveries for this group.";
    [ObservableProperty] private object? _deliveryRows;
    [ObservableProperty] private int _discordTab;
    internal string? DeliveryGroup => _loadedGroupId == _settingsService.CurrentGroupId ? _loadedGroupId : null;

    [RelayCommand]
    private async Task LoadDeliveriesAsync()
    {
        if (_loadedGroupId is not { } group || group != _settingsService.CurrentGroupId) return;
        DeliveryRows = null;
        DeliverySummary = "Loading local receipts…";
        try
        {
            var page = await Task.Run(() => new DeliveryHistory(() => new()).PageAsync(group));
            if (_loadedGroupId != group || group != _settingsService.CurrentGroupId) return;
            DeliveryRows = page.Rows;
            DeliverySummary = page.Summary;
        }
        catch { if (DeliveryGroup==group) DeliverySummary = "Could not read local delivery history."; }
    }
    private bool _isLoading = false; // Prevent auto-save during initial load

    // Webhook URLs per category
    [ObservableProperty]
    private string _webhookMemberEvents = "";

    [ObservableProperty]
    private string _webhookRoleEvents = "";

    [ObservableProperty]
    private string _webhookInstanceEvents = "";

    [ObservableProperty]
    private string _webhookGroupEvents = "";

    [ObservableProperty]
    private string _webhookInviteEvents = "";

    [ObservableProperty]
    private string _webhookAnnouncementEvents = "";

    [ObservableProperty]
    private string _webhookGalleryEvents = "";

    [ObservableProperty]
    private string _webhookPostEvents = "";

    // User Events
    [ObservableProperty]
    private bool _notifyUserJoins;

    [ObservableProperty]
    private bool _notifyUserLeaves;

    [ObservableProperty]
    private bool _notifyUserKicked;

    [ObservableProperty]
    private bool _notifyUserBanned;

    [ObservableProperty]
    private bool _notifyUserUnbanned;

    [ObservableProperty]
    private bool _notifyUserRoleAdd;

    [ObservableProperty]
    private bool _notifyUserRoleRemove;

    // Role Events
    [ObservableProperty]
    private bool _notifyRoleCreate;

    [ObservableProperty]
    private bool _notifyRoleUpdate;

    [ObservableProperty]
    private bool _notifyRoleDelete;

    // Instance Events
    [ObservableProperty]
    private bool _notifyInstanceCreate;

    [ObservableProperty]
    private bool _notifyInstanceDelete;

    [ObservableProperty]
    private bool _notifyInstanceOpened;

    [ObservableProperty]
    private bool _notifyInstanceClosed;

    [ObservableProperty]
    private bool _notifyInstanceWarn;

    [ObservableProperty]
    private bool _notifyInstanceKick;

    [ObservableProperty]
    private bool _notifyInstanceAnnouncement;

    [ObservableProperty]
    private string _sharedWebhook = "";

    // Group Events
    [ObservableProperty]
    private bool _notifyGroupUpdate;

    // Invite Events
    [ObservableProperty]
    private bool _notifyInviteCreate;

    [ObservableProperty]
    private bool _notifyInviteAccept;

    [ObservableProperty]
    private bool _notifyInviteReject;

    [ObservableProperty]
    private bool _notifyJoinRequests;

    // Announcement Events
    [ObservableProperty]
    private bool _notifyAnnouncementCreate;

    [ObservableProperty]
    private bool _notifyAnnouncementDelete;

    // Gallery Events
    [ObservableProperty]
    private bool _notifyGalleryCreate;

    [ObservableProperty]
    private bool _notifyGalleryDelete;

    // Post Events
    [ObservableProperty]
    private bool _notifyPostCreate;

    [ObservableProperty]
    private bool _notifyPostDelete;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private string _testStatus = "";

    public OpenInstanceAnnouncementsViewModel OpenInstances { get; private set; } = null!;

    public DiscordSettingsViewModel() : this(App.Services.GetRequiredService<ISettingsService>(),
        App.Services.GetRequiredService<IDiscordWebhookService>(), App.Services.GetRequiredService<OpenInstanceAnnouncementService>()) { }

    public DiscordSettingsViewModel(ISettingsService settings, IDiscordWebhookService discord, OpenInstanceAnnouncementService announcements)
    {
        OpenInstances = new OpenInstanceAnnouncementsViewModel(announcements, settings);
        _settingsService = settings;
        _discordService = discord;

        LoadSettings();
    }

    public void RefreshGroup()
    {
        OpenInstances.RefreshGroup();
        LoadSettings();
    }

    public int ActiveAuditCategories { get; private set; }
    public int MissingAuditWebhooks { get; private set; }

    private void UpdateStatus(GroupConfiguration? group)
    {
        ActiveAuditCategories = MissingAuditWebhooks = 0;
        if (group == null)
        {
            StatusMessage = "Select a managed group to configure audit notifications.";
            return;
        }

        var categories = new (string Name, string Event, bool Enabled)[]
        {
            ("Member", "group.user.join", NotifyUserJoins || NotifyUserLeaves || NotifyUserKicked || NotifyUserBanned || NotifyUserUnbanned || NotifyUserRoleAdd || NotifyUserRoleRemove),
            ("Role", "group.role.create", NotifyRoleCreate || NotifyRoleUpdate || NotifyRoleDelete),
            ("Instance", "group.instance.create", NotifyInstanceCreate || NotifyInstanceDelete || NotifyInstanceOpened || NotifyInstanceClosed || NotifyInstanceWarn || NotifyInstanceKick || NotifyInstanceAnnouncement),
            ("Group", "group.update", NotifyGroupUpdate),
            ("Invite & Join", "group.invite.create", NotifyInviteCreate || NotifyInviteAccept || NotifyInviteReject || NotifyJoinRequests),
            ("Announcement", "group.announcement.create", NotifyAnnouncementCreate || NotifyAnnouncementDelete),
            ("Gallery", "group.gallery.create", NotifyGalleryCreate || NotifyGalleryDelete),
            ("Post", "group.post.create", NotifyPostCreate || NotifyPostDelete)
        };
        var enabled = categories.Where(c => c.Enabled).ToList();
        var missing = enabled.Where(c => string.IsNullOrWhiteSpace(_discordService.GetWebhookUrlForEventType(c.Event, group.GroupId)))
            .Select(c => c.Name).ToList();
        ActiveAuditCategories = enabled.Count - missing.Count;
        MissingAuditWebhooks = missing.Count;
        var message = enabled.Count == 0
            ? "Select the events you want to send to Discord."
            : missing.Count > 0
                ? $"Add a webhook for {string.Join(", ", missing)}."
                : "Every selected category has a webhook. New events are checked while audit polling is active.";
        StatusMessage = string.IsNullOrWhiteSpace(group.DisplayName) ? message : $"{group.DisplayName} · {message}";
    }

    private void LoadSettings()
    {
        ResetWebhookTest();
        _isLoading = true; // Prevent auto-save during load
        
        var current = _settingsService.GetCurrentGroupConfig();
        DeliveryRows = null;
        DeliverySummary = "Load the latest 500 audit deliveries for this group.";
        _loadedGroupId = current?.GroupId;
        SharedWebhook = "";
        var groupConfig = current ?? new GroupConfiguration();
        // User Events
        NotifyUserJoins = groupConfig.DiscordNotifyUserJoins;
        NotifyUserLeaves = groupConfig.DiscordNotifyUserLeaves;
        NotifyUserKicked = groupConfig.DiscordNotifyUserKicked;
        NotifyUserBanned = groupConfig.DiscordNotifyUserBanned;
        NotifyUserUnbanned = groupConfig.DiscordNotifyUserUnbanned;
        NotifyUserRoleAdd = groupConfig.DiscordNotifyUserRoleAdd;
        NotifyUserRoleRemove = groupConfig.DiscordNotifyUserRoleRemove;

        // Role Events
        NotifyRoleCreate = groupConfig.DiscordNotifyRoleCreate;
        NotifyRoleUpdate = groupConfig.DiscordNotifyRoleUpdate;
        NotifyRoleDelete = groupConfig.DiscordNotifyRoleDelete;

        // Instance Events
        NotifyInstanceCreate = groupConfig.DiscordNotifyInstanceCreate;
        NotifyInstanceDelete = groupConfig.DiscordNotifyInstanceDelete;
        NotifyInstanceOpened = groupConfig.DiscordNotifyInstanceOpened;
        NotifyInstanceClosed = groupConfig.DiscordNotifyInstanceClosed;
        NotifyInstanceWarn = groupConfig.DiscordNotifyInstanceWarn;
        NotifyInstanceKick = groupConfig.DiscordNotifyInstanceKick;
        NotifyInstanceAnnouncement = groupConfig.DiscordNotifyInstanceAnnouncement;

        // Group Events
        NotifyGroupUpdate = groupConfig.DiscordNotifyGroupUpdate;

        // Invite Events
        NotifyInviteCreate = groupConfig.DiscordNotifyInviteCreate;
        NotifyInviteAccept = groupConfig.DiscordNotifyInviteAccept;
        NotifyInviteReject = groupConfig.DiscordNotifyInviteReject;
        NotifyJoinRequests = groupConfig.DiscordNotifyJoinRequests;

        // Announcement Events
        NotifyAnnouncementCreate = groupConfig.DiscordNotifyAnnouncementCreate;
        NotifyAnnouncementDelete = groupConfig.DiscordNotifyAnnouncementDelete;

        // Gallery Events
        NotifyGalleryCreate = groupConfig.DiscordNotifyGalleryCreate;
        NotifyGalleryDelete = groupConfig.DiscordNotifyGalleryDelete;

        // Post Events
        NotifyPostCreate = groupConfig.DiscordNotifyPostCreate;
        NotifyPostDelete = groupConfig.DiscordNotifyPostDelete;

        // Load webhook URLs for each category
        WebhookMemberEvents = groupConfig.DiscordWebhookMemberEvents ?? "";
        WebhookRoleEvents = groupConfig.DiscordWebhookRoleEvents ?? "";
        WebhookInstanceEvents = groupConfig.DiscordWebhookInstanceEvents ?? "";
        WebhookGroupEvents = groupConfig.DiscordWebhookGroupEvents ?? "";
        WebhookInviteEvents = groupConfig.DiscordWebhookInviteEvents ?? "";
        WebhookAnnouncementEvents = groupConfig.DiscordWebhookAnnouncementEvents ?? "";
        WebhookGalleryEvents = groupConfig.DiscordWebhookGalleryEvents ?? "";
        WebhookPostEvents = groupConfig.DiscordWebhookPostEvents ?? "";
        _isLoading = false;
        UpdateStatus(current);
    }

    // Webhook URL change handlers
    partial void OnWebhookMemberEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookRoleEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookInstanceEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookGroupEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookInviteEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookAnnouncementEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookGalleryEventsChanged(string value) => WebhookEdited();
    partial void OnWebhookPostEventsChanged(string value) => WebhookEdited();

    // Auto-save when any notification setting changes
    partial void OnNotifyUserJoinsChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserJoins changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserLeavesChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserLeaves changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserKickedChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserKicked changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserBannedChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserBanned changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserUnbannedChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserUnbanned changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserRoleAddChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserRoleAdd changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyUserRoleRemoveChanged(bool value) { Console.WriteLine($"[DISCORD-VM] NotifyUserRoleRemove changed to: {value}"); AutoSaveSettings(); }
    partial void OnNotifyRoleCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyRoleUpdateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyRoleDeleteChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceDeleteChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceOpenedChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceClosedChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceWarnChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceKickChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInstanceAnnouncementChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyGroupUpdateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInviteCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInviteAcceptChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyInviteRejectChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyJoinRequestsChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyAnnouncementCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyAnnouncementDeleteChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyGalleryCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyGalleryDeleteChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyPostCreateChanged(bool value) => AutoSaveSettings();
    partial void OnNotifyPostDeleteChanged(bool value) => AutoSaveSettings();

    private void AutoSaveSettings()
    {
        if (_isLoading)
        {
            Console.WriteLine("[DISCORD-VM] AutoSaveSettings skipped - still loading");
            return; // Don't save during initial load
        }
        
        Console.WriteLine("[DISCORD-VM] AutoSaveSettings triggered - saving now");
        SaveSettings();
    }

    private (string Name, string Url)[] CategoryWebhooks =>
    [
        ("Member events", WebhookMemberEvents), ("Roles", WebhookRoleEvents),
        ("Instances", WebhookInstanceEvents), ("Group settings", WebhookGroupEvents),
        ("Invitations and requests", WebhookInviteEvents), ("Announcements", WebhookAnnouncementEvents),
        ("Gallery", WebhookGalleryEvents), ("Posts", WebhookPostEvents)
    ];

    private string[] ConfiguredUrls() => CategoryWebhooks.Select(c => c.Url.Trim())
        .Where(url => url.Length > 0).Distinct().ToArray();

    private string SharedDestination(string[] existing) =>
        string.IsNullOrWhiteSpace(SharedWebhook) && existing.Length == 1 ? existing[0] : SharedWebhook.Trim();

    public void ResetWebhookTest()
    {
        if (IsTesting) TestWebhookCommand.Cancel();
        TestStatus = "";
    }

    partial void OnSharedWebhookChanged(string value) => ResetWebhookTest();

    private void WebhookEdited()
    {
        ResetWebhookTest();
        AutoSaveSettings();
    }

    [RelayCommand]
    private async Task TestWebhookAsync(string? category, CancellationToken token)
    {
        if (IsTesting) return;
        var group = _settingsService.GetCurrentGroupConfig();
        if (group == null || group.GroupId != _loadedGroupId)
        {
            TestStatus = "Select a managed group before testing.";
            return;
        }

        var shared = category == "Shared webhook";
        var url = shared ? SharedDestination(ConfiguredUrls()) :
            CategoryWebhooks.FirstOrDefault(c => c.Name == category).Url?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            TestStatus = shared ? "Paste a shared URL or click Test beside a category." :
                $"Enter a webhook URL for {category} first.";
            return;
        }
        if (!DiscordWebhookService.IsDiscordWebhook(url))
        {
            TestStatus = $"{category} · Enter a valid Discord webhook URL.";
            return;
        }

        IsTesting = true;
        TestStatus = $"{category} · Sending one test message to Discord…";
        try
        {
            var result = await _discordService.TestWebhookAsync(url, token);
            if (token.IsCancellationRequested || group.GroupId != _settingsService.CurrentGroupId) return;
            var status = result.StatusCode is int code ? $" (HTTP {code})" : "";
            TestStatus = result.Success
                ? $"{category} · Discord confirmed the test message{status}."
                : $"{category}{status} · {result.ErrorMessage}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) TestStatus = "Delivery unconfirmed. Check the channel and your connection.";
        }
        finally { IsTesting = false; }
    }

    [RelayCommand]
    private void UseForAll() => ApplySharedWebhook(() =>
        System.Windows.MessageBox.Show("Replace the existing webhook destinations in all eight categories for this group? Your event choices will stay the same.",
            "Use one webhook for all categories", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes);

    public void ApplySharedWebhook(Func<bool> confirmReplacement)
    {
        var group = _settingsService.GetCurrentGroupConfig();
        if (group == null || group.GroupId != _loadedGroupId)
        {
            LoadSettings();
            return;
        }

        var urls = CategoryWebhooks.Select(c => c.Url).ToArray();
        var existing = ConfiguredUrls();
        var url = SharedDestination(existing);
        if (!DiscordWebhookService.IsDiscordWebhook(url))
        {
            StatusMessage = "Paste a Discord webhook URL in the shared field first.";
            return;
        }
        if (existing.Any(u => u != url) && !confirmReplacement()) return;
        if (group != _settingsService.GetCurrentGroupConfig() || group.GroupId != _loadedGroupId) return;

        // Apply the eight changes in a single settings write.
        void SetFields(string[] values)
        {
            _isLoading = true;
            try
            {
                (WebhookMemberEvents, WebhookRoleEvents, WebhookInstanceEvents, WebhookGroupEvents,
                    WebhookInviteEvents, WebhookAnnouncementEvents, WebhookGalleryEvents, WebhookPostEvents) =
                    (values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7]);
            }
            finally { _isLoading = false; }
        }
        SetFields(Enumerable.Repeat(url, 8).ToArray());
        if (!SaveCurrentSettings())
        {
            SetFields(urls);
            SetGroupWebhooks(group);
            UpdateStatus(group);
            StatusMessage = "Could not save all categories. The previous URLs were restored.";
            return;
        }
        SharedWebhook = "";
        StatusMessage = "Saved one webhook for all 8 categories. " + StatusMessage;
    }

    [RelayCommand]
    private void SaveSettings() => SaveCurrentSettings();

    private bool SaveCurrentSettings()
    {
        Console.WriteLine("[DISCORD-VM] SaveSettings called");
        var groupConfig = _settingsService.GetCurrentGroupConfig();
        if (groupConfig == null || groupConfig.GroupId != _loadedGroupId)
        {
            LoadSettings();
            return false;
        }

        // User Events
        groupConfig.DiscordNotifyUserJoins = NotifyUserJoins;
        groupConfig.DiscordNotifyUserLeaves = NotifyUserLeaves;
        groupConfig.DiscordNotifyUserKicked = NotifyUserKicked;
        groupConfig.DiscordNotifyUserBanned = NotifyUserBanned;
        groupConfig.DiscordNotifyUserUnbanned = NotifyUserUnbanned;
        groupConfig.DiscordNotifyUserRoleAdd = NotifyUserRoleAdd;
        groupConfig.DiscordNotifyUserRoleRemove = NotifyUserRoleRemove;

        // Role Events
        groupConfig.DiscordNotifyRoleCreate = NotifyRoleCreate;
        groupConfig.DiscordNotifyRoleUpdate = NotifyRoleUpdate;
        groupConfig.DiscordNotifyRoleDelete = NotifyRoleDelete;

        // Instance Events
        groupConfig.DiscordNotifyInstanceCreate = NotifyInstanceCreate;
        groupConfig.DiscordNotifyInstanceDelete = NotifyInstanceDelete;
        groupConfig.DiscordNotifyInstanceOpened = NotifyInstanceOpened;
        groupConfig.DiscordNotifyInstanceClosed = NotifyInstanceClosed;
        groupConfig.DiscordNotifyInstanceWarn = NotifyInstanceWarn;
        groupConfig.DiscordNotifyInstanceKick = NotifyInstanceKick;
        groupConfig.DiscordNotifyInstanceAnnouncement = NotifyInstanceAnnouncement;

        // Group Events
        groupConfig.DiscordNotifyGroupUpdate = NotifyGroupUpdate;

        // Invite Events
        groupConfig.DiscordNotifyInviteCreate = NotifyInviteCreate;
        groupConfig.DiscordNotifyInviteAccept = NotifyInviteAccept;
        groupConfig.DiscordNotifyInviteReject = NotifyInviteReject;
        groupConfig.DiscordNotifyJoinRequests = NotifyJoinRequests;

        // Announcement Events
        groupConfig.DiscordNotifyAnnouncementCreate = NotifyAnnouncementCreate;
        groupConfig.DiscordNotifyAnnouncementDelete = NotifyAnnouncementDelete;

        // Gallery Events
        groupConfig.DiscordNotifyGalleryCreate = NotifyGalleryCreate;
        groupConfig.DiscordNotifyGalleryDelete = NotifyGalleryDelete;

        // Post Events
        groupConfig.DiscordNotifyPostCreate = NotifyPostCreate;
        groupConfig.DiscordNotifyPostDelete = NotifyPostDelete;

        SetGroupWebhooks(groupConfig);
        UpdateStatus(groupConfig);
        if (_settingsService.TrySave()) return true;
        StatusMessage = "Could not save webhook settings. Check database access.";
        return false;
    }

    private void SetGroupWebhooks(GroupConfiguration groupConfig)
    {
        groupConfig.DiscordWebhookMemberEvents = WebhookMemberEvents;
        groupConfig.DiscordWebhookRoleEvents = WebhookRoleEvents;
        groupConfig.DiscordWebhookInstanceEvents = WebhookInstanceEvents;
        groupConfig.DiscordWebhookGroupEvents = WebhookGroupEvents;
        groupConfig.DiscordWebhookInviteEvents = WebhookInviteEvents;
        groupConfig.DiscordWebhookAnnouncementEvents = WebhookAnnouncementEvents;
        groupConfig.DiscordWebhookGalleryEvents = WebhookGalleryEvents;
        groupConfig.DiscordWebhookPostEvents = WebhookPostEvents;
    }

    [RelayCommand]
    private void SelectAll() => SetAllEvents(true);

    [RelayCommand]
    private void DeselectAll() => SetAllEvents(false);

    private void SetAllEvents(bool enabled)
    {
        _isLoading = true;
        try
        {
            // User Events
            NotifyUserJoins = enabled;
            NotifyUserLeaves = enabled;
            NotifyUserKicked = enabled;
            NotifyUserBanned = enabled;
            NotifyUserUnbanned = enabled;
            NotifyUserRoleAdd = enabled;
            NotifyUserRoleRemove = enabled;

            // Role Events
            NotifyRoleCreate = enabled;
            NotifyRoleUpdate = enabled;
            NotifyRoleDelete = enabled;

            // Instance Events
            NotifyInstanceCreate = enabled;
            NotifyInstanceDelete = enabled;
            NotifyInstanceOpened = enabled;
            NotifyInstanceClosed = enabled;
            NotifyInstanceWarn = enabled;
            NotifyInstanceKick = enabled;
            NotifyInstanceAnnouncement = enabled;

            // Group Events
            NotifyGroupUpdate = enabled;

            // Invite Events
            NotifyInviteCreate = enabled;
            NotifyInviteAccept = enabled;
            NotifyInviteReject = enabled;
            NotifyJoinRequests = enabled;

            // Announcement Events
            NotifyAnnouncementCreate = enabled;
            NotifyAnnouncementDelete = enabled;

            // Gallery Events
            NotifyGalleryCreate = enabled;
            NotifyGalleryDelete = enabled;

            // Post Events
            NotifyPostCreate = enabled;
            NotifyPostDelete = enabled;
        }
        finally { _isLoading = false; }
        SaveSettings();
    }
}
