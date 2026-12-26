using System.Net.Http;
using System.Net;
using System.Globalization;
using Newtonsoft.Json.Linq;
using System.Text;
using Newtonsoft.Json;

namespace VRCGroupTools.Services;

public interface IDiscordWebhookService
{
    Task<bool> SendMessageAsync(string title, string description, int color, string? thumbnailUrl = null, string? groupId = null);
    Task<WebhookTestResult> TestWebhookAsync(string webhookUrl, CancellationToken cancellationToken = default);
    Task<bool> SendModerationActionAsync(string actionType, string targetUserId, string targetName, string actorName, string reason, string? description, DateTime actionTime, DateTime? expiresAt = null, int? infractionCount = null, string? groupId = null);
    Task<bool> SendWebhookAsync(string webhookUrl, object payload);
    bool IsConfigured { get; }
    bool IsConfiguredForGroup(string? groupId);
    Task<bool> SendAuditEventAsync(string eventType, string actorName, string? targetName, string? description, string? groupId = null, CancellationToken cancellationToken = default);
    bool ShouldSendAuditEvent(string eventType, string? groupId = null);
    string? GetWebhookUrlForEventType(string eventType, string? groupId = null);
}

public class WebhookTestResult
{
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public string? ErrorMessage { get; set; }
}

public class DiscordWebhookService : IDiscordWebhookService
{
    internal DeliveryHistory? History { get; set; }
    private readonly AsyncLocal<Func<DeliveryState, DateTimeOffset?, Task>?> _receipt = new();

    internal async Task<bool> DeliverAsync(AuditLogEntry log, string group, CancellationToken token)
    {
        if (History == null) return await SendAuditEventAsync(log.EventType, log.ActorName ?? "Unknown",
            log.TargetName, log.Description, group, token);
        var destination = GetWebhookUrlForEventType(log.EventType, group);
        var history = History;
        var previous = _receipt.Value;
        var state = DeliveryState.Sending;
        DateTimeOffset? lastCooldown = null;
        async Task Record(DeliveryState status, DateTimeOffset? retry)
        {
            state = status;
            lastCooldown = retry ?? lastCooldown;
            await history.RecordAsync(group, log.Id, status, lastCooldown);
        }
        _receipt.Value = Record;
        try
        {
            await Record(DeliveryState.Sending, null);
            if (token.IsCancellationRequested || destination != GetWebhookUrlForEventType(log.EventType, group)) return false;
            var sent = await SendAuditEventAsync(log.EventType, log.ActorName ?? "Unknown",
                log.TargetName, log.Description, group, token);
            if (sent) await Record(DeliveryState.Delivered, null);
            return sent;
        }
        finally
        {
            _receipt.Value = previous;
            if (state is DeliveryState.Sending or DeliveryState.CoolingDown)
                await Record(token.IsCancellationRequested ? DeliveryState.Interrupted : DeliveryState.Unconfirmed, null);
        }
    }

