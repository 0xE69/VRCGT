namespace VRCGroupTools.Services;

/// <summary>One sender's cadence, retained across scans and stop/start in the same view model.</summary>
public sealed class BulkInvitePacer
{
    public const string Description = "Per account: random 19–33 seconds between invites; +30–50s after 21–33 sent, +50–160s after 73–102 sent, +200–260s after 150–192 sent. Each threshold and pause is picked again after it triggers. Overlapping pauses add together. Skipped users add no delay.";
    private readonly Func<int, int, int> _random;
    private readonly PauseRule[] _pauses;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private DateTimeOffset _next;
    public long Sent { get; private set; }
    public BulkInvitePacer(Func<int, int, int>? random = null, Func<DateTimeOffset>? now = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _random = random ?? ((minimum, maximumExclusive) => Random.Shared.Next(minimum, maximumExclusive));
        _pauses = new[] { new PauseRule(21, 33, 30, 50), new PauseRule(73, 102, 50, 160), new PauseRule(150, 192, 200, 260) };
        foreach (var pause in _pauses) pause.NextAt = Draw(pause.MinimumInvites, pause.MaximumInvites);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _now = now ?? (() => DateTimeOffset.UnixEpoch + clock.Elapsed);
        _delay = delay ?? Task.Delay;
    }
    private int Draw(int minimum, int maximumInclusive) => Math.Clamp(_random(minimum, maximumInclusive + 1), minimum, maximumInclusive);
    private sealed class PauseRule(int minimumInvites, int maximumInvites, int minimumSeconds, int maximumSeconds)
    {
        public int MinimumInvites { get; } = minimumInvites;
        public int MaximumInvites { get; } = maximumInvites;
        public int MinimumSeconds { get; } = minimumSeconds;
        public int MaximumSeconds { get; } = maximumSeconds;
        public long NextAt { get; set; }
    }
    public int RecordAttempt(bool sent)
    {
        if (sent) Sent++;
        var seconds = Draw(19, 33);
        if (sent)
        {
            foreach (var pause in _pauses)
            {
                if (Sent < pause.NextAt) continue;
                seconds += Draw(pause.MinimumSeconds, pause.MaximumSeconds);
                pause.NextAt = Sent + Draw(pause.MinimumInvites, pause.MaximumInvites);
            }
        }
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
