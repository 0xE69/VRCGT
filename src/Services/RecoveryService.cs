using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using VRCGroupTools.Data;

namespace VRCGroupTools.Services;

public sealed record RecoveryPolicy(int Days = 0, bool BeforeRemoval = false, DateTime? LastUtc = null, bool Rotate = false);
public sealed record RecoveryCopy(string File, DateTime Created, long Bytes)
{
    public string Label => $"{Created:dd MMM yyyy  HH:mm:ss}    ·    {Bytes / 1048576d:N1} MB    ·    {(Path.GetFileName(File).StartsWith("Before-roles") ? "Before role removal" : Path.GetFileName(File).Split('-')[0])}";
}

public sealed class RecoveryService(WorkspaceDatabase workspace)
{
    public static RecoveryService Current { get; } = new(WorkspaceDatabase.Current);
    private readonly object _gate = new();
    private const int Limit = 256 * 1024 * 1024;
    private const string Extension = ".vrcgt-backup";
    private static SqliteConnection Open(string file, bool write = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = file, Mode = write ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        return db;
    }

    public RecoveryPolicy Read()
    {
        using var db = Open(workspace.DatabasePath);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='LocalRecovery'";
        if ((long)cmd.ExecuteScalar()! == 0) return new();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='ScheduledRetention'";
        bool rotate = false;
        if ((long)cmd.ExecuteScalar()! != 0)
        {
            cmd.CommandText = "SELECT Enabled FROM ScheduledRetention WHERE Id=1";
            rotate = cmd.ExecuteScalar() is 1L;
        }
        cmd.CommandText = "SELECT Days, BeforeRemoval, LastUtc FROM LocalRecovery WHERE Id=1";
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return new();
        var days = row.GetInt32(0);
        return new(days is 1 or 7 ? days : 0, row.GetBoolean(1),
            row.IsDBNull(2) ? null : new DateTime(row.GetInt64(2), DateTimeKind.Utc), rotate);
    }

    public void Configure(int days, bool before, bool rotate = false)
    {
        lock (_gate) Save(new(days, before, Read().LastUtc, rotate));
    }

