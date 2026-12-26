using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VRCGroupTools.Models;

namespace VRCGroupTools.Services;

public interface IAutoCloserService
{
    event EventHandler<AutoCloserEventArgs>? InstanceClosed;
    event EventHandler<string>? StatusChanged;
    event EventHandler<List<GroupInstanceInfo>>? InstancesChecked;
    
    Task StartMonitoringAsync(string groupId);
    void StopMonitoring();
    Task<List<GroupInstanceInfo>> GetActiveInstancesAsync();
    Task<CloseInstanceResult> CloseInstanceAsync(string worldId, string instanceId);
    bool IsMonitoring { get; }
    int ClosedInstanceCount { get; }
}

public class AutoCloserEventArgs : EventArgs
{
    public string InstanceId { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime ClosedAt { get; set; }
}

public class GroupInstanceInfo
{
    public string GroupId { get; set; } = string.Empty;
    public string? OpenedById { get; set; }
    public string? OpenedByName { get; set; }
    public string Location => $"{WorldId}:{InstanceId}";
    public string InstanceId { get; set; } = string.Empty;
    public string WorldId { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public bool AgeGated { get; set; }
    public int UserCount { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string? AccessType { get; set; }
}

public class AutoCloserService : IAutoCloserService, IDisposable
{
    private readonly IVRChatApiService _apiService;
    private readonly ISettingsService _settingsService;

    // Tracks instances we recently closed. VRChat keeps soft-closed instances listed in the
    // group-instances response (and returns 403 "not allowed to close an already closed
    // instance" on a re-close attempt), so we skip them for a cooldown window instead of
    // re-attempting the close every polling cycle.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _recentlyClosedInstances = new();
    private static readonly TimeSpan ClosedInstanceCooldown = TimeSpan.FromMinutes(10);
    private readonly IDiscordWebhookService _discordService;
    
    private readonly ICacheService _cache;
    private sealed record MonitorSession(GroupConfiguration Group, long Generation)
    {
        public CancellationTokenSource Stop { get; } = new();
    }
    private volatile MonitorSession? _session;
    private int _closedInstanceCount;

    public event EventHandler<List<GroupInstanceInfo>>? InstancesChecked;
    public event EventHandler<AutoCloserEventArgs>? InstanceClosed;
    public event EventHandler<string>? StatusChanged;
    
    public bool IsMonitoring => _session != null;
    public DateTime? LastCheckUtc { get; private set; }
    public DateTime? NextCheckUtc { get; private set; }
    public int ClosedInstanceCount => _closedInstanceCount;
    
    public AutoCloserService(
        IVRChatApiService apiService,
        ISettingsService settingsService,
        IDiscordWebhookService discordService,
        ICacheService cache)
    {
        _apiService = apiService;
        _settingsService = settingsService;
        _discordService = discordService;
        _cache = cache;
    }
    
    public async Task StartMonitoringAsync(string groupId)
    {
        StopMonitoring();
        var group = _settingsService.GetGroupConfig(groupId);
        if (group == null || !_settingsService.Settings.AutoCloserEnabled || !_apiService.IsLoggedIn ||
            _apiService.CurrentGroupId != groupId)
        {
            StatusChanged?.Invoke(this, "Select a group and enable automatic closing first.");
            return;
        }

        var session = new MonitorSession(group, _apiService.InvitationSession);
        LastCheckUtc = NextCheckUtc = null;
        _session = session;
        _closedInstanceCount = 0;
        StatusChanged?.Invoke(this, "Checking active instances…");
        await CheckInstancesAsync(session);
        _ = MonitorAsync(session);
    }

    private bool IsCurrent(MonitorSession session) =>
        ReferenceEquals(_session, session) && _apiService.IsLoggedIn &&
        _apiService.InvitationSession == session.Generation && _apiService.CurrentGroupId == session.Group.GroupId &&
        _settingsService.GetGroupConfig(session.Group.GroupId) == session.Group && _settingsService.Settings.AutoCloserEnabled;

    // Only one pass at a time, even if audit lookups run longer than the interval.
    private async Task MonitorAsync(MonitorSession session)
    {
        try
        {
            while (IsCurrent(session))
            {
                var seconds = Math.Max(_settingsService.Settings.AutoCloserCheckIntervalSeconds, 1);
                NextCheckUtc = DateTime.UtcNow.AddSeconds(seconds);
                await Task.Delay(TimeSpan.FromSeconds(seconds), session.Stop.Token);
                if (IsCurrent(session)) await CheckInstancesAsync(session);
            }
        }
        catch (OperationCanceledException) when (session.Stop.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_session, session)) StopMonitoring();
            session.Stop.Dispose();
        }
    }

