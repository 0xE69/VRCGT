using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace VRCGroupTools.Services;

internal sealed class RequestSchedule(int interval)
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly SemaphoreSlim _gate = new(1,1);
    private readonly object _sync = new();
    private TimeSpan _due;
    private int _queued, _failed, _active;
    private TimeSpan _blocked;
    internal void Started() => Interlocked.Increment(ref _active);
    internal void Ended() => Interlocked.Decrement(ref _active);
    internal void Failed() => Interlocked.Increment(ref _failed);
    internal string Summary()
    {
        var remaining = Remaining;
        bool throttled;
        lock (_sync) throttled = _blocked > _clock.Elapsed;
        var next = remaining > TimeSpan.FromDays(365) ? "Extended cooldown" : throttled ? $"Cooldown until {DateTime.Now.Add(remaining):ddd HH:mm:ss}" :
            remaining > TimeSpan.Zero ? $"Next slot in {Math.Ceiling(remaining.TotalMilliseconds)} ms" : "Ready";
        return $"API · {Queued} queued · {Volatile.Read(ref _active)} in flight · {Volatile.Read(ref _failed)} unsuccessful · {next}";
    }
    internal int Queued => Volatile.Read(ref _queued);
    internal TimeSpan Remaining { get { lock (_sync) return _due > _clock.Elapsed ? _due - _clock.Elapsed : TimeSpan.Zero; } }
    internal void Observe(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode) Failed();
        if (response.StatusCode != HttpStatusCode.TooManyRequests) return;
        var retry = response.Headers.RetryAfter;
        var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(30);
        if (delay <= TimeSpan.Zero) delay = TimeSpan.FromSeconds(1);
        lock (_sync)
        {
            var now = _clock.Elapsed;
            var until = delay > TimeSpan.MaxValue - now ? TimeSpan.MaxValue : now + delay;
            if (until > _blocked) _blocked = until;
            if (until > _due) _due = until;
        }
    }
    internal async Task WaitAsync(CancellationToken token)
    {
        Interlocked.Increment(ref _queued);
        try
        {
            await _gate.WaitAsync(token);
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    TimeSpan wait;
                    lock (_sync)
                    {
                        wait = _due - _clock.Elapsed;
                        if (wait <= TimeSpan.Zero) { _due = _clock.Elapsed + TimeSpan.FromMilliseconds(interval); return; }
                    }
                    await Task.Delay((int)Math.Clamp(Math.Ceiling(wait.TotalMilliseconds),1,60000), token);
                }
            }
            finally { _gate.Release(); }
        }
        finally { Interlocked.Decrement(ref _queued); }
    }
}

internal sealed class ResponseObserver(RequestSchedule schedule, HttpMessageHandler handler) : DelegatingHandler(handler)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        schedule.Started();
        try
        {
            var response = await base.SendAsync(request,token).ConfigureAwait(false);
            schedule.Observe(response);
            return response;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { schedule.Failed(); throw; }
        finally { schedule.Ended(); }
    }
}
