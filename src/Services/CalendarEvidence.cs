using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;

namespace VRCGroupTools.Services;

// Read-only. A publication receipt belongs to one permanent draft key. Webhooks belong to audit IDs.
internal sealed class CalendarEvidence(Func<AppDbContext> open)
{
    internal async Task<string> DescribeAsync(string group, Guid id, ICalendarEventService calendar)
    {
        var saved = (await calendar.GetEventsAsync()).SingleOrDefault(e=>e.Id==id && e.GroupId==group);
        using var db = open();
        await db.Database.OpenConnectionAsync();
        using var query = db.Database.GetDbConnection().CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='PublicationEffects'";
        string? state = null, target = null;
        if (Convert.ToInt64(await query.ExecuteScalarAsync()) > 0)
        {
            query.CommandText = "SELECT State,TargetId FROM PublicationEffects WHERE EffectKey=$key";
            var key = query.CreateParameter();
            key.ParameterName = "$key";
            key.Value = $"{group}:{id}:event:create";
            query.Parameters.Add(key);
            using var reader = await query.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                state = reader.GetString(0);
                target = reader.IsDBNull(1) ? null : reader.GetString(1);
            }
        }
        var publication = state switch
        {
            "Confirmed" when saved?.PublishedFingerprint == null => "Confirmed earlier · current content unverified",
            "Confirmed" when saved.PublishedFingerprint != saved.Fingerprint() => "Confirmed earlier · saved draft changed" + saved.ChangedFields(),
            "InFlight" => "Unconfirmed · check VRChat",
            null when !string.IsNullOrWhiteSpace(saved?.ExternalId) => "Linked · no local confirmation",
            null => "No publication receipt",
            _ => state
        };
        var local = saved == null ? "No saved draft" : "Saved locally";
        string summary = $"Calendar · {local}    |    VRChat · {publication}    |    Discord · ";
        var external = state == "Confirmed" ? target : saved?.ExternalId;
        if (string.IsNullOrWhiteSpace(external)) return summary + "No verified event link";
        if (!string.IsNullOrWhiteSpace(saved?.ExternalId) && saved.ExternalId != external)
            return summary + "Conflicting event IDs";
        var ids = await db.AuditLogs.AsNoTracking().Where(x=>x.GroupId==group && x.TargetId==external &&
            (x.EventType.Contains("calendar") || x.EventType.Contains("event")) && x.EventType.EndsWith(".create"))
            .Select(x=>x.AuditLogId).Distinct().Take(2).ToArrayAsync();
        if (ids.Length != 1) return summary + (ids.Length == 0 ? "No matching creation log" : "Multiple creation logs · verify manually");
        var rows = await new DeliveryHistory(open).ForEventsAsync(group,ids);
        return summary + (rows.TryGetValue(ids[0],out var receipt) ? receipt.Outcome : "No delivery receipt") + $" · {ids[0]}";
    }

    internal async Task<string?> ForAuditAsync(string group, string audit, ICalendarEventService calendar)
    {
        using var db = open();
        var target = await db.AuditLogs.Where(x=>x.GroupId==group && x.AuditLogId==audit &&
            (x.EventType.Contains("calendar") || x.EventType.Contains("event")) && x.EventType.EndsWith(".create"))
            .Select(x=>x.TargetId).SingleOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(target)) return null;
        var matches = (await calendar.GetEventsAsync()).Where(e=>e.GroupId==group && e.ExternalId==target).Take(2).ToList();
        return matches.Count != 1 ? null : await DescribeAsync(group,matches[0].Id,calendar);
    }
}
