using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Timers;
using System.Linq;
using Timer = System.Timers.Timer;

namespace VRCGroupTools.Services;

public interface IAuditLogService
{
    event EventHandler<List<AuditLogEntry>>? NewLogsReceived;
    event EventHandler<string>? StatusChanged;
    event EventHandler<FetchProgressEventArgs>? FetchProgressChanged;
    
    Task StartPollingAsync(string groupId);
    Task LoadPausedGroupAsync(string groupId);
    void StopPolling();
    Task<List<AuditLogEntry>> GetAllLogsAsync();
    Task<List<AuditLogEntry>> SearchLogsAsync(string? searchQuery = null, string? eventType = null, DateTime? fromDate = null, DateTime? toDate = null);
    Task<List<AuditLogEntry>> FetchHistoricalLogsAsync(int maxPages = 100);
    Task RefreshLogsAsync();
    bool IsPolling { get; }
    int TotalLogCount { get; }
}

public class FetchProgressEventArgs : EventArgs
{
    public int PagesFetched { get; set; }
    public int TotalLogsFetched { get; set; }
}

public class AuditLogService : IAuditLogService, IDisposable
{
    private readonly IVRChatApiService _apiService;
    private readonly ICacheService _cacheService;
    private readonly IDiscordWebhookService _discordService;
    private readonly ISecurityMonitorService? _securityMonitor;
    private readonly ISettingsService _settingsService;
    private Timer? _pollingTimer;
    private string? _currentGroupId;
    private volatile bool _isPolling;
    private int _generation;
    private readonly object _lifecycle = new();
    public DateTime? LastCheckUtc { get; private set; }
    public DateTime? NextCheckUtc { get; private set; }
    public bool CheckFailed { get; private set; }
    public string? LastFailure { get; private set; }
    public DateTime? LastDeliveryUtc { get; private set; }
    public int DeliveryPending { get; private set; }
    public int DeliveryConfirmed { get; private set; }
    public int DeliveryFailures { get; private set; }
    private int _totalLogCount;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly SemaphoreSlim _deliveryGate = new(1, 1);
    private CancellationTokenSource? _deliveryStop;

    public event EventHandler<List<AuditLogEntry>>? NewLogsReceived;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<FetchProgressEventArgs>? FetchProgressChanged;

    public bool IsPolling => _isPolling;
    public int TotalLogCount => _totalLogCount;

    public AuditLogService(IVRChatApiService apiService, ICacheService cacheService, IDiscordWebhookService discordService, ISettingsService settingsService, ISecurityMonitorService? securityMonitor = null)
    {
        _apiService = apiService;
        _cacheService = cacheService;
        _discordService = discordService;
        _settingsService = settingsService;
        _securityMonitor = securityMonitor;
    }

    public Task StartPollingAsync(string groupId) => SelectGroupAsync(groupId, true);
    public Task LoadPausedGroupAsync(string groupId) => SelectGroupAsync(groupId, false);

    private async Task SelectGroupAsync(string groupId, bool start)
    {
        int generation;
        lock (_lifecycle)
        {
            generation = Interlocked.Increment(ref _generation);
            StopTimer();
            if (groupId != _currentGroupId)
            {
                LastCheckUtc = LastDeliveryUtc = null;
                DeliveryPending = DeliveryConfirmed = DeliveryFailures = 0;
                CheckFailed = false;
                LastFailure = null;
            }
            _currentGroupId = groupId;
        }
        
        // Get count from database
        var count = await _cacheService.GetAuditLogCountAsync(groupId);
        if (generation != _generation) return;
        _totalLogCount = count;
        Console.WriteLine($"[AUDIT-SVC] Database has {_totalLogCount} cached audit logs for this group");
        StatusChanged?.Invoke(this, $"Loading {_totalLogCount} cached logs from database...");
        
        // Load cached logs and notify UI
        var cachedLogs = await _cacheService.LoadAuditLogsAsync(groupId);
        if (generation != _generation) return;
        Console.WriteLine($"[AUDIT-SVC] Loaded {cachedLogs.Count} logs from cache");
        
        if (cachedLogs.Count > 0)
        {
            NewLogsReceived?.Invoke(this, cachedLogs);
            StatusChanged?.Invoke(this, $"✓ Loaded {cachedLogs.Count} cached logs from database");
        }
        else
        {
            StatusChanged?.Invoke(this, "No cached logs. Click 'Fetch History' to download.");
        }

        // Don't send unsent logs on initial load - only send newly fetched logs going forward
        // This prevents spamming Discord with old logs when app starts

        // Start polling timer with configurable interval
        var interval = TimeSpan.FromSeconds(Math.Max(1, _settingsService.Settings.AuditLogPollingIntervalSeconds));
        lock (_lifecycle)
        {
            if (!start || generation != _generation) return;
            _pollingTimer = new Timer(interval.TotalMilliseconds);
            _pollingTimer.Elapsed += async (_, _) =>
            {
                if (generation != _generation) return;
                NextCheckUtc = DateTime.UtcNow + interval;
                await PollForNewLogsAsync(generation);
            };
            NextCheckUtc = DateTime.UtcNow + interval;
            _deliveryStop = new CancellationTokenSource();
            _isPolling = true;
            _pollingTimer.Start();
        }

        // Do an initial poll
        Console.WriteLine("[AUDIT-SVC] Starting initial poll...");
        StatusChanged?.Invoke(this, $"▶ Polling active - auto-checking every {_settingsService.Settings.AuditLogPollingIntervalSeconds}s | Total: {_totalLogCount} logs");
        await PollForNewLogsAsync(generation);
        
        Console.WriteLine($"[AUDIT-SVC] Polling timer started ({_settingsService.Settings.AuditLogPollingIntervalSeconds} second interval)");
    }

