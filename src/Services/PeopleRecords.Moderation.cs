using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

public sealed record DecisionChoice(string Id, string Label);

public sealed partial class PeopleRecords
{
    internal static string IncidentKey(string groupId, string id) => $"mh.i.{groupId}.{id}";
    private string LinkPrefix => $"mh.d.{group}.";

    private static string? Kind(string type) => type switch
    {
        "group.user.ban" or "group.member.ban" => "ban",
        "group.user.kick" or "group.member.kick" or "group.instance.kick" => "kick",
        "group.instance.warn" or "group.user.warn" => "warning",
        _ => null
    };

    private static bool Matches(AuditLogEntity audit, ModerationActionEntity decision) =>
        !string.IsNullOrWhiteSpace(audit.ActorId) && !string.IsNullOrWhiteSpace(audit.TargetId) &&
        audit.ActorId == decision.ActorUserId && audit.TargetId == decision.TargetUserId &&
        audit.GroupId == decision.GroupId && Kind(audit.EventType) == decision.ActionType &&
        (!decision.IsInstanceAction || string.IsNullOrWhiteSpace(audit.InstanceId) ||
            string.IsNullOrWhiteSpace(decision.InstanceId) || audit.InstanceId == decision.InstanceId) &&
        audit.EventType.StartsWith("group.instance.", StringComparison.Ordinal) == decision.IsInstanceAction;

