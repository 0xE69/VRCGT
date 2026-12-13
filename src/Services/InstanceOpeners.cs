using System.Text.Json;

namespace VRCGroupTools.Services;

internal static class InstanceOpeners
{
    private const string Creation = "group.instance.create";

    internal static bool IsUserId(string? id) => ApprovalPublisher.Id(id, "usr");

    // Group instance ownership identifies the group. Only the creation actor
    // identifies the member who opened that exact world and instance.
    public static async Task ResolveAsync(string groupId, List<GroupInstanceInfo> instances,
        ICacheService cache, IVRChatApiService api, bool allowLookup)
    {
        var locations = instances.Where(i => i.InstanceId.Split('~').Contains($"group({groupId})") &&
                ApprovalPublisher.Id(i.WorldId, "wrld"))
            .Select(i => i.Location).ToHashSet(StringComparer.Ordinal);
        if (locations.Count == 0) return;

        // Do not carry an old opener indefinitely if a location is reused.
        var since = DateTime.UtcNow.AddDays(-1);
        var openers = new Dictionary<string, AuditLogEntry?>(StringComparer.Ordinal);
        void Record(AuditLogEntry? entry)
        {
            if (entry?.EventType != Creation || entry.TargetId == null || !locations.Contains(entry.TargetId) ||
                entry.CreatedAt < since || entry.CreatedAt > DateTime.UtcNow.AddMinutes(1)) return;
            if (!IsUserId(entry.ActorId) || openers.TryGetValue(entry.TargetId, out var other) &&
                !string.Equals(other?.ActorId, entry.ActorId, StringComparison.OrdinalIgnoreCase))
                openers[entry.TargetId] = null;
            else openers[entry.TargetId] = entry;
        }

        try
        {
            foreach (var entry in await cache.SearchAuditLogsAsync(groupId, eventType: Creation, fromDate: since))
                Record(entry);
        }
        catch (Exception ex)
        {
            LoggingService.Warn("AUTO-CLOSER", $"Could not read local creation events ({ex.GetType().Name}).");
        }

        // One filtered page for all missing locations, independent of audit
        // polling. Never mark events processed or send notifications here.
        if (allowLookup && api.CurrentGroupId == groupId && locations.Any(key => !openers.ContainsKey(key)))
        {
            try
            {
                var page = await api.GetInstanceCreationsAsync(groupId);
                if (page is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("results", out var results) &&
                    results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var row in results.EnumerateArray())
                    {
                        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("groupId", out var group) ||
                            group.ValueKind != JsonValueKind.String || group.GetString() != groupId) continue;
                        Record(AuditLogService.ParseAuditLogEntry(row, groupId));
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.Warn("AUTO-CLOSER", $"Unable to verify missing openers ({ex.GetType().Name}). Retrying next check.");
            }
        }

        foreach (var instance in instances)
        {
            if (!openers.TryGetValue(instance.Location, out var entry) || entry == null) continue;
            instance.OpenedById = entry.ActorId!.ToLowerInvariant();
            instance.OpenedByName = entry.ActorName;
        }
    }
}
