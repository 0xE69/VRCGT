using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VRCGroupTools.Services;

public partial class VRChatApiService
{
    public async Task<List<GroupJoinRequest>> GetGroupJoinRequestsAsync(string groupId)
    {
        try
        {
            var requests = new List<GroupJoinRequest>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var session = InvitationSession;
            for (var offset = 0; ; offset += 100)
            {
                if (session != InvitationSession) throw new OperationCanceledException();
                await RateLimitAsync();
                var url = $"groups/{groupId}/requests?apiKey={ApiKey}&n=100&offset={offset}";
                using var response = await _httpClient.GetAsync(url);
                var content = await response.Content.ReadAsStringAsync();

                LogHttp("GROUP-REQUESTS", url, response, content);

                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[GROUP-REQUESTS] Failed to get join requests: {response.StatusCode}");
                    response.EnsureSuccessStatusCode();
                }

                var json = JsonConvert.DeserializeObject<JArray>(content);
                if (json == null)
                {
                    throw new Newtonsoft.Json.JsonException("No request list returned.");
                }


                foreach (var item in json)
                {
                    var userObj = item["user"] as JObject;
                    if (userObj == null || string.IsNullOrWhiteSpace(userObj["id"]?.ToString()))
                        throw new Newtonsoft.Json.JsonException("Incomplete join request.");

                    var tags = userObj["tags"]?.ToObject<List<string>>() ?? new List<string>();
                    var id = userObj["id"]!.ToString();
                    if (!VrcId.Is(id,"usr") || !seen.Add(id) ||
                        item["userId"] is { } user && user.ToString() != id ||
                        item["groupId"] is { } owner && owner.ToString() != groupId)
                        throw new InvalidDataException("Invalid or duplicate request identity.");
                    var isAgeVerified = userObj["ageVerified"]?.Type == JTokenType.Boolean &&
                        userObj["ageVerified"]!.Value<bool>() && userObj["ageVerificationStatus"]?.ToString()=="18+";

                    requests.Add(new GroupJoinRequest
                    {
                        ConflictingAge = userObj["ageVerified"]?.Type == JTokenType.Boolean && !userObj["ageVerified"]!.Value<bool>() ||
                            userObj["ageVerificationStatus"]?.ToString() is "unverified" or "not_verified",
                        RequestId = item["id"]?.ToString(),
                        UserId = userObj["id"]?.ToString() ?? "",
                        DisplayName = userObj["displayName"]?.ToString() ?? "",
                        ProfilePicUrl = userObj["currentAvatarImageUrl"]?.ToString() ?? userObj["profilePicOverride"]?.ToString(),
                        CreatedAt = item["createdAt"]?.Type == JTokenType.Date
                            ? item["createdAt"]!.Value<DateTime>().ToString("O") : item["createdAt"]?.ToString(),
                        IsAgeVerified = isAgeVerified,
                        Tags = tags
                    });
                }

                if (session != InvitationSession) throw new OperationCanceledException();
                if (json.Count < 100) break;
            }
            return requests;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-REQUESTS] Exception: {ex.Message}");
            throw;
        }
    }

    public async Task<bool> RespondToGroupJoinRequestAsync(string groupId, string userId, string action, Func<bool>? canSend = null)
        => await DecideJoinAsync(groupId, userId, action, canSend ?? (() => true)) == JoinDecision.Confirmed;

    public async Task<JoinDecision> DecideJoinAsync(string groupId, string userId, string action, Func<bool> canSend)
    {
        try
        {
            var queuedSession = InvitationSession;
            await Schedule.WaitAsync(CancellationToken.None);

            var payload = new
            {
                action = action // "accept" or "reject"
            };

            var url = $"groups/{groupId}/requests/{userId}?apiKey={ApiKey}";
            using var request = new HttpRequestMessage(HttpMethod.Put, url)
            {
                Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
            };

            if (!canSend() || queuedSession != InvitationSession || action is not ("accept" or "reject")) return JoinDecision.Stopped;
            using var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-REQUEST-RESPOND", url, response, content);

            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[GROUP-REQUEST-RESPOND] Failed to {action} user {userId}: {response.StatusCode}");
                return (int)response.StatusCode is 400 or 401 or 403 or 422
                    ? JoinDecision.Rejected : JoinDecision.Unknown;
            }

            Console.WriteLine($"[GROUP-REQUEST-RESPOND] Successfully {action}ed user {userId}");
            return JoinDecision.Confirmed;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-REQUEST-RESPOND] Exception: {ex.Message}");
            return JoinDecision.Unknown;
        }
    }
}
