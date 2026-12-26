using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using Microsoft.Data.Sqlite;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

if (args.Length == 2 && args[0] == "--source") return await RealSourceCheck.RunAsync(args[1]);

var root = Path.Combine(Path.GetTempPath(), "vrcgt-bulk-sqlite-" + Guid.NewGuid());
Directory.CreateDirectory(root);
const string group = "grp_11111111-1111-1111-1111-111111111111";
const string actor = "usr_11111111-1111-1111-1111-111111111111";
string User(int n) => $"usr_22222222-2222-2222-2222-{n:000000000000}";
int passed = 0, failed = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
async Task Test(string name, Func<Task> run)
{
    try { await run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
}
async Task<string> Database(params string[] ids)
{
    var path = Path.Combine(root, Guid.NewGuid() + ".db");
    using var connection = new SqliteConnection("Data Source=" + path); await connection.OpenAsync();
    using var command = connection.CreateCommand();
    command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE people(user_id TEXT, extra TEXT)"; await command.ExecuteNonQueryAsync();
    foreach (var id in ids) { command.CommandText = "INSERT INTO people VALUES($id, 'untouched')"; command.Parameters.Clear(); command.Parameters.AddWithValue("$id", id); await command.ExecuteNonQueryAsync(); }
    return path;
}
BulkInvitePacer FastPacer()
{
    var now = DateTimeOffset.UtcNow;
    return new((minimum, _) => minimum, () => now, (wait, token) => { token.ThrowIfCancellationRequested(); now += wait; return Task.CompletedTask; });
}

await Test("Source discovery and repeated read-only WAL scans include late inserts and deduplicate IDs", async () =>
{
    var path = await Database(User(1), User(1).ToUpperInvariant(), "invalid", "", User(2));
    var source = new SqliteInviteSource(); var schema = await source.InspectAsync(path);
    Check(schema.Single().Name == "people" && schema[0].Columns.Contains("user_id"), "Schema discovery");
    Check((await source.ReadAsync(path, "people", "user_id")).Count == 2, "Invalid/duplicate IDs accepted");
    using var writer = new SqliteConnection("Data Source=" + path); await writer.OpenAsync();
    using var command = writer.CreateCommand(); command.CommandText = "INSERT INTO people VALUES($id,'untouched')"; command.Parameters.AddWithValue("$id", User(3)); await command.ExecuteNonQueryAsync();
    Check((await source.ReadAsync(path, "people", "user_id")).Count == 3, "Late insert missed");
    command.CommandText = "SELECT COUNT(*) FROM people WHERE extra='untouched'"; command.Parameters.Clear();
    Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 6, "Source rows modified");
    try { await source.ReadAsync(path, "people", "missing"); throw new Exception("Missing column silently accepted"); } catch (SqliteException) { }
    try { await source.ReadAsync(path, "people; DROP TABLE people", "user_id"); throw new Exception("SQL identifier executed"); } catch (SqliteException) { }
    var missing = Path.Combine(root, "absent.db");
    try { await source.InspectAsync(missing); throw new Exception("Missing DB accepted"); } catch (FileNotFoundException) { }
    Check(!File.Exists(missing), "Source recreated");
});

await Test("WITHOUT ROWID and quoted identifiers work", async () =>
{
    var path = await Database();
    using var db = new SqliteConnection("Data Source=" + path); await db.OpenAsync();
    using var command = db.CreateCommand(); command.CommandText = "CREATE TABLE \"odd table\"(\"user\"\"id\" TEXT PRIMARY KEY) WITHOUT ROWID; INSERT INTO \"odd table\" VALUES($id)"; command.Parameters.AddWithValue("$id", User(1)); await command.ExecuteNonQueryAsync();
    Check((await new SqliteInviteSource().ReadAsync(path, "odd table", "user\"id")).Single() == User(1), "Quoted table read failed");
});