    public void StopPolling()
    {
        Console.WriteLine("[AUDIT-SVC] StopPolling() called");
        lock (_lifecycle)
        {
            Interlocked.Increment(ref _generation);
            StopTimer();
        }
        StatusChanged?.Invoke(this, $"⏸ Polling stopped | Total: {_totalLogCount} logs in database");
    }

    private void StopTimer()
    {
        _pollingTimer?.Stop();
        _pollingTimer?.Dispose();
        _pollingTimer = null;
        _isPolling = false;
        _deliveryStop?.Cancel();
        _deliveryStop?.Dispose();
        _deliveryStop = null;
        Console.WriteLine("[AUDIT-SVC] Polling stopped");
        NextCheckUtc = null;
    }

    public async Task<List<AuditLogEntry>> GetAllLogsAsync()
    {
        if (string.IsNullOrEmpty(_currentGroupId)) return new List<AuditLogEntry>();
        return await _cacheService.LoadAuditLogsAsync(_currentGroupId);
    }

    public async Task<List<AuditLogEntry>> SearchLogsAsync(
        string? searchQuery = null, 
        string? eventType = null, 
        DateTime? fromDate = null, 
        DateTime? toDate = null)
    {
        if (string.IsNullOrEmpty(_currentGroupId)) return new List<AuditLogEntry>();
        return await _cacheService.SearchAuditLogsAsync(_currentGroupId, searchQuery, eventType, fromDate, toDate);
    }

    public async Task RefreshLogsAsync()
    {
        await PollForNewLogsAsync(_generation);
    }

    // Accessed only under _pollGate. Keep following the live head even while filling
    // a large gap. The offset is relative to HeadId so new arrivals cannot displace it.
    private sealed record CatchUp(string HeadId, int NextOffset, DateTime Since);
    private readonly Dictionary<string, DateTime> _liveWatermarks = new();

    private async Task<(List<AuditLogEntry> Logs, CatchUp? Next)> FetchLiveBatchAsync(
        string groupId, int generation, DateTime since, HashSet<string> existingIds, CatchUp? pending)
    {
        const int pageSize = 100, pageLimit = 5;
        if (pending != null) since = pending.Since;
        var logs = new List<AuditLogEntry>();
        var seen = new HashSet<string>();
        var offset = 0;
        for (var page = 0; page < pageLimit; page++)
        {
            if (page > 0) await Task.Delay(1000); // Same pacing as history.
            if (generation != _generation || groupId != _currentGroupId) return ([], null);
            var rows = await FetchLogsFromApiAsync(groupId, pageSize, offset);
            if (generation != _generation || groupId != _currentGroupId) return ([], null);
            if (rows.Count == 0) return (logs, null);

            var before = seen.Count;
            foreach (var row in rows)
            {
                // Preserve normal first-page behavior. Never treat the historical
                // tail of an extra page as live events, even on a sparse cache.
                if (seen.Add(row.Id) && (page == 0 || row.CreatedAt >= since))
                    logs.Add(row);
            }
            if (rows.Count == pageSize && before == seen.Count)
                throw new AuditLogFetchException("VRChat repeated a full audit page. Catch-up will retry.");

            // Without a prior checkpoint, seed from the first page only. Include
            // timestamp ties across pages because several actions can share a second.
            if (since == DateTime.MinValue || rows.Count < pageSize ||
                rows.Any(r => r.CreatedAt != DateTime.MinValue && r.CreatedAt < since) ||
                (page == 0 && pending == null && rows.All(r => existingIds.Contains(r.Id))))
                return (logs, null);

            var headIndex = pending == null ? -1 : rows.FindIndex(r => r.Id == pending.HeadId);
            offset += headIndex < 0 ? rows.Count : Math.Max(rows.Count, headIndex + pending!.NextOffset);
            if (headIndex >= 0) pending = null;
        }
        return (logs, new CatchUp(logs[0].Id, offset, since));
    }

