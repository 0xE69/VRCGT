using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace VRCGroupTools.Services;

/// <summary>Independent 60-second discovery and single FIFO sender; no concurrent dispatch.</summary>
public sealed class SqliteBulkInviteSession : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    private readonly Func<CancellationToken, Task<List<string>>> _read;
    private readonly Func<bool> _valid;
    private readonly Func<string, CancellationToken, Task> _process;
    private readonly Action<string> _status;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ConcurrentQueue<string> _queue = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cancel = new();
    private int _polling;
    private Task _sending = Task.CompletedTask;
    public int QueueCount => _queue.Count;
    public int DiscoveredCount => _seen.Count;
    public bool IsRunning => !_cancel.IsCancellationRequested;
    public Task PendingSend => _sending;
    public SqliteBulkInviteSession(Func<CancellationToken, Task<List<string>>> read, Func<bool> valid,
        Func<string, CancellationToken, Task> process, Action<string> status,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    { _read = read; _valid = valid; _process = process; _status = status; _delay = delay ?? Task.Delay; }
    private bool Valid()
    {
        if (!IsRunning) return false;
        if (_valid()) return true;
        Stop("Stopped: account, login session, group or source changed."); return false;
    }
    public async Task RunAsync()
    {
        try
        {
            while (Valid())
            {
                await ScanAsync();
                await _delay(PollInterval, _cancel.Token);
            }
        }
        catch (OperationCanceledException) when (!IsRunning) { }
        catch (Exception ex) { Stop($"SQLite monitoring stopped: {ex.Message}"); }
        finally { Stop(); await _sending; }
    }
    public async Task ScanAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            if (!Valid()) return;
            var ids = await _read(_cancel.Token);
            if (!Valid()) return;
            var added = 0;
            foreach (var id in ids)
                if (ApprovalPublisher.Id(id, "usr") && _seen.Add(id)) { _queue.Enqueue(id); added++; }
            _status($"Last scan {DateTime.Now:HH:mm:ss}: {added} new users · {QueueCount} queued · checks every 60s");
            if (_sending.IsCompleted && !_queue.IsEmpty) _sending = DrainAsync();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        {
            _status("Source database is busy. Queue retained; next scan in 60 seconds.");
        }
        finally { Volatile.Write(ref _polling, 0); }
    }
    private async Task DrainAsync()
    {
        try
        {
            while (Valid() && _queue.TryDequeue(out var id))
                await _process(id, _cancel.Token);
        }
        catch (OperationCanceledException) when (!IsRunning) { }
        catch (Exception ex) { Stop($"Sender stopped: {ex.Message}"); }
    }
    public void Stop(string message = "Stopped. Any request already sent may still complete.")
    {
        if (!IsRunning) return;
        _cancel.Cancel(); _status(message);
    }
    public void Dispose() => Stop();
}