    public void StopMonitoring()
    {
        var session = _session;
        if (session == null) return;
        _session = null;
        NextCheckUtc = null;
        session.Stop.Cancel();
        StatusChanged?.Invoke(this, "Monitoring stopped");
    }

    public Task<List<GroupInstanceInfo>> GetActiveInstancesAsync() =>
        LoadInstancesAsync(_apiService.CurrentGroupId, preview: true);

    private async Task<List<GroupInstanceInfo>> LoadInstancesAsync(string? groupId, bool preview)
    {
        var instances = new List<GroupInstanceInfo>();
        if (string.IsNullOrEmpty(groupId)) return instances;

        try
        {
            var response = await _apiService.GetGroupInstancesAsync(groupId);
            if (response != null)
            {
                foreach (var instance in response)
                {
                    instances.Add(new GroupInstanceInfo
                    {
                        GroupId = groupId,
                        InstanceId = instance.InstanceId,
                        WorldId = instance.WorldId,
                        WorldName = instance.WorldName,
                        Region = instance.Region,
                        AgeGated = instance.AgeGated,
                        UserCount = instance.UserCount,
                        OwnerId = instance.OwnerId,
                        OwnerName = instance.OwnerName,
                        CreatedAt = instance.CreatedAt,
                        AccessType = instance.AccessType
                    });
                }
            }
        }
        catch (Exception ex)
        {
            LoggingService.Error("AUTO-CLOSER", ex, "Failed to get group instances");
            throw;
        }
        
        var hasWhitelist = _settingsService.GetGroupConfig(groupId)?.AutoCloserWhitelist is { Count: > 0 };
        if (instances.Count > 0 && (hasWhitelist || preview))
            await InstanceOpeners.ResolveAsync(groupId, instances, _cache, _apiService, hasWhitelist);
        return instances;
    }

    public Task<CloseInstanceResult> CloseInstanceAsync(string worldId, string instanceId) =>
        CloseAsync(worldId, instanceId, null);

    private async Task<CloseInstanceResult> CloseAsync(string worldId, string instanceId, Func<bool>? canClose)
    {
        try
        {
            if (string.IsNullOrEmpty(worldId) || string.IsNullOrEmpty(instanceId))
            {
                return CloseInstanceResult.Failed;
            }
            
            LoggingService.Info("AUTO-CLOSER", $"Attempting to close instance: {instanceId}");
            
            var result = canClose == null
                ? await _apiService.CloseGroupInstanceAsync(worldId, instanceId)
                : await _apiService.CloseGroupInstanceGuardedAsync(worldId, instanceId, canClose);
            
            switch (result)
            {
                case CloseInstanceResult.Closed:
                    _closedInstanceCount++;
                    LoggingService.Info("AUTO-CLOSER", $"✓ Successfully closed instance: {instanceId}");
                    break;
                case CloseInstanceResult.AlreadyClosed:
                    // Already in the desired state — log at info, don't count it as a
                    // close we performed and don't fire a Discord "auto-closed" ping.
                    LoggingService.Info("AUTO-CLOSER", $"ℹ Instance already closed (no-op): {instanceId}");
                    break;
                case CloseInstanceResult.Failed:
                default:
                    LoggingService.Warn("AUTO-CLOSER", $"✗ Failed to close instance: {instanceId}");
                    break;
            }
            
            return result;
        }
        catch (Exception ex)
        {
            LoggingService.Error("AUTO-CLOSER", ex, $"Error closing instance: {instanceId}");
            return CloseInstanceResult.Failed;
        }
    }
    
