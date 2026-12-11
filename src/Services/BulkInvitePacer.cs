namespace VRCGroupTools.Services;

/// <summary>One sender's cadence, retained across scans and stop/start in the same view model.</summary>
public sealed class BulkInvitePacer
{
    public const string Description = "28–39 seconds between invites; +130s every 23 sent, +60s every 50 sent, +5 minutes every 94 sent. Matching pauses add together. Skipped users add no delay.";
    private readonly Func<int> _random;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private DateTimeOffset _next;
    public long Sent { get; private set; }
    public BulkInvitePacer(Func<int>? random = null, Func<DateTimeOffset>? now = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _random = random ?? (() => Random.Shared.Next(28, 40));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _now = now ?? (() => DateTimeOffset.UnixEpoch + clock.Elapsed);
        _delay = delay ?? Task.Delay;
    }
    public static int ExtraSeconds(long successfulCount) => successfulCount <= 0 ? 0 :
        (successfulCount % 23 == 0 ? 130 : 0) + (successfulCount % 50 == 0 ? 60 : 0) + (successfulCount % 94 == 0 ? 300 : 0);
    public int RecordAttempt(bool sent)
    {
        if (sent) Sent++;
        var seconds = Math.Clamp(_random(), 28, 39) + (sent ? ExtraSeconds(Sent) : 0);
        _next = _now().AddSeconds(seconds);
        return seconds;
    }
    public async Task WaitAsync(CancellationToken token)
    {
        for (var wait = _next - _now(); wait > TimeSpan.Zero; wait = _next - _now())
            await _delay(wait, token);
        token.ThrowIfCancellationRequested();
    }
}
