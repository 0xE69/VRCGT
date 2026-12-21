using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace VRCGroupTools.Data;

/// <summary>One fixed database per process. Only the next-start path lives outside SQLite.</summary>
public sealed class WorkspaceDatabase
{
    public static WorkspaceDatabase Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRCGroupTools"));

    private readonly string _root;
    private string Pointer => Path.Combine(_root, "database.location");
    public string DatabasePath { get; }
    public string DefaultPath => Path.Combine(_root, "vrcgrouptools.db");
    public string NextPath => File.Exists(Pointer) ? Path.GetFullPath(File.ReadAllText(Pointer).Trim()) : DefaultPath;
    public string Backups => Path.Combine(Path.GetDirectoryName(DatabasePath)!, "Backups");
    private static readonly string[] Documents =
        ["settings.json", "events.json", "event_templates.json", "event_automation.json", "events.json.pending-posts.json"];

    public WorkspaceDatabase(string root)
    {
        _root = Path.GetFullPath(root);
        DatabasePath = NextPath;
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 10
        }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA trusted_schema=OFF";
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    // Some profiles already have a scoped, encrypted document store. Its composite
    // keys, history and blobs belong together. Never repurpose or rename that table.
    private static string DocumentTable(SqliteConnection db, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        HashSet<string> Columns(string name)
        {
            cmd.CommandText = $"PRAGMA main.table_info('{name}')";
            using var columns = cmd.ExecuteReader();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (columns.Read()) names.Add(columns.GetString(1));
            return names;
        }

        var table = "WorkspaceDocuments";
        var names = Columns(table);
        if (names.SetEquals(["Collection", "Id", "ScopeKind", "ScopeId", "Payload", "Revision"]))
        {
            table = "WorkspaceFileDocuments";
            names = Columns(table);
        }
        if (names.Count == 0 || names.SetEquals(["Key", "Payload"])) return table;
        throw new InvalidDataException($"Unrecognized {table} layout. The existing documents were left in place.");
    }

    private static bool Migrated(SqliteConnection db)
    {
        var table = DocumentTable(db);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$table COLLATE NOCASE";
        cmd.Parameters.AddWithValue("$table", table);
        if (cmd.ExecuteScalar() == null) return false;
        cmd.CommandText = $"SELECT Payload FROM {table} WHERE Key='schema'";
        return cmd.ExecuteScalar() as string == "1";
    }

    // Run before EF creates or upgrades any tables. Never create a blank replacement on a missing drive.
    public void Prepare()
    {
        Directory.CreateDirectory(_root);
        if (File.Exists(Pointer))
        {
            try { Verify(DatabasePath); }
            catch (Exception e)
            {
                throw new InvalidDataException($"Cannot open the selected VRCGT database. Reconnect its drive or rename {Pointer} to return to the original database.", e);
            }
            return;
        }
        if (!File.Exists(DatabasePath) || new FileInfo(DatabasePath).Length == 0) return;
        using var db = Open(DatabasePath, SqliteOpenMode.ReadOnly);
        if (!Migrated(db)) Backup("before-migration", requireWorkspace: false);
    }