await Test("Random timing resamples inclusive interval, threshold and pause ranges independently", async () =>
{
    var now = DateTimeOffset.UtcNow; var waits = new List<double>(); var calls = new Dictionary<int,int>();
    int Draw(int minimum, int maximumExclusive)
    {
        var index = calls.GetValueOrDefault(minimum); calls[minimum] = index + 1;
        var values = minimum switch
        {
            19 => new[]{19,20,27,33}, 21 => new[]{21,33}, 30 => new[]{30,50},
            73 => new[]{73,102}, 50 => new[]{50,160}, 150 => new[]{150,192}, 200 => new[]{200,260},
            _ => throw new Exception("Unexpected random range")
        };
        Check(values.All(value => value >= minimum && value < maximumExclusive), "Range excludes an endpoint");
        return values[index % values.Length];
    }
    var extras = new Dictionary<int,int> { [21]=30,[54]=50,[73]=50,[75]=30,[108]=50,[129]=30,[150]=200,[162]=50,
        [175]=160,[183]=30,[216]=50,[237]=30,[248]=50,[270]=50,[291]=30,[324]=50,[342]=260,[345]=30,[350]=160 };
    var pacer = new BulkInvitePacer(Draw, () => now, (wait, token) => { token.ThrowIfCancellationRequested(); waits.Add(wait.TotalSeconds); now += wait; return Task.CompletedTask; });
    var previous = 0;
    for (int i = 1; i <= 350; i++)
    {
        await pacer.WaitAsync(CancellationToken.None);
        if (i > 1) Check(waits[^1] == previous, "Selected pause was not actually waited");
        var expected = new[]{19,20,27,33}[(i-1)%4] + extras.GetValueOrDefault(i);
        Check(pacer.RecordAttempt(true) == expected, "Wrong pause at " + i);
        previous = expected;
    }
    var thresholds = new[]{calls[21], calls[73], calls[150]}; await pacer.WaitAsync(CancellationToken.None);
    Check(pacer.RecordAttempt(false) == 27 && pacer.Sent == 350 && thresholds.SequenceEqual(new[]{calls[21],calls[73],calls[150]}), "Failed invite changed thresholds or send counts");
});

await Test("Account cooldowns and randomly selected thresholds remain independent", async () =>
{
    var start = DateTimeOffset.UtcNow; var nowA = start; var nowB = start;
    var a = new BulkInvitePacer((minimum, _) => minimum, () => nowA,
        (wait, _) => { nowA += wait; return Task.CompletedTask; });
    var b = new BulkInvitePacer((_, maximum) => maximum - 1, () => nowB,
        (wait, _) => { nowB += wait; return Task.CompletedTask; });
    for (var i = 0; i < 21; i++) a.RecordAttempt(true);
    for (var i = 0; i < 32; i++) b.RecordAttempt(true);
    await a.WaitAsync(CancellationToken.None);
    Check(nowA == start.AddSeconds(49) && nowB == start && b.Sent == 32, "Account A pause affected account B");
    await b.WaitAsync(CancellationToken.None);
    Check(nowB == start.AddSeconds(33), "Account B inherited account A pause");
    Check(b.RecordAttempt(true) == 83 && a.RecordAttempt(true) == 19, "Accounts shared pause thresholds or durations");
});

await Test("Overlapping independently selected pauses add together", () =>
{
    var pacer = new BulkInvitePacer((minimum, maximum) => minimum switch {21=>25,73=>75,150=>150,_=>maximum-1});
    for (var i=1;i<=150;i++)
    {
        var expected = 33 + (i%25==0?50:0) + (i%75==0?160:0) + (i==150?260:0);
        Check(pacer.RecordAttempt(true)==expected,"Overlapping pauses missing at "+i);
    }
    return Task.CompletedTask;
});

