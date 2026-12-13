using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace VRCGroupTools.Services;

public enum SqliteRunIssue { None, DatabaseBusy, ReadFailed, SenderFailed }

/// <summary>Independent discovery and a shared FIFO queue with one sender per selected account.</summary>
public sealed class SqliteBulkInviteSession : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    private readonly Func<CancellationToken, Task<List<string>>> _read;
    private readonly Func<bool> _valid;
    private readonly IReadOnlyList<Func<string, CancellationToken, Task>> _processors;
    private readonly Action<string> _status;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ConcurrentQueue<string> _queue = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cancel = new();
    private int _polling;
    private readonly Task[] _senders;
    public int QueueCount => _queue.Count;
    public SqliteRunIssue Issue { get; private set; }
    public DateTime? LastScanUtc { get; private set; }
    public int DiscoveredCount => _seen.Count;
    public bool IsRunning => !_cancel.IsCancellationRequested;
    public Task PendingSend => Task.WhenAll(_senders);
    public SqliteBulkInviteSession(Func<CancellationToken, Task<List<string>>> read, Func<bool> valid,
        Func<string, CancellationToken, Task> process, Action<string> status,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
        : this(read, valid, new[] { process }, status, delay) { }
    public SqliteBulkInviteSession(Func<CancellationToken, Task<List<string>>> read, Func<bool> valid,
        IReadOnlyList<Func<string, CancellationToken, Task>> processors, Action<string> status,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        if (processors.Count == 0) throw new ArgumentException("Select at least one account.");
        _read = read; _valid = valid; _processors = processors.ToArray(); _status = status; _delay = delay ?? Task.Delay;
        _senders = Enumerable.Repeat(Task.CompletedTask, processors.Count).ToArray();
    }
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
        catch (Exception ex) when (IsRunning)
        {
            Issue = SqliteRunIssue.ReadFailed;
            Stop($"SQLite monitoring stopped: {ex.Message}");
        }
        catch (Exception) when (!IsRunning) { }
        finally { Stop(); await PendingSend; }
    }
    public async Task ScanAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            if (!Valid()) return;
            var ids = await _read(_cancel.Token);
            if (!Valid()) return;
            Issue = SqliteRunIssue.None;
            LastScanUtc = DateTime.UtcNow;
            var added = 0;
            foreach (var id in ids)
                if (ApprovalPublisher.Id(id, "usr") && _seen.Add(id)) { _queue.Enqueue(id); added++; }
            _status($"Last scan {DateTime.Now:HH:mm:ss}: {added} new users · {QueueCount} queued · checks every 60s");
            for (var i = 0; i < _senders.Length && !_queue.IsEmpty; i++)
                if (_senders[i].IsCompleted) _senders[i] = DrainAsync(_processors[i]);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        {
            if (!IsRunning) return;
            Issue = SqliteRunIssue.DatabaseBusy;
            LastScanUtc = DateTime.UtcNow;
            _status("Source database is busy. Queue retained; next scan in 60 seconds.");
        }
        finally { Volatile.Write(ref _polling, 0); }
    }
    private async Task DrainAsync(Func<string, CancellationToken, Task> process)
    {
        try
        {
            while (Valid() && _queue.TryDequeue(out var id))
                await process(id, _cancel.Token);
        }
        catch (OperationCanceledException) when (!IsRunning) { }
        catch (Exception ex)
        {
            if (!IsRunning) return;
            Issue = SqliteRunIssue.SenderFailed;
            Stop($"Sender stopped: {ex.Message}");
        }
    }
    public void Stop(string message = "Stopped. Any request already sent may still complete.")
    {
        if (!IsRunning) return;
        _cancel.Cancel(); _status(message);
    }
    public void Dispose() => Stop();
}