    // EF EnsureCreated must run first on an empty installation.
    public void Migrate()
    {
        using var db = Open(DatabasePath);
        if (Migrated(db)) return;
        using var tx = db.BeginTransaction();
        var table = DocumentTable(db, tx);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {table} (Key TEXT PRIMARY KEY, Payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Configuration (GroupId TEXT PRIMARY KEY, Enabled INTEGER NOT NULL, Secret BLOB NOT NULL, Fingerprint TEXT NOT NULL, RetryUtc TEXT);
            CREATE TABLE IF NOT EXISTS Delivery (GroupId TEXT, WorldId TEXT, InstanceId TEXT, Destination TEXT, State TEXT NOT NULL, MessageId TEXT, PRIMARY KEY(GroupId,WorldId,InstanceId,Destination));
            CREATE TABLE IF NOT EXISTS PublicationEffects (EffectKey TEXT PRIMARY KEY, Digest TEXT NOT NULL, State TEXT NOT NULL, TargetId TEXT NULL);
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = $"SELECT Payload FROM {table} WHERE Key='schema'";
        if (cmd.ExecuteScalar() is string version)
        {
            if (version != "1") throw new InvalidDataException("Unsupported VRCGT database version.");
            return;
        }
        cmd.CommandText = $"SELECT 1 FROM {table} LIMIT 1";
        if (cmd.ExecuteScalar() != null)
            throw new InvalidDataException($"Missing schema version in {table}. Existing documents were preserved.");

        foreach (var key in Documents)
        {
            var path = Path.Combine(_root, key);
            if (!File.Exists(path)) continue;
            var payload = File.ReadAllText(path);
            ValidateDocument(key, payload);
            Put(cmd, table, key, payload);
        }
        Import("instance-announcements.db", ("Configuration", "GroupId,Enabled,Secret,Fingerprint,RetryUtc"),
            ("Delivery", "GroupId,WorldId,InstanceId,Destination,State,MessageId"));
        Import("publication-effects.db", ("PublicationEffects", "EffectKey,Digest,State,TargetId"));
        Put(cmd, table, "schema", "1");
        tx.Commit();

        void Import(string file, params (string Table, string Columns)[] tables)
        {
            var path = Path.Combine(_root, file);
            if (!File.Exists(path)) return;
            using var from = Open(path, SqliteOpenMode.ReadOnly);
            using var snapshot = from.BeginTransaction(deferred: true);
            using var read = from.CreateCommand();
            read.Transaction = snapshot;
            foreach (var (table, columns) in tables)
            {
                read.CommandText = $"SELECT {columns} FROM {table}";
                using var rows = read.ExecuteReader();
                cmd.Parameters.Clear();
                var names = Enumerable.Range(0, rows.FieldCount).Select(i => "$p" + i).ToArray();
                cmd.CommandText = $"INSERT INTO {table} ({columns}) VALUES ({string.Join(',', names)})";
                while (rows.Read())
                {
                    cmd.Parameters.Clear();
                    for (var i = 0; i < names.Length; i++) cmd.Parameters.AddWithValue(names[i], rows.GetValue(i));
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }

    private static void ValidateDocument(string key, string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            if (json.RootElement.ValueKind == (key == "settings.json" ? JsonValueKind.Object : JsonValueKind.Array)) return;
        }
        catch (JsonException) { }
        throw new InvalidDataException($"Invalid {key}. The original files have been preserved.");
    }

    private static void Put(SqliteCommand cmd, string table, string key, string payload)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = $"INSERT INTO {table} (Key,Payload) VALUES ($key,$value) ON CONFLICT(Key) DO UPDATE SET Payload=excluded.Payload";
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", payload);
        cmd.ExecuteNonQuery();
    }

    public string? Read(string key)
    {
        using var db = Open(DatabasePath, SqliteOpenMode.ReadOnly);
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT Payload FROM {DocumentTable(db)} WHERE Key=$key";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void Write(params (string Key, string Payload)[] items)
    {
        using var db = Open(DatabasePath);
        using var tx = db.BeginTransaction();
        var table = DocumentTable(db, tx);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        foreach (var (key, value) in items)
        {
            var companion = key.StartsWith("companion-v1-usr_", StringComparison.Ordinal) &&
                Guid.TryParseExact(key["companion-v1-usr_".Length..], "D", out _);
            if (!companion && !Documents.Contains(key)) throw new ArgumentException("Unknown workspace document.");
            Put(cmd, table, key, value);
        }
        tx.Commit();
    }

    public static void Verify(string path, bool requireWorkspace = true)
    {
        using var db = Open(path, SqliteOpenMode.ReadOnly);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA quick_check";
        if (cmd.ExecuteScalar() as string != "ok") throw new InvalidDataException("SQLite integrity check failed.");
        if (!requireWorkspace) return;
        cmd.CommandText = """
            SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN
            ('AuditLogs','GroupMembers','AppSettings','CachedSessions','SecurityIncidents','Configuration','Delivery','PublicationEffects')
            """;
        if ((long)cmd.ExecuteScalar()! != 8 || !Migrated(db))
            throw new InvalidDataException("Choose a complete VRCGT database exported from this version.");
        cmd.CommandText = $"SELECT Key, Payload FROM {DocumentTable(db)} WHERE Key <> 'schema'";
        using var docs = cmd.ExecuteReader();
        while (docs.Read())
        {
            var key = docs.GetString(0);
            ValidateDocument(key, docs.GetString(1));
        }
    }

    public string Backup() => Backup("VRCGT", true);

    private string Backup(string name, bool requireWorkspace)
    {
        Directory.CreateDirectory(Backups);
        return Export(Path.Combine(Backups, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db"), requireWorkspace);
    }

    public string Export(string path, bool requireWorkspace = true)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path) || File.Exists(path + "-wal") || File.Exists(path + "-shm") || File.Exists(path + "-journal"))
            throw new IOException("Choose a new file name. Existing databases are never overwritten.");
        // Leave room for SQLite's journal suffix even under a deeply nested Windows profile.
        var staging = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        using (File.Open(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        try
        {
            using (var source = Open(DatabasePath, SqliteOpenMode.ReadOnly))
            using (var target = Open(staging, SqliteOpenMode.ReadWriteCreate))
            {
                source.BackupDatabase(target);
                using var cmd = target.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode=DELETE";
                cmd.ExecuteScalar();
            }
            Verify(staging, requireWorkspace);
            File.Move(staging, path);
            return path;
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    public void SelectForRestart(string path)
    {
        path = Path.GetFullPath(path);
        Verify(path);
        // A valid but read-only copy would strand the app on its next launch.
        using (var writable = Open(path))
        using (var check = writable.BeginTransaction()) check.Rollback();
        var temp = Pointer + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, path);
        File.Move(temp, Pointer, true);
    }
}
