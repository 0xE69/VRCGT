using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

/// <summary>Explicit read-only compatibility check. Queue processing is simulated, never sent.</summary>
static class RealSourceCheck
{
    public static async Task<int> RunAsync(string path)
    {
        var folder = Path.Combine(Path.GetTempPath(), "vrcgt-source-check-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        var api = DispatchProxy.Create<IVRChatApiService, NoSourceNetwork>();
        var vm = new BulkInviterViewModel(api, () => null, new GroupInviteLedger(Path.Combine(folder, "isolated-ledger.db")));
        await vm.LoadDatabaseAsync(path);
        var table = vm.SelectedTable ?? throw new Exception(vm.ScanStatus);
        var column = vm.SelectedColumn ?? throw new Exception("No user ID column selected.");
        var source = new SqliteInviteSource();
        var original = await source.ReadAsync(path, table.Name, column);
        if (vm.IsRunning || File.Exists(Path.Combine(folder, "isolated-ledger.db"))) throw new Exception("Selecting source started invitations.");

        var snapshot = Path.Combine(folder, "source-snapshot.sqlite");
        using (var input = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var output = new SqliteConnection("Data Source=" + snapshot))
        { input.Open(); output.Open(); input.BackupDatabase(output); }

        var initial = await source.ReadAsync(snapshot, table.Name, column);
        if (initial.Count == 0) throw new Exception("No valid user IDs available for the queue test.");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var simulated = new List<string>();
        using var session = new SqliteBulkInviteSession(token => source.ReadAsync(snapshot, table.Name, column, token), () => true,
            async (id, token) => { simulated.Add(id); if (simulated.Count == 1) { entered.SetResult(); await release.Task.WaitAsync(token); } }, _ => { });
        await session.ScanAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await session.ScanAsync();
        if (session.DiscoveredCount != initial.Count || simulated.Count != 1) throw new Exception("Repeated scan duplicated the queue.");

        // Add one synthetic ID to the snapshot only, copying any required column values.
        string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        var added = "usr_" + Guid.NewGuid().ToString("D");
        using (var writer = new SqliteConnection("Data Source=" + snapshot))
        {
            await writer.OpenAsync(); using var command = writer.CreateCommand();
            command.CommandText = $"INSERT INTO {Quote(table.Name)} ({string.Join(',', table.Columns.Select(Quote))}) SELECT {string.Join(',', table.Columns.Select(c => c == column ? "$id" : Quote(c)))} FROM {Quote(table.Name)} LIMIT 1";
            command.Parameters.AddWithValue("$id", added); await command.ExecuteNonQueryAsync();
        }
        await session.ScanAsync();
        if (session.DiscoveredCount != initial.Count + 1 || simulated.Count != 1) throw new Exception("New row missed while sender paused.");
        release.SetResult(); await session.PendingSend.WaitAsync(TimeSpan.FromSeconds(10));
        await session.ScanAsync(); await session.PendingSend;
        if (simulated.Count != initial.Count + 1 || simulated.Distinct().Count() != simulated.Count) throw new Exception("Lost or repeated queued entries.");
        Console.WriteLine(JsonSerializer.Serialize(new { source = Path.GetFullPath(path), table = table.Name,
            userIdColumn = column, validSourceIds = original.Count, snapshotIds = initial.Count,
            simulatedQueueEntries = simulated.Count, insertedSnapshotRows = 1, realInvitesSent = 0,
            originalDatabaseOpenedReadOnly = true, repeatedScansDeduplicated = true, addedRowQueuedDuringPause = true }));
        return 0;
    }
}

public class NoSourceNetwork : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        throw new Exception("Network API must not be called by source compatibility checks: " + method?.Name);
}
