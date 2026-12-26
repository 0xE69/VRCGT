using Microsoft.Data.Sqlite;
using System.IO;

namespace VRCGroupTools.Services;

public enum GroupInviteState { None, InFlight, Sent, Unknown, Failed, NotSent }
public sealed record GroupInviteRecord(string GroupId, string UserId, GroupInviteState State, string UpdatedUtc);
public sealed class GroupInviteSuppressedException : Exception
{
    public GroupInviteState State { get; }
    public bool AccessDenied { get; }
    public bool RateLimited { get; init; }
    public GroupInviteSuppressedException(GroupInviteState state, bool accessDenied = false) : base($"Group invite: {state}. Local duplicate protection; no automatic retry. Unknown may have been sent; InFlight may still be pending or interrupted. Check VRChat before taking further action.") { State = state; AccessDenied = accessDenied; }
}

/// <summary>Group-wide local ledger, intentionally shared across accounts: changing sender must not re-invite a recipient.
/// Atomic SQLite claims survive crashes. An orphaned InFlight is deliberately never retried automatically.</summary>
public sealed partial class GroupInviteLedger
{
    internal static event Action<string>? MembershipChanged;
    private readonly string _connectionString;
    public GroupInviteLedger(string? databasePath = null)
    {
        databasePath ??= VRCGroupTools.Data.WorkspaceDatabase.Current.DatabasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, DefaultTimeout = 30 }.ToString();
    }
    private async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS GroupMembershipSnapshots (GroupId TEXT PRIMARY KEY, Snapshot TEXT NOT NULL); CREATE TABLE IF NOT EXISTS GroupInviteLedger (GroupId TEXT NOT NULL, UserId TEXT NOT NULL, State TEXT NOT NULL, UpdatedUtc TEXT NOT NULL, PRIMARY KEY(GroupId,UserId))";
        await command.ExecuteNonQueryAsync();
        return connection;
    }
    internal async Task<bool> OnHoldAsync(string groupId, string userId)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS (SELECT 1 FROM GroupMembershipSnapshots s, json_each(s.Snapshot,'$.Held') h WHERE s.GroupId=$g AND h.value=$u)";
        command.Parameters.AddWithValue("$g",groupId);
        command.Parameters.AddWithValue("$u",userId);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) != 0;
    }

    public Task<bool> TryClaimAsync(string groupId, string userId) => ClaimAsync(groupId, userId, true);
    public Task<bool> TryClaimAutomaticAsync(string groupId, string userId) => ClaimAsync(groupId, userId, false);
    private async Task<bool> ClaimAsync(string groupId, string userId, bool manual)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO GroupInviteLedger(GroupId,UserId,State,UpdatedUtc) SELECT $g,$u,'InFlight',$t WHERE NOT EXISTS (SELECT 1 FROM GroupMembershipSnapshots s, json_each(s.Snapshot,'$.Held') h WHERE s.GroupId=$g AND h.value=$u) ON CONFLICT(GroupId,UserId) DO UPDATE SET State='InFlight',UpdatedUtc=$t WHERE GroupInviteLedger.State " + (manual ? "IN ('Failed','NotSent')" : "= 'NotSent'");
        Parameters(command, groupId, userId);
        return await command.ExecuteNonQueryAsync() == 1;
    }
    public async Task CompleteAsync(string groupId, string userId, GroupInviteState state)
    {
        if (state is not (GroupInviteState.Sent or GroupInviteState.Unknown or GroupInviteState.Failed or GroupInviteState.NotSent)) throw new ArgumentException("Invalid completion state");
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE GroupInviteLedger SET State=$s,UpdatedUtc=$t WHERE GroupId=$g AND UserId=$u AND State='InFlight'";
        Parameters(command, groupId, userId);
        command.Parameters.AddWithValue("$s", state.ToString());
        await command.ExecuteNonQueryAsync();
    }
    public async Task<List<GroupInviteRecord>> ReadAsync(string groupId)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId,State,UpdatedUtc FROM GroupInviteLedger WHERE GroupId=$g ORDER BY UpdatedUtc DESC";
        command.Parameters.AddWithValue("$g", groupId);
        using var reader = await command.ExecuteReaderAsync();
        var records = new List<GroupInviteRecord>();
        while (await reader.ReadAsync()) records.Add(new(groupId, reader.GetString(0), Enum.Parse<GroupInviteState>(reader.GetString(1)), reader.GetString(2)));
        return records;
    }
    public async Task<GroupInviteState> GetStateAsync(string groupId, string userId)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT State FROM GroupInviteLedger WHERE GroupId=$g AND UserId=$u";
        command.Parameters.AddWithValue("$g", groupId);
        command.Parameters.AddWithValue("$u", userId);
        var state = await command.ExecuteScalarAsync() as string;
        return state == null ? GroupInviteState.None : Enum.Parse<GroupInviteState>(state);
    }
    private static readonly SemaphoreSlim MembershipGate = new(1, 1);
    public async Task MarkIncompleteAsync(string groupId, string reason, HashSet<string> partial, DateTime? started = null)
    {
        await MembershipGate.WaitAsync();
        try
        {
            var previous = await ReadMembershipAsync(groupId);
            if (started.HasValue && (previous?.AttemptUtc ?? previous?.CapturedUtc) > started.Value) return;
            var snapshot = previous ?? new GroupMembershipSnapshot(groupId, partial, default, false);
            await WriteMembershipAsync(snapshot with { IsComplete = false, FailedUtc = DateTime.UtcNow, Failure = reason, AttemptUtc = started ?? DateTime.UtcNow }, expected: previous?.Revision ?? 0);
        }
        finally { MembershipGate.Release(); }
    }
    internal async Task CommitRosterAsync(GroupMembershipSnapshot snapshot, SavedRoster members, long? expectedRevision = null)
    {
        await MembershipGate.WaitAsync();
        try
        {
            var previous = await ReadMembershipAsync(snapshot.GroupId);
            if ((expectedRevision.HasValue && expectedRevision != (previous?.Revision ?? 0)) || (previous?.AttemptUtc ?? previous?.CapturedUtc) > snapshot.CapturedUtc)
            {
                if (previous != null)
                    await WriteMembershipAsync((previous with { ConflictUtc = DateTime.UtcNow }).Record("Discarded older refresh"), expected: previous.Revision);
                throw new InvalidOperationException("A newer roster change superseded this refresh. Refresh again.");
            }
            await CacheService.RosterWrites.WaitAsync();
            try
            {
                var next = snapshot with { Revision=(previous?.Revision ?? 0)+1, RolesComplete=true,
                    AttemptUtc=snapshot.CapturedUtc, RecentChanges=previous?.RecentChanges,
                    // Absence, including after a refresh, does not establish that a ban was lifted.
                    Held=previous?.Held?.Except(snapshot.MemberIds).ToHashSet() };
                await WriteMembershipAsync(next.Record($"Full refresh · {members.Count:N0} members"), members, previous?.Revision ?? 0);
            }
            finally { CacheService.RosterWrites.Release(); }
        }
        finally { MembershipGate.Release(); }
    }

    public async Task SaveMembershipAsync(GroupMembershipSnapshot snapshot)
    {
        await MembershipGate.WaitAsync();
        try
        {
            var prior = await ReadMembershipAsync(snapshot.GroupId);
            if ((prior?.AttemptUtc ?? prior?.CapturedUtc) > snapshot.CapturedUtc) return;
            await WriteMembershipAsync(snapshot with { Revision = (prior?.Revision ?? 0)+1, Held = prior?.Held }, expected: prior?.Revision ?? 0);
        }
        finally { MembershipGate.Release(); }
    }
    internal async Task EditRosterAsync(string group, string user, bool remove, Action<List<GroupMember>> mutate)
    {
        await MembershipGate.WaitAsync();
        try
        {
            await CacheService.RosterWrites.WaitAsync();
            try
            {
                var previous = await ReadMembershipAsync(group) ?? new(group, [], default, false);
                using var db = await OpenAsync();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "SELECT Value FROM AppSettings WHERE Key=$key";
                cmd.Parameters.AddWithValue("$key", "group_members_" + group);
                var roster = new SavedRoster();
                if (await cmd.ExecuteScalarAsync() is string data)
                    roster.AddRange(System.Text.Json.JsonSerializer.Deserialize<List<GroupMember>>(data) ?? throw new System.IO.InvalidDataException());
                else if (!remove && previous.CapturedUtc == default) return;
                bool consistent = previous.MemberIds.SetEquals(roster.Select(m=>m.UserId));
                var before = roster.Find(m => m.UserId == user)?.RoleIds?.ToHashSet() ?? [];
                mutate(roster);
                var after = roster.Find(m => m.UserId == user)?.RoleIds?.ToHashSet() ?? [];
                var change = remove ? "Removed · invitation on hold" : $"Roles +{after.Except(before).Count()} / −{before.Except(after).Count()}";
                var held = previous.Held ?? [];
                if (remove) held.Add(user);
                var edited = previous with {
                    MemberIds = roster.Select(m => m.UserId).ToHashSet(), Held = held,
                    Revision = previous.Revision + 1, AttemptUtc = DateTime.UtcNow,
                    IsComplete = previous.IsComplete && consistent
                };
                await WriteMembershipAsync(edited.Record($"{change} · {user}"), roster, previous.Revision);
            }
            finally { CacheService.RosterWrites.Release(); }
        }
        finally { MembershipGate.Release(); }
    }

    private async Task WriteMembershipAsync(GroupMembershipSnapshot snapshot, SavedRoster? members = null, long? expected = null)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        using var transaction = connection.BeginTransaction();
        command.Transaction = transaction;
        if (expected.HasValue)
        {
            command.CommandText = "SELECT COALESCE(json_extract(Snapshot,'$.Revision'),0) FROM GroupMembershipSnapshots WHERE GroupId=$group";
            command.Parameters.AddWithValue("$group",snapshot.GroupId);
            if (Convert.ToInt64(await command.ExecuteScalarAsync()) != expected)
                throw new InvalidOperationException("Roster changed concurrently. Refresh members.");
            command.Parameters.Clear();
        }
        if (members != null)
        {
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AppSettings'";
            if (Convert.ToInt64(await command.ExecuteScalarAsync()) == 1)
            {
                command.CommandText = "SELECT Value FROM AppSettings WHERE Key=$key";
                command.Parameters.AddWithValue("$key","group_members_"+snapshot.GroupId);
                if (await command.ExecuteScalarAsync() is string json)
                {
                    try
                    {
                        var old = System.Text.Json.JsonSerializer.Deserialize<List<GroupMember>>(json);
                        if (old != null && old.All(m=>m?.UserId != null && m.RoleIds != null))
                        {
                            var prior = old.GroupBy(m=>m.UserId).ToDictionary(x=>x.Key,x=>x.First().RoleIds);
                            snapshot=snapshot with
                            {
                                Added=members.Count(m=>!prior.ContainsKey(m.UserId)),
                                Removed=prior.Keys.Count(id=>!snapshot.MemberIds.Contains(id)),
                                RoleChanges=members.Count(m=>prior.TryGetValue(m.UserId,out var roles) &&
                                    !roles.ToHashSet().SetEquals(m.RoleIds))
                            };
                        }
                    }
                    catch (System.Text.Json.JsonException) { /* Never invent a delta from damaged data. */ }
                }
                command.CommandText = "INSERT INTO AppSettings(Key,Value,LastUpdated) VALUES ($key,$json,$now) ON CONFLICT(Key) DO UPDATE SET Value=$json, LastUpdated=$now";
                command.Parameters.AddWithValue("$json",System.Text.Json.JsonSerializer.Serialize(members));
                command.Parameters.AddWithValue("$now",DateTime.UtcNow);
                await command.ExecuteNonQueryAsync();
                command.Parameters.Clear();
            }
        }
        command.CommandText = "CREATE TABLE IF NOT EXISTS GroupMembershipSnapshots (GroupId TEXT PRIMARY KEY, Snapshot TEXT NOT NULL); INSERT INTO GroupMembershipSnapshots VALUES ($g,$s) ON CONFLICT(GroupId) DO UPDATE SET Snapshot=$s";
        command.Parameters.AddWithValue("$g", snapshot.GroupId);
        command.Parameters.AddWithValue("$s", System.Text.Json.JsonSerializer.Serialize(snapshot));
        await command.ExecuteNonQueryAsync();
        transaction.Commit();
        if (members != null) members.Persisted = true;
        MembershipChanged?.Invoke(snapshot.GroupId);
    }
    public async Task<GroupMembershipSnapshot?> ReadMembershipAsync(string groupId)
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS GroupMembershipSnapshots (GroupId TEXT PRIMARY KEY, Snapshot TEXT NOT NULL); SELECT Snapshot FROM GroupMembershipSnapshots WHERE GroupId=$g";
        command.Parameters.AddWithValue("$g", groupId);
        var json = await command.ExecuteScalarAsync() as string;
        return json == null ? null : System.Text.Json.JsonSerializer.Deserialize<GroupMembershipSnapshot>(json);
    }
    private static void Parameters(SqliteCommand command, string groupId, string userId)
    {
        command.Parameters.AddWithValue("$g", groupId);
        command.Parameters.AddWithValue("$u", userId);
        command.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
    }
}
