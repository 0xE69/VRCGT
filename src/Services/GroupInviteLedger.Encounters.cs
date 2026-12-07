using System.Text.Json;
using Microsoft.Data.Sqlite;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Services;

public sealed partial class GroupInviteLedger
{
    private const string CreateEncounters = "CREATE TABLE IF NOT EXISTS GroupInviteEncounters (Identity TEXT PRIMARY KEY, Record TEXT NOT NULL, UpdatedUtc TEXT NOT NULL)";
    private const string CreateReset = "CREATE TABLE IF NOT EXISTS EncounterReset (Id INTEGER PRIMARY KEY CHECK(Id=1), Revision INTEGER NOT NULL, Positions TEXT NOT NULL)";
    internal sealed record LogPosition(long CreatedTicks, long Offset, bool Partial);

    internal async Task<(long Revision, Dictionary<string, LogPosition> Positions)> ReadResetAsync()
    {
        using var db = await OpenAsync();
        using var cmd = db.CreateCommand();
        cmd.CommandText = CreateReset + "; SELECT Revision, Positions FROM EncounterReset WHERE Id=1";
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return (0, new());
        return (reader.GetInt64(0), JsonSerializer.Deserialize<Dictionary<string, LogPosition>>(reader.GetString(1))!);
    }

    internal async Task<int> ClearEncountersAsync(Dictionary<string, LogPosition> positions)
    {
        using var db = await OpenAsync();
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = CreateEncounters + "; " + CreateReset + """
            ; INSERT INTO EncounterReset (Id,Revision,Positions) VALUES (1,1,$positions)
              ON CONFLICT(Id) DO UPDATE SET Revision=Revision+1, Positions=excluded.Positions
            """;
        cmd.Parameters.AddWithValue("$positions", JsonSerializer.Serialize(positions));
        await cmd.ExecuteNonQueryAsync();
        cmd.CommandText = "DELETE FROM GroupInviteEncounters";
        var removed = await cmd.ExecuteNonQueryAsync();
        transaction.Commit();
        return removed;
    }

    public Task SaveEncountersAsync(List<SeenUser> users) => MergeEncountersAsync(users, includeProfile: true);
    internal Task SaveLocalDiscoveriesAsync(List<SeenUser> users, long? revision) =>
        MergeEncountersAsync(users, includeProfile: false, revision: revision);
    internal Task UpdateRetainedProfilesAsync(List<SeenUser> users) =>
        MergeEncountersAsync(users, includeProfile: true, existingOnly: true);

    private async Task MergeEncountersAsync(List<SeenUser> users, bool includeProfile, long? revision = null, bool existingOnly = false)
    {
        if (users.Count == 0) return;
        using var connection = await OpenAsync();
        using var transaction = connection.BeginTransaction();
        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = CreateEncounters;
        await read.ExecuteNonQueryAsync();
        if (revision.HasValue)
        {
            // Another reader may have been scanning when the user cleared history.
            read.CommandText = "SELECT COALESCE((SELECT Revision FROM EncounterReset WHERE Id=1),0)";
            if (Convert.ToInt64(await read.ExecuteScalarAsync()) != revision.Value)
                throw new InvalidOperationException("History was cleared during the scan. Refresh to see new encounters.");
        }
        read.CommandText = "SELECT Record FROM GroupInviteEncounters WHERE Identity = $id";
        var readId = read.Parameters.Add("$id", SqliteType.Text);

        using var write = connection.CreateCommand();
        write.Transaction = transaction;
        write.CommandText = """
            INSERT INTO GroupInviteEncounters(Identity,Record,UpdatedUtc) VALUES ($id,$record,$utc)
            ON CONFLICT(Identity) DO UPDATE SET Record=excluded.Record, UpdatedUtc=excluded.UpdatedUtc
            """;
        var writeId = write.Parameters.Add("$id", SqliteType.Text);
        var writeRecord = write.Parameters.Add("$record", SqliteType.Text);
        write.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O"));
        foreach (var user in users)
        {
            var id = ApprovalPublisher.Id(user.UserId, "usr") ? user.UserId : "name:" + user.DisplayName;
            readId.Value = writeId.Value = id;
            var previous = await read.ExecuteScalarAsync() as string;
            if (existingOnly && previous == null) continue;
            var existing = previous == null ? null : JsonSerializer.Deserialize<SeenUser>(previous);
            var record = user;
            if (existing != null)
            {
                if (!existingOnly)
                    foreach (var (key, seen) in user.SeenInInstances)
                        if (!existing.SeenInInstances.TryGetValue(key, out var last) || seen > last)
                            existing.SeenInInstances[key] = seen;
                // Importing older logs or rediscovering an exact ID must preserve the newest encounter and any known profile.
                if (user.LastSeenAt >= existing.LastSeenAt)
                {
                    existing.DisplayName = user.DisplayName;
                    existing.LastSeenAt = user.LastSeenAt;
                    existing.WorldId = user.WorldId;
                    existing.Source = user.Source;
                }
                if (includeProfile)
                {
                    existing.ProfilePicUrl = user.ProfilePicUrl;
                    existing.IsAgeVerified = user.IsAgeVerified;
                    existing.Tags = user.Tags;
                }
                record = existing;
            }
            var json = JsonSerializer.Serialize(record);
            if (json == previous) continue;
            writeRecord.Value = json;
            await write.ExecuteNonQueryAsync();
        }
        transaction.Commit();
    }

    public async Task<List<SeenUser>> ReadEncountersAsync()
    {
        using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = CreateEncounters + "; SELECT Record FROM GroupInviteEncounters ORDER BY Identity";
        using var reader = await command.ExecuteReaderAsync();
        var users = new List<SeenUser>();
        while (await reader.ReadAsync())
        {
            var user = JsonSerializer.Deserialize<SeenUser>(reader.GetString(0));
            if (user != null) users.Add(user);
        }
        return users.OrderByDescending(u => u.LastSeenAt).ToList();
    }
}
