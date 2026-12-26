using System.IO;
using Microsoft.Data.Sqlite;

namespace VRCGroupTools.Services;

public sealed record SqliteInviteTable(string Name, IReadOnlyList<string> Columns);

/// <summary>Reads an external database without changing its schema, journal mode or rows.</summary>
public sealed class SqliteInviteSource
{
    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
    private static async Task<SqliteConnection> OpenAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The selected SQLite database is unavailable.", path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 }.ToString());
        try
        {
            await connection.OpenAsync(token);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF;";
            await command.ExecuteNonQueryAsync(token);
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    public Task<List<SqliteInviteTable>> InspectAsync(string path, CancellationToken token = default) => Task.Run(async () =>
    {
        using var connection = await OpenAsync(path, token);
        var names = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) names.Add(reader.GetString(0));
        }
        var tables = new List<SqliteInviteTable>();
        foreach (var name in names)
        {
            var columns = new List<string>();
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({Quote(name)})";
            using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) columns.Add(reader.GetString(1));
            if (columns.Count > 0) tables.Add(new(name, columns));
        }
        return tables;
    }, token);

    public Task<(List<string> Ids, int Invalid, int Duplicates)> PreviewAsync(string path, string table, string column) =>
        Task.Run(async () =>
        {
            using var db = await OpenAsync(path, default);
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"SELECT source.{Quote(column)} FROM {Quote(table)} AS source";
            using var reader = await cmd.ExecuteReaderAsync();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            int invalid = 0, duplicates = 0;
            while (await reader.ReadAsync())
            {
                var id = Convert.ToString(reader.GetValue(0))?.Trim().ToLowerInvariant();
                if (!ApprovalPublisher.Id(id, "usr")) invalid++;
                else if (!ids.Add(id!)) duplicates++;
            }
            return (ids.ToList(), invalid, duplicates);
        });

    public Task<List<string>> ReadAsync(string path, string table, string column, CancellationToken token = default) => Task.Run(async () =>
    {
        using var connection = await OpenAsync(path, token);
        using var command = connection.CreateCommand();
        // Identifiers are quoted, never treated as SQL. Full scans also find late inserts,
        // edited rows and WITHOUT ROWID tables without relying on a timestamp/watermark.
        command.CommandText = $"SELECT DISTINCT source.{Quote(column)} FROM {Quote(table)} AS source WHERE source.{Quote(column)} IS NOT NULL";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            var id = Convert.ToString(reader.GetValue(0))?.Trim().ToLowerInvariant();
            if (ApprovalPublisher.Id(id, "usr")) ids.Add(id!);
        }
        return ids.ToList();
    }, token);
}