await Test("Skipped profiles, filters, members and shared history add no delay or milestone count", async () =>
{
    foreach (var automatic in new[] { false, true })
    {
        var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
        await ledger.TryClaimAsync(group, User(7)); await ledger.CompleteAsync(group, User(7), GroupInviteState.Sent);
        var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api;
        fake.Ledger = ledger; fake.Actor = actor;
        fake.Profile = id => id == User(1) ? null : new UserDetails { UserId = id, IsAgeVerified = id != User(2),
            Tags = id == User(3) ? new() { "system_trust_basic" } : new() };
        fake.Membership = id => id == User(4) ? GroupMembershipState.CachedMember : id == User(5) ? GroupMembershipState.ApiError
            : id == User(6) ? GroupMembershipState.Blocked : GroupMembershipState.CachedNonMember;
        var start = DateTimeOffset.UtcNow; var now = start; var waits = new List<double>(); var randomCalls = 0;
        var pacer = new BulkInvitePacer((minimum, _) => { if (minimum == 19) randomCalls++; return minimum; }, () => now,
            (wait, token) => { token.ThrowIfCancellationRequested(); waits.Add(wait.TotalSeconds); now += wait; return Task.CompletedTask; });
        for (var i = 0; i < 21; i++) pacer.RecordAttempt(true);
        fake.OnLookup = () => Check(now == start, "Skipped user consumed pending invite cooldown");
        var vm = new BulkInviterViewModel(api, () => group, ledger, pacer)
            { Only18Plus = true, SkipNewUsers = true, ConfirmBatch = (_, _) => true, ConfirmSqlite = _ => true };
        var skipped = Enumerable.Range(1, 7).Select(User).ToArray();
        if (automatic)
        {
            await vm.LoadDatabaseAsync(await Database(skipped.Append(User(8)).ToArray()));
            fake.AfterSend = () => vm.StopCommand.Execute(null);
            await vm.StartSqliteCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
            Check(vm.SkippedCount == 7, "SQLite did not skip the expected users");
        }
        else
        {
            vm.UserIdsText = string.Join("\n", skipped); await vm.RunBulkCommand.ExecuteAsync(null);
            Check(vm.SkippedCount == 7 && fake.Sends == 0 && waits.Count == 0 && randomCalls == 21 && pacer.Sent == 21,
                "Skipped-only batch changed timing or send counts");
            vm.UserIdsText = User(8); await vm.RunBulkCommand.ExecuteAsync(null);
        }
        Check(fake.Sends == 1 && waits.SequenceEqual(new[] {49d}) && randomCalls == 22 && pacer.Sent == 22,
            "Skips added delay or erased the pending randomly selected milestone pause");
    }
});

await Test("Activity centre distinguishes a locked source, recovery and a failed scan", async () =>
{
    int reads = 0;
    using var session = new SqliteBulkInviteSession(_ => ++reads switch
        {
            1 => throw new Microsoft.Data.Sqlite.SqliteException("Busy", 5),
            2 => Task.FromResult(new List<string>()),
            _ => throw new IOException("Unavailable")
        }, () => true, (_, _) => Task.CompletedTask, _ => {});
    await session.ScanAsync();
    Check(session.Issue == SqliteRunIssue.DatabaseBusy && session.LastScanUtc != null, "Busy read looked healthy");
    await session.ScanAsync();
    Check(session.Issue == SqliteRunIssue.None, "Read recovery did not clear the issue");
    await session.RunAsync();
    Check(!session.IsRunning && session.Issue == SqliteRunIssue.ReadFailed, "Lost the source failure");
});

await Test("Scans enqueue new users while sender is paused; queue stays FIFO with one sender", async () =>
{
    var ids = new List<string> { User(1), User(2) }; var sent = new List<string>();
    var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var session = new SqliteBulkInviteSession(_ => Task.FromResult(ids.ToList()), () => true,
        async (id, token) => { sent.Add(id); if (id == User(1)) { entered.TrySetResult(); await blocked.Task.WaitAsync(token); } }, _ => { });
    await session.ScanAsync(); await entered.Task;
    ids.Add(User(3)); ids.Add(User(1)); await session.ScanAsync();
    Check(session.DiscoveredCount == 3 && session.QueueCount == 2 && sent.Count == 1, "Busy sender lost scan or dispatched concurrently");
    blocked.SetResult(); await session.PendingSend;
    await session.ScanAsync(); await session.PendingSend;
    Check(sent.SequenceEqual(new[] { User(1), User(2), User(3) }), "Duplicate or out-of-order invite");
});

await Test("Automatic poll interval is 60 seconds; stopping cancels pending sender", async () =>
{
    int scans = 0; var waits = new List<TimeSpan>(); SqliteBulkInviteSession? session = null;
    session = new(_ => { scans++; return Task.FromResult(new List<string>()); }, () => true,
        (_, _) => Task.CompletedTask, _ => { }, (wait, _) => { waits.Add(wait); if (scans == 3) session!.Stop(); return Task.CompletedTask; });
    using (session) await session.RunAsync();
    Check(scans == 3 && waits.All(w => w == TimeSpan.FromSeconds(60)), "Wrong scan interval");
    var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); int completed = 0;
    using var blocked = new SqliteBulkInviteSession(_ => Task.FromResult(new List<string> { User(1), User(2) }), () => true,
        async (_, token) => { waiting.SetResult(); await Task.Delay(Timeout.Infinite, token); completed++; }, _ => { });
    await blocked.ScanAsync(); await waiting.Task; blocked.Stop(); await blocked.PendingSend;
    Check(completed == 0 && !blocked.IsRunning, "Stop did not cancel wait");
});

