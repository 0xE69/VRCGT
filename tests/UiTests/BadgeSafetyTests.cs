using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class BadgeSafetyTests
{
    private const string Group = "grp_11111111-1111-1111-1111-111111111111";
    private const string User = "usr_22222222-2222-2222-2222-222222222222";

    public static void Run()
    {
        var scanner = new BadgeScannerViewModel { GroupId = Group };
        scanner.LoadFromCacheCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        scanner.SelectAllUnverifiedCommand.Execute(null);
        if (scanner.SelectedCount == 0 || scanner.AllResults.Any(r => r.CanSelect != r.IsSelected))
            throw new Exception("Scanner permitted a verified, unknown or kicked selection.");
        scanner.GroupId = "grp_22222222-2222-2222-2222-222222222222";
        scanner.GroupId = Group;
        if (scanner.AllResults.Count + scanner.FilteredResults.Count + scanner.SelectedCount +
            scanner.ScannedMembers + scanner.TotalMembers + scanner.KickedCount != 0)
            throw new Exception("Changing groups retained old scan data.");
        scanner.KickSelectedCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        if (!scanner.StatusMessage.StartsWith("Complete a scan", StringComparison.Ordinal))
            throw new Exception("Scanner retained permission to moderate old results.");
        Task.Run(CheckProfilesAsync).GetAwaiter().GetResult();
    }

    private static async Task CheckProfilesAsync()
    {
        using var handler = new ProfileHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://fixtures.invalid/") };
        using var api = new VRChatApiService(http);
        async Task Check(string fields, bool? expected)
        {
            handler.Body = "{\"id\":\"" + User + "\"" + fields + "}";
            var user = await api.GetUserAsync(User);
            if (user == null || user.VerificationEvidence != expected)
                throw new Exception("Badge scanner misclassified profile evidence.");
        }
        await Check("", null);
        await Check(",\"ageVerified\":false", null);
        await Check(",\"ageVerified\":false,\"ageVerificationStatus\":\"unverified\"", false);
        await Check(",\"ageVerified\":true,\"ageVerificationStatus\":\"18+\"", true);
        handler.Body = null;
        var earliest = DateTimeOffset.UtcNow.AddSeconds(92);
        if (await api.GetUserAsync(User) != null || api.BadgeRetryUntil < earliest)
            throw new Exception("Scanner ignored profile rate limit.");
    }

    private sealed class ProfileHandler : HttpMessageHandler
    {
        public string? Body { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Body != null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(93));
            return Task.FromResult(response);
        }
    }
}
