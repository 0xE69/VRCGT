using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class AutoCloserViewModel : ObservableObject
{
    private readonly IAutoCloserService _autoCloserService;
    private readonly ISettingsService _settingsService;
    private readonly IVRChatApiService _apiService;

    [ObservableProperty]
    private bool _autoCloserEnabled;

    [ObservableProperty]
    private bool _autoCloserRequireAgeGate;

    [ObservableProperty]
    private int _autoCloserCheckIntervalSeconds;

    [ObservableProperty]
    private bool _autoCloserNotifyDiscord;

    [ObservableProperty]
    private string _autoCloserAllowedRegions = string.Empty;

    [ObservableProperty]
    private string _autoCloserAllowedAccessTypes = string.Empty;

    // Access-type checkboxes (checked = allowed to stay open). Backed by the
    // comma-separated AutoCloserAllowedAccessTypes setting via Build/Apply helpers.
    [ObservableProperty]
    private bool _allowAccessGroup;

    [ObservableProperty]
    private bool _allowAccessGroupPlus;

    [ObservableProperty]
    private bool _allowAccessPublic;

    // Region checkboxes (checked = allowed to stay open).
    // VRChat reports US regions as us_west / us_east (not a single "us").
    [ObservableProperty]
    private bool _allowRegionUsWest;

    [ObservableProperty]
    private bool _allowRegionUsEast;

    [ObservableProperty]
    private bool _allowRegionEu;

    [ObservableProperty]
    private bool _allowRegionJp;

    [ObservableProperty]
    private bool _isMonitoring;

    [ObservableProperty]
    private string _statusMessage = "Auto Closer is not active";

    [ObservableProperty]
    private int _closedInstanceCount;

    [ObservableProperty]
    private ObservableCollection<GroupInstanceDisplayItem> _activeInstances = new();

    [ObservableProperty]
    private bool _isLoadingInstances;

    public AutoCloserViewModel(
        IAutoCloserService autoCloserService,
        ISettingsService settingsService,
        IVRChatApiService apiService,
        ICacheService cache)
    {
        _autoCloserService = autoCloserService;
        _settingsService = settingsService;
        _apiService = apiService;
        _cache = cache;

        _autoCloserService.StatusChanged += (s, status) =>
        {
            StatusMessage = status;
            IsMonitoring = _autoCloserService.IsMonitoring;
            ClosedInstanceCount = _autoCloserService.ClosedInstanceCount;
        };

        _autoCloserService.InstancesChecked += (_, instances) =>
        {
            if (_group != null && instances.All(i => i.GroupId == _group.GroupId))
                ShowInstances(instances);
        };

        LoadSettings();
        RefreshGroup(_settingsService.CurrentGroupId);
    }

    private void LoadSettings()
    {
        var settings = _settingsService.Settings;
        AutoCloserEnabled = settings.AutoCloserEnabled;
        AutoCloserRequireAgeGate = settings.AutoCloserRequireAgeGate;
        AutoCloserCheckIntervalSeconds = settings.AutoCloserCheckIntervalSeconds;
        AutoCloserNotifyDiscord = settings.AutoCloserNotifyDiscord;
        AutoCloserAllowedRegions = settings.AutoCloserAllowedRegions;
        AutoCloserAllowedAccessTypes = settings.AutoCloserAllowedAccessTypes;
        ApplyAccessCheckboxes(settings.AutoCloserAllowedAccessTypes);
        ApplyRegionCheckboxes(settings.AutoCloserAllowedRegions);
        IsMonitoring = _autoCloserService.IsMonitoring;
        ClosedInstanceCount = _autoCloserService.ClosedInstanceCount;
    }

    [RelayCommand]
    private void SaveSettings() => TrySaveSettings();

    private bool TrySaveSettings()
    {
        try
        {
            var settings = _settingsService.Settings;
            settings.AutoCloserEnabled = AutoCloserEnabled;
            settings.AutoCloserRequireAgeGate = AutoCloserRequireAgeGate;
            settings.AutoCloserCheckIntervalSeconds = AutoCloserCheckIntervalSeconds;
            settings.AutoCloserNotifyDiscord = AutoCloserNotifyDiscord;
            var regionCsv = BuildRegionCsv();
            var accessCsv = BuildAccessCsv();
            AutoCloserAllowedRegions = regionCsv;
            AutoCloserAllowedAccessTypes = accessCsv;
            settings.AutoCloserAllowedRegions = regionCsv;
            settings.AutoCloserAllowedAccessTypes = accessCsv;

            if (!AutoCloserEnabled) _autoCloserService.StopMonitoring();
            if (!_settingsService.TrySave())
            {
                _autoCloserService.StopMonitoring();
                StatusMessage = "Unable to save settings. Monitoring stopped.";
                return false;
            }
            StatusMessage = "✓ Settings saved successfully!";
            LoggingService.Info("AUTO-CLOSER-VM", "Settings saved");
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Failed to save settings: {ex.Message}";
            LoggingService.Error("AUTO-CLOSER-VM", ex, "Failed to save settings");
            return false;
        }
    }

    // --- Access / region checkbox helpers (bridge to the comma-separated settings) ---

    private static HashSet<string> ParseCsvSet(string csv)
    {
        return (csv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant())
            .ToHashSet();
    }

    private void ApplyAccessCheckboxes(string csv)
    {
        var set = ParseCsvSet(csv);
        AllowAccessGroup = set.Contains("group") || set.Contains("members");
        AllowAccessGroupPlus = set.Contains("plus") || set.Contains("group_fof");
        AllowAccessPublic = set.Contains("public");
    }

    private void ApplyRegionCheckboxes(string csv)
    {
        var set = ParseCsvSet(csv);
        AllowRegionUsWest = set.Contains("us_west");
        AllowRegionUsEast = set.Contains("us_east");
        // Back-compat: older settings stored a single "us" — treat it as both US regions.
        if (set.Contains("us"))
        {
            AllowRegionUsWest = true;
            AllowRegionUsEast = true;
        }
        AllowRegionEu = set.Contains("eu");
        AllowRegionJp = set.Contains("jp");
    }

    private string BuildAccessCsv()
    {
        var list = new List<string>();
        if (AllowAccessGroup) list.Add("group");
        if (AllowAccessGroupPlus) list.Add("plus");
        if (AllowAccessPublic) list.Add("public");
        return string.Join(",", list);
    }

    private string BuildRegionCsv()
    {
        var list = new List<string>();
        if (AllowRegionUsWest) list.Add("us_west");
        if (AllowRegionUsEast) list.Add("us_east");
        if (AllowRegionEu) list.Add("eu");
        if (AllowRegionJp) list.Add("jp");
        return string.Join(",", list);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleMonitoringAsync()
    {
        try
        {
            if (IsMonitoring)
            {
                _autoCloserService.StopMonitoring();
                IsMonitoring = false;
                StatusMessage = "⏸ Monitoring stopped";
            }
            else
            {
                var groupId = _apiService.CurrentGroupId;
                if (string.IsNullOrEmpty(groupId))
                {
                    StatusMessage = "⚠ Please set a Group ID first";
                    return;
                }

                // Save settings first
                if (!TrySaveSettings()) return;

                await _autoCloserService.StartMonitoringAsync(groupId);
                IsMonitoring = _autoCloserService.IsMonitoring;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Error: {ex.Message}";
            LoggingService.Error("AUTO-CLOSER-VM", ex, "Failed to toggle monitoring");
        }
    }

    [RelayCommand]
    private async Task RefreshInstancesAsync()
    {
        var version = ++_refreshVersion;
        try
        {
            IsLoadingInstances = true;
            var instances = await _autoCloserService.GetActiveInstancesAsync();
            if (version != _refreshVersion || _group == null || instances.Any(i => i.GroupId != _group.GroupId)) return;
            ShowInstances(instances);
            StatusMessage = $"Found {instances.Count} active instances";
        }
        catch (Exception ex)
        {
            if (version == _refreshVersion) StatusMessage = $"Failed to load instances: {ex.Message}";
            LoggingService.Error("AUTO-CLOSER-VM", ex, "Failed to refresh instances");
        }
        finally
        {
            if (version == _refreshVersion) IsLoadingInstances = false;
        }
    }

    private void ShowInstances(List<GroupInstanceInfo> instances)
    {
        _lastInstances = instances;
        ActiveInstances.Clear();
        foreach (var instance in instances)
        {
            var access = (instance.AccessType ?? string.Empty).Trim().ToLowerInvariant();
            var (accessDisplay, accessColor) = access switch
            {
                "members" or "group" => ("Group", "#4CAF50"),
                "plus" or "group_fof" => ("Group+", "#4CAF50"),
                "public" => ("Public", "#F44336"),
                "friends" => ("Friends", "#FF9800"),
                "private" => ("Private", "#9E9E9E"),
                _ => ("—", "#888")
            };

            var opener = instance.OpenedByName;
            var label = "Opener unavailable";
            if (instance.OpenedById is { } id)
            {
                if (string.IsNullOrWhiteSpace(opener) || opener == "Unknown") opener = id;
                label = _group?.AutoCloserWhitelist?.ContainsKey(id) == true
                    ? $"Whitelisted  ·  {opener}" : $"Opened by {opener}";
            }
            else if (WhitelistedMembers.Count > 0) label = "Waiting for opener  ·  Kept open";

            if (WhitelistedMembers.Count == 0 || (instance.OpenedById is { } openerId &&
                _group?.AutoCloserWhitelist?.ContainsKey(openerId) != true))
                label += " · " + AutoCloserService.Explain(instance, _settingsService.Settings);

            var displayItem = new GroupInstanceDisplayItem
            {
                InstanceId = instance.InstanceId,
                WorldId = instance.WorldId,
                WorldName = instance.WorldName,
                Region = instance.Region,
                AgeGated = instance.AgeGated,
                UserCount = instance.UserCount,
                OpenerLabel = label,
                OpenedById = instance.OpenedById,
                CreatedAt = instance.CreatedAt,
                AgeGatedDisplay = instance.AgeGated ? "✓ 18+" : "✗ No",
                AgeGatedColor = instance.AgeGated ? "#4CAF50" : "#F44336",
                AccessType = instance.AccessType ?? string.Empty,
                AccessDisplay = accessDisplay,
                AccessColor = accessColor
            };

            ActiveInstances.Add(displayItem);
        }
    }

    [RelayCommand]
    private async Task CloseInstanceAsync(GroupInstanceDisplayItem item)
    {
        try
        {
            StatusMessage = $"Closing instance {item.InstanceId}...";
            
            var result = await _autoCloserService.CloseInstanceAsync(item.WorldId, item.InstanceId);
            
            switch (result)
            {
                case CloseInstanceResult.Closed:
                    StatusMessage = $"✓ Instance closed successfully";
                    await RefreshInstancesAsync();
                    break;
                case CloseInstanceResult.AlreadyClosed:
                    StatusMessage = $"ℹ Instance was already closed";
                    await RefreshInstancesAsync();
                    break;
                case CloseInstanceResult.Failed:
                default:
                    StatusMessage = "✗ Failed to close instance";
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"✗ Error: {ex.Message}";
            LoggingService.Error("AUTO-CLOSER-VM", ex, $"Failed to close instance {item.InstanceId}");
        }
    }
}

public class GroupInstanceDisplayItem
{
    public string InstanceId { get; set; } = string.Empty;
    public string WorldId { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public bool AgeGated { get; set; }
    public int UserCount { get; set; }
    public string OpenerLabel { get; set; } = string.Empty;
    public string? OpenedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public string AgeGatedDisplay { get; set; } = string.Empty;
    public string AgeGatedColor { get; set; } = "#888";
    public string AccessType { get; set; } = string.Empty;
    public string AccessDisplay { get; set; } = string.Empty;
    public string AccessColor { get; set; } = "#888";
}
