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

    private string Unpack(string file)
    {
        CheckSize(file);
        var destination = Path.Combine(Path.GetDirectoryName(workspace.DatabasePath)!, $"Recovered-{Guid.NewGuid():N}.db");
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

    private static long[] Counts(string path)
    {
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT (SELECT count(*) FROM AuditLogs), (SELECT count(*) FROM GroupMembers), (SELECT count(*) FROM SecurityIncidents)";
        using var row = cmd.ExecuteReader();
        row.Read();
        return [row.GetInt64(0), row.GetInt64(1), row.GetInt64(2)];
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
        var temp = Unpack(file);
        try
        {
            var saved = Counts(temp);
            var live = Counts(workspace.DatabasePath);
            string[] labels = ["Audit records", "Cached memberships", "Security incidents"];
            var bytes = new FileInfo(temp).Length;
            return $"Verified rehearsal · {bytes / 1048576d:N1} MB · Active workspace unchanged\nBackup → current workspace\n" + string.Join("     ", labels.Select((s,i) => $"{s}   {saved[i]:N0} → {live[i]:N0}"));
        }
        finally { File.Delete(temp); }
    }
}
