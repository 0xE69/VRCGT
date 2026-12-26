using System.Net;
using Newtonsoft.Json.Linq;

namespace VRCGroupTools.Services;

public enum SessionCheck { Verified, SignInRequired, AccountMismatch, Unavailable, RateLimited, Changed }

public partial class VRChatApiService
{
    private DateTimeOffset _nextSessionCheck;
    public async Task<SessionCheck> CheckSessionAsync(string expectedId, CancellationToken token)
    {
        var session = InvitationSession;
        bool Current() => session == InvitationSession && IsLoggedIn && expectedId == CurrentUserId;
        if (!Current()) return SessionCheck.Changed;
        if (_nextSessionCheck > DateTimeOffset.UtcNow) return SessionCheck.RateLimited;
        try
        {
            await RateLimitAsync(token);
            if (!Current()) return SessionCheck.Changed;
            using var response = await _httpClient.GetAsync($"auth/user?apiKey={ApiKey}", token);
            if (!Current()) return SessionCheck.Changed;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                _nextSessionCheck = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(1));
                return SessionCheck.RateLimited;
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized) return SessionCheck.SignInRequired;
            if (!response.IsSuccessStatusCode) return SessionCheck.Unavailable;
            var data = JObject.Parse(await response.Content.ReadAsStringAsync(token));
            if (!Current()) return SessionCheck.Changed;
            if (data["requiresTwoFactorAuth"] is JArray { Count: > 0 }) return SessionCheck.SignInRequired;
            var actual = data["id"]?.ToString() ?? "";
            if (!ApprovalPublisher.Id(actual, "usr")) return SessionCheck.Unavailable;
            return actual == expectedId ? SessionCheck.Verified : SessionCheck.AccountMismatch;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return SessionCheck.Unavailable; }
    }
}
