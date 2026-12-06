namespace VRCGroupTools.Services;

/// <summary>One explicitly confirmed account/group/history scope. Never restored from settings. Legacy location fields are unused by group history consent.</summary>
public sealed record AutoGroupInviteContext(string GroupId, string AccountId, long LoginSession, string ClientSession, string WorldId, string InstanceId);

public sealed class AutoGroupInviteSession : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    public const int MinimumSeconds = 6, MaximumSeconds = 19, BatchSize = 50, BreakSeconds = 33;
    public static string PacingDescription => $"Random waits of {MinimumSeconds}–{MaximumSeconds} seconds, with a {BreakSeconds}-second break after every {BatchSize} successful invites.";
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Func<int> _nextSeconds;
    private readonly int _priorSends;
    private int _checked, _sent, _skipped, _unsuccessful;
    public CancellationToken Token => _cancel.Token;
    private string Progress => $"Checked {_checked:N0}/{_seen.Count:N0} · Sent {_sent:N0} · Skipped {_skipped:N0} · Unsuccessful {_unsuccessful:N0}";
    private readonly AutoGroupInviteContext _confirmed;
    private readonly Func<AutoGroupInviteContext?> _context;
    private readonly Func<Task<List<InstanceUser>>> _discover;
    private readonly Func<InstanceUser, Task<bool>> _eligible;
    private readonly Func<InstanceUser, bool> _stillEligible;
    private readonly Func<string, Func<bool>, CancellationToken, Task<GroupInviteAttempt>> _send;
    private readonly Action<string> _status;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _cancel = new();
    private int _polling;
    private Task _sending = Task.CompletedTask;
    private DateTimeOffset _nextSend;
    public bool IsRunning => !_cancel.IsCancellationRequested;
    public Task PendingSend => _sending;

    public AutoGroupInviteSession(AutoGroupInviteContext confirmed, Func<AutoGroupInviteContext?> context,
        Func<Task<List<InstanceUser>>> discover, Func<InstanceUser, Task<bool>> eligible,
        Func<InstanceUser, bool> stillEligible,
        Func<string, Func<bool>, CancellationToken, Task<GroupInviteAttempt>> send, Action<string> status,
        Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<int>? nextSeconds = null, int priorSends = 0)
    {
        _confirmed = confirmed; _context = context; _discover = discover; _eligible = eligible;
        _stillEligible = stillEligible; _send = send; _status = status;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _now = now ?? (() => DateTimeOffset.UnixEpoch + clock.Elapsed);
        _delay = delay ?? Task.Delay;
        _priorSends = priorSends % BatchSize;
        _nextSeconds = nextSeconds ?? (() => Random.Shared.Next(MinimumSeconds, MaximumSeconds + 1));
    }
    private bool Valid()
    {
        if (!IsRunning) return false;
        try { if (_context() == _confirmed) return true; } catch { }
        Stop("Auto Invite stopped: account/authentication, selected group or authorised history scope changed.");
        return false;
    }
    public async Task RunAsync()
    {
        var due = _now() + PollInterval;
        try
        {
            while (IsRunning)
            {
                var wait = due - _now();
                if (wait > TimeSpan.Zero) await _delay(wait, _cancel.Token);
                if (!IsRunning) break;
                await TickAsync();
                due += PollInterval;
                // Missed ticks are dropped, never replayed as a burst.
                if (due <= _now()) due = _now() + PollInterval;
            }
        }
        catch (OperationCanceledException) when (!IsRunning) { }
        catch { Stop("Auto Invite stopped: local polling failed. Refresh and explicitly enable again."); }
    }
    public async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) != 0) return;
        try
        {
            if (!Valid()) return;
            var users = await _discover();
            if (!Valid() || !_sending.IsCompleted) return;
            // Freeze each pass in discovery order. Later arrivals cannot starve older encounters.
            var pending = users.Where(u => _seen.Add(u.UserId)).ToList();
            if (pending.Count > 0) _sending = DrainAsync(pending);
        }
        catch { Stop("Auto Invite stopped: eligibility/history unavailable. No automatic retry."); }
        finally { Volatile.Write(ref _polling, 0); }
    }

    private async Task DrainAsync(List<InstanceUser> pending)
    {
        try
        {
            foreach (var user in pending)
            {
                if (!Valid()) return;
                // Preflight one recipient during the previous cooldown. The five-second
                // local discovery timer neither rounds up nor shortens the send delay.
                if (!await _eligible(user))
                {
                    if (!Valid()) return;
                    _checked++;
                    _skipped++;
                    _status($"{Progress} · {user.DisplayName} skipped");
                    continue;
                }
                if (!Valid()) return;
                for (var wait = _nextSend - _now(); wait > TimeSpan.Zero; wait = _nextSend - _now())
                    await _delay(wait, Token);
                if (!Valid()) return;
                _checked++;
                if (!_stillEligible(user)) { _skipped++; continue; }
                var result = await _send(user.UserId, () => Valid() && _stillEligible(user) && Valid(), Token);
                if (!Valid()) return;
                if (result.Sent) _sent++;
                else _unsuccessful++;
                var pause = result.Sent && (_priorSends + _sent) % BatchSize == 0;
                int seconds = pause ? BreakSeconds : _nextSeconds();
                _nextSend = _now().AddSeconds(seconds);
                _status($"{Progress} · {user.DisplayName} · {result.Message} · {(pause ? "Batch break" : "Next invite in at least")} {seconds}s");
                if (result.StopSession || result.State == GroupInviteState.InFlight)
                {
                    Stop($"Auto Invite stopped: {result.Message} · {Progress}");
                    return;
                }
            }
            if (Valid()) _status($"History pass complete · {Progress}");
        }
        catch (OperationCanceledException) when (!IsRunning) { }
        catch (Exception ex) { Stop($"Auto Invite stopped: {ex.GetType().Name} during lookup or dispatch. Check local history. {Progress}"); }
    }
    public void Stop(string reason = "Auto Invite off. Pending requests may already have reached VRChat; see local history.")
    {
        if (!IsRunning) return;
        _cancel.Cancel(); _status(reason);
    }
    public void Dispose() => Stop();
}