    private async Task PollForNewLogsAsync(int generation)
    {
        var groupId = _currentGroupId;
        if (string.IsNullOrEmpty(groupId))
        {
            Console.WriteLine("[AUDIT-SVC] PollForNewLogsAsync: No group ID set, skipping");
            return;
        }

        // Timer and manual refresh must not both dispatch the same uncached events.
        Task delivery = Task.CompletedTask;
        await _pollGate.WaitAsync();
        try
        {
            if (generation != _generation || groupId != _currentGroupId) return;
            Console.WriteLine($"[AUDIT-SVC] Polling VRChat API for new audit logs (group: {groupId})...");
            StatusChanged?.Invoke(this, "🔍 Checking VRChat API for new audit logs...");

            // Get existing log IDs before fetch
            var existingLogs = await _cacheService.LoadAuditLogsAsync(groupId);
            var existingIds = new HashSet<string>(existingLogs.Select(l => l.Id));
            if (generation != _generation) return;

            var started = DateTime.UtcNow;
            if (!_liveWatermarks.TryGetValue(groupId, out var since))
                since = existingLogs.Where(l => l.CreatedAt <= started).Select(l => l.CreatedAt).DefaultIfEmpty().Max();
            var cursorKey = $"audit_live_cursor_v1_{groupId}";
            var stored = await _cacheService.LoadAsync<JsonElement?>(cursorKey);
            var pending = stored?.Deserialize<CatchUp>();
            var (newLogs, next) = await FetchLiveBatchAsync(groupId, generation, since, existingIds, pending);
            if (generation != _generation || groupId != _currentGroupId) return;
            LastCheckUtc = DateTime.UtcNow;
            CheckFailed = false;
            LastFailure = null;
            Console.WriteLine($"[AUDIT-SVC] API returned {newLogs.Count} log entries");
            
            if (newLogs.Count > 0)
            {
                // Find truly new logs (not in existing) AND not older than configured max age
                var maxAgeMinutes = _settingsService.Settings.AuditLogDiscordNotificationMaxAgeMinutes;
                var cutoffTime = DateTime.UtcNow.AddMinutes(-maxAgeMinutes);
                var trulyNewLogs = newLogs.Where(l => l.CreatedAt >= cutoffTime && !existingIds.Contains(l.Id)).ToList();
                Console.WriteLine($"[AUDIT-SVC] Found {trulyNewLogs.Count} new logs within last {maxAgeMinutes} minutes");
                
                // SQLite stores events and settings separately. Preserve the original
                // watermark before the first partial append so even a crash between
                // writes restarts at a safe overlap, never beyond an unsaved page.
                if (next != null && pending == null)
                    await _cacheService.SaveAsync(cursorKey, JsonSerializer.SerializeToElement(new CatchUp("", 0, since)));
                if (generation != _generation || groupId != _currentGroupId) return;
                var savedCount = await _cacheService.AppendAuditLogsAsync(groupId, newLogs);
                var newest = newLogs.Where(l => l.CreatedAt <= started).Select(l => l.CreatedAt).DefaultIfEmpty().Max();
                _liveWatermarks[groupId] = newest > since ? newest : since;
                var updatedCount = await _cacheService.GetAuditLogCountAsync(groupId);
                if (generation != _generation) return;
                _totalLogCount = updatedCount;
                Console.WriteLine($"[AUDIT-SVC] Saved {savedCount} new entries (duplicates skipped). Total in DB: {_totalLogCount}");
                
                if (generation != _generation || groupId != _currentGroupId) return;
                // Parsing/history must have no moderation side effects. Security has its own
                // persistent event-ID deduplication and action-specific time windows; Discord's
                // max notification age must not control security monitoring.
                foreach (var log in newLogs.Where(l => !existingIds.Contains(l.Id)).OrderBy(l => l.CreatedAt))
                {
                    if (!_isPolling || generation != _generation || groupId != _currentGroupId) break;
                    await TrackSecurityActionAsync(log, groupId, generation);
                }
                if (trulyNewLogs.Count > 0)
                {
                    CancellationToken token;
                    lock (_lifecycle)
                        token = generation == _generation && _deliveryStop != null
                            ? _deliveryStop.Token : new CancellationToken(true);
                    if (!token.IsCancellationRequested)
                        delivery = SendNewDiscordLogsAsync(groupId, trulyNewLogs, generation, token);
                }

                if (generation != _generation || groupId != _currentGroupId) return;
                // Only advance after the batch is durable. Re-reading an overlap on
                // restart is harmless because cached IDs are excluded from dispatch.
                if (next != null)
                    await _cacheService.SaveAsync(cursorKey, JsonSerializer.SerializeToElement(next));
                else if (pending != null)
                    await _cacheService.DeleteAsync(cursorKey);

                // Reload from database and notify
                var allLogs = await _cacheService.LoadAuditLogsAsync(groupId);
                if (generation != _generation || groupId != _currentGroupId) return;
                NewLogsReceived?.Invoke(this, allLogs);
                
                if (next != null)
                    StatusChanged?.Invoke(this, $"Catching up on audit events. More pages pending | Total: {_totalLogCount} logs");
                else if (savedCount > 0)
                {
                    StatusChanged?.Invoke(this, $"✓ Found {savedCount} new entries | Total: {_totalLogCount} logs");
                }
                else
                {
                    StatusChanged?.Invoke(this, $"✓ Up to date | Total: {_totalLogCount} logs");
                }
            }
            else
            {
                if (since == DateTime.MinValue) _liveWatermarks[groupId] = started;
                Console.WriteLine("[AUDIT-SVC] Audit check succeeded with an empty results array");
                StatusChanged?.Invoke(this, $"✓ No new logs from API | Total: {_totalLogCount} logs");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AUDIT-SVC] ERROR polling: {ex.Message}");
            Console.WriteLine($"[AUDIT-SVC] Stack trace: {ex.StackTrace}");
            if (generation != _generation || groupId != _currentGroupId) return;
            LastCheckUtc = DateTime.UtcNow;
            CheckFailed = true;
            LastFailure = ex is AuditLogFetchException ? ex.Message : "Audit check failed. Review Audit logs.";
            LoggingService.Warn("AUDIT-SVC", ex is AuditLogFetchException ? LastFailure : ex.GetType().Name);
            StatusChanged?.Invoke(this, $"✗ Audit check failed: {ex.Message} Cached logs retained ({_totalLogCount})."
                + (_isPolling ? " Will check again on a scheduled poll." : ""));
        }
        finally
        {
            // New polls and security checks must continue during a Discord cooldown.
            _pollGate.Release();
            try { await delivery; }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Console.WriteLine($"[AUDIT-SVC] Discord batch failed ({error.GetType().Name}).");
            }
        }
    }

    public async Task<List<AuditLogEntry>> FetchHistoricalLogsAsync(int maxPages = 100)
    {
        var groupId = _currentGroupId;
        if (string.IsNullOrEmpty(groupId))
        {
            Console.WriteLine("[AUDIT-SVC] FetchHistoricalLogsAsync: No group ID set");
            return new List<AuditLogEntry>();
        }

        Console.WriteLine($"[AUDIT-SVC] FetchHistoricalLogsAsync starting (max {maxPages} pages, 100 logs per page)");
        StatusChanged?.Invoke(this, "📥 Starting historical fetch from VRChat API...");

        var allNewLogs = new List<AuditLogEntry>();
        int page = 0;
        int pageSize = 100;
        bool hasMore = true;
        int totalSaved = 0;

        while (hasMore && page < maxPages)
        {
            Console.WriteLine($"[AUDIT-SVC] Fetching page {page + 1}/{maxPages} (offset: {page * pageSize})...");
            StatusChanged?.Invoke(this, $"📥 Fetching page {page + 1}/{maxPages}... ({allNewLogs.Count} fetched, {totalSaved} new)");
            
            // Emit progress
            FetchProgressChanged?.Invoke(this, new FetchProgressEventArgs 
            { 
                PagesFetched = page + 1, 
                TotalLogsFetched = allNewLogs.Count 
            });
            
            List<AuditLogEntry> logs;
            try
            {
                logs = await FetchLogsFromApiAsync(groupId, pageSize, page * pageSize);
            }
            catch (Exception ex)
            {
                if (groupId == _currentGroupId)
                {
                    _totalLogCount = await _cacheService.GetAuditLogCountAsync(groupId);
                    NewLogsReceived?.Invoke(this, await _cacheService.LoadAuditLogsAsync(groupId));
                    StatusChanged?.Invoke(this, $"✗ History fetch interrupted: {ex.Message} Saved pages retained; total {_totalLogCount} logs.");
                }
                throw;
            }
            if (groupId != _currentGroupId) return allNewLogs;
            Console.WriteLine($"[AUDIT-SVC] Page {page + 1} returned {logs.Count} entries");
            
            if (logs.Count == 0)
            {
                Console.WriteLine("[AUDIT-SVC] Received 0 logs, stopping fetch");
                hasMore = false;
            }
            else
            {
                // Save to database immediately
                var savedCount = await _cacheService.AppendAuditLogsAsync(groupId, logs);
                totalSaved += savedCount;
                allNewLogs.AddRange(logs);
                Console.WriteLine($"[AUDIT-SVC] Saved {savedCount} new entries from page {page + 1}");
                page++;
                
                // If we got fewer than requested, we've reached the end
                if (logs.Count < pageSize)
                {
                    Console.WriteLine($"[AUDIT-SVC] Received {logs.Count} < {pageSize}, reached end of logs");
                    hasMore = false;
                }
                
                // Rate limit delay - VRChat API prefers slower requests
                // 1 second delay to avoid hitting rate limits
                if (hasMore)
                {
                    Console.WriteLine("[AUDIT-SVC] Rate limiting: waiting 1000ms before next request...");
                    await Task.Delay(1000);
                }
            }
        }

        if (groupId != _currentGroupId) return allNewLogs;
        _totalLogCount = await _cacheService.GetAuditLogCountAsync(groupId);
        Console.WriteLine($"[AUDIT-SVC] Historical fetch complete: {allNewLogs.Count} fetched from {page} pages, {totalSaved} new entries saved");
        
        // Reload and notify
        var allLogs = await _cacheService.LoadAuditLogsAsync(groupId);
        NewLogsReceived?.Invoke(this, allLogs);

        StatusChanged?.Invoke(this, $"✓ Complete! Fetched {page} pages, saved {totalSaved} new | Total: {_totalLogCount} logs");
        
        return allNewLogs;
    }

    private async Task<List<AuditLogEntry>> FetchLogsFromApiAsync(string groupId, int count = 100, int offset = 0)
    {
        var logs = new List<AuditLogEntry>();
        Console.WriteLine($"[AUDIT-SVC] API Request: GetGroupAuditLogsAsync(group={groupId}, count={count}, offset={offset})");
        var response = await _apiService.GetGroupAuditLogsAsync(groupId, count, offset);
        if (groupId != _currentGroupId) return logs;
        if (!response.HasValue || response.Value.ValueKind != JsonValueKind.Object
            || !response.Value.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            throw new AuditLogFetchException("No valid audit response was received from VRChat.");

        foreach (var entry in results.EnumerateArray())
        {
            var log = ParseAuditLogEntry(entry, groupId);
            if (log == null) throw new AuditLogFetchException("VRChat returned an invalid audit entry; this page was not saved.");
            logs.Add(log);
        }
        Console.WriteLine($"[AUDIT-SVC] API Response: Parsed {logs.Count} log entries");
        return logs;
    }

    internal static AuditLogEntry? ParseAuditLogEntry(JsonElement entry, string groupId)
    {
        try
        {
            var eventType = entry.TryGetProperty("eventType", out var et) ? et.GetString() ?? "unknown" : "unknown";
            var rawJson = entry.GetRawText();
            var idValue = entry.TryGetProperty("id", out var id) ? id.GetString() : null;
            if (string.IsNullOrWhiteSpace(idValue))
            {
                idValue = ComputeAuditLogId(rawJson);
            }
            
            var log = new AuditLogEntry
            {
                Id = idValue,
                EventType = eventType,
                CreatedAt = entry.TryGetProperty("created_at", out var createdAt) 
                    ? DateTimeOffset.Parse(createdAt.GetString()!, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal).UtcDateTime
                    : DateTime.MinValue,
                RawData = rawJson
            };

            // Parse actor info
            if (entry.TryGetProperty("actorId", out var actorId))
            {
                log.ActorId = actorId.GetString();
            }
            if (entry.TryGetProperty("actorDisplayName", out var actorName))
            {
                log.ActorName = actorName.GetString() ?? "Unknown";
            }

            // Parse target info if exists
            if (entry.TryGetProperty("targetId", out var targetId))
            {
                log.TargetId = targetId.GetString();
            }
            if (entry.TryGetProperty("targetDisplayName", out var targetName))
            {
                log.TargetName = targetName.GetString();
            }

            // Parse instance and world info from data object (if present)
            if (entry.TryGetProperty("data", out var dataObj) && dataObj.ValueKind == JsonValueKind.Object)
            {
                // Try to get instance ID
                if (dataObj.TryGetProperty("instanceId", out var instanceId))
                {
                    log.InstanceId = instanceId.GetString();
                }
                // Try to get world name
                if (dataObj.TryGetProperty("worldName", out var worldName))
                {
                    log.WorldName = worldName.GetString();
                }
                // Some events have world info nested in instance object
                if (dataObj.TryGetProperty("instance", out var instanceObj) && instanceObj.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrEmpty(log.InstanceId) && instanceObj.TryGetProperty("instanceId", out var nestedInstanceId))
                    {
                        log.InstanceId = nestedInstanceId.GetString();
                    }
                    if (string.IsNullOrEmpty(log.WorldName) && instanceObj.TryGetProperty("world", out var worldObj) && worldObj.ValueKind == JsonValueKind.Object)
                    {
                        if (worldObj.TryGetProperty("name", out var nestedWorldName))
                        {
                            log.WorldName = nestedWorldName.GetString();
                        }
                    }
                }
            }

            // Parse description
            if (entry.TryGetProperty("description", out var desc))
            {
                log.Description = desc.GetString() ?? "";
            }
            if (string.IsNullOrWhiteSpace(log.TargetName) && eventType is "group.user.ban" or "group.member.ban")
                log.TargetName = BanDescription(log).Target;

            // Generate a readable description if not provided
            if (string.IsNullOrEmpty(log.Description))
            {
                log.Description = GenerateDescription(log);
            }

            // VRChat puts instance announcement text in data, separate from the audit summary.
            if (eventType == "group.instance.announcement" && dataObj.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in new[] { "title", "message" })
                {
                    if (dataObj.TryGetProperty(field, out var part) && part.ValueKind == JsonValueKind.String
                        && part.GetString() is string text && !string.IsNullOrWhiteSpace(text)
                        && !log.Description.Contains(text, StringComparison.Ordinal))
                        log.Description += "\n" + text;
                }
            }

            // Set event color
            log.EventColor = GetEventColor(eventType);

            return log;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AUDIT] Error parsing entry: {ex.Message}");
            return null;
        }
    }

    private static string GenerateDescription(AuditLogEntry log)
    {
        var actor = log.ActorName ?? "Someone";
        var target = log.TargetName ?? "a user";

        return log.EventType switch
        {
            "group.user.join" => $"{target} joined the group",
            "group.user.leave" => $"{target} left the group",
            "group.user.kick" => $"{actor} kicked {target}",
            "group.user.ban" => $"{actor} banned {target}",
            "group.user.unban" => $"{actor} unbanned {target}",
            "group.user.role.add" => $"{actor} added a role to {target}",
            "group.user.role.remove" => $"{actor} removed a role from {target}",
            "group.user.join_request" => $"{target} requested to join the group",
            "group.joinRequest" => $"{target} requested to join the group",
            "group.role.create" => $"{actor} created a new role",
            "group.role.update" => $"{actor} updated a role",
            "group.role.delete" => $"{actor} deleted a role",
            "group.update" => $"{actor} updated group settings",
            "group.announcement.create" => $"{actor} created an announcement",
            "group.announcement.delete" => $"{actor} deleted an announcement",
            "group.invite.create" => $"{actor} invited {target}",
            "group.user.invite" => $"{actor} invited {target}",
            "group.invite.accept" => $"{target} accepted an invite",
            "group.invite.reject" => $"{target} rejected an invite",
            "group.instance.create" => $"{actor} created a group instance",
            "group.instance.delete" => $"{actor} deleted a group instance",
            "group.instance.warn" => $"{actor} issued an instance warning for {target}",
            "group.instance.kick" => $"{actor} kicked {target} from the instance",
            "group.instance.announcement" => $"{actor} made an instance announcement",
            "group.gallery.create" => $"{actor} added to gallery",
            "group.gallery.delete" => $"{actor} removed from gallery",
            "group.post.create" => $"{actor} created a post",
            "group.post.delete" => $"{actor} deleted a post",
            _ => $"{actor}: {log.EventType}"
        };
    }

    private static string GetEventColor(string eventType)
    {
        return eventType.ToLower() switch
        {
            var t when t.Contains("join") => "#4CAF50",
            var t when t.Contains("leave") => "#FF9800",
            var t when t.Contains("kick") => "#f44336",
            var t when t.Contains("ban") => "#B71C1C",
            var t when t.Contains("unban") => "#81C784",
            var t when t.Contains("role") => "#2196F3",
            var t when t.Contains("announcement") => "#9C27B0",
            var t when t.Contains("invite") => "#00BCD4",
            _ => "#607D8B"
        };
    }

    private async Task SendNewDiscordLogsAsync(string groupId, List<AuditLogEntry> logs, int generation, CancellationToken token)
    {
        if (!_discordService.IsConfiguredForGroup(groupId))
        {
            Console.WriteLine($"[AUDIT-SVC] No Discord webhook configured for this group. Skipped {logs.Count} new events.");
            return;
        }

        // Capture the original destinations before waiting behind a rate-limited batch.
        var pending = new List<(AuditLogEntry Log, string Url)>();
        int disabled = 0, missing = 0;
        foreach (var log in logs)
        {
            if (generation != _generation || groupId != _currentGroupId) break;
            if (!_discordService.ShouldSendAuditEvent(log.EventType, groupId))
            {
                disabled++;
                continue;
            }
            var url = _discordService.GetWebhookUrlForEventType(log.EventType, groupId);
            if (string.IsNullOrWhiteSpace(url))
            {
                missing++;
                Console.WriteLine($"[AUDIT-SVC] No webhook for {log.EventType}.");
                continue;
            }

            pending.Add((log, url));
        }

        var sentIds = new List<string>();
        int attempted = 0;
        await _deliveryGate.WaitAsync(token);
        try
        {
            var remaining = pending.Count;
            foreach (var (log, url) in pending)
            {
                if (generation == _generation) DeliveryPending = remaining--;
                if (attempted > 0)
                {
                    try { await Task.Delay(500, token); }
                    catch (OperationCanceledException) { break; }
                }
                if (token.IsCancellationRequested || generation != _generation || groupId != _currentGroupId) break;
                if (!_discordService.ShouldSendAuditEvent(log.EventType, groupId)
                    || _discordService.GetWebhookUrlForEventType(log.EventType, groupId) != url)
                {
                    disabled++;
                    continue;
                }
                attempted++;
                try
                {
                    if (_discordService is DiscordWebhookService discord
                        ? await discord.DeliverAsync(log, groupId, token)
                        : await _discordService.SendAuditEventAsync(log.EventType, log.ActorName ?? "Unknown",
                            log.TargetName, log.Description, groupId, token))
                        sentIds.Add(log.Id);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    Console.WriteLine($"[AUDIT-SVC] Discord delivery failed for {log.EventType} ({ex.GetType().Name}).");
                }
            }
        }
        finally { if (generation == _generation) DeliveryPending = 0; _deliveryGate.Release(); }

        if (attempted > 0 && generation == _generation)
        {
            LastDeliveryUtc = DateTime.UtcNow;
            DeliveryConfirmed = sentIds.Count;
            DeliveryFailures = attempted - sentIds.Count;
        }
        if (sentIds.Count > 0)
            await _cacheService.MarkLogsAsSentToDiscordAsync(sentIds);
        Console.WriteLine($"[AUDIT-SVC] Discord sent {sentIds.Count}, failed {attempted - sentIds.Count}, disabled {disabled}, missing webhook {missing}.");
    }

    private static string ComputeAuditLogId(string rawJson)
    {
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(rawJson);
        var hash = sha.ComputeHash(bytes);
        return Convert.ToHexString(hash);
    }

    public void Dispose()
    {
        StopPolling();
    }

    // Some VRChat audit records contain an empty data object. Match the full sentence
    // including its actor, so words in a display name cannot change the category.
    private static (bool Preemptive, string? Target) BanDescription(AuditLogEntry log)
    {
        var text = log.Description.Trim().TrimEnd('.', '!', 'ǃ');
        if (!text.StartsWith("User ", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(log.ActorName))
            return default;
        foreach (var preemptive in new[] { true, false })
        {
            var verb = preemptive ? "was preemptively banned" : "was banned";
            var suffix = $" {verb} by {log.ActorName.Trim().TrimEnd('.', '!', 'ǃ')}";
            if (text.Length > 5 + suffix.Length && text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return (preemptive, text[5..^suffix.Length].Trim());
        }
        return default;
    }

    private static bool? PreemptiveFlag(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return null;
        if (data.TryGetProperty("wasMember", out var wasMember) && wasMember.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return !wasMember.GetBoolean();
        if (data.TryGetProperty("targetMembershipStatus", out var status) && status.ValueKind == JsonValueKind.String)
        {
            if (string.Equals(status.GetString(), "member", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrWhiteSpace(status.GetString())) return true;
        }
        if (data.TryGetProperty("member", out var member))
            return member.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.False => true,
                JsonValueKind.True or JsonValueKind.Object => false,
                _ => null
            };
        return null;
    }

    private async Task TrackSecurityActionAsync(AuditLogEntry log, string groupId, int generation)
    {
        bool IsCurrent() => _isPolling && generation == Volatile.Read(ref _generation) && groupId == _currentGroupId;
        if (_securityMonitor == null || !IsCurrent())
            return;

        // Only track actions that have an actor (someone performed the action)
        if (string.IsNullOrEmpty(log.ActorId))
            return;

        // Check if this is an instance-specific action and if target was a member
        var eventType = log.EventType.ToLowerInvariant();
        if (eventType.StartsWith("group.member.", StringComparison.Ordinal))
            eventType = "group.user." + eventType["group.member.".Length..];
        bool isInstanceAction = eventType.StartsWith("group.instance.", StringComparison.Ordinal)
            || !string.IsNullOrEmpty(log.InstanceId);
        bool isPreemptiveBan = eventType == "group.user.ban" && BanDescription(log).Preemptive;
        string? roleId = null;
        
        if (!string.IsNullOrEmpty(log.RawData))
        {
            try
            {
                using var json = JsonDocument.Parse(log.RawData);
                var entry = json.RootElement;
                entry.TryGetProperty("data", out var data);
                isInstanceAction |= entry.TryGetProperty("instanceId", out var instance)
                    && instance.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(instance.GetString());
                if (eventType == "group.user.ban")
                    isPreemptiveBan = PreemptiveFlag(entry) ?? PreemptiveFlag(data) ?? isPreemptiveBan;
                if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("roleId", out var role)
                    && role.ValueKind == JsonValueKind.String)
                    roleId = role.GetString();
            }
            catch { /* Ignore parse errors */ }
        }

        // Map audit log event types to security action types, with instance vs group vs preemptive distinction
        string? actionType = eventType switch
        {
            "group.instance.kick" => "instance_kick",
            "group.instance.ban" => "instance_ban",
            "group.user.kick" => isInstanceAction ? "instance_kick" : "group_kick",
            "group.user.ban" when isInstanceAction => "instance_ban",
            "group.user.ban" when isPreemptiveBan => "preemptive_ban",
            "group.user.ban" => "group_ban",
            "group.user.role.remove" or "group.user.role.unassign" or "group.role.remove" => "role_remove",
            "group.invite.reject" => "invite_reject",
            "group.post.delete" => "post_delete",
            "group.announcement.delete" => "post_delete",
            "group.gallery.delete" => "post_delete",
            _ => null
        };

        if (actionType != null)
        {
            await _securityMonitor.TrackActionAsync(
                groupId,
                log.ActorId,
                log.ActorName ?? "Unknown",
                actionType,
                log.Id,
                log.CreatedAt,
                log.TargetId,
                log.TargetName,
                new { EventType = log.EventType, Timestamp = log.CreatedAt, IsInstanceAction = isInstanceAction, IsPreemptiveBan = isPreemptiveBan },
                roleId,
                IsCurrent
            );
        }
    }
}