    private void Save(RecoveryPolicy policy)
    {
        if (policy.Days is not (0 or 1 or 7)) throw new ArgumentOutOfRangeException(nameof(policy));
        using var db = Open(workspace.DatabasePath, true);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS LocalRecovery(Id INTEGER PRIMARY KEY, Days INTEGER, BeforeRemoval INTEGER, LastUtc INTEGER);
            CREATE TABLE IF NOT EXISTS ScheduledRetention(Id INTEGER PRIMARY KEY, Enabled INTEGER);
            INSERT OR REPLACE INTO ScheduledRetention VALUES(1,$rotate);
            INSERT OR REPLACE INTO LocalRecovery VALUES(1,$days,$before,$last);
            """;
        cmd.Parameters.AddWithValue("$rotate", policy.Rotate);
        cmd.Parameters.AddWithValue("$days", policy.Days);
        cmd.Parameters.AddWithValue("$before", policy.BeforeRemoval);
        cmd.Parameters.AddWithValue("$last", (object?)policy.LastUtc?.Ticks ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public RecoveryCopy[] List() => !Directory.Exists(workspace.Backups) ? [] :
        Directory.EnumerateFiles(workspace.Backups, "*" + Extension).Select(p => new FileInfo(p))
        .OrderByDescending(f => f.LastWriteTime).Select(f => new RecoveryCopy(f.FullName, f.LastWriteTime, f.Length)).ToArray();

    public string? Run(bool manual = false, bool beforeRemoval = false)
    {
        lock (_gate)
        {
            var settings = Read();
            if (beforeRemoval && !settings.BeforeRemoval) return null;
            if (!manual && !beforeRemoval && (settings.Days == 0 ||
                settings.LastUtc?.AddDays(settings.Days) > DateTime.UtcNow)) return null;
            CheckSize(workspace.DatabasePath);
            Directory.CreateDirectory(workspace.Backups);
            var name = beforeRemoval ? "Before-roles" : manual ? "Manual" : "Scheduled";
            var target = Path.Combine(workspace.Backups, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}{Extension}");
            var temp = workspace.Export(Path.Combine(workspace.Backups, Path.GetRandomFileName()));
            try
            {
                CheckSize(temp);
                var plain = File.ReadAllBytes(temp);
                try
                {
                    var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                    using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                    output.Write(encrypted);
                    output.Flush(true);
                }
                finally { CryptographicOperations.ZeroMemory(plain); }
                var check = Unpack(target);
                File.Delete(check);
                if (!beforeRemoval) Save(settings with { LastUtc = DateTime.UtcNow });
                // Rotate only after verification. Never delete manual or pre-removal backups.
                if (settings.Rotate && !manual && !beforeRemoval)
                {
                    try
                    {
                        foreach (var old in List().Where(c => c.File != target &&
                            System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(c.File),
                                @"^Scheduled-[0-9]{8}-[0-9]{6}-[0-9]{3}-[a-f0-9]{32}\.vrcgt-backup$")).Skip(9))
                            File.Delete(old.File);
                    }
                    catch (Exception e) { System.Diagnostics.Trace.TraceWarning($"Backup rotation skipped ({e.GetType().Name})."); }
                }
                return target;
            }
            catch { File.Delete(target); throw; }
            finally { File.Delete(temp); }
        }
    }

    private static void CheckSize(string file)
    {
        if (new FileInfo(file).Length > Limit) throw new IOException("Encrypted backups support up to 256 MB. Use Settings → Export for larger databases.");
    }

    private string Unpack(string file, string? drillPath = null)
    {
        CheckSize(file);
        var destination = drillPath ?? Path.Combine(Path.GetDirectoryName(workspace.DatabasePath)!, $"Recovered-{Guid.NewGuid():N}.db");
        var data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        try
        {
            using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write)) stream.Write(data);
            WorkspaceDatabase.Verify(destination);
            return destination;
        }
        catch { File.Delete(destination); throw; }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public string Recover(string file) => Unpack(file);

    private sealed record Snapshot(Dictionary<string,string> Schema, Dictionary<string,long> Rows,
        Dictionary<(string Group, string User), HashSet<string>> Roles, Dictionary<string,long> ByGroup, long Moderation, long Pending, long Unresolved, long UncertainInvites, long Reviewed, long Checks);

    private static Snapshot Inspect(string path)
    {
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;";
        cmd.ExecuteNonQuery();
        using var transaction = db.BeginTransaction(deferred: true);
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT type, name, sql FROM sqlite_schema WHERE name NOT GLOB 'sqlite_*' AND sql IS NOT NULL ORDER BY name";
        var schema = new Dictionary<string,string>();
        var tables = new List<string>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var type = reader.GetString(0);
                var name = reader.GetString(1);
                schema[type + " " + name] = reader.GetString(2);
                if (type == "table" && !reader.GetString(2).StartsWith("CREATE VIRTUAL", StringComparison.OrdinalIgnoreCase))
                    tables.Add(name);
            }
        }
        var counts = new Dictionary<string,long>();
        foreach (var table in tables)
        {
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\"";
            counts[table] = (long)cmd.ExecuteScalar()!;
        }
        var roles = new Dictionary<(string,string), HashSet<string>>();
        cmd.CommandText = "SELECT Key, Value FROM AppSettings WHERE Key GLOB 'group_members_*'";
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var group = reader.GetString(0)["group_members_".Length..];
                using var roster = System.Text.Json.JsonDocument.Parse(reader.GetString(1));
                if (roster.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                foreach (var member in roster.RootElement.EnumerateArray())
                {
                    if (!member.TryGetProperty("UserId", out var uid) || uid.GetString() is not { Length: > 0 } user ||
                        !member.TryGetProperty("RoleIds", out var ids) || ids.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    roles[(group,user)] = ids.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToHashSet();
                }
            }
        }
        long Count(string sql)
        {
            cmd.CommandText = sql;
            return (long)cmd.ExecuteScalar()!;
        }
        cmd.CommandText = """
            SELECT json_extract(m.Value,'$.Group'), COUNT(*) FROM AppSettings m
            WHERE m.Key GLOB 'moderation.v1.*' AND CASE WHEN json_valid(m.Value) THEN json_extract(m.Value,'$.Outcome')=0 END
              AND NOT EXISTS (SELECT 1 FROM AppSettings r WHERE r.Key='reviewed.'||m.Key)
            GROUP BY 1
            """;
        var byGroup = new Dictionary<string,long>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) byGroup[reader.IsDBNull(0) ? "Unknown group" : reader.GetString(0)] = reader.GetInt64(1);
        var moderation = byGroup.Values.Sum();
        var pending = moderation + Count("SELECT COUNT(*) FROM AppSettings WHERE Key GLOB 'pending.role.*' OR Key GLOB 'ps.*' OR Key GLOB 'pj.*'");
        var unresolved = Count("SELECT COUNT(*) FROM SecurityIncidents WHERE IsResolved=0");
        var invites = tables.Contains("GroupInviteLedger") ?
            Count("SELECT COUNT(*) FROM GroupInviteLedger WHERE State IN ('Unknown','InFlight')") : 0;
        return new(schema, counts, roles, byGroup, moderation, pending, unresolved, invites,
            Count("SELECT COUNT(*) FROM AppSettings WHERE Key GLOB 'reviewed.*'"),
            Count("SELECT COUNT(*) FROM AppSettings WHERE Key GLOB 'proof.*'"));
    }

    public string Forecast(int frequency, bool rotate)
    {
        var size = new FileInfo(workspace.DatabasePath).Length;
        var scheduled = frequency == 0 ? 0 : (int)Math.Ceiling(30d / frequency);
        var estimate = size * (rotate ? Math.Min(10, scheduled) : scheduled);
        return $"Next 30 days · {scheduled} scheduled · about {estimate / 1048576d:N1} MB at current size, excluding manual copies";
    }

    public string Compare(string file)
    {
        var directory = Directory.CreateTempSubdirectory("VRCGT-rehearsal-");
        var drill = new WorkspaceDatabase(directory.FullName);
        try
        {
            Unpack(file, drill.DefaultPath);
            drill.Prepare();
            drill.Migrate();
            WorkspaceDatabase.Verify(drill.DatabasePath);
            return Differences(Inspect(drill.DatabasePath), Inspect(workspace.DatabasePath), "Verified disposable workspace");
        }
        finally
        {
            // Delete only the private directory created by this invocation.
            directory.Delete(recursive: true);
        }
    }

    public string CompareWorkingCopy(string file)
    {
        WorkspaceDatabase.Verify(file);
        return Differences(Inspect(file), Inspect(workspace.DatabasePath), "Selected → current workspace");
    }

    public string UpgradeReview()
    {
        WorkspaceDatabase.Verify(workspace.DatabasePath);
        var latest = List().FirstOrDefault();
        if (latest != null) return $"Last encrypted backup {latest.Created:g} → current\n" + Compare(latest.File);
        var live = Inspect(workspace.DatabasePath);
        return $"Current database verified · {live.Pending} pending actions ({live.Moderation} moderation) · {live.Unresolved} open incidents · {live.UncertainInvites} uncertain invitations · {live.Reviewed} reviewed · {live.Checks} checks.\n" +
            string.Concat(live.ByGroup.Select(x=>$"{x.Key} · {x.Value} unreviewed · Activity Centre → Pending actions\n")) +
            "No encrypted recovery copy found. Use Operations → Recovery to back up before updating.";
    }

    private static string Differences(Snapshot saved, Snapshot live, string label)
    {
        var changes = saved.Schema.Keys.Union(live.Schema.Keys)
            .Where(k => saved.Schema.GetValueOrDefault(k) != live.Schema.GetValueOrDefault(k)).ToList();
        var lines = new List<string>
        {
            label + " · Active workspace unchanged",
            $"Unreviewed moderation   {saved.Moderation} → {live.Moderation}",
            $"Pending actions   {saved.Pending} → {live.Pending}    ·    Open incidents   {saved.Unresolved} → {live.Unresolved}",
            $"Reviewed reminders   {saved.Reviewed} → {live.Reviewed}    ·    Verification records   {saved.Checks} → {live.Checks}",
            $"Uncertain invitations   {saved.UncertainInvites} → {live.UncertainInvites}",
            changes.Count == 0 ? "Schema matches" : $"Schema differences ({changes.Count}) · {string.Join(", ", changes.Take(12))}"
        };
        foreach (var groupId in saved.ByGroup.Keys.Union(live.ByGroup.Keys).Order())
            lines.Add($"{groupId} · unreviewed moderation {saved.ByGroup.GetValueOrDefault(groupId)} → {live.ByGroup.GetValueOrDefault(groupId)} · Activity Centre → Pending actions");
        var common = saved.Roles.Keys.Intersect(live.Roles.Keys).ToList();
        var removed = common.Sum(k => saved.Roles[k].Except(live.Roles[k]).Count());
        var added = common.Sum(k => live.Roles[k].Except(saved.Roles[k]).Count());
        lines.Add($"Cached roles · {common.Count:N0} matched memberships · {saved.Roles.Count - common.Count:N0} backup only · {live.Roles.Count - common.Count:N0} current only");
        lines.Add(common.Count == 0 ? "No comparable cached memberships" :
            $"Role assignments · {removed:N0} backup only · {added:N0} current only");
        foreach (var key in common.Where(k => !saved.Roles[k].SetEquals(live.Roles[k])).Take(10))
        {
            var before = string.Join(", ", saved.Roles[key].Except(live.Roles[key]));
            var after = string.Join(", ", live.Roles[key].Except(saved.Roles[key]));
            lines.Add($"{key.Group} · {key.User}  {(!string.IsNullOrEmpty(before) ? "− " + before : "")}  {(!string.IsNullOrEmpty(after) ? "+ " + after : "")}");
        }
        lines.Add("Table rows · Backup → current");
        foreach (var table in saved.Rows.Keys.Union(live.Rows.Keys).Order())
            lines.Add($"{table}   {(saved.Rows.TryGetValue(table, out var a) ? a.ToString("N0") : "missing")} → {(live.Rows.TryGetValue(table, out var b) ? b.ToString("N0") : "missing")}");
        return string.Join("\n", lines);
    }
}