    // Only a reviewed association changes. Never replay a moderation action.
    public async Task SetDecisionLinkAsync(string user, string auditId, string decisionId, bool remove)
    {
        using var db = open();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var audit = await db.AuditLogs.SingleOrDefaultAsync(a => a.GroupId == group && a.AuditLogId == auditId &&
            (a.ActorId == user || a.TargetId == user));
        var decision = await db.ModerationActions.SingleOrDefaultAsync(d => d.GroupId == group && d.ActionId == decisionId);
        if (audit == null || decision == null || !Matches(audit, decision) ||
            string.IsNullOrWhiteSpace(auditId) || string.IsNullOrWhiteSpace(decisionId))
            throw new ArgumentException("This decision does not match the selected audit event.");

        string prefix = LinkPrefix, key = prefix + auditId;
        var links = await db.AppSettings.Where(s => s.Key.StartsWith(prefix) &&
            (s.Key == key || s.Value == decisionId)).ToListAsync();
        if (remove && links.Count == 1 && links[0].Key == key && links[0].Value == decisionId)
            db.AppSettings.Remove(links[0]);
        else if (!remove && links.Count == 0)
            db.AppSettings.Add(new() { Key = key, Value = decisionId, LastUpdated = DateTime.UtcNow });
        else throw new ArgumentException("The link changed. Reload member history before continuing.");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private static string Decision(ModerationActionEntity d) =>
        $"{d.ActionType} · {d.Reason}\nDecision {d.ActionId} · {d.ActionTime:u}\nModerator {d.ActorDisplayName} {d.ActorUserId}\nMember {d.TargetDisplayName} {d.TargetUserId}" +
        (d.IsInstanceAction ? $"\nInstance {d.InstanceId}" : "") +
        (string.IsNullOrWhiteSpace(d.Description) ? "" : $"\n{d.Description}") +
        (d.RevokedAt is DateTime at ? $"\nRevoked {at:u} by {d.RevokedByUserId} · {d.RevokeReason}" : "");

    private static string Receipt(SecurityIncidentEntity i)
    {
        var removed = SecurityMonitorService.RoleIds(i.RemovedRoleIds);
        var restored = SecurityMonitorService.RoleIds(i.RestoredRoleIds).Intersect(removed).ToArray();
        return $"{i.IncidentType} · {(i.IsResolved ? "Resolved" : "Open")} · {i.ActionCount} actions\nIncident {i.IncidentId} · {i.DetectedAt:u}" +
            (removed.Length == 0 ? "" : $"\nRoles removed  {string.Join(", ", removed)}\nVerified restored  {restored.Length}/{removed.Length}  {string.Join(", ", restored)}") +
            (i.ResolvedAt is DateTime at ? $"\nResolved {at:u}" : "");
    }

    private sealed record Removal(string IncidentId, string RoleId);

    private static Removal? ParseRemoval(string? data)
    {
        try { return JsonSerializer.Deserialize<Removal>(data ?? "null"); }
        catch (JsonException) { return null; }
    }

    private static string[] EventIds(string json)
    {
        try { return JsonSerializer.Deserialize<string[]>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    internal async Task<string?> LookupAsync(string participant, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > 160) return null;
        using var db = open();
        var link = await db.AppSettings.AsNoTracking().SingleOrDefaultAsync(x=>x.Key==LinkPrefix+reference);
        var id = link?.Value ?? reference;
        var decision = await db.ModerationActions.AsNoTracking().SingleOrDefaultAsync(d=>d.GroupId==group &&
            d.ActionId==id && (d.ActorUserId==participant || d.TargetUserId==participant));
        var receipt = await db.AppSettings.FromSql($"""
            SELECT * FROM AppSettings WHERE Key GLOB {$"moderation.v1.{group}.*"} AND json_valid(Value)
              AND json_extract(Value,'$.Group')={group} AND json_extract(Value,'$.Id')={id}
              AND (json_extract(Value,'$.Actor')={participant} OR json_extract(Value,'$.Target')={participant})
            """).AsNoTracking().SingleOrDefaultAsync();
        var entry = receipt == null ? null : JsonSerializer.Deserialize<ModerationReceipt>(receipt.Value);
        if (entry != null && (entry.Key != receipt!.Key || entry.Group != group || entry.Id != id)) return null;
        if (decision == null)
            return entry == null || link != null ? null :
                $"{entry.Action} · {entry.Outcome} · {entry.At:u}\nReceipt {id}\nModerator {entry.Actor}\nMember {entry.Target}";
        var prefix = LinkPrefix;
        link ??= await db.AppSettings.AsNoTracking().SingleOrDefaultAsync(x=>x.Key.StartsWith(prefix) && x.Value==id);
        string auditText = "";
        if (link != null)
        {
            var auditId = link.Key[prefix.Length..];
            var audit = await db.AuditLogs.AsNoTracking().SingleOrDefaultAsync(a=>a.GroupId==group && a.AuditLogId==auditId);
            if (audit == null || !Matches(audit,decision)) return null;
            auditText = $"\nReviewed audit · {auditId} · {audit.CreatedAt:u}";
            var incidents = await db.SecurityIncidents.AsNoTracking().Where(i=>i.GroupId==group && i.ActorUserId==decision.ActorUserId).ToListAsync();
            var keys = incidents.Select(i=>IncidentKey(group,i.IncidentId)).ToArray();
            var evidence = await db.AppSettings.AsNoTracking().Where(s=>keys.Contains(s.Key)).ToDictionaryAsync(s=>s.Key,s=>s.Value);
            foreach (var incident in incidents.Where(i=>EventIds(evidence.GetValueOrDefault(IncidentKey(group,i.IncidentId),"[]")).Contains(auditId))) auditText += "\n"+Receipt(incident);
        }
        var outcome = entry == null ? "Local record" : decision.ActionType == "warning" ? "Recorded locally" : entry.Outcome.ToString();
        return Decision(decision) + "\nOutcome · " + outcome + auditText;
    }

    public async Task<List<PeopleEvent>> TimelineAsync(string user, int limit = 200)
    {
        using var db = open();
        var audits = await db.AuditLogs.AsNoTracking().Where(a => a.GroupId == group && (a.ActorId == user || a.TargetId == user))
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).Take(limit).ToListAsync();
        var decisions = await db.ModerationActions.AsNoTracking().Where(d => d.GroupId == group &&
            (d.TargetUserId == user || d.ActorUserId == user)).OrderByDescending(d => d.ActionTime).ThenByDescending(d=>d.ActionId).Take(limit).ToListAsync();
        string prefix = LinkPrefix, incidentPrefix = IncidentKey(group, "");
        var eventKeys = audits.Select(a => prefix + a.AuditLogId).ToArray();
        var decisionIds = decisions.Select(d => d.ActionId).ToArray();
        var links = await db.AppSettings.AsNoTracking().Where(s => eventKeys.Contains(s.Key) ||
            (s.Key.StartsWith(prefix) && decisionIds.Contains(s.Value)))
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        var used = links.Values.ToHashSet();
        var missing = used.Except(decisionIds).ToArray();
        if (missing.Length > 0)
            decisions.AddRange(await db.ModerationActions.AsNoTracking().Where(d=>d.GroupId==group &&
                (d.ActorUserId==user || d.TargetUserId==user) && missing.Contains(d.ActionId)).ToListAsync());
        var byPair = decisions.ToLookup(d => (d.ActorUserId, d.TargetUserId));
        var merged = new HashSet<string>();
        var timeline = new List<PeopleEvent>();
        foreach(var receipt in await new JoinDecisionJournal(open).HistoryAsync(group,user,limit))
            timeline.Add(new(receipt.At,"Join request", $"{receipt.State} · {receipt.Action}\nOperator {receipt.Actor}") {Moderation=true});
        var review = new PendingActions(open, group);
        foreach(var archived in new[]{false,true})
            foreach(var item in await review.ReadAsync(archived,user,timelineLimit:limit))
                timeline.Add(new(item.At,archived?"Reviewed reminder":"Pending action",item.Details+"\n"+item.LastCheck)
                    { Moderation=true });
        var receiptKeys = decisions.Select(d=>$"moderation.v1.{group}.{d.TargetUserId}.{d.ActionId}").ToArray();
        var receiptsForMember = await db.AppSettings.AsNoTracking().Where(x=>receiptKeys.Contains(x.Key)).ToListAsync();
        foreach (var uncertain in new[] { true, false })
        {
            var rows = await db.AppSettings.FromSql($"""
                SELECT * FROM AppSettings WHERE Key GLOB {$"moderation.v1.{group}.*"} AND json_valid(Value)
                    AND json_extract(Value,'$.Group') = {group}
                    AND (json_extract(Value,'$.Target') = {user} OR json_extract(Value,'$.Actor') = {user})
                    AND json_extract(Value,'$.Outcome') IN (0,2,3)
                    AND (json_extract(Value,'$.Outcome')=0 AND NOT EXISTS
                        (SELECT 1 FROM AppSettings r WHERE r.Key='reviewed.' || AppSettings.Key)) = {uncertain}
                ORDER BY LastUpdated DESC, Key LIMIT {(uncertain ? -1 : limit)}
                """).AsNoTracking().ToListAsync();
            receiptsForMember.AddRange(rows);
        }
        var confirmed = new HashSet<string>();
        foreach (var row in receiptsForMember)
        {
            ModerationReceipt? entry;
            try { entry = JsonSerializer.Deserialize<ModerationReceipt>(row.Value); }
            catch (JsonException) { continue; }
            if (entry == null || entry.Key != row.Key || (entry.Target != user && entry.Actor != user) || entry.Group != group) continue;
            if (entry.Outcome == ModerationOutcome.Confirmed)
            {
                if (byPair[(entry.Actor,entry.Target)].Any(d=>d.ActionId==entry.Id && d.ActionType==entry.Action))
                    confirmed.Add(entry.Id);
            }
            else timeline.Add(new(entry.At, entry.Outcome.ToString(),
                $"{entry.Action} · {entry.Outcome} · excluded from totals\nReceipt {entry.Id}\nModerator {entry.Actor}\nMember {entry.Target}") { Moderation = true, DecisionId = entry.Id });
        }
        string Summary(ModerationActionEntity d)
        {
            var state = confirmed.Contains(d.ActionId) ? d.ActionType == "warning" ? "Recorded locally" : "Confirmed" :
                byPair[(d.ActorUserId,d.TargetUserId)].Any(other => !confirmed.Contains(other.ActionId) && other.ActionId != d.ActionId &&
                    other.ActionType == d.ActionType && other.Reason == d.Reason &&
                    Math.Abs((other.ActionTime-d.ActionTime).TotalSeconds)<10)
                ? "Possible duplicate · review audit" : "Local record";
            return Decision(d) + "\nOutcome · " + state;
        }
        var auditIds = audits.Select(a => a.AuditLogId).ToArray();
        var delivery = await new DeliveryHistory(open).ForEventsAsync(group, auditIds);
        var removals = await db.SecurityActions.AsNoTracking().Where(s => s.GroupId == group &&
            s.ActionType == "automatic_role_remove" && s.AuditLogId != null && auditIds.Contains(s.AuditLogId))
            .ToListAsync();
        var actors = audits.Select(a => a.ActorId).Concat(removals.Select(s => s.TargetUserId)).Append(user).OfType<string>().Distinct().ToArray();
        var incidents = await db.SecurityIncidents.AsNoTracking().Where(i => i.GroupId == group &&
            actors.Contains(i.ActorUserId)).ToListAsync();
        var incidentKeys = incidents.Select(i => incidentPrefix + i.IncidentId).ToArray();
        var mappings = await db.AppSettings.AsNoTracking().Where(s => incidentKeys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        var receipts = incidents.SelectMany(i => EventIds(mappings.GetValueOrDefault(incidentPrefix + i.IncidentId, "[]"))
            .Select(id => (id, incident: i))).ToLookup(x => (x.id, x.incident.ActorUserId), x => x.incident);

        foreach (var a in audits)
        {
            var matches = byPair[(a.ActorId ?? "", a.TargetId ?? "")].Where(d => Matches(a, d));
            var linked = links.TryGetValue(prefix + a.AuditLogId, out var id);
            var decision = linked ? matches.FirstOrDefault(d => d.ActionId == id) : null;
            var related = receipts[(a.AuditLogId, a.ActorId ?? "")].ToList();
            var removal = removals.FirstOrDefault(s => s.AuditLogId == a.AuditLogId &&
                s.ActorUserId == a.ActorId && s.TargetUserId == a.TargetId);
            if (ParseRemoval(removal?.AdditionalData) is { } match &&
                incidents.FirstOrDefault(i => i.IncidentId == match.IncidentId && i.ActorUserId == a.TargetId &&
                    i.RoleRemoverUserId == a.ActorId && SecurityMonitorService.RoleIds(i.RemovedRoleIds).Contains(match.RoleId))
                    is { } original && !related.Contains(original))
                related.Add(original);
            var detail = $"{a.EventType} · {a.Description}\nAudit {a.AuditLogId} · {a.CreatedAt:u}\nActor {a.ActorName} {a.ActorId}\nTarget {a.TargetName} {a.TargetId}";
            if (!string.IsNullOrWhiteSpace(a.InstanceId)) detail += $"\nInstance {a.InstanceId}";
            detail += delivery.TryGetValue(a.AuditLogId, out var sent)
                ? $"\nDiscord · {sent.Outcome} · {sent.Utc:u}" + (sent.RetryUtc is { } end ? $" · Cooldown ends {end.UtcDateTime:u}" : "")
                : "\nDiscord · No matching local receipt";
            if (decision != null)
            {
                merged.Add(decision.ActionId);
                detail += "\n\n" + Summary(decision);
            }
            foreach (var incident in related) detail += "\n\n" + Receipt(incident);
            timeline.Add(new(a.CreatedAt, decision != null ? "Linked decision" : related.Count > 0 ? "Incident audit" :
                a.ActorId == user ? "Actor" : "Target", detail)
            {
                AuditId = a.AuditLogId, DecisionId = decision?.ActionId,
                Moderation = related.Count > 0 || Kind(a.EventType) != null || a.EventType.Contains(".role.") || a.EventType.EndsWith(".unban"),
                Choices = linked || Kind(a.EventType) == null ? [] : matches.Where(d => !used.Contains(d.ActionId))
                    .Select(d => new DecisionChoice(d.ActionId, Decision(d).ReplaceLineEndings("  "))).ToArray()
            });
        }
        foreach (var d in decisions.Where(d => !merged.Contains(d.ActionId)))
            timeline.Add(new(d.ActionTime, "Decision", Summary(d)) { Moderation = true, DecisionId = d.ActionId });
        foreach (var d in decisions.Where(d => d.RevokedAt.HasValue))
            timeline.Add(new(d.RevokedAt!.Value, "Revoked", Decision(d)) { Moderation = true });
        foreach (var i in incidents.Where(i => i.ActorUserId == user))
        {
            timeline.Add(new(i.DetectedAt, "Security", Receipt(i)) { Moderation = true });
            if (i.ResolvedAt is DateTime at) timeline.Add(new(at, "Resolution", Receipt(i)) { Moderation = true });
        }
        foreach (var r in await db.RoleSnapshots.AsNoTracking().Where(r => r.GroupId == group && r.UserId == user).ToListAsync())
        {
            var detail = r.RoleName + (r.SnapshotId.Length == 0 ? "" : $"\nSnapshot {r.SnapshotId} · {r.RoleId}");
            timeline.Add(new(r.CreatedAt, "Role snapshot", detail) { Moderation = true });
            if (r.IsRestored && r.RestoredAt is DateTime at)
                timeline.Add(new(at, "Role restored", detail) { Moderation = true });
        }
        return timeline;
    }
}
