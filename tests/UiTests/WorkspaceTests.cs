using System.IO;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class WorkspaceTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or SqliteException or JsonException) { return; }
        throw new Exception(message);
    }

    private static string Connect(string path) => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();

    private static object? Query(string path, string sql)
    {
        using var connection = new SqliteConnection(Connect(path));
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Create(WorkspaceDatabase store)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Connect(store.DatabasePath)).Options);
        db.Database.EnsureCreated();
    }

    private static void ScopedDocuments(string root)
    {
        var store = new WorkspaceDatabase(root);
        store.Prepare();
        Create(store);
        Query(store.DatabasePath, """
            CREATE TABLE WorkspaceDocuments (
                Collection TEXT NOT NULL, Id TEXT NOT NULL, ScopeKind TEXT NOT NULL, ScopeId TEXT NOT NULL,
                Payload BLOB NOT NULL, Revision INTEGER NOT NULL, PRIMARY KEY(Collection,Id));
            INSERT INTO WorkspaceDocuments VALUES ('global.settings','schema','Global','',X'FF0080',7);
            INSERT INTO WorkspaceDocuments VALUES ('legacy.sources','settings.json','Legacy','',X'010002',1);
            CREATE TABLE WorkspaceDocumentHeads (Collection TEXT, Id TEXT, Revision INTEGER);
            INSERT INTO WorkspaceDocumentHeads VALUES ('global.settings','schema',7);
            """);
        static void AssertPreserved(string path)
        {
            Check((long)Query(path, "SELECT count(*) FROM WorkspaceDocuments")! == 2
                && (long)Query(path, """
                    SELECT count(*) FROM WorkspaceDocuments d JOIN WorkspaceDocumentHeads h USING(Collection,Id,Revision)
                    WHERE d.Collection='global.settings' AND d.Revision=7 AND d.Payload=X'FF0080'
                    """)! == 1
                && (long)Query(path, "SELECT count(*) FROM WorkspaceDocuments WHERE Id='settings.json' AND Payload=X'010002'")! == 1,
                "Scoped document data or its revision was changed");
        }
        var settings = Path.Combine(root, "settings.json");
        File.WriteAllText(settings, "{");
        store.Prepare();
        var backup = Directory.GetFiles(store.Backups, "*.db").Single();
        AssertPreserved(backup);
        Reject(store.Migrate, "Invalid side file accepted");
        AssertPreserved(store.DatabasePath);
        Check((long)Query(store.DatabasePath, "SELECT count(*) FROM sqlite_master WHERE name='WorkspaceFileDocuments'")! == 0,
            "Failed upgrade left a partial settings table");

        File.WriteAllText(settings, """{"GlobalSettings":{"Theme":"Light"},"ManagedGroups":[]}""");
        store.Migrate();
        Check(new SettingsService(store).Settings.Theme == "Light", "Scoped upgrade did not load settings");
        store.Write(("events.json", "[{}]"), ("settings.json", """{"GlobalSettings":{"Theme":"Dark"}}"""));
        var restart = new WorkspaceDatabase(root);
        restart.Prepare();
        restart.Migrate();
        Check(Directory.GetFiles(store.Backups, "*.db").Length == 1 && restart.Read("events.json") == "[{}]"
            && new SettingsService(restart).Settings.Theme == "Dark", "Restart repeated the scoped upgrade");
        AssertPreserved(restart.DatabasePath);
        var exported = restart.Export(Path.Combine(root, "scoped-export.db"));
        AssertPreserved(exported);
        restart.SelectForRestart(exported);
        var selected = new WorkspaceDatabase(root);
        selected.Prepare();
        Check(selected.Read("events.json") == "[{}]", "Exported scoped database did not reopen");
        Query(exported, "UPDATE WorkspaceFileDocuments SET Payload='{' WHERE Key='events.json'");
        Reject(() => WorkspaceDatabase.Verify(exported), "Verification skipped the active settings table");
        Query(store.DatabasePath, "DELETE FROM WorkspaceFileDocuments WHERE Key='schema'");
        Reject(store.Migrate, "Overwrote existing documents without a version marker");
        Check(store.Read("events.json") == "[{}]", "Missing marker caused a destructive import");
        AssertPreserved(store.DatabasePath);
    }

    public static async Task Storage(PreviewServices fixtures)
    {
        var root = Directory.CreateDirectory(Path.Combine(fixtures.Root, "storage")).FullName;
        ScopedDocuments(Path.Combine(root, "scoped"));
        var store = new WorkspaceDatabase(root);
        store.Prepare();
        Create(store);
        var legacy = Path.Combine(root, "settings.json");
        File.WriteAllText(legacy, """{"GlobalSettings":{"Theme":"Light","SecurityAutoRemoveRoles":true},"ManagedGroups":[]}""");
        File.WriteAllText(Path.Combine(root, "events.json"), """[{"name":"Opening night"}]""");
        File.WriteAllText(Path.Combine(root, "events.json.pending-posts.json"), """[{"key":"draft"}]""");
        var templates = Path.Combine(root, "event_templates.json");
        File.WriteAllText(templates, "[");
        Query(Path.Combine(root, "instance-announcements.db"), """
            CREATE TABLE Configuration (GroupId TEXT, Enabled INTEGER, Secret BLOB, Fingerprint TEXT, RetryUtc TEXT);
            INSERT INTO Configuration VALUES ('group',1,X'1234','dest',NULL);
            CREATE TABLE Delivery (GroupId TEXT,WorldId TEXT,InstanceId TEXT,Destination TEXT,State TEXT,MessageId TEXT);
            INSERT INTO Delivery VALUES ('group','world','1','dest','Unknown',NULL);
            """);
        var effects = Path.Combine(root, "publication-effects.db");
        Query(effects, "CREATE TABLE PublicationEffects (EffectKey TEXT, Digest TEXT, State TEXT);");
        store.Prepare();
        Check(Directory.GetFiles(store.Backups, "*.db").Length == 1, "No pre-migration snapshot");
        Reject(store.Migrate, "Corrupt JSON imported");
        File.WriteAllText(templates, "[]");
        Reject(store.Migrate, "Incomplete publication schema imported");
        Check((long)Query(store.DatabasePath, "SELECT count(*) FROM sqlite_master WHERE name IN ('WorkspaceDocuments','Delivery')")! == 0,
            "Failed migration left partial tables");
        Query(effects, "ALTER TABLE PublicationEffects ADD COLUMN TargetId TEXT; INSERT INTO PublicationEffects VALUES ('key','digest','InFlight',NULL)");
        store.Migrate();
        WorkspaceDatabase.Verify(store.DatabasePath);
        var settings = new SettingsService(store);
        Check(settings.Settings.Theme == "Light" && !settings.Settings.SecurityAutoRemoveRoles, "Settings or safety migration lost");
        settings.AddOrUpdateGroup(new() { GroupId = "world-test", SavedWorlds = [DiscoveryTests.Example(3)] });
        var saved = new SettingsService(store).GetGroupConfig("world-test")?.SavedWorlds.Single();
        Check(saved?.Name == DiscoveryTests.Example(3).Name && saved.Tags.Contains("chill"), "Local world bookmarks did not survive SQLite reload");
        settings.Settings.Theme = "Dark";
        Check(settings.TrySave(), "Settings save failed");
        Check(File.ReadAllText(legacy).Contains("Light"), "Changed old settings");
        using var calendar = new CalendarEventService((IVRChatApiService)fixtures.GetService(typeof(IVRChatApiService))!,
            (IDiscordWebhookService)fixtures.GetService(typeof(IDiscordWebhookService))!, root, () => DateTime.UtcNow, store);
        Check((await calendar.GetEventsAsync()).Single().Name == "Opening night" && (await calendar.GetPendingPostsAsync()).Single().Key == "draft",
            "Schedule missing");
        await calendar.AddOrUpdateEventAsync(new CalendarEvent { Name = "Next meeting" });
        Check(store.Read("events.json")!.Contains("Next meeting") && !File.ReadAllText(Path.Combine(root, "events.json")).Contains("Next meeting"),
            "Calendar still wrote side files");
        store.Prepare();
        store.Migrate();
        Check(new SettingsService(store).Settings.Theme == "Dark", "Old settings re-imported");
        using var writer = new SqliteConnection(Connect(store.DatabasePath));
        writer.Open();
        using var command = writer.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE TestWal (Id INTEGER); INSERT INTO TestWal VALUES(27);";
        command.ExecuteNonQuery();
        var backup = store.Backup();
        var export = store.Export(Path.Combine(root, "copy; with spaces.db"));
        foreach (var copy in new[] { backup, export })
        {
            WorkspaceDatabase.Verify(copy);
            Check((long)Query(copy, "SELECT Id FROM TestWal")! == 27 && Query(copy, "SELECT hex(Secret) FROM Configuration") as string == "1234"
                && Query(copy, "SELECT State FROM Delivery") as string == "Unknown"
                && Query(copy, "SELECT State FROM PublicationEffects") as string == "InFlight", "Snapshot data mismatch");
        }
        Reject(() => store.Export(backup), "Allowed overwrite");
        var broken = store.Export(Path.Combine(root, "broken.db"));
        Query(broken, "UPDATE WorkspaceDocuments SET Payload='{' WHERE Key='settings.json'");
        Reject(() => store.SelectForRestart(broken), "Allowed corrupt settings");
        Check(store.NextPath == store.DatabasePath, "A failed integrity check switched databases");
        Reject(() => store.SelectForRestart(effects), "Accepted unrelated database");
        store.SelectForRestart(export);
        Check(store.DatabasePath != export && store.NextPath == export, "Switched an active database");
        var next = new WorkspaceDatabase(root);
        next.Prepare();
        next.Migrate();
        Check(next.DatabasePath == export && new SettingsService(next).Settings.Theme == "Dark", "Restart did not load selected database");
        File.Move(export, export + ".moved");
        Reject(next.Prepare, "Re-created unavailable database");
        Check(!File.Exists(export), "Unavailable file silently replaced");

        var clean = new WorkspaceDatabase(Path.Combine(root, "clean"));
        clean.Prepare();
        Create(clean);
        clean.Migrate();
        WorkspaceDatabase.Verify(clean.DatabasePath);
        Check(new SettingsService(clean).TrySave(), "Clean startup failed");
        var recovery = new RecoveryService(clean);
        Check(recovery.Run() == null && recovery.Run(beforeRemoval:true) == null, "New schedules must be off");
        recovery.Configure(1,true);
        Check(!recovery.Read().Rotate, "Backup pruning must be opt-in");
        Check(recovery.Forecast(1,true).Contains("30 scheduled") && recovery.Forecast(0,false).Contains("0 scheduled"), "Schedule forecast");
        Query(clean.DatabasePath, """
            INSERT INTO AppSettings(Key,Value,LastUpdated) VALUES('moderation.v1.demo.member.receipt','{"Id":"receipt","Group":"demo","Actor":"staff","Target":"member","Action":"ban","Outcome":0}',datetime('now'));
            INSERT INTO AppSettings(Key,Value,LastUpdated) VALUES('group_members_demo','[{"UserId":"member","RoleIds":["host","shared"]}]',datetime('now'));
            """);
        Check(recovery.UpgradeReview().Contains("No encrypted recovery"), "Missing recovery copy not reported");
        var encrypted = recovery.Run()!;
        Query(clean.DatabasePath, """
            UPDATE AppSettings SET Key='moderation.v1.demo.member.new' WHERE Key='moderation.v1.demo.member.receipt';
            UPDATE AppSettings SET Value='[{"UserId":"member","RoleIds":["staff","shared"]},{"UserId":"new","RoleIds":["extra"]}]' WHERE Key='group_members_demo';
            INSERT INTO AppSettings(Key,Value,LastUpdated) VALUES('pj.demo.row','test',datetime('now'));
            CREATE TABLE DrillOnly(Value TEXT);
            INSERT INTO DrillOnly VALUES('test');
            """);
        var comparison = recovery.Compare(encrypted);
        var diff=recovery.GroupDifferences(encrypted,"demo");
        Check(diff.Contains("Backup only · moderation.v1.demo.member.receipt") && diff.Contains("Current only · moderation.v1.demo.member.new") &&
            recovery.GroupDifferences(encrypted,"other").Count==0,"Equal totals must expose substituted receipts for this group only");
        Check(comparison.Contains("demo · unreviewed moderation 1 → 1") && comparison.Contains("Schema differences") && comparison.Contains("DrillOnly   missing → 1") &&
            comparison.Contains("Role assignments · 1 backup only · 1 current only") && comparison.Contains("− host") &&
            comparison.Contains("+ staff") && (long)Query(clean.DatabasePath, "SELECT count(*) FROM DrillOnly")! == 1,
            "Rehearsal missed schema, cached role changes, or modified current data");
        Check(recovery.Run() == null && recovery.List().Length == 1, "Duplicate scheduled backup");
        Check(recovery.Compare(encrypted).Contains("Verified"), "Encrypted comparison failed");
        Check(recovery.UpgradeReview().Contains("Pending actions   1 → 2"), "Pending work missing from upgrade check");
        var recovered = recovery.Recover(encrypted);
        Check(recovery.CompareWorkingCopy(recovered).Contains("Pending actions   1 → 2") &&
            recovery.CompareWorkingCopy(recovered).Contains("demo · unreviewed moderation 1 → 1") && recovery.CompareWorkingCopy(recovered).Contains("Open incidents") &&
            (long)Query(recovered,"SELECT COUNT(*) FROM AppSettings WHERE Key='pj.demo.row'")! == 0,
            "Working copy comparison mutated data or omitted pending work");
        WorkspaceDatabase.Verify(recovered);
        Check(recovered != clean.DatabasePath && recovery.Run(beforeRemoval:true) != null, "Recovery overwrote live database or skipped role protection");
        recovery.Configure(7,false);
        Check(recovery.Read().Days == 7 && recovery.Run(beforeRemoval:true) == null, "Schedule changes ignored");
        File.WriteAllText(encrypted,"damaged");
        try { recovery.Recover(encrypted); throw new Exception("Damaged backup accepted"); }
        catch (System.Security.Cryptography.CryptographicException) { }
        WorkspaceDatabase.Verify(clean.DatabasePath);
        var manual = recovery.Run(manual:true)!;
        for (int i = 0; i < 11; i++)
            File.Copy(manual, Path.Combine(clean.Backups, $"Scheduled-20260101-000000-000-{Guid.NewGuid():N}.vrcgt-backup"));
        recovery.Configure(1, true, rotate:true);
        Query(clean.DatabasePath, "UPDATE LocalRecovery SET LastUtc=NULL");
        var latest = recovery.Run()!;
        Check(recovery.List().Length == 12 && File.Exists(manual) && recovery.Compare(latest).Contains("Verified") &&
            recovery.List().Any(c => Path.GetFileName(c.File).StartsWith("Before-roles")), "Unsafe retention");
        Console.WriteLine("PASS encrypted recovery, schedule, comparison, damaged copy and role protection");
    }

    public static void History(MainViewModel main, string root)
    {
        var group = main.GroupId;
        var other = "grp_99999999-9999-9999-9999-999999999999";
        var world = "wrld_33333333-3333-3333-3333-333333333333";
        var user = "usr_22222222-2222-2222-2222-222222222222";
        var location = $"{world}:125~group({group})~groupAccessType(plus)~region(eu)~ageGate~nonce(secret)";
        var folder = Directory.CreateDirectory(Path.Combine(root, "rooms")).FullName;
        var file = Path.Combine(folder, "output_log_fixture.txt");
        var start = DateTime.Today.AddDays(-1).AddHours(12);
        string Line(int i, string body) => start.AddSeconds(i).ToString("yyyy.MM.dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            + " Log - [Behaviour] " + body + "\n";
        File.WriteAllText(file, Line(0, "Entering Room: Test world") + Line(1, "Joining " + location) +
            Line(2, "Joining or Creating Room: ignored") + Line(3, "OnPlayerJoined Before") +
            Line(4, "Successfully joined room") + Line(5, $"OnPlayerJoined Pat ({user})") +
            Line(6, "OnPlayerJoined Name only") + Line(7, $"OnPlayerJoined Pat ({user})") +
            Line(8, "OnLeftRoom") + Line(9, "OnPlayerJoined Outside") +
            Line(10, "Joining " + location.Replace(group, other)) + Line(11, "OnJoinedRoom") +
            Line(12, "OnPlayerJoined Someone else") + Line(20, "Joining " + location) +
            Line(21, "OnJoinedRoom") + Line(22, "OnPlayerJoined Short").TrimEnd());
        var reader = new InstanceLogReader();
        var archive = new InstanceArchive();
        archive.Merge(reader.Scan(folder, group));
        Check(archive.Rooms.Count == 2 && archive.Rooms.Sum(r => r.Joins.Count) == 3, "Incomplete or unrelated joins imported");
        File.AppendAllText(file, " name\n");
        archive.Merge(reader.Scan(folder, group));
        archive.Merge(reader.Scan(folder, group));
        var json = JsonSerializer.Serialize(archive);
        Check(!json.Contains("secret") && !json.Contains(other), "Saved raw location");
        archive = JsonSerializer.Deserialize<InstanceArchive>(json)!;
        AuditLogEntry Event(int i, string action, string actor) => new()
            { TargetId = location, EventType = "group.instance." + action, ActorName = actor, ActorId = user, CreatedAt = start.AddSeconds(i).ToUniversalTime() };
        var page = JsonSerializer.SerializeToElement(new { results = new[]
        {
            new { groupId = group, eventType = "group.instance.create", targetId = location, actorDisplayName = "Host",
                actorId = user, created_at = start.ToUniversalTime().ToString("O") },
            new { groupId = other, eventType = "group.instance.create", targetId = location, actorDisplayName = "Wrong group",
                actorId = user, created_at = start.ToUniversalTime().ToString("O") }
        } });
        var open = InstanceHistory.AuditPage(page, group).Single();
        Check(open.ActorName == "Host", "API audit opener incorrect");
        var close = Event(15, "close", "Moderator");
        List<AuditLogEntry> events = [close, open, open, Event(19, "create", "Second host")];
        var now = start.AddMinutes(1).ToUniversalTime();
        var active = new GroupInstanceDetails { WorldId = world, InstanceId = location.Split(':')[1], WorldName = "Test world" };
        var rows = InstanceHistory.Build(group, events, archive, [active], now);
        var closed = rows.Single(r => r.State == "Closed");
        Check(rows.Count == 2 && rows[0].Live && rows[0].Joins.Single().Name == "Short name", "Reused room mixed visits");
        Check(closed.Opener == "Host" && closed.ClosedUtc == close.CreatedAt && closed.Joins.Count == 3 &&
            closed.Joins.Count(j => j.UserId == user) == 2, "Audit actor or repeated visits incorrect");
        Check(InstanceHistory.Build(group, [], archive, [], now)[0].State == "Unknown", "Stale open or fabricated closure");
        Check(InstanceHistory.Build(other, events, new(), [active], now).Count == 0, "Cross-group room");
        Reject(() => InstanceHistory.Build(other, events, archive, [], now), "Reused another group's archive");
        Check(rows[0].Players == 0 && closed.Players == null, "Occupancy was missing or applied to an older room");
        var vm = main.InstanceHistoryVM!;
        closed.World = new WorldInfo { Id = world, Name = "Test world", ThumbnailImageUrl = "https://invalid.example/thumbnail" };
        Check(closed.Thumbnail == null, "Untrusted thumbnail");
        vm.Busy = true;
        vm.SetRows(rows);
        vm.Query = "Pat";
        Check(vm.Rows.Count == 1 && vm.Selected == closed, "Player filter incorrect");
        vm.Filter = "Open";
        Check(vm.Selected == null && !vm.CanReopen, "Stale selection");
        vm.Filter = "Closed";
        main.InstanceCreatorVM!.ShortName = "999";
        vm.QuickReopenCommand.Execute(null);
        var draft = main.InstanceCreatorVM;
        Check(main.CurrentModule == "InstanceCreator" && draft.WorldId == world && draft.Region == "Europe"
            && draft.GroupAccess == "Plus" && draft.AgeGateEnabled && draft.ShortName == "" && !draft.SchedulingEnabled && draft.Plans.Count == 0,
            "Quick reopen did not prepare a fresh draft");
        vm.ChangeGroup(null);
        Check(vm.Rows.Count == 0 && vm.Selected == null, "Group change retained visits");
        vm.ChangeGroup(group);
        main.SelectModuleCommand.Execute("Dashboard");
    }
}
