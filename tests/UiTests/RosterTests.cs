using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using VRCGroupTools;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class RosterTests
{
    public static async Task Run(PreviewServices preview)
    {
        // Exercise the production cache serializer across reopened SQLite connections.
        var database = DispatchProxy.Create<IDatabaseService, RosterDatabase>();
        ((RosterDatabase)database).FileName = Path.Combine(preview.Root, "roster.db");
        var cache = new CacheService(database);
        var group = preview.Groups[0].GroupId;
        var key = $"group_members_{group}";
        await cache.SaveAsync(key, new List<GroupMember> { new() { UserId = "a" }, new() { UserId = "b" } });
        await cache.EditCachedMemberAsync(group, "a", "host", true);
        var reopened = new CacheService(database);
        var rows = await reopened.LoadAsync<List<GroupMember>>(key);
        if (rows?.Count != 2 || !rows[0].RoleIds.SequenceEqual(new[] { "host" }))
            throw new Exception("Role edit did not survive a SQLite reload");
        await reopened.EditCachedMemberAsync(group, "a", "host", false);
        await reopened.EditCachedMemberAsync(group, "b");
        rows = await cache.LoadAsync<List<GroupMember>>(key);
        if (rows?.Count != 1 || rows[0].RoleIds.Count != 0 || rows[0].UserId != "a")
            throw new Exception("Member removal or role removal was not persisted");
    }
}

public class RosterDatabase : DispatchProxy
{
    public string FileName = "";
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "SearchAuditLogsAsync") return Task.FromResult(new List<VRCGroupTools.Data.Models.AuditLogEntity>());
        using var connection = new SqliteConnection($"Data Source={FileName};Pooling=False");
        connection.Open();
        using var sql = connection.CreateCommand();
        sql.CommandText = "CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY, Value TEXT)";
        sql.ExecuteNonQuery();
        sql.Parameters.AddWithValue("$key", (string)args![0]!);
        if (method!.Name == "GetSettingAsync")
        {
            sql.CommandText = "SELECT Value FROM Settings WHERE Key = $key";
            return Task.FromResult((string?)sql.ExecuteScalar());
        }
        if (method.Name != "SaveSettingAsync") throw new NotSupportedException(method.Name);
        sql.Parameters.AddWithValue("$value", (string)args[1]!);
        sql.CommandText = "INSERT OR REPLACE INTO Settings VALUES ($key, $value)";
        sql.ExecuteNonQuery();
        return Task.CompletedTask;
    }
}
