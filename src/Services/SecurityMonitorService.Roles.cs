using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;

namespace VRCGroupTools.Services;

public sealed record IncidentRestoreResult(bool Complete, string Message);

public partial class SecurityMonitorService
{
    private static async Task ReconcileCompletedAsync(AppDbContext db, string group)
    {
        var open = await db.SecurityIncidents.Where(i => i.GroupId == group && i.RolesRemoved &&
            !i.IsResolved && i.RestoredRoleIds != null).ToListAsync();
        foreach (var incident in open)
        {
            var removed = RoleIds(incident.RemovedRoleIds);
            if (removed.Length > 0 && removed.All(id => ApprovalPublisher.Id(id, "grol")) &&
                !removed.Except(RoleIds(incident.RestoredRoleIds)).Any())
                incident.IsResolved = true; // Historical resolution time is unknown.
        }
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync();
    }

    private static readonly SemaphoreSlim RestoreGate = new(1, 1);

    public static string[] RoleIds(string? ids) =>
        (ids ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();

    private static async Task<string?> MatchAutomaticRemovalAsync(AppDbContext db, SecurityActionEntity action, string roleId)
    {
        // Match exactly one audit event per successful removal, including across restarts.
        var earliest = action.ActionTime.AddMinutes(-2);
        var latest = action.ActionTime.AddSeconds(5);
        var candidates = await db.SecurityIncidents.AsNoTracking().Where(i =>
            i.GroupId == action.GroupId && i.ActorUserId == action.TargetUserId &&
            i.RoleRemoverUserId == action.ActorUserId && i.RolesRemoved &&
            i.DetectedAt >= earliest && i.DetectedAt <= latest).ToListAsync();
        foreach (var incident in candidates.Where(i => RoleIds(i.RemovedRoleIds).Contains(roleId)))
        {
            var match = JsonConvert.SerializeObject(new { incident.IncidentId, RoleId = roleId });
            if (!await db.SecurityActions.AnyAsync(a => a.GroupId == action.GroupId &&
                a.ActionType == "automatic_role_remove" && a.AdditionalData == match))
                return match;
        }
        return null;
    }

    private bool Active(string groupId, string? account, long session) =>
        !string.IsNullOrWhiteSpace(account) && _apiService.IsLoggedIn && _apiService.CurrentUserId == account &&
        _apiService.InvitationSession == session && _apiService.CurrentGroupId == groupId &&
        _settingsService.CurrentGroupId == groupId;

    private async Task ApplyIncidentPolicyAsync(AppDbContext db, SecurityIncidentEntity incident, DateTime firstCountedAction, Func<bool>? isCurrent)
    {
        var groupId = incident.GroupId;
        var userId = incident.ActorUserId;
        var group = _settingsService.GetGroupConfig(groupId);
        if (group?.SecurityAutoRemoveRoles != true || !group.SecurityMonitoringEnabled ||
            group.SecurityRoleRemovalEnabledAtUtc is not DateTime enabled || firstCountedAction < enabled)
            return;

        var account = _apiService.CurrentUserId;
        var session = _apiService.InvitationSession;
        var settings = _settingsService.Settings;
        var requireOwner = settings.SecurityRequireOwnerRole;
        var designated = settings.SecurityOwnerUserId?.Trim();
        // Recheck the originating poll even after the API's rate-limit wait. Already
        // completed changes must still be saved so they can be restored later.
        bool Allowed() => isCurrent?.Invoke() != false && Active(groupId, account, session) &&
            _settingsService.GetGroupConfig(groupId) == group && group.CanRemoveRoles(account) &&
            group.SecurityRoleRemovalEnabledAtUtc == enabled && settings.SecurityMonitoringEnabled &&
            settings.SecurityRequireOwnerRole == requireOwner && settings.SecurityOwnerUserId?.Trim() == designated &&
            (string.IsNullOrEmpty(designated) || account == designated) &&
            !settings.SecurityTrustedUserIds.Contains(userId) && userId != account;

        try
        {
            if (!Allowed())
            {
                incident.Details += "\nAlert only. The signed-in account is protected or removal is not authorized.";
            }
            else
            {
                var live = await _apiService.GetGroupAsync(groupId);
                if (!Allowed() || live?.Id != groupId || string.IsNullOrWhiteSpace(live.OwnerId) ||
                    live.OwnerId == userId || (requireOwner && live.OwnerId != account))
                {
                    incident.Details += "\nAlert only. Group ownership check did not authorize removal.";
                }
                else
                {
                    var member = await _apiService.GetGroupMemberAsync(groupId, userId);
                    if (member?.UserId != userId || !member.HasVerifiedRoles)
                    {
                        incident.Details += "\nAlert only. Could not verify this member's roles.";
                        await db.SaveChangesAsync();
                        return;
                    }
                    var roles = member.RoleIds.Distinct().ToArray();
                    var removed = new List<string>();
                    foreach (var role in roles)
                    {
                        if (!Allowed()) break;
                        if (!ApprovalPublisher.Id(role, "grol")) continue;
                        var intent = new AppSettingEntity
                        {
                            Key = $"ps.{groupId}.{Guid.NewGuid():N}",
                            Value = $"{userId}|{role}|{incident.IncidentId}|{account}",
                            LastUpdated = DateTime.UtcNow
                        };
                        db.AppSettings.Add(intent);
                        await db.SaveChangesAsync();
                        var cancelled = false;
                        bool Guard()
                        {
                            if (Allowed()) return true;
                            cancelled = true;
                            return false;
                        }
                        if (!Guard() || !await _apiService.ChangeIncidentRoleAsync(groupId, userId, role, false, Guard))
                        {
                            if (cancelled) db.AppSettings.Remove(intent);
                            else incident.Details += "\nUnconfirmed role removal. Review Pending actions.";
                            await db.SaveChangesAsync();
                            continue;
                        }
                        db.AppSettings.Remove(intent);
                        removed.Add(role);
                        incident.RoleRemoverUserId = account;
                        incident.RolesRemoved = true;
                        incident.RemovedRoleIds = string.Join(",", removed);
                        // A later error must not lose the IDs needed for recovery.
                        await db.SaveChangesAsync();
                        await UpdateRoleCacheAsync(groupId, userId, role, false);
                    }
                    incident.Details += $"\nAutomatically removed {removed.Count} of {roles.Length} role(s).";
                }
            }
        }
        catch (Exception ex)
        {
            LoggingService.Warn("SECURITY", $"Role removal stopped ({ex.GetType().Name}).");
            incident.Details += "\nAutomatic role removal was interrupted. Check the group audit log.";
        }
        await db.SaveChangesAsync();
        LoggingService.Info("SECURITY", $"Incident {incident.IncidentId}: {RoleIds(incident.RemovedRoleIds).Length} roles removed.");
    }

    private async Task UpdateRoleCacheAsync(string groupId, string userId, string roleId, bool add)
    {
        try { await _cacheService.EditCachedMemberAsync(groupId, userId, roleId, add); }
        catch (Exception ex) { LoggingService.Warn("SECURITY", $"Could not update cached role ({ex.GetType().Name})."); }
    }

    public async Task<IncidentRestoreResult> RestorePermissionsAsync(string groupId, string incidentId, Func<string, bool> confirm)
    {
        if (!await RestoreGate.WaitAsync(0)) return new(false, "A permission review is already open.");
        try
        {
            var account = _apiService.CurrentUserId;
            var session = _apiService.InvitationSession;
            bool Current() => Active(groupId, account, session);
            if (!Current() || !ApprovalPublisher.Id(groupId, "grp"))
                return new(false, "Select the original group and sign in before restoring permissions.");

            using var db = _createContext();
            var incident = await db.SecurityIncidents.SingleOrDefaultAsync(i => i.GroupId == groupId && i.IncidentId == incidentId);
            if (incident?.RolesRemoved != true || !ApprovalPublisher.Id(incident.ActorUserId, "usr"))
                return new(false, "No recoverable incident for this group.");
            var target = incident.ActorUserId;
            var removed = RoleIds(incident.RemovedRoleIds);
            if (removed.Length == 0 || removed.Any(id => !ApprovalPublisher.Id(id, "grol")))
                return new(false, "The incident has no valid list of removed roles. Review the group audit log.");

            var done = RoleIds(incident.RestoredRoleIds).Intersect(removed).ToHashSet();
            if (done.Count == removed.Length)
            {
                await ReconcileCompletedAsync(db, groupId);
                return new(true, "All recorded roles were already restored.");
            }
            var member = await _apiService.GetGroupMemberAsync(groupId, target);
            if (!Current() || member?.UserId != target || !member.HasVerifiedRoles)
                return new(false, "Could not verify current group membership and roles. No changes made.");
            var roles = await _apiService.GetGroupRolesAsync(groupId);
            if (!Current() || roles.Count == 0) return new(false, "Could not verify roles for the selected group.");
            var pending = removed.Except(done).ToArray();
            var present = pending.Intersect(member.RoleIds).ToArray();
            var missing = pending.Except(present).ToArray();
            var assignments = roles.Where(r => missing.Contains(r.RoleId)).DistinctBy(r => r.RoleId).ToArray();
            var unavailable = missing.Except(assignments.Select(r => r.RoleId)).ToArray();
            if (assignments.Length == 0 && present.Length == 0)
                return new(false, "The recorded roles are no longer available in this group.");

            var review = $"Group: {groupId}\nMember: {incident.ActorDisplayName}\n{target}\nIncident: {incident.DetectedAt:yyyy-MM-dd HH:mm:ss} UTC\n\n" +
                (assignments.Length == 0 ? "No new assignments needed." : "Assign these missing roles:\n" +
                    string.Join("\n", assignments.Select(r => $"• {r.Name} ({r.RoleId})"))) +
                $"\n\nAlready held or restored: {present.Length + done.Count}. Unavailable: {unavailable.Length}." +
                "\nOnly roles recorded for this incident are included. Existing roles stay in place.";
            if (!confirm(review)) return new(false, "Restore cancelled. No changes made.");
            if (!Current()) return new(false, "Group or account changed. Restore cancelled.");

            done.UnionWith(present);
            var failed = new List<string>();
            foreach (var role in assignments)
            {
                if (!Current()) break;
                if (!await _apiService.ChangeIncidentRoleAsync(groupId, target, role.RoleId, true, Current))
                {
                    failed.Add(role.Name);
                    continue;
                }
                done.Add(role.RoleId);
                incident.RestoredRoleIds = string.Join(",", done);
                if (done.Count == removed.Length)
                {
                    incident.IsResolved = true;
                    incident.ResolvedAt ??= DateTime.UtcNow;
                }
                await db.SaveChangesAsync();
                await UpdateRoleCacheAsync(groupId, target, role.RoleId, true);
            }
            incident.RestoredRoleIds = string.Join(",", done);
            var complete = done.Count == removed.Length;
            if (complete)
            {
                incident.IsResolved = true;
                incident.ResolvedAt ??= DateTime.UtcNow;
            }
            await db.SaveChangesAsync();
            LoggingService.Info("SECURITY", $"Incident {incidentId}: {done.Count}/{removed.Length} roles restored or present.");
            var message = $"{done.Count} of {removed.Length} roles restored or already present.";
            if (!Current()) message += " Stopped because the group or account changed.";
            if (failed.Count > 0) message += $" Could not confirm {string.Join(", ", failed)}. Check your role permissions and retry.";
            if (unavailable.Length > 0) message += $" {unavailable.Length} recorded role(s) unavailable.";
            return new(complete, message);
        }
        catch (Exception ex)
        {
            LoggingService.Warn("SECURITY", $"Permission restore interrupted ({ex.GetType().Name}).");
            return new(false, "Restore interrupted. Check the member’s current roles before retrying.");
        }
        finally { RestoreGate.Release(); }
    }
}