    private async Task CheckInstancesAsync(MonitorSession session)
    {
        var settings = _settingsService.Settings;
        try
        {
            var instances = await LoadInstancesAsync(session.Group.GroupId, preview: false);
            if (!IsCurrent(session)) return;
            int protectedCount = 0, unknown = 0;
            var (allowedRegions, allowedAccess) = Rules(settings);
            foreach (var instance in instances)
            {
                // Skip instances we recently closed — VRChat keeps soft-closed instances
                // listed and returns 403 on re-close, so avoid re-attempting every cycle.
                if (!IsCurrent(session)) return;
                if (IsRecentlyClosed(instance.Location))
                {
                    LoggingService.Debug("AUTO-CLOSER", $"Skipping recently-closed instance: {instance.InstanceId}");
                    continue;
                }

                Task Note(string reasonText,bool closed=false) => CloserNote.RecordAsync(_cache,session.Group.GroupId,instance.Location,
                    instance.OpenedById,reasonText,closed);
                if (session.Group.AutoCloserWhitelist is { Count: > 0 } whitelist)
                {
                    if (instance.OpenedById == null) { unknown++; await Note("Skipped · opener unknown"); continue; }
                    if (whitelist.ContainsKey(instance.OpenedById)) { protectedCount++; await Note("Skipped · whitelisted"); continue; }
                }

                var reason = RuleReason(instance, settings, allowedRegions, allowedAccess);
                if (reason.Length != 0)
                {
                    LoggingService.Warn("AUTO-CLOSER", $"Closing instance: {instance.WorldName} ({instance.InstanceId}) - {reason}");
                    
                    // Read the current list again after the API rate-limit wait.
                    bool CanClose() => IsCurrent(session) &&
                        (session.Group.AutoCloserWhitelist is not { Count: > 0 } current ||
                         instance.OpenedById != null && !current.ContainsKey(instance.OpenedById));
                    var closeResult = await CloseAsync(instance.WorldId, instance.InstanceId, CanClose);
                    await Note($"{closeResult} · {reason}",closeResult==CloseInstanceResult.Closed);
                    if (!IsCurrent(session)) return;
                    
                    if (closeResult == CloseInstanceResult.Closed)
                    {
                        MarkInstanceClosed(instance.Location);

                        var eventArgs = new AutoCloserEventArgs
                        {
                            InstanceId = instance.InstanceId,
                            WorldName = instance.WorldName,
                            Reason = reason,
                            ClosedAt = DateTime.UtcNow
                        };
                        
                        InstanceClosed?.Invoke(this, eventArgs);
                        
                        // Send Discord notification
                        if (settings.AutoCloserNotifyDiscord && _discordService.IsConfigured)
                        {
                            await SendDiscordNotificationAsync(instance, reason);
                        }
                    }
                    else if (closeResult == CloseInstanceResult.AlreadyClosed)
                    {
                        // Already in the desired (closed) state — record it so we skip
                        // re-attempting during the cooldown window. We do NOT count it
                        // as a close we performed and do NOT ping Discord.
                        MarkInstanceClosed(instance.Location);
                        LoggingService.Info("AUTO-CLOSER", $"Instance was already closed, skipping: {instance.InstanceId}");
                    }
                    
                    // Rate limit between close attempts
                    await Task.Delay(1000);
                }
            }
            
            if (!IsCurrent(session)) return;
            InstancesChecked?.Invoke(this, instances.Where(i => !IsRecentlyClosed(i.Location)).ToList());
            var summary = $"Checked {instances.Count}  ·  Whitelisted {protectedCount}";
            if (unknown > 0) summary += $"  ·  {unknown} awaiting opener verification. Check audit access.";
            LastCheckUtc = DateTime.UtcNow;
            StatusChanged?.Invoke(this, summary);
        }
        catch (Exception ex)
        {
            if (!IsCurrent(session)) return;
            LoggingService.Error("AUTO-CLOSER", ex, "Error during instance check");
            StatusChanged?.Invoke(this, $"✗ Error: {ex.Message}");
        }
    }
    
    /// <summary>
    /// Returns true if the given instance was closed within the cooldown window, so the
    /// auto-closer skips re-attempting it (VRChat keeps soft-closed instances listed).
    /// </summary>
    private bool IsRecentlyClosed(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return false;
        return _recentlyClosedInstances.TryGetValue(instanceId, out var closedAt) &&
               (DateTime.UtcNow - closedAt) < ClosedInstanceCooldown;
    }

    /// <summary>
    /// Records a successful close so the instance is skipped during the cooldown window.
    /// Also prunes stale entries to keep the dictionary small.
    /// </summary>
    private void MarkInstanceClosed(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return;
        _recentlyClosedInstances[instanceId] = DateTime.UtcNow;

        var cutoff = DateTime.UtcNow - ClosedInstanceCooldown;
        foreach (var kvp in _recentlyClosedInstances)
        {
            if (kvp.Value < cutoff)
                _recentlyClosedInstances.TryRemove(kvp.Key, out _);
        }
    }

    /// <summary>
    /// Normalizes access type values so both the app's vocabulary (members/plus/public)
    /// and VRChat's raw values (group/group_fof/friends/private) compare consistently.
    /// </summary>
    private static string? NormalizeAccess(string? access)
    {
        var value = (access ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "members" or "group" => "group",
            "plus" or "group_fof" => "plus",
            "public" => "public",
            "friends" => "friends",
            "private" => "private",
            _ => value.Length > 0 ? value : null
        };
    }
    