    private readonly ISettingsService _settingsService;
    private readonly HttpClient _httpClient;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settingsService.Settings.DiscordWebhookUrl);

    public bool IsConfiguredForGroup(string? groupId)
    {
        if (string.IsNullOrEmpty(groupId)) return IsConfigured;
        var groupConfig = _settingsService.GetGroupConfig(groupId);
        if (groupConfig == null) return IsConfigured;
        // Check any per-category or legacy webhook on the group, then fall back to global
        return !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookMemberEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookRoleEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookInstanceEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookGroupEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookInviteEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookAnnouncementEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookGalleryEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookPostEvents)
            || !string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookUrl)
            || IsConfigured;
    }

    public DiscordWebhookService(ISettingsService settingsService, HttpClient? httpClient = null)
    {
        _settingsService = settingsService;
        _httpClient = httpClient ?? new HttpClient();
    }

    public async Task<bool> SendMessageAsync(string title, string description, int color, string? thumbnailUrl = null, string? groupId = null)
    {
        Console.WriteLine($"[DISCORD] SendMessageAsync called - Title: {title}");
        
        // For group-specific events, try to get the appropriate webhook based on event type
        string? webhookUrl = null;
        if (!string.IsNullOrEmpty(groupId))
        {
            // Try to extract event type from title to route to correct webhook
            var eventType = ExtractEventTypeFromTitle(title);
            if (!string.IsNullOrEmpty(eventType))
            {
                webhookUrl = GetWebhookUrlForEventType(eventType, groupId);
            }
            
            // Fallback to legacy webhook if no category-specific webhook found
            if (string.IsNullOrWhiteSpace(webhookUrl))
            {
                webhookUrl = _settingsService.GetGroupConfig(groupId)?.DiscordWebhookUrl;
            }
        }
        
        // Fallback to global if no group-level webhook was resolved
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            webhookUrl = _settingsService.Settings.DiscordWebhookUrl;
        }
        
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            Console.WriteLine("[DISCORD] Not configured, webhook URL is missing");
            return false;
        }

        return await SendEmbedAsync(webhookUrl, title, description, color, thumbnailUrl);
    }

    private async Task<bool> SendEmbedAsync(string webhookUrl, string title, string description, int color,
        string? thumbnailUrl = null, CancellationToken cancellationToken = default, Func<bool>? stillEnabled = null)
    {
        try
        {
            var embed = new
            {
                title = title,
                description = description,
                color = color,
                timestamp = DateTime.UtcNow.ToString("o"),
                thumbnail = thumbnailUrl != null ? new { url = thumbnailUrl } : null,
                footer = new
                {
                    text = "VRC Group Tools"
                }
            };

            var payload = new
            {
                embeds = new[] { embed }
            };

            var json = JsonConvert.SerializeObject(payload);
            using var response = await PostJsonAsync(webhookUrl, json, cancellationToken, stillEnabled);
            Console.WriteLine($"[DISCORD] HTTP Status: {response.StatusCode}");
            
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DISCORD] Failed to send message: {ex.GetType().Name}");
            return false;
        }
    }

    public static bool IsDiscordWebhook(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host is "discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        System.Text.RegularExpressions.Regex.IsMatch(uri.AbsolutePath, @"\A/api/(?:v[0-9]+/)?webhooks/[0-9]+/[A-Za-z0-9_-]+/?\z");

    public async Task<WebhookTestResult> TestWebhookAsync(string webhookUrl, CancellationToken cancellationToken = default)
    {
        if (!IsDiscordWebhook(webhookUrl))
            return new() { ErrorMessage = "Enter a valid Discord webhook URL." };

        try
        {
            // Ask Discord to return the created message. Preserve a configured thread_id.
            var endpoint = new UriBuilder(webhookUrl.Trim());
            var query = System.Web.HttpUtility.ParseQueryString(endpoint.Query);
            query["wait"] = "true";
            endpoint.Query = query.ToString();
            var webhookId = endpoint.Path.TrimEnd('/').Split('/')[^2];
            var payload = new
            {
                allowed_mentions = new { parse = Array.Empty<string>() },
                embeds = new[] { new
                {
                    title = "VRCGT webhook test",
                    description = "This channel received a test message from VRC Group Tools.",
                    color = 0x4CAF50,
                    timestamp = DateTime.UtcNow.ToString("o")
                } }
            };
            using var response = await PostJsonAsync(endpoint.Uri.AbsoluteUri, JsonConvert.SerializeObject(payload), cancellationToken);
            var code = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                // Never surface raw Discord responses, which may echo credentials.
                return new() { StatusCode = code, ErrorMessage = code switch
                {
                    400 => "Check the webhook and thread settings.",
                    401 or 403 => "Discord denied access. Check the webhook permissions.",
                    404 => "Webhook or thread not found. Copy a fresh URL from Discord.",
                    429 => "Discord is still rate limiting this webhook. Try again later.",
                    _ => "Discord rejected the test. Check the webhook and try again."
                } };
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(body))
            {
                var message = JObject.Parse(body);
                if (message["webhook_id"]?.ToString() == webhookId &&
                    ulong.TryParse(message["id"]?.ToString(), out var messageId) && messageId != 0)
                    return new() { Success = true, StatusCode = code };
            }
            return new() { StatusCode = code, ErrorMessage = "Delivery unconfirmed. Check the channel before sending again." };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (JsonException)
        {
            return new() { ErrorMessage = "Delivery unconfirmed. Check the channel before sending again." };
        }
        catch (Exception)
        {
            return new() { ErrorMessage = "Could not confirm delivery. Check the channel and your connection to Discord." };
        }
    }

    public async Task<bool> SendWebhookAsync(string webhookUrl, object payload)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl))
            return false;

        try
        {
            var json = JsonConvert.SerializeObject(payload);
            using var response = await PostJsonAsync(webhookUrl, json);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DISCORD] SendWebhookAsync failed: {ex.GetType().Name}");
            return false;
        }
    }

    // Keep Discord's cooldown even when a batch ends or the last retry fails.
    // The route key excludes query parameters and stores no webhook credentials.
    private readonly Dictionary<int, DateTimeOffset> _cooldowns = new();
    private DateTimeOffset _globalCooldown;
    private const int MaxRetries = 3;

    private async Task<HttpResponseMessage> PostJsonAsync(string url, string json,
        CancellationToken token = default, Func<bool>? stillEnabled = null)
    {
        url = url.Trim();
        var route = StringComparer.Ordinal.GetHashCode(new Uri(url).GetLeftPart(UriPartial.Path));
        for (int attempt = 0; ; attempt++)
        {
            while (true)
            {
                TimeSpan remaining;
                lock (_cooldowns)
                {
                    var local = _cooldowns.GetValueOrDefault(route);
                    var now = DateTimeOffset.UtcNow;
                    if (local <= now) _cooldowns.Remove(route);
                    remaining = (local > _globalCooldown ? local : _globalCooldown) - now;
                }
                if (remaining <= TimeSpan.Zero) break;
                await Task.Delay(remaining > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) :
                    TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds)), token);
            }

            token.ThrowIfCancellationRequested();
            if (stillEnabled != null && !stillEnabled())
                throw new OperationCanceledException("Webhook destination or selection changed.");
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync(url, content, token);
            if (response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                if (!response.IsSuccessStatusCode && _receipt.Value is { } failed)
                    await failed((int)response.StatusCode >= 500 ? DeliveryState.ServerError : DeliveryState.Rejected, null);
                return response;
            }

            try
            {
                var (delay, global) = await ReadCooldownAsync(response, attempt, token);
                var until = DateTimeOffset.UtcNow + delay;
                lock (_cooldowns)
                {
                    if (global)
                    {
                        if (until > _globalCooldown) _globalCooldown = until;
                    }
                    else if (until > _cooldowns.GetValueOrDefault(route)) _cooldowns[route] = until;
                }
                if (_receipt.Value is { } record)
                    await record(attempt == MaxRetries ? DeliveryState.RateLimited : DeliveryState.CoolingDown, until);
                if (attempt == MaxRetries)
                {
                    Console.WriteLine("[DISCORD] HTTP 429. Retry limit reached.");
                    return response;
                }
                Console.WriteLine($"[DISCORD] HTTP 429. Retry {attempt + 1}/{MaxRetries} in {delay.TotalSeconds:0.###}s.");
            }
            catch { response.Dispose(); throw; }
            response.Dispose();
        }
    }

    private static async Task<(TimeSpan Delay, bool Global)> ReadCooldownAsync(
        HttpResponseMessage response, int attempt, CancellationToken token)
    {
        // Discord specifies seconds (including fractions), never milliseconds.
        double seconds = 0;
        void Include(string? raw)
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                && double.IsFinite(value) && value > seconds) seconds = value;
        }
        string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
        Include(Header("Retry-After"));
        if (response.Headers.RetryAfter?.Date is { } date)
            seconds = Math.Max(seconds, (date - DateTimeOffset.UtcNow).TotalSeconds);
        Include(Header("X-RateLimit-Reset-After"));
        bool global = string.Equals(Header("X-RateLimit-Global"), "true", StringComparison.OrdinalIgnoreCase)
            || Header("X-RateLimit-Scope") == "global";
        try
        {
            var body = JObject.Parse(await response.Content.ReadAsStringAsync(token));
            Include(body["retry_after"]?.ToString(Formatting.None).Trim('"'));
            global |= body["global"]?.Type == JTokenType.Boolean && body["global"]!.Value<bool>();
        }
        catch (JsonException) { /* Some gateways return HTML or no body. */ }
        if (seconds <= 0) seconds = 2 << attempt;
        return (TimeSpan.FromMilliseconds(Math.Ceiling(seconds * 1000)), global);
    }

    private static string NormalizeAuditEvent(string eventType)
    {
        var type = eventType.ToLowerInvariant();
        if (type.StartsWith("group.member.", StringComparison.Ordinal))
            type = "group.user." + type["group.member.".Length..];

        return type switch
        {
            "group.user.role.assign" => "group.user.role.add",
            "group.user.role.unassign" => "group.user.role.remove",
            "group.joinrequest" or "group.user.join_request" => "group.request.create",
            "group.user.invite" => "group.invite.create",
            _ => type
        };
    }

    public bool ShouldSendAuditEvent(string eventType, string? groupId = null)
    {
        // Group-specific settings
        if (!string.IsNullOrEmpty(groupId))
        {
            var groupConfig = _settingsService.GetGroupConfig(groupId);
            if (groupConfig != null)
            {
                var type = NormalizeAuditEvent(eventType);

                return type switch
                {
                    // Member Events
                    "group.user.join" => groupConfig.DiscordNotifyUserJoins,
                    "group.user.leave" => groupConfig.DiscordNotifyUserLeaves,
                    "group.user.kick" => groupConfig.DiscordNotifyUserKicked,
                    "group.user.ban" => groupConfig.DiscordNotifyUserBanned,
                    "group.user.unban" => groupConfig.DiscordNotifyUserUnbanned,
                    "group.user.role.add" => groupConfig.DiscordNotifyUserRoleAdd,
                    "group.user.role.remove" => groupConfig.DiscordNotifyUserRoleRemove,
                    
                    // Join Request Events
                    "group.request.create" => groupConfig.DiscordNotifyJoinRequests,
                    "group.request.accept" => groupConfig.DiscordNotifyJoinRequests,
                    "group.request.reject" => groupConfig.DiscordNotifyJoinRequests,
                    "group.request.block" => groupConfig.DiscordNotifyJoinRequests,
                    "group.request.unblock" => groupConfig.DiscordNotifyJoinRequests,

                    // Role Events
                    "group.role.create" => groupConfig.DiscordNotifyRoleCreate,
                    "group.role.update" => groupConfig.DiscordNotifyRoleUpdate,
                    "group.role.delete" => groupConfig.DiscordNotifyRoleDelete,

                    // Instance Events
                    "group.instance.create" => groupConfig.DiscordNotifyInstanceCreate,
                    "group.instance.delete" => groupConfig.DiscordNotifyInstanceDelete,
                    "group.instance.open" => groupConfig.DiscordNotifyInstanceOpened,
                    "group.instance.close" => groupConfig.DiscordNotifyInstanceClosed,
                    "group.instance.warn" => groupConfig.DiscordNotifyInstanceWarn,
                    "group.instance.kick" => groupConfig.DiscordNotifyInstanceKick,
                    "group.instance.announcement" => groupConfig.DiscordNotifyInstanceAnnouncement,

                    // Group Events
                    "group.update" => groupConfig.DiscordNotifyGroupUpdate,

                    // Invite Events
                    "group.invite.create" => groupConfig.DiscordNotifyInviteCreate,
                    "group.invite.accept" => groupConfig.DiscordNotifyInviteAccept,
                    "group.invite.reject" => groupConfig.DiscordNotifyInviteReject,

                    // Announcement Events
                    "group.announcement.create" => groupConfig.DiscordNotifyAnnouncementCreate,
                    "group.announcement.delete" => groupConfig.DiscordNotifyAnnouncementDelete,

                    // Gallery Events
                    "group.gallery.create" => groupConfig.DiscordNotifyGalleryCreate,
                    "group.gallery.delete" => groupConfig.DiscordNotifyGalleryDelete,

                    // Post Events
                    "group.post.create" => groupConfig.DiscordNotifyPostCreate,
                    "group.post.delete" => groupConfig.DiscordNotifyPostDelete,

                    _ => false
                };
            }
        }

        // Global fallback
        var settings = _settingsService.Settings;
        var t = NormalizeAuditEvent(eventType);

        return t switch
        {
            // Member Events
            "group.user.join" => settings.DiscordNotifyUserJoins,
            "group.user.leave" => settings.DiscordNotifyUserLeaves,
            "group.user.kick" => settings.DiscordNotifyUserKicked,
            "group.user.ban" => settings.DiscordNotifyUserBanned,
            "group.user.unban" => settings.DiscordNotifyUserUnbanned,
            "group.user.role.add" => settings.DiscordNotifyUserRoleAdd,
            "group.user.role.remove" => settings.DiscordNotifyUserRoleRemove,
            
            // Join Request Events
            "group.request.create" => settings.DiscordNotifyJoinRequests,
            "group.request.accept" => settings.DiscordNotifyJoinRequests,
            "group.request.reject" => settings.DiscordNotifyJoinRequests,
            "group.request.block" => settings.DiscordNotifyJoinRequests,
            "group.request.unblock" => settings.DiscordNotifyJoinRequests,

            // Role Events
            "group.role.create" => settings.DiscordNotifyRoleCreate,
            "group.role.update" => settings.DiscordNotifyRoleUpdate,
            "group.role.delete" => settings.DiscordNotifyRoleDelete,

            // Instance Events
            "group.instance.create" => settings.DiscordNotifyInstanceCreate,
            "group.instance.delete" => settings.DiscordNotifyInstanceDelete,
            "group.instance.open" => settings.DiscordNotifyInstanceOpened,
            "group.instance.close" => settings.DiscordNotifyInstanceClosed,
            "group.instance.warn" => settings.DiscordNotifyInstanceWarn,
            "group.instance.kick" => settings.DiscordNotifyInstanceKick,
            "group.instance.announcement" => settings.DiscordNotifyInstanceAnnouncement,

            // Group Events
            "group.update" => settings.DiscordNotifyGroupUpdate,

            // Invite Events
            "group.invite.create" => settings.DiscordNotifyInviteCreate,
            "group.invite.accept" => settings.DiscordNotifyInviteAccept,
            "group.invite.reject" => settings.DiscordNotifyInviteReject,
            
            // Announcement Events
            "group.announcement.create" => settings.DiscordNotifyAnnouncementCreate,
            "group.announcement.delete" => settings.DiscordNotifyAnnouncementDelete,

            // Gallery Events
            "group.gallery.create" => settings.DiscordNotifyGalleryCreate,
            "group.gallery.delete" => settings.DiscordNotifyGalleryDelete,

            // Post Events
            "group.post.create" => settings.DiscordNotifyPostCreate,
            "group.post.delete" => settings.DiscordNotifyPostDelete,

            _ => false
        };
    }

    // Helper method to send audit log events
    public async Task<bool> SendAuditEventAsync(string eventType, string actorName, string? targetName, string? description, string? groupId = null, CancellationToken cancellationToken = default)
    {
        var type = NormalizeAuditEvent(eventType);

        // Get the webhook URL for this event type
        var webhookUrl = GetWebhookUrlForEventType(eventType, groupId);
        bool configured = !string.IsNullOrWhiteSpace(webhookUrl);
        
        Console.WriteLine($"[DISCORD] SendAuditEventAsync called - EventType: {type} (raw: {eventType}), IsConfigured: {configured}");
        
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            Console.WriteLine($"[DISCORD] Webhook not configured for this event type, skipping notification");
            return false;
        }
        
        // check with original eventType as ShouldSendAuditEvent now handles logic
        bool shouldSend = ShouldSendAuditEvent(eventType, groupId);

        if (!shouldSend)
        {
            Console.WriteLine($"[DISCORD] Event type '{eventType}' is disabled in settings, skipping");
            return false;
        }
        
        // Use normalized type for formatting switch
        var (title, color, emoji) = type switch
        {
            // User Events
            "group.user.join" => ("Member Joined", 0x4CAF50, "👋"),
            "group.user.leave" => ("Member Left", 0x9E9E9E, "🚪"),
            "group.user.kick" => ("Member Kicked", 0xFF9800, "👢"),
            "group.user.ban" => ("Member Banned", 0xF44336, "🔨"),
            "group.user.unban" => ("Member Unbanned", 0x4CAF50, "✅"),
            "group.user.role.add" => ("Role Added", 0x9C27B0, "➕"),
            "group.user.role.remove" => ("Role Removed", 0xFF5722, "➖"),
            
            // Join Request Events
            "group.request.create" => ("Join Request", 0x7C4DFF, "📥"),
            "group.request.accept" => ("Request Accepted", 0x4CAF50, "✅"),
            "group.request.reject" => ("Request Rejected", 0xF44336, "❌"),
            "group.request.block" => ("Request Blocked", 0xD32F2F, "🚫"),
            "group.request.unblock" => ("Request Unblocked", 0x8BC34A, "🔓"),

            // Role Events
            "group.role.create" => ("Role Created", 0x00BCD4, "🎭"),
            "group.role.update" => ("Role Updated", 0x9C27B0, "🏷️"),
            "group.role.delete" => ("Role Deleted", 0xF44336, "🗑️"),
            
            // Instance Events
            "group.instance.create" => ("Instance Created", 0x03A9F4, "🌍"),
            "group.instance.delete" => ("Instance Deleted", 0x9E9E9E, "🚫"),
            "group.instance.open" => ("Instance Opened", 0x2196F3, "🌐"),
            "group.instance.close" => ("Instance Closed", 0x9E9E9E, "🔒"),
            "group.instance.warn" => ("Instance Warning Issued", 0xFFC107, "⚠️"),
            "group.instance.kick" => ("Instance Kick", 0xF44336, "👢"),
            "group.instance.announcement" => ("Instance Announcement", 0x2196F3, "📢"),
            
            // Group Events
            "group.update" => ("Group Updated", 0xFFC107, "⚙️"),
            
            // Invite Events
            "group.invite.create" => ("Invite Sent", 0x8BC34A, "💌"),
            "group.invite.accept" => ("Invite Accepted", 0x4CAF50, "✔️"),
            "group.invite.reject" => ("Invite Rejected", 0xFF5722, "❌"),
            
            // Announcement Events
            "group.announcement.create" => ("Announcement Posted", 0xFF9800, "📢"),
            "group.announcement.delete" => ("Announcement Deleted", 0x757575, "🗑️"),
            
            // Gallery Events
            "group.gallery.create" => ("Gallery Item Added", 0xE91E63, "🖼️"),
            "group.gallery.delete" => ("Gallery Item Removed", 0x9E9E9E, "🗑️"),
            
            // Post Events
            "group.post.create" => ("Post Created", 0x2196F3, "📝"),
            "group.post.delete" => ("Post Deleted", 0x757575, "🗑️"),
            
            _ => ($"Event: {eventType}", 0x757575, "📋")
        };

        var desc = new StringBuilder();
        desc.AppendLine($"**Actor:** {actorName}");
        if (!string.IsNullOrEmpty(targetName))
            desc.AppendLine($"**Target:** {targetName}");
        if (!string.IsNullOrEmpty(description))
            desc.AppendLine($"**Details:** {description}");

        Console.WriteLine($"[DISCORD] Sending message: {emoji} {title} (Color: {color})");
        var success = await SendEmbedAsync(webhookUrl, $"{emoji} {title}", desc.ToString(), color,
            cancellationToken: cancellationToken, stillEnabled: () =>
                ShouldSendAuditEvent(eventType, groupId) && GetWebhookUrlForEventType(eventType, groupId) == webhookUrl);
        Console.WriteLine($"[DISCORD] Message send result: {success}");
        return success;
    }
    
    // Helper method to send moderation action notifications with timestamps
    public async Task<bool> SendModerationActionAsync(
        string actionType,
        string targetUserId,
        string targetName,
        string actorName,
        string reason,
        string? description,
        DateTime actionTime,
        DateTime? expiresAt = null,
        int? infractionCount = null,
        string? groupId = null)
    {
        if (!IsConfiguredForGroup(groupId))
        {
            return false;
        }
        
        var (title, color, emoji) = actionType.ToLower() switch
        {
            "warning" => ("User Warned", 0xFFC107, "⚠️"),
            "kick" => ("User Kicked", 0xFF9800, "👢"),
            "ban" => ("User Banned", 0xF44336, "🔨"),
            _ => ("Moderation Action", 0x757575, "📋")
        };
        
        var desc = new StringBuilder();
        var vrchatUrl = $"https://vrchat.com/home/user/{targetUserId}";
        desc.AppendLine($"**Target:** [{targetName}]({vrchatUrl})");
        desc.AppendLine($"**User ID:** `{targetUserId}`");
        desc.AppendLine($"**Moderator:** {actorName}");
        desc.AppendLine($"**Reason:** {reason}");
        
        if (!string.IsNullOrEmpty(description))
        {
            desc.AppendLine($"**Details:** {description}");
        }
        
        // Add Discord timestamp for action time
        var unixTime = ((DateTimeOffset)actionTime).ToUnixTimeSeconds();
        desc.AppendLine($"**Time:** <t:{unixTime}:F>");
        
        // Add expiration if provided
        if (expiresAt.HasValue)
        {
            var expiryUnixTime = ((DateTimeOffset)expiresAt.Value).ToUnixTimeSeconds();
            desc.AppendLine($"**Expires:** <t:{expiryUnixTime}:R>");
        }
        else if (actionType.ToLower() == "ban")
        {
            desc.AppendLine($"**Duration:** Permanent");
        }
        
        // Add infraction count if provided
        if (infractionCount.HasValue && infractionCount.Value > 0)
        {
            desc.AppendLine($"**Previous Infractions:** {infractionCount.Value}");
        }
        
        return await SendMessageAsync($"{emoji} {title}", desc.ToString(), color, null, groupId);
    }
    
    /// <summary>
    /// Extract event type from title for webhook routing
    /// </summary>
    private string? ExtractEventTypeFromTitle(string title)
    {
        var lower = title.ToLowerInvariant();
        
        // Member events
        if (lower.Contains("joined")) return "group.user.join";
        if (lower.Contains("left")) return "group.user.leave";
        if (lower.Contains("kicked")) return "group.user.kick";
        if (lower.Contains("banned") && !lower.Contains("unbanned")) return "group.user.ban";
        if (lower.Contains("unbanned")) return "group.user.unban";
        if (lower.Contains("role added")) return "group.user.role.add";
        if (lower.Contains("role removed")) return "group.user.role.remove";
        
        // Role events
        if (lower.Contains("role created")) return "group.role.create";
        if (lower.Contains("role updated")) return "group.role.update";
        if (lower.Contains("role deleted")) return "group.role.delete";
        
        // Instance events
        if (lower.Contains("instance created")) return "group.instance.create";
        if (lower.Contains("instance deleted")) return "group.instance.delete";
        if (lower.Contains("instance opened")) return "group.instance.open";
        if (lower.Contains("instance closed")) return "group.instance.close";
        if (lower.Contains("instance warning")) return "group.instance.warn";
        
        // Group events
        if (lower.Contains("group updated")) return "group.update";
        
        // Invite events
        if (lower.Contains("join request")) return "group.request.create";
        if (lower.Contains("invite sent")) return "group.invite.create";
        if (lower.Contains("invite accepted")) return "group.invite.accept";
        if (lower.Contains("invite rejected")) return "group.invite.reject";
        
        // Announcement events
        if (lower.Contains("announcement posted")) return "group.announcement.create";
        if (lower.Contains("announcement deleted")) return "group.announcement.delete";
        
        // Gallery events
        if (lower.Contains("gallery item added")) return "group.gallery.create";
        if (lower.Contains("gallery item removed")) return "group.gallery.delete";
        
        // Post events
        if (lower.Contains("post created")) return "group.post.create";
        if (lower.Contains("post deleted")) return "group.post.delete";
        
        return null;
    }
    
    /// <summary>
    /// Gets the appropriate webhook URL for a specific event type
    /// </summary>
    public string? GetWebhookUrlForEventType(string eventType, string? groupId = null)
    {
        if (string.IsNullOrEmpty(groupId))
            return _settingsService.Settings.DiscordWebhookUrl;
            
        var groupConfig = _settingsService.GetGroupConfig(groupId);
        if (groupConfig == null)
            return null;
            
        var categoryWebhook = NormalizeAuditEvent(eventType) switch
        {
            var t when t.StartsWith("group.user.") => groupConfig.DiscordWebhookMemberEvents,
            var t when t.StartsWith("group.role.") => groupConfig.DiscordWebhookRoleEvents,
            var t when t.StartsWith("group.instance.") => groupConfig.DiscordWebhookInstanceEvents,
            "group.update" => groupConfig.DiscordWebhookGroupEvents,
            var t when t.StartsWith("group.invite.") || t.StartsWith("group.request.") => groupConfig.DiscordWebhookInviteEvents,
            var t when t.StartsWith("group.announcement.") => groupConfig.DiscordWebhookAnnouncementEvents,
            var t when t.StartsWith("group.gallery.") => groupConfig.DiscordWebhookGalleryEvents,
            var t when t.StartsWith("group.post.") => groupConfig.DiscordWebhookPostEvents,
            _ => null
        };

        // If category-specific webhook is set, use it; otherwise fall back to legacy per-group webhook, then global
        if (!string.IsNullOrWhiteSpace(categoryWebhook))
            return categoryWebhook;
        if (!string.IsNullOrWhiteSpace(groupConfig.DiscordWebhookUrl))
            return groupConfig.DiscordWebhookUrl;
        return _settingsService.Settings.DiscordWebhookUrl;
    }
}