await Test("Source failure and account changes stop monitoring without sending", async () =>
{
    var valid = true; int sends = 0;
    using var session = new SqliteBulkInviteSession(_ => { valid = false; return Task.FromResult(new List<string> { User(1) }); }, () => valid,
        (_, _) => { sends++; return Task.CompletedTask; }, _ => { });
    await session.ScanAsync(); Check(sends == 0 && !session.IsRunning, "Stale account sent");
    using var error = new SqliteBulkInviteSession(_ => throw new IOException("locked/unavailable source"), () => true,
        (_, _) => { sends++; return Task.CompletedTask; }, _ => { });
    await error.RunAsync(); Check(!error.IsRunning && sends == 0, "Source failure kept sender active");
});

await Test("SQLite Bulk Inviter shares real API invite history across tools and restarts", async () =>
{
    var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
    using var http = new HttpClient(new Accept()) { BaseAddress = new("https://offline.invalid/") };
    var realApi = new VRChatApiService(http, ledger);
    typeof(VRChatApiService).GetProperty("IsLoggedIn")!.SetValue(realApi, true);
    typeof(VRChatApiService).GetProperty("CurrentUserId")!.SetValue(realApi, actor);
    Check(await realApi.SendGroupInviteAsync(group, User(1)), "Other tool send failed");
    var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api;
    fake.Ledger = ledger; fake.Actor = actor;
    var vm = new BulkInviterViewModel(api, () => group, ledger, FastPacer()) { ConfirmSqlite = _ => true };
    await vm.LoadDatabaseAsync(await Database(User(1), User(2), User(2)));
    Check(fake.Sends == 0 && !vm.IsRunning && vm.SelectedColumn == "user_id", "Selection sent or guessed wrong column");
    fake.AfterSend = () => vm.StopCommand.Execute(null);
    await vm.StartSqliteCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
    Check(fake.Sends == 1 && fake.Lookups == 1 && vm.InvitedCount == 1 && vm.SkippedCount == 1, "Shared duplicate protection failed");
    Check(await ledger.GetStateAsync(group, User(2)) == GroupInviteState.Sent, "Successful send not shared");
    var restarted = new BulkInviterViewModel(api, () => group, ledger, FastPacer()) { ConfirmBatch = (_, _) => true, UserIdsText = User(2) };
    await restarted.RunBulkCommand.ExecuteAsync(null);
    Check(fake.Sends == 1 && restarted.SkippedCount == 1, "Restart resent SQLite invite");
});

await Test("Bulk list and SQLite resume a confirmed 429 once and recheck the recipient", async () =>
{
    foreach (var sqlite in new[] { false, true })
    {
        var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
        var api = DispatchProxy.Create<IVRChatApiService, FakeApi>();
        var fake = (FakeApi)(object)api; fake.Ledger = ledger; fake.Actor = actor; fake.RateLimit = true;
        var clock = DateTimeOffset.UtcNow;
        var waits = 0;
        Task Delay(TimeSpan duration, CancellationToken token)
        {
            Check(++waits == 1 && duration == TimeSpan.FromMinutes(72), "Wrong pause duration");
            clock += duration;
            fake.RateLimit = false;
            return Task.CompletedTask;
        }
        var vm = new BulkInviterViewModel(api, () => group, ledger, FastPacer(), now: () => clock, delay: Delay)
            { ConfirmBatch = (_, _) => true, ConfirmSqlite = _ => true, UserIdsText = User(1) };
        if (sqlite)
        {
            await vm.LoadDatabaseAsync(await Database(User(1)));
            fake.AfterSend = () => vm.StopCommand.Execute(null);
            await vm.StartSqliteCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        }
        else await vm.RunBulkCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Check(waits == 1 && fake.Sends == 2 && fake.Lookups == 2 && vm.InvitedCount == 1 && vm.Results.Count == 1,
            "Lost or duplicated a paused recipient");
    }
});

