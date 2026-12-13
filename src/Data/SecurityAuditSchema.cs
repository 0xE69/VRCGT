using Microsoft.EntityFrameworkCore;

namespace VRCGroupTools.Data;

public static class SecurityAuditSchema
{
    public static async Task EnsureAsync(AppDbContext context)
    {
        await context.Database.OpenConnectionAsync();
        var connection = context.Database.GetDbConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(SecurityActions)";
        var hasAuditLogId = false;
        using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                hasAuditLogId |= reader.GetString(1) == "AuditLogId";

        // Preserve legacy history, but never use its poll-time duplicates for enforcement.
        if (!hasAuditLogId)
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityActions ADD COLUMN AuditLogId TEXT NULL");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_SecurityActions_GroupId_AuditLogId ON SecurityActions(GroupId, AuditLogId)");

        command.CommandText = "PRAGMA table_info(SecurityIncidents)";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) columns.Add(reader.GetString(1));
        if (!columns.Contains("RoleRemoverUserId"))
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityIncidents ADD COLUMN RoleRemoverUserId TEXT NULL");
        if (!columns.Contains("RestoredRoleIds"))
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE SecurityIncidents ADD COLUMN RestoredRoleIds TEXT NULL");
    }
}
