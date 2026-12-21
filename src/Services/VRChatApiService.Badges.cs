using System.Net.Http;

namespace VRCGroupTools.Services;

public partial class VRChatApiService
{
    // GetUserAsync returns null on failure for existing callers. Preserve the
    // server's cooldown separately so a scanner never skips a throttled user.
    private readonly object _badgeLock = new();
    private DateTimeOffset _badgeRetryUntil;
    public DateTimeOffset BadgeRetryUntil { get { lock (_badgeLock) return _badgeRetryUntil; } }

    private void ObserveBadgeThrottle(HttpResponseMessage response)
    {
        var now = DateTimeOffset.UtcNow;
        var header = response.Headers.RetryAfter;
        var until = header?.Date ?? now.Add(header?.Delta ?? TimeSpan.FromMinutes(1));
        if (until <= now) until = now.AddSeconds(1);
        lock (_badgeLock)
            if (until > _badgeRetryUntil) _badgeRetryUntil = until;
    }
}