await Test("Decline, changed account and Stop during a rate limit prevent further sends", async () =>
{
    foreach (var mode in new[] { "decline", "account", "rate" })
    {
        var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
        var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api; fake.Ledger = ledger; fake.Actor = actor;
        var vm = new BulkInviterViewModel(api, () => group, ledger, FastPacer()) { ConfirmSqlite = _ => mode != "decline" };
        await vm.LoadDatabaseAsync(await Database(User(1), User(2)));
        if (mode == "account") fake.OnLookup = () => fake.Actor = User(99);
        if (mode == "rate") fake.RateLimit = true;
        var run = vm.StartSqliteCommand.ExecuteAsync(null);
        if (mode == "rate")
        {
            for (var i = 0; i < 500 && !vm.StatusText.Contains("rate limit"); i++) await Task.Delay(10);
            Check(vm.IsRunning && vm.StatusText.Contains("rate limit"), "Missing shared pause");
            vm.StopCommand.Execute(null);
        }
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!vm.IsRunning && fake.Sends == (mode == "rate" ? 1 : 0), mode + " leaked sends");
    }
});

await Test("Temporary SQLite lock retries on the next scan without duplicating the queue", async () =>
{
    var calls = 0; var sends = 0;
    using var session = new SqliteBulkInviteSession(_ => ++calls == 1 ? throw new SqliteException("busy", 5)
        : Task.FromResult(new List<string> { User(1) }), () => true,
        (_, _) => { sends++; return Task.CompletedTask; }, _ => { });
    await session.ScanAsync(); Check(session.IsRunning && sends == 0, "Busy source stopped monitoring");
    await session.ScanAsync(); await session.PendingSend; await session.ScanAsync();
    Check(sends == 1, "Retry lost or duplicated user");
});

await Test("Bulk results distinguish sent, rejected, unknown and interrupted outcomes", async () =>
{
    foreach (var outcome in new[] { GroupInviteState.Sent, GroupInviteState.Failed, GroupInviteState.Unknown, GroupInviteState.InFlight })
    {
        var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
        var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api;
        fake.Ledger = ledger; fake.Actor = actor; fake.SendOutcome = outcome;
        var vm = new BulkInviterViewModel(api, () => group, ledger, FastPacer()) { UserIdsText = User(1), ConfirmBatch = (_, _) => true };
        await vm.RunBulkCommand.ExecuteAsync(null);
        Check(vm.Results.Single().Outcome == outcome.ToString(), "Wrong displayed outcome: " + outcome);
        Check(vm.InvitedCount == (outcome == GroupInviteState.Sent ? 1 : 0), "False sent count: " + outcome);
        Check(await ledger.GetStateAsync(group, User(1)) == outcome, "Lost durable outcome: " + outcome);
        if (outcome != GroupInviteState.Failed)
        {
            await vm.RunBulkCommand.ExecuteAsync(null);
            Check(fake.Sends == 1 && vm.SkippedCount == 1, "Unsafe repeat after " + outcome);
        }
    }
});

foreach (var (name, run) in MultiAccountTests.All()) await Test(name, () => MultiAccountTests.OnUiContext(run));
foreach (var (name, run) in EmailTwoFactorTests.All()) await Test(name, () => MultiAccountTests.OnUiContext(run));

await Test("Compiled Bulk Inviter controls bind and render without network activity", async () =>
{
    var ledger = new GroupInviteLedger(Path.Combine(root, Guid.NewGuid() + ".db"));
    var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api; fake.Ledger = ledger; fake.Actor = actor;
    var database = await Database(User(1));
    var preview = Path.Combine(Directory.GetCurrentDirectory(), "installer", "Output", "bulk-preview.png");
    Directory.CreateDirectory(Path.GetDirectoryName(preview)!);
    fake.DisplayName = "Aurora";
    BulkUiTests.Run(() =>
    {
        var vm = new BulkInviterViewModel(api, () => group, ledger, FastPacer()) { DatabasePath = database,
            StatusText = "Select the user-ID column, then start monitoring.",
            ScanStatus = "Ready. Existing and newly added users will be checked against shared invite history." };
        var table = new SqliteInviteTable("people", new[] { "user_id", "extra" });
        vm.Tables.Add(table); vm.SelectedTable = table;
        return vm;
    }, preview);
    Check(fake.Lookups == 0 && fake.Sends == 0, "Rendering started invitations");
});