    private static (List<string>?, List<string>?) Rules(AppSettings settings)
    {
        var allowedRegions = string.IsNullOrWhiteSpace(settings.AutoCloserAllowedRegions)
            ? null
            : settings.AutoCloserAllowedRegions.Split(',').Select(r => r.Trim().ToLower()).ToList();

        var allowedAccess = string.IsNullOrWhiteSpace(settings.AutoCloserAllowedAccessTypes)
            ? null
            : settings.AutoCloserAllowedAccessTypes.Split(',').Select(a => a.Trim().ToLower()).Where(a => a.Length > 0).ToList();

        return (allowedRegions, allowedAccess);
    }

    internal static string Explain(GroupInstanceInfo instance, AppSettings settings)
    {
        var (regions, access) = Rules(settings);
        var reason = RuleReason(instance, settings, regions, access);
        return reason == "" ? "Passes saved rules" : "Matches close rule · " + reason;
    }

    private static string RuleReason(GroupInstanceInfo instance, AppSettings settings, List<string>? allowedRegions, List<string>? allowedAccess)
    {
        var shouldClose = false;
        var reason = "";

        // Check age gate requirement
        if (settings.AutoCloserRequireAgeGate && !instance.AgeGated)
        {
            shouldClose = true;
            reason = "Instance is not age-gated (18+)";
        }

        // Check region restriction
        if (!shouldClose && allowedRegions != null && allowedRegions.Count > 0)
        {
            if (!IsRegionAllowed(instance.Region, allowedRegions))
            {
                shouldClose = true;
                reason = $"Instance region '{instance.Region}' is not in allowed regions";
            }
        }

        // Check access type restriction (e.g., only allow Group / Group+, close Public)
        if (!shouldClose && allowedAccess != null && allowedAccess.Count > 0)
        {
            if (!IsAccessAllowed(instance.AccessType, allowedAccess))
            {
                shouldClose = true;
                reason = $"Instance access '{instance.AccessType ?? "unknown"}' is not in allowed access types";
            }
        }

        return reason;
    }

    private static bool IsAccessAllowed(string? access, List<string> allowed)
    {
        var normalized = NormalizeAccess(access);
        // Leave instances with an unknown/missing access type alone — safer not to close what we can't identify
        if (normalized == null)
        {
            return true;
        }
        return allowed.Any(a => NormalizeAccess(a) == normalized);
    }

    /// <summary>
    /// Normalizes a region value so "us_west", "us-west" and "US West" all compare
    /// consistently as "us_west".
    /// </summary>
    private static string? NormalizeRegion(string? region)
    {
        var value = (region ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0) return null;
        value = value.Replace('-', '_').Replace(' ', '_');
        while (value.Contains("__")) value = value.Replace("__", "_");
        return value;
    }

    /// <summary>
    /// True if the instance's region is within the allowed set. Handles the fine-grained
    /// US regions (us_west / us_east) and keeps legacy "us" settings working by treating
    /// them as a prefix covering both US sub-regions. A null/empty allowed list means
    /// "allow all".
    /// </summary>
    private static bool IsRegionAllowed(string? region, List<string>? allowed)
    {
        if (allowed == null || allowed.Count == 0) return true;
        var r = NormalizeRegion(region);
        if (r == null) return false;
        return allowed.Any(a =>
        {
            var allowedRegion = NormalizeRegion(a);
            if (allowedRegion == null) return false;
            // Exact match, or the instance region is a sub-region of an allowed one
            // (so a legacy "us" still covers "us_west" / "us_east").
            return r == allowedRegion
                || r.StartsWith(allowedRegion + "_", StringComparison.Ordinal);
        });
    }
    
    private async Task SendDiscordNotificationAsync(GroupInstanceInfo instance, string reason)
    {
        try
        {
            if (_discordService is DiscordWebhookService discordSvc)
            {
                // Build description with instance details
                var description = $"An instance was automatically closed by VRCGT Auto Closer\n\n" +
                    $"**World:** {instance.WorldName}\n" +
                    $"**Region:** {instance.Region}\n" +
                    $"**Age Gated:** {(instance.AgeGated ? "Yes" : "No")}\n" +
                    $"**Reason:** {reason}\n" +
                    $"**Instance ID:** `{instance.InstanceId}`";
                
                await discordSvc.SendMessageAsync("🚫 Instance Auto-Closed", description, 0xFF5722, null, instance.GroupId);
            }
        }
        catch (Exception ex)
        {
            LoggingService.Error("AUTO-CLOSER", ex, "Failed to send Discord notification");
        }
    }
    
    public void Dispose()
    {
        StopMonitoring();
    }
}