Console.WriteLine($"{passed} passed; {failed} failed. Fixtures: {root}");
return failed == 0 ? 0 : 1;

public class FakeApi : DispatchProxy
{
    public GroupInviteLedger Ledger = null!;
    public string Actor = "";
    public string? DisplayName;
    public int Sends, Lookups;
    public Action? AfterSend, OnLookup;
    public Func<string, UserDetails?>? Profile;
    public Func<string, GroupMembershipState>? Membership;
    public bool RateLimit;
    public bool LoggedIn = true, PermissionAllowed = true, MissingAuth;
    public long Session = 1;
    public DateTimeOffset Cooldown = DateTimeOffset.MinValue;
    public int PermissionChecks;
    public Func<Task>? BeforeSend;
    public Func<string, string, Task<LoginResult>>? Login;
    public Func<string, string, Task<LoginResult>>? Verify;
    public Func<string, string?, Task<LoginResult>>? Restore;
    public GroupInviteState SendOutcome = GroupInviteState.Sent;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
    {
        "get_IsLoggedIn" => LoggedIn,
        "get_CurrentUserId" => Actor,
        "get_AuthenticatedAt" => null,
        "get_CurrentUserDisplayName" => DisplayName ?? Actor,
        "get_InvitationSession" => Session,
        "get_GroupInviteRetryAfterUtc" => Cooldown,
        "CanSendGroupInvitesAsync" => Permission(),
        "LoginAsync" => Login!((string)args![0]!, (string)args[1]!),
        "Verify2FAAsync" => Verify!((string)args![0]!, (string)args[1]!),
        "RestoreSessionAsync" => Restore!((string)args![0]!, (string?)args[1]),
        "GetAuthCookie" => MissingAuth ? null : "fixture-auth-" + Actor,
        "GetTwoFactorCookie" => "fixture-2fa-" + Actor,
        "Logout" => Logout(),
        "GetExactUserIdentityAsync" => Lookup((string)args![0]!),
        "CheckAutomaticMembershipAsync" => Task.FromResult(Membership?.Invoke((string)args![1]!) ?? GroupMembershipState.CachedNonMember),
        "SendAutomaticGroupInviteAsync" => Send((string)args![0]!, (string)args[1]!, (Func<bool>)args[2]!, true),
        "SendBulkManualInviteAsync" or "SendGroupInviteGuardedAsync" => Send((string)args![0]!, (string)args[1]!, (Func<bool>)args[2]!, false),
        _ => throw new Exception("Unexpected API call " + method.Name)
    };
    private Task<bool> Permission() { PermissionChecks++; return Task.FromResult(PermissionAllowed); }
    private object? Logout() { LoggedIn = false; Actor = ""; Session++; return null; }
    private Task<UserDetails?> Lookup(string id)
    {
        Lookups++; OnLookup?.Invoke(); return Task.FromResult(Profile != null ? Profile(id) : new UserDetails { UserId = id, DisplayName = "Offline", IsAgeVerified = true });
    }
    private async Task<bool> Send(string group, string id, Func<bool> guard, bool automatic)
    {
        if (BeforeSend != null) await BeforeSend();
        if (!guard()) throw new Exception("Invalid context dispatched");
        Sends++;
        if (RateLimit) throw new GroupInviteSuppressedException(GroupInviteState.NotSent) { RateLimited = true };
        if (!(automatic ? await Ledger.TryClaimAutomaticAsync(group, id) : await Ledger.TryClaimAsync(group, id)))
            throw new GroupInviteSuppressedException(await Ledger.GetStateAsync(group, id));
        if (SendOutcome == GroupInviteState.InFlight) throw new GroupInviteSuppressedException(SendOutcome);
        await Ledger.CompleteAsync(group, id, SendOutcome); AfterSend?.Invoke();
        if (SendOutcome == GroupInviteState.Unknown) throw new GroupInviteSuppressedException(SendOutcome);
        return SendOutcome == GroupInviteState.Sent;
    }
}
sealed class Accept : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    { if (request.RequestUri!.Host != "offline.invalid") throw new Exception("Live request"); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)); }
}
