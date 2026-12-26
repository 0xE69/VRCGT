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

public interface IVRChatApiService
{
    bool IsLoggedIn { get; }
    DateTimeOffset? AuthenticatedAt => null;
    Task<SessionCheck> CheckSessionAsync(string expectedId, CancellationToken token) =>
        Task.FromResult(SessionCheck.Unavailable);
    string? CurrentUserId { get; }
    string? CurrentUserDisplayName { get; }
    string? CurrentUserProfilePicUrl { get; }
    string? CurrentGroupId { get; set; }
    Task<LoginResult> LoginAsync(string username, string password);
    Task<LoginResult> Verify2FAAsync(string code, string authType);
    Task<LoginResult> RestoreSessionAsync(string authCookie, string? twoFactorCookie);
    Task<LoginResult> ResumeForVerificationAsync(string authCookie, string? twoFactorCookie) =>
        RestoreSessionAsync(authCookie, twoFactorCookie);
    Task<bool> CanSendGroupInvitesAsync(string groupId, CancellationToken token) => Task.FromResult(false);
    DateTimeOffset GroupInviteRetryAfterUtc => DateTimeOffset.MinValue;
    Task<List<GroupMember>> GetGroupMembersAsync(string groupId, Action<int, int>? progressCallback = null, bool requireComplete = false);
    Task<List<GroupBanEntry>> GetGroupBansAsync(string groupId, Action<int, int>? progressCallback = null);
    Task<GroupInfo?> GetGroupAsync(string groupId, bool requireSuccess = false);
    Task<bool> SendGroupInviteAsync(string groupId, string userId);
    Task<bool> SendBulkManualInviteAsync(string groupId, string userId, Func<bool> canSend, CancellationToken token) => SendGroupInviteGuardedAsync(groupId, userId, canSend);
    Task<bool> SendGroupInviteGuardedAsync(string groupId, string userId, Func<bool> canSend) => SendGroupInviteAsync(groupId, userId);
    long InvitationSession => 0;
    Task<bool> SendAutomaticGroupInviteAsync(string groupId, string userId, Func<bool> canSend, CancellationToken cancellationToken) => throw new NotSupportedException("Automatic guarded invitations unavailable");
    Task<GroupPostResult?> CreateGroupPostAsync(string groupId, string title, string text, IEnumerable<string>? roleIds = null, string visibility = "public", bool sendNotification = true, string? imageId = null);
    Task<UserDetails?> GetUserAsync(string userId);
    // Separate fail-closed contract: implementations must validate the actual response id, never a fallback DTO id.
    Task<UserDetails?> GetExactUserIdentityAsync(string userId) => Task.FromResult<UserDetails?>(null);
    Task<UserPresence?> GetUserPresenceAsync(string userId, Func<bool> canRead, CancellationToken cancellationToken) => Task.FromResult<UserPresence?>(null);
    Task<UserDetails?> LookupUserByIdAsync(string userId) => GetUserAsync(userId);
    Task<List<UserSearchResult>> SearchUsersAsync(string query);
    Task<WorldInfo?> GetWorldAsync(string worldId);
    Task<IReadOnlyList<Models.WorldSuggestion>> DiscoverWorldsAsync(WorldCategory category, CancellationToken token);
    Task<List<WorldInfo>> SearchWorldsAsync(string query, int n = 20, int offset = 0, string sort = "relevance");
    Task<bool> SelfInviteAsync(string worldId, string instanceId, string? shortName = null, string? userId = null);
    Task<InstanceCreateResult?> CreateInstanceAsync(
        string worldId,
        string region,
        string groupId,
        string groupAccessType,
        bool ageGate,
        bool queueEnabled,
        string? displayName = null,
        string? shortName = null,
        bool canRequestInvite = false,
        IEnumerable<string>? roleIds = null,
        string type = "group");
    Task<GroupMemberApiResult?> GetGroupMemberAsync(string groupId, string userId);
    Task<GroupMembershipState> CheckAutomaticMembershipAsync(string groupId, string userId, CancellationToken token) => CheckGroupMembershipAsync(groupId, userId);
    Task<GroupMembershipState> CheckGroupMembershipAsync(string groupId, string userId) => Task.FromResult(GroupMembershipState.Unknown);
    Task<List<GroupRole>> GetGroupRolesAsync(string groupId);
    Task<List<string>> GetGroupMemberRolesAsync(string groupId, string userId);
    Task<bool> AssignGroupRoleAsync(string groupId, string userId, string roleId);
    Task<bool> RemoveGroupRoleAsync(string groupId, string userId, string roleId);
    Task<bool> RemoveGroupMemberRoleAsync(string groupId, string userId, string roleId);
    Task<bool> ChangeIncidentRoleAsync(string groupId, string userId, string roleId, bool assign, Func<bool> canChange)
        => Task.FromResult(false);
    Task<bool> KickGroupMemberAsync(string groupId, string userId, string? reason = null, string? description = null);
    Task<bool> KickGroupMemberGuardedAsync(string groupId, string userId, Func<bool> valid) =>
        valid() ? KickGroupMemberAsync(groupId, userId) : Task.FromResult(false);
    Task<bool> BanGroupMemberAsync(string groupId, string userId, string? reason = null, string? description = null);
    Task<bool> WarnUserAsync(string groupId, string userId, string reason, string? description = null);
    Task<bool> UnbanGroupMemberAsync(string groupId, string oderId);
    Task<bool> UnbanGroupMemberGuardedAsync(string groupId, string userId, Func<bool> valid) =>
        valid() ? UnbanGroupMemberAsync(groupId, userId) : Task.FromResult(false);
    // Failed HTTP requests and invalid response envelopes throw AuditLogFetchException.
    Task<JsonElement?> GetGroupAuditLogsAsync(string groupId, int count = 100, int offset = 0);
    Task<JsonElement?> GetInstanceCreationsAsync(string groupId) => GetGroupAuditLogsAsync(groupId);
    Task<JsonElement?> GetInstanceClosuresAsync(string groupId) => GetGroupAuditLogsAsync(groupId);
    Task<List<GroupInfo>> GetMyManageableGroupsAsync();
    Task<string?> UploadImageAsync(string filePath);
    Task<GroupCalendarEvent?> CreateGroupEventAsync(string groupId, GroupEventCreateRequest request);
    Task<List<GroupCalendarEvent>> GetGroupEventsAsync(string groupId);
    Task<bool> DeleteGroupEventAsync(string groupId, string eventId);
    Task<List<GroupPost>> GetGroupPostsAsync(string groupId, int n = 60, int offset = 0, bool publicOnly = false);
    Task<bool> DeleteGroupPostAsync(string groupId, string postId);
    Task<bool> DeleteGroupPostGuardedAsync(string groupId, string postId, Func<bool> valid) =>
        valid() ? DeleteGroupPostAsync(groupId, postId) : Task.FromResult(false);
    Task<GroupPost?> UpdateGroupPostAsync(string groupId, string postId, string title, string text, string visibility = "public", bool sendNotification = false);
    Task<List<FriendInfo>> GetFriendsAsync(bool onlineOnly = false, int n = 100, int offset = 0);
    Task<InstanceDetails?> GetInstanceAsync(string worldId, string instanceId);
    Task<bool> InviteUserToInstanceAsync(string userId, string worldId, string instanceId);
    Task<bool> InviteUserToInstanceGuardedAsync(string userId, string worldId, string instanceId, Func<bool> canSend);
    Task<List<GroupJoinRequest>> GetGroupJoinRequestsAsync(string groupId);
    Task<JoinDecision> DecideJoinAsync(string groupId, string userId, string action, Func<bool> canSend);
    Task<bool> RespondToGroupJoinRequestAsync(string groupId, string userId, string action, Func<bool>? canSend = null);
    Task<List<GroupInstanceDetails>> GetGroupInstancesAsync(string groupId);
    Task<CloseInstanceResult> CloseGroupInstanceAsync(string worldId, string instanceId);
    Task<CloseInstanceResult> CloseGroupInstanceGuardedAsync(string worldId, string instanceId, Func<bool> canClose)
        => canClose() ? CloseGroupInstanceAsync(worldId, instanceId) : Task.FromResult(CloseInstanceResult.Failed);
    string? GetAuthCookie();
    string? GetTwoFactorCookie();
    void Logout();
}

/// <summary>
/// Outcome of a close-instance request. Distinguishes a real close from the "already
/// closed" 403 VRChat returns when a soft-closed instance is re-closed, and from a
/// genuine failure (auth / rate limit / not found / server error).
/// </summary>
public enum CloseInstanceResult
{
    /// <summary>We closed the instance.</summary>
    Closed,
    /// <summary>The instance was already closed (by us, a group member, or another tool). No-op.</summary>
    AlreadyClosed,
    /// <summary>The close attempt failed for an unrelated reason.</summary>
    Failed
}

public class InstanceCreateResult
{
    public string? Location { get; set; }
    public string? WorldId { get; set; }
    public string? InstanceId { get; set; }
    public string? ShortName { get; set; }
    public string? SecureName { get; set; }
    public string? DisplayName { get; set; }
}

public class GroupInstanceDetails
{
    public string? FullLocation { get; set; }
    public bool HasUserCount { get; set; } = true;
    public string InstanceId { get; set; } = string.Empty;
    public string WorldId { get; set; } = string.Empty;
    public string WorldName { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public bool AgeGated { get; set; }
    public int UserCount { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string? AccessType { get; set; }
    public bool QueueEnabled { get; set; }
}

public class GroupInfo
{
    public bool HasMemberCount { get; set; } = true;
    public bool HasOnlineCount { get; set; } = true;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ShortCode { get; set; }
    public string? Description { get; set; }
    public int MemberCount { get; set; }
    public int OnlineCount { get; set; }
    public string? IconUrl { get; set; }
    public string? BannerUrl { get; set; }
    public string? Privacy { get; set; }
    public string? OwnerId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public List<string> Links { get; set; } = new();
    public List<string> Rules { get; set; } = new();
    public List<string> GalleryImageUrls { get; set; } = new();
}

public class GroupPostResult
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Text { get; set; }
    public string? Visibility { get; set; }
    public string? ImageId { get; set; }
}

public class GroupPost
{
    public string Id { get; set; } = string.Empty;
    public string GroupId { get; set; } = string.Empty;
    public string AuthorId { get; set; } = string.Empty;
    public string? EditorId { get; set; }
    public string Visibility { get; set; } = "public";
    public List<string> RoleIds { get; set; } = new();
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string? ImageId { get; set; }
    public string? ImageUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public partial class VRChatApiService : IVRChatApiService, IDisposable
{
    private const string BaseUrl = "https://api.vrchat.cloud/api/1";
    private const string ApiKey = "JlE5Jldo5Jibnk5O5hTx6XVqsJu4WJ26";
    private const int RateLimitDelayMs = 100;

    private readonly HttpClient _httpClient;
    private readonly CookieContainer _cookieContainer;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };
    private string? _authToken;
    private string? _twoFactorToken;
    internal readonly RequestSchedule Schedule = new(RateLimitDelayMs);

    private bool _isLoggedIn;
    public DateTimeOffset? AuthenticatedAt { get; private set; }
    public bool IsLoggedIn
    {
        get => _isLoggedIn;
        private set
        {
            _isLoggedIn = value;
            AuthenticatedAt = value ? DateTimeOffset.UtcNow : null;
            Interlocked.Increment(ref _publicationSession);
        }
    }
    public string? CurrentUserId { get; private set; }
    public string? CurrentUserDisplayName { get; private set; }
    public string? CurrentUserProfilePicUrl { get; private set; }
    private string? _currentGroupId;
    public string? CurrentGroupId { get => _currentGroupId; set { if (_currentGroupId != value) { _currentGroupId = value; Interlocked.Increment(ref _publicationSession); } } }

    public VRChatApiService()
    {
        _cookieContainer = new CookieContainer();
        var handler = new HttpClientHandler
        {
            CookieContainer = _cookieContainer,
            UseCookies = true,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

        _httpClient = new HttpClient(new ResponseObserver(Schedule, handler))
        {
            BaseAddress = new Uri(BaseUrl + "/")
        };

        // VRChat requires a proper User-Agent
        _httpClient.DefaultRequestHeaders.Add("User-Agent", $"VRCGT/{App.Version} (https://github.com/RE-LITY/VRCGT)");
        _httpClient.DefaultRequestHeaders.Add("Accept", "application/json");
    }

    /// <summary>Transport injection for deterministic, network-free verification.</summary>
    public VRChatApiService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _cookieContainer = new CookieContainer();
    }

    private readonly GroupInviteLedger _groupInviteLedger = new();
    private readonly SemaphoreSlim _groupInviteDispatchGate = new(1, 1);
    private long _groupInviteRetryAfterTicks;
    private void ObserveInviteThrottle(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests) return;
        var until = response.Headers.RetryAfter?.Date ??
            DateTimeOffset.UtcNow + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
        if (until <= DateTimeOffset.UtcNow) until = DateTimeOffset.UtcNow.AddMinutes(1);
        long prior;
        do
        {
            prior = Interlocked.Read(ref _groupInviteRetryAfterTicks);
            if (prior >= until.UtcTicks) return;
        } while (Interlocked.CompareExchange(ref _groupInviteRetryAfterTicks, until.UtcTicks, prior) != prior);
    }
    private async Task WaitForInviteThrottleAsync(CancellationToken token)
    {
        for (var wait = GroupInviteRetryAfterUtc - DateTimeOffset.UtcNow; wait > TimeSpan.Zero; wait = GroupInviteRetryAfterUtc - DateTimeOffset.UtcNow)
            await Task.Delay(wait, token);
    }
    public DateTimeOffset GroupInviteRetryAfterUtc => new(Interlocked.Read(ref _groupInviteRetryAfterTicks), TimeSpan.Zero);

    public VRChatApiService(HttpClient httpClient, GroupInviteLedger ledger) : this(httpClient)
    {
        _groupInviteLedger = ledger;
    }

    public VRChatApiService(GroupInviteLedger ledger) : this() { _groupInviteLedger = ledger; }
    public void Dispose() { Logout(); _httpClient.Dispose(); }
    public Task<bool> CanSendGroupInvitesAsync(string groupId, CancellationToken token) =>
        RetainsInvitePermissionAsync(groupId, CurrentUserId, InvitationSession, token);

    private async Task RateLimitAsync(CancellationToken token = default)
    {
        var session = InvitationSession;
        await Schedule.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (session != InvitationSession)
            throw new OperationCanceledException("Session changed while waiting for API access.");
    }

    private async Task<HttpResponseMessage> SendJsonAsync(HttpMethod method, string url, object? payload)
    {
        await RateLimitAsync();
        var request = new HttpRequestMessage(method, url);
        if (payload != null)
        {
            var json = JsonConvert.SerializeObject(payload);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return await _httpClient.SendAsync(request);
    }

    private void LogHttp(string tag, string url, HttpResponseMessage response, string content, string? extra = null)
    {
        if (tag is "GROUP" or "GROUP-INSTANCES" or "GROUP-REQUESTS")
        {
            LoggingService.Debug(tag, $"HTTP {(int)response.StatusCode}");
            return;
        }
        var safeUrl = SanitizeUrl(url);
        var status = $"{(int)response.StatusCode} {response.StatusCode}";
        var prefix = extra == null
            ? $"HTTP {response.RequestMessage?.Method} {safeUrl} {status}"
            : $"HTTP {response.RequestMessage?.Method} {safeUrl} {status} ({extra})";

        LoggingService.Debug(tag, prefix);

    }

    private static string SanitizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        return url.Replace(ApiKey, "***");
    }

    private static string GetMimeType(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "application/octet-stream"
        };
    }

    public async Task<LoginResult> LoginAsync(string username, string password)
    {
        // An explicit login must never authenticate via a previous or partial session.
        Logout();
        try
        {
            await RateLimitAsync();

            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
            Console.WriteLine("[API] Credentials encoded");
            
            var request = new HttpRequestMessage(HttpMethod.Get, $"auth/user?apiKey={ApiKey}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
            Console.WriteLine("[API] Requesting user authentication");

            var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            Console.WriteLine($"[API] Response status: {response.StatusCode}");

            if (!response.IsSuccessStatusCode)
            {
                var errorObj = JsonConvert.DeserializeObject<JObject>(content);
                return new LoginResult
                {
                    Success = false,
                    Message = errorObj?["error"]?["message"]?.ToString() ?? "Login failed"
                };
            }

            var data = JsonConvert.DeserializeObject<JObject>(content);

            // Check for 2FA requirement
            if (data?["requiresTwoFactorAuth"] != null)
            {
                var types = data["requiresTwoFactorAuth"]!.ToObject<List<string>>() ?? new List<string>();
                Console.WriteLine($"[API] 2FA required, types: {string.Join(", ", types)}");
                return new LoginResult
                {
                    Success = false,
                    Requires2FA = true,
                    TwoFactorTypes = types,
                    Message = "2FA required"
                };
            }

            // Login successful
            if (!ApprovalPublisher.Id(data?["id"]?.ToString() ?? "", "usr"))
            {
                Logout();
                return new LoginResult { Message = "Could not verify the signed-in account." };
            }
            CurrentUserId = data!["id"]!.ToString();
            CurrentUserDisplayName = data?["displayName"]?.ToString();
            // Prefer userIcon over avatar thumbnail
            CurrentUserProfilePicUrl = data?["userIcon"]?.ToString();
            if (string.IsNullOrEmpty(CurrentUserProfilePicUrl))
            {
                CurrentUserProfilePicUrl = data?["currentAvatarThumbnailImageUrl"]?.ToString()
                    ?? data?["currentAvatarImageUrl"]?.ToString();
            }
            IsLoggedIn = true;
            Console.WriteLine($"[API] Login successful! User: {CurrentUserDisplayName} ({CurrentUserId})");

            // Store auth cookie
            var cookies = _cookieContainer.GetCookies(new Uri(BaseUrl));
            foreach (Cookie cookie in cookies)
            {
                if (cookie.Name == "auth")
                {
                    _authToken = cookie.Value;
                    Console.WriteLine("[API] Auth cookie stored");
                    break;
                }
            }

            return new LoginResult
            {
                Success = true,
                UserId = CurrentUserId,
                DisplayName = CurrentUserDisplayName,
                Message = "Login successful"
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[API] Login exception: {ex}");
            return new LoginResult
            {
                Success = false,
                Message = $"Connection error: {ex.Message}"
            };
        }
    }

    public async Task<LoginResult> Verify2FAAsync(string code, string authType)
    {
        try
        {
            var endpoint = TwoFactorMethods.Normalize(authType) switch
            {
                "totp" => "auth/twofactorauth/totp/verify",
                "otp" => "auth/twofactorauth/otp/verify",
                "emailotp" => "auth/twofactorauth/emailotp/verify",
                _ => null
            };
            if (endpoint == null) return new LoginResult { Message = "Unsupported two-factor authentication method." };
            await RateLimitAsync();

            var payload = JsonConvert.SerializeObject(new { code });
            var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}?apiKey={ApiKey}")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();

            System.Diagnostics.Debug.WriteLine($"[2FA] Status: {response.StatusCode}");

            if (!response.IsSuccessStatusCode)
            {
                return new LoginResult
                {
                    Success = false,
                    Message = "Invalid 2FA code"
                };
            }

            var data = JsonConvert.DeserializeObject<JObject>(content);
            if (data?["verified"]?.Value<bool>() == true)
            {
                // Now get user info
                await RateLimitAsync();
                var userResponse = await _httpClient.GetAsync($"auth/user?apiKey={ApiKey}");
                var userContent = await userResponse.Content.ReadAsStringAsync();
                var userData = JsonConvert.DeserializeObject<JObject>(userContent);

                if (!userResponse.IsSuccessStatusCode || !ApprovalPublisher.Id(userData?["id"]?.ToString() ?? "", "usr"))
                {
                    Logout();
                    return new LoginResult { Message = "Could not verify the signed-in account." };
                }
                CurrentUserId = userData!["id"]!.ToString();
                CurrentUserDisplayName = userData?["displayName"]?.ToString();
                // Prefer userIcon over avatar thumbnail
                CurrentUserProfilePicUrl = userData?["userIcon"]?.ToString();
                if (string.IsNullOrEmpty(CurrentUserProfilePicUrl))
                {
                    CurrentUserProfilePicUrl = userData?["currentAvatarThumbnailImageUrl"]?.ToString()
                        ?? userData?["currentAvatarImageUrl"]?.ToString();
                }
                IsLoggedIn = true;

                return new LoginResult
                {
                    Success = true,
                    UserId = CurrentUserId,
                    DisplayName = CurrentUserDisplayName,
                    Message = "2FA verified"
                };
            }

            return new LoginResult
            {
                Success = false,
                Message = "Verification failed"
            };
        }
        catch (Exception ex)
        {
            return new LoginResult
            {
                Success = false,
                Message = $"Error: {ex.Message}"
            };
        }
    }

    public async Task<List<GroupMember>> GetGroupMembersAsync(string groupId, Action<int, int>? progressCallback = null, bool requireComplete = false)
    {
        var members = new List<GroupMember>();
        int offset = 0;
        const int limit = 100;
        int total = 0;
        int transientFailures = 0;
        bool complete = false;
        var snapshotAccountId = CurrentUserId;
        var snapshotSession = InvitationSession;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failure = "Interrupted";

        try
        {
            while (true)
            {
                await RateLimitAsync();

                var url = $"groups/{groupId}/members?apiKey={ApiKey}&n={limit}&offset={offset}";
                if (snapshotSession != InvitationSession || snapshotAccountId != CurrentUserId) break;
                using var response = await _httpClient.GetAsync(url);
                failure = response.IsSuccessStatusCode ? "Invalid roster" : $"HTTP {(int)response.StatusCode}";

                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    ObserveBadgeThrottle(response);
                    var retry = response.Headers.RetryAfter;
                    var seconds = (retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow))?.TotalSeconds ?? 30;
                    if (++transientFailures >= 3 || seconds > 120) break;
                    var delaySeconds = Math.Max(1, (int)Math.Ceiling(seconds));
                    Console.WriteLine($"[MEMBERS] Rate limited. Waiting {delaySeconds}s before retry...");
                    await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
                    continue; // retry same offset
                }

                if ((int)response.StatusCode >= 500)
                {
                    transientFailures++;
                    Console.WriteLine($"[MEMBERS] Server error {response.StatusCode} at offset {offset} (attempt {transientFailures}/3)");
                    if (transientFailures >= 3)
                    {
                        Console.WriteLine("[MEMBERS] Too many server errors, stopping member fetch.");
                        break;
                    }
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    continue; // retry same offset
                }

                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[MEMBERS] Error: {response.StatusCode} at offset {offset}");
                    break;
                }

                var content = await response.Content.ReadAsStringAsync();
                var data = JsonConvert.DeserializeObject<List<JObject>>(content);

                if (data == null) throw new InvalidDataException("Invalid member list");
                if (data.Count == 0) { complete = true; break; }

                foreach (var memberData in data)
                {
                    var member = new GroupMember
                    {
                        UserId = memberData["userId"]?.ToString() ?? "",
                        DisplayName = memberData["user"]?["displayName"]?.ToString() ?? "Unknown",
                        JoinedAt = memberData["joinedAt"]?.ToString(),
                        RoleIds = memberData["roleIds"]?.ToObject<List<string>>() ?? new List<string>()
                    };
                    if (!ApprovalPublisher.Id(member.UserId, "usr") || !seen.Add(member.UserId) ||
                        (memberData["groupId"]?.ToString() is { Length: > 0 } returned && returned != groupId))
                        throw new InvalidDataException("Invalid or duplicate membership");
                    members.Add(member);
                }

                total = members.Count;
                progressCallback?.Invoke(total, -1); // -1 means unknown total
                Console.WriteLine($"[MEMBERS] Fetched {data.Count} members (total so far: {total})");

                if (data.Count < limit) { complete = true; break; }

                offset += limit;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MEMBERS] Exception: {ex.Message}");
        }

        if (CurrentUserId != snapshotAccountId || snapshotSession != InvitationSession)
        {
            if (requireComplete) throw new InvalidOperationException("Account changed during refresh.");
            return [];
        }
        if (complete) await _groupInviteLedger.SaveMembershipAsync(new(groupId, seen, DateTime.UtcNow, true, snapshotAccountId));
        else await _groupInviteLedger.MarkIncompleteAsync(groupId, failure, seen);
        if (requireComplete && !complete)
            throw new InvalidOperationException("The member refresh was interrupted. Saved members are still available.");
        return members;
    }

    public async Task<List<GroupBanEntry>> GetGroupBansAsync(string groupId, Action<int, int>? progressCallback = null)
    {
        var bans = new List<GroupBanEntry>();
        int offset = 0;
        const int limit = 100;

        try
        {
            while (true)
            {
                await RateLimitAsync();

                var response = await _httpClient.GetAsync($"groups/{groupId}/bans?apiKey={ApiKey}&n={limit}&offset={offset}");

                if (!response.IsSuccessStatusCode)
                {
                    response.EnsureSuccessStatusCode();
                }

                var content = await response.Content.ReadAsStringAsync();
                var data = JsonConvert.DeserializeObject<List<JObject>>(content);

                if (data == null) throw new Newtonsoft.Json.JsonException("Missing ban list.");
                if (data.Count == 0) break;
                foreach (var banData in data)
                {
                    if (!ApprovalPublisher.Id((string?)banData["userId"] ?? "", "usr") ||
                        ((string?)banData["groupId"] is string group && group != groupId))
                        throw new Newtonsoft.Json.JsonException("Invalid ban row.");
                    // Determine if it's an instance ban by checking for instanceId
                    var isInstanceBan = banData["instanceId"] != null && !string.IsNullOrEmpty(banData["instanceId"]?.ToString());
                    
                    // Check if user was a member by looking at the membershipStatus field
                    // If membershipStatus exists and isn't "notMember", they were a member
                    var membershipStatus = banData["membershipStatus"]?.ToString();
                    var wasMember = !string.IsNullOrEmpty(membershipStatus) && membershipStatus != "notMember";
                    
                    var ban = new GroupBanEntry
                    {
                        UserId = banData["userId"]?.ToString() ?? string.Empty,
                        DisplayName = banData["user"]?["displayName"]?.ToString() ?? "Unknown",
                        Reason = banData["reason"]?.ToString() ?? string.Empty,
                        BannedAt = banData["createdAt"]?.ToString(),
                        ExpiresAt = banData["expiresAt"]?.ToString(),
                        IsInstanceBan = isInstanceBan,
                        WasMember = wasMember
                    };
                    bans.Add(ban);
                }

                progressCallback?.Invoke(bans.Count, -1);

                if (data.Count < limit)
                {
                    break;
                }

                offset += limit;
            }
        }
        catch (Exception ex)
        {
            LoggingService.Warn("BANS", ex.GetType().Name);
            throw;
        }

        return bans;
    }

    public async Task<GroupInfo?> GetGroupAsync(string groupId, bool requireSuccess = false)
    {
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}?apiKey={ApiKey}";
            using var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP", url, response, content);
            if (requireSuccess) response.EnsureSuccessStatusCode();
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = JsonConvert.DeserializeObject<JObject>(content);
            if (json == null)
            {
                return null;
            }

            if (requireSuccess && json["id"]?.ToString() != groupId) return null;
            var links = new List<string>();
            if (json["links"] is JArray linkArr)
            {
                foreach (var l in linkArr)
                {
                    if (l.Type == JTokenType.String)
                        links.Add(l.ToString());
                    else if (l.Type == JTokenType.Object)
                    {
                        var linkUrl = l["url"]?.ToString() ?? l["linkUrl"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(linkUrl)) links.Add(linkUrl);
                    }
                }
            }

            var rules = new List<string>();
            if (json["rules"] is JArray ruleArr)
            {
                foreach (var r in ruleArr)
                {
                    if (r.Type == JTokenType.String)
                        rules.Add(r.ToString());
                    else if (r.Type == JTokenType.Object)
                    {
                        var text = r["text"]?.ToString() ?? r["description"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(text)) rules.Add(text);
                    }
                }
            }

            var gallery = new List<string>();
            if (json["gallery"] is JArray galArr)
            {
                foreach (var g in galArr)
                {
                    if (g.Type == JTokenType.String)
                        gallery.Add(g.ToString());
                    else if (g.Type == JTokenType.Object)
                    {
                        var img = g["imageUrl"]?.ToString() ?? g["url"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(img)) gallery.Add(img);
                    }
                }
            }

            return new GroupInfo
            {
                Id = json["id"]?.ToString() ?? groupId,
                Name = json["name"]?.ToString() ?? string.Empty,
                ShortCode = json["shortCode"]?.ToString(),
                Description = json["description"]?.ToString(),
                HasMemberCount = json["memberCount"]?.Value<int?>() >= 0,
                HasOnlineCount = json["onlineMemberCount"]?.Value<int?>() >= 0,
                MemberCount = json["memberCount"]?.Value<int?>() ?? 0,
                OnlineCount = json["onlineMemberCount"]?.Value<int?>() ?? 0,
                IconUrl = json["iconUrl"]?.ToString(),
                BannerUrl = json["bannerUrl"]?.ToString(),
                Privacy = json["privacy"]?.ToString(),
                OwnerId = json["ownerId"]?.ToString(),
                CreatedAt = json["createdAt"]?.Value<DateTime?>(),
                Links = links,
                Rules = rules,
                GalleryImageUrls = gallery
            };
        }
        catch (Exception ex)
        {
            if (requireSuccess) throw;
            Console.WriteLine($"[GROUP] Exception: {ex.Message}");
            return null;
        }
    }

    public async Task<List<GroupInfo>> GetMyManageableGroupsAsync()
    {
        var manageableGroups = new List<GroupInfo>();
        var processedGroupIds = new HashSet<string>(); // Track processed groups to avoid duplicates
        
        try
        {
            // Get the current user's ID
            await RateLimitAsync();
            var userResponse = await _httpClient.GetAsync($"auth/user?apiKey={ApiKey}");
            
            if (!userResponse.IsSuccessStatusCode)
            {
                LoggingService.Debug("API", $"Failed to get user info: {userResponse.StatusCode}");
                return manageableGroups;
            }

            var userContent = await userResponse.Content.ReadAsStringAsync();
            var userData = JsonConvert.DeserializeObject<JObject>(userContent);
            
            if (userData == null)
            {
                return manageableGroups;
            }

            var userId = userData["id"]?.ToString();
            if (string.IsNullOrEmpty(userId))
            {
                return manageableGroups;
            }

            // Fetch user's groups - basic list includes ownerId
            int offset = 0;
            const int limit = 100;
            
            while (true)
            {
                await RateLimitAsync();
                var groupsResponse = await _httpClient.GetAsync($"users/{userId}/groups?apiKey={ApiKey}&n={limit}&offset={offset}");
                
                if (!groupsResponse.IsSuccessStatusCode)
                {
                    LoggingService.Debug("API", $"Failed to get user groups: {groupsResponse.StatusCode}");
                    break;
                }

                var groupsContent = await groupsResponse.Content.ReadAsStringAsync();
                var groupsData = JsonConvert.DeserializeObject<List<JObject>>(groupsContent);
                
                if (groupsData == null || groupsData.Count == 0)
                {
                    break;
                }
                
                // Process groups - check ownership directly from this response
                foreach (var groupData in groupsData)
                {
                    try
                    {
                        // In users/{userId}/groups response:
                        // - "id" is the membership ID (gmem_*)
                        // - "groupId" is the actual group ID (grp_*)
                        var membershipId = groupData["id"]?.ToString();
                        var groupId = groupData["groupId"]?.ToString(); // This is the actual group ID
                        var groupName = groupData["name"]?.ToString();
                        var ownerId = groupData["ownerId"]?.ToString();
                        
                        // Skip if we've already processed this group or missing group ID
                        if (string.IsNullOrEmpty(groupId) || processedGroupIds.Contains(groupId))
                        {
                            continue;
                        }
                        
                        // Only add groups where user is the owner
                        if (ownerId == userId)
                        {
                            processedGroupIds.Add(groupId); // Mark as processed
                            LoggingService.Info("API", $"✓ {groupName}: User is OWNER");
                            
                            // Parse group info
                            var links = new List<string>();
                            if (groupData["links"] is JArray linkArr)
                            {
                                foreach (var l in linkArr)
                                {
                                    if (l.Type == JTokenType.String)
                                        links.Add(l.ToString());
                                    else if (l.Type == JTokenType.Object)
                                    {
                                        var linkUrl = l["url"]?.ToString() ?? l["linkUrl"]?.ToString();
                                        if (!string.IsNullOrWhiteSpace(linkUrl)) links.Add(linkUrl);
                                    }
                                }
                            }

                            var rules = new List<string>();
                            if (groupData["rules"] is JArray ruleArr)
                            {
                                foreach (var r in ruleArr)
                                {
                                    if (r.Type == JTokenType.String)
                                        rules.Add(r.ToString());
                                    else if (r.Type == JTokenType.Object)
                                    {
                                        var text = r["text"]?.ToString() ?? r["description"]?.ToString();
                                        if (!string.IsNullOrWhiteSpace(text)) rules.Add(text);
                                    }
                                }
                            }

                            var gallery = new List<string>();
                            if (groupData["gallery"] is JArray galArr)
                            {
                                foreach (var g in galArr)
                                {
                                    if (g.Type == JTokenType.String)
                                        gallery.Add(g.ToString());
                                    else if (g.Type == JTokenType.Object)
                                    {
                                        var img = g["imageUrl"]?.ToString() ?? g["url"]?.ToString();
                                        if (!string.IsNullOrWhiteSpace(img)) gallery.Add(img);
                                    }
                                }
                            }

                            var groupInfo = new GroupInfo
                            {
                                Id = groupId, // Use groupId, not membershipId
                                Name = groupData["name"]?.ToString() ?? string.Empty,
                                ShortCode = groupData["shortCode"]?.ToString(),
                                Description = groupData["description"]?.ToString(),
                                MemberCount = groupData["memberCount"]?.Value<int?>() ?? 0,
                                OnlineCount = groupData["onlineMemberCount"]?.Value<int?>() ?? 0,
                                IconUrl = groupData["iconUrl"]?.ToString(),
                                BannerUrl = groupData["bannerUrl"]?.ToString(),
                                Privacy = groupData["privacy"]?.ToString(),
                                OwnerId = groupData["ownerId"]?.ToString(),
                                CreatedAt = groupData["createdAt"]?.Value<DateTime?>(),
                                Links = links,
                                Rules = rules,
                                GalleryImageUrls = gallery
                            };

                            manageableGroups.Add(groupInfo);
                        }
                    }
                    catch (Exception ex)
                    {
                        LoggingService.Error("API", $"Error processing group: {ex.Message}");
                    }
                }

                if (groupsData.Count < limit)
                {
                    break;
                }

                offset += limit;
            }

            LoggingService.Info("API", $"Found {manageableGroups.Count} manageable groups");
        }
        catch (Exception ex)
        {
            LoggingService.Error("API", $"Exception in GetMyManageableGroupsAsync: {ex.Message}");
        }

        return manageableGroups;
    }

    /// <summary>Moderation identity lookup: only a 404 means not found; all other failures remain errors.</summary>
    public async Task<UserDetails?> LookupUserByIdAsync(string userId)
    {
        if (ModerationUserSearch.UserId(userId) != userId) throw new ArgumentException("Expected exact usr_<UUID>");
        await RateLimitAsync();
        using var response = await _httpClient.GetAsync($"users/{userId}?apiKey={ApiKey}");
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var data = JsonConvert.DeserializeObject<JObject>(await response.Content.ReadAsStringAsync()) ?? throw new InvalidDataException("Invalid user response");
        if (!string.Equals(data["id"]?.ToString(), userId, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unexpected user identity");
        return new() { UserId = userId, DisplayName = data["displayName"]?.ToString() ?? userId, ProfilePicUrl = data["userIcon"]?.ToString() ?? data["currentAvatarThumbnailImageUrl"]?.ToString(), Bio = data["bio"]?.ToString(), Tags = data["tags"]?.ToObject<List<string>>() ?? new() };
    }

    public async Task<UserDetails?> GetUserAsync(string userId)
    {
        try
        {
            Console.WriteLine($"[API] GetUserAsync called for: {userId}");
            await RateLimitAsync();

            Console.WriteLine($"[API] Making request: users/{userId}");
            var response = await _httpClient.GetAsync($"users/{userId}?apiKey={ApiKey}");
            if (response.StatusCode == HttpStatusCode.TooManyRequests) { ObserveBadgeThrottle(response); return null; }
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[API] GetUserAsync failed: {response.StatusCode}");
                var errorContent = await response.Content.ReadAsStringAsync();
                return null;
            }

            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[API] Response length: {content.Length} chars");
            var data = JsonConvert.DeserializeObject<JObject>(content);

            if (data == null)
            {
                Console.WriteLine("[API] Failed to parse user data");
                return null;
            }

            Console.WriteLine($"[API] Parsed user: {data["displayName"]}");

            var badges = data["badges"]?.ToObject<List<JObject>>() ?? new List<JObject>();
            var badgeNames = badges.Select(b => b["badgeId"]?.ToString() ?? "").ToList();
            var tags = data["tags"]?.ToObject<List<string>>() ?? new List<string>();
            
            // Check for 18+ age verification
            // VRChat uses: ageVerificationStatus = "18+" and ageVerified = true
            var ageVerificationStatus = data["ageVerificationStatus"]?.ToString();
            var ageVerified = data["ageVerified"]?.Value<bool>() ?? false;
            
            bool isAgeVerified18Plus = 
                (ageVerificationStatus == "18+" && ageVerified) ||
                badgeNames.Any(b => b.Contains("age_verification", StringComparison.OrdinalIgnoreCase)) ||
                tags.Any(t => t.Contains("age_verified", StringComparison.OrdinalIgnoreCase));
            

            // Get profile picture - prefer userIcon, fallback to avatar thumbnail
            var profilePicUrl = data["userIcon"]?.ToString();
            if (string.IsNullOrEmpty(profilePicUrl))
            {
                profilePicUrl = data["currentAvatarThumbnailImageUrl"]?.ToString();
            }

            // New-user detection signals: friendCount (reliable) + account creation date (best-effort).
            int friendCount = -1;
            var fcNode = data["friendCount"];
            if (fcNode != null && fcNode.Type == JTokenType.Integer)
                friendCount = fcNode.Value<int>();

            DateTime? createdUtc = null;
            foreach (var field in new[] { "createdDate", "createdAt", "accountCreatedDate", "created" })
            {
                var raw = data[field]?.ToString();
                if (!string.IsNullOrEmpty(raw) && DateTime.TryParse(raw, out var dt))
                {
                    createdUtc = dt.ToUniversalTime();
                    break;
                }
            }

            return new UserDetails
            {
                UserId = data["id"]?.ToString() ?? userId,
                DisplayName = data["displayName"]?.ToString() ?? "Unknown",
                Bio = data["bio"]?.ToString(),
                ProfilePicUrl = profilePicUrl,
                Badges = badgeNames,
                Tags = tags,
                VerificationEvidence = data["id"]?.ToString() != userId ? null :
                    isAgeVerified18Plus ? true :
                    data["ageVerified"]?.Type == JTokenType.Boolean && !ageVerified &&
                    ageVerificationStatus is "unverified" or "not_verified" ? false : null,
                IsAgeVerified = isAgeVerified18Plus,
                FriendCount = friendCount,
                CreatedUtc = createdUtc
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[USER-API] Exception: {ex.Message}");
            return null;
        }
    }

    public async Task<List<UserSearchResult>> SearchUsersAsync(string query)
    {
        var results = new List<UserSearchResult>();
        try
        {
            await RateLimitAsync();
            
            var encodedQuery = Uri.EscapeDataString(query);
            var response = await _httpClient.GetAsync($"users?apiKey={ApiKey}&search={encodedQuery}&n=25");
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[SEARCH] Error: {response.StatusCode}");
                return results;
            }

            var content = await response.Content.ReadAsStringAsync();
            var users = JsonConvert.DeserializeObject<List<JObject>>(content) ?? new List<JObject>();

            foreach (var user in users)
            {
                // Prefer userIcon over avatar thumbnail
                var profilePic = user["userIcon"]?.ToString();
                if (string.IsNullOrEmpty(profilePic))
                {
                    profilePic = user["currentAvatarThumbnailImageUrl"]?.ToString();
                }
                
                results.Add(new UserSearchResult
                {
                    UserId = user["id"]?.ToString() ?? "",
                    DisplayName = user["displayName"]?.ToString() ?? "Unknown",
                    ProfilePicUrl = profilePic,
                    StatusDescription = user["statusDescription"]?.ToString()
                });
            }
            
            Console.WriteLine($"[SEARCH] Found {results.Count} users for query: {query}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SEARCH] Exception: {ex.Message}");
        }
        return results;
    }

    public async Task<GroupMemberApiResult?> GetGroupMemberAsync(string groupId, string userId)
    {
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}/members/{userId}?apiKey={ApiKey}";
            var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP_MEMBER", url, response, content);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var data = JsonConvert.DeserializeObject<JObject>(content);

            if (data == null) return null;

            var verifiedMember = data["userId"]?.ToString() == userId && data["groupId"]?.ToString() == groupId &&
                data["membershipStatus"]?.ToString() == "member";
            return new GroupMemberApiResult
            {
                UserId = data["userId"]?.ToString() ?? userId,
                IsVerifiedMember = verifiedMember,
                HasVerifiedRoles = verifiedMember && data["roleIds"] is JArray,
                DisplayName = data["user"]?["displayName"]?.ToString() ?? "Unknown",
                JoinedAt = data["joinedAt"]?.ToString(),
                RoleIds = data["roleIds"]?.ToObject<List<string>>() ?? new List<string>(),
                IsRepresenting = data["isRepresenting"]?.Value<bool>() ?? false
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP_MEMBER] Exception: {ex.Message}");
            return null;
        }
    }

    public Task<bool> SendGroupInviteAsync(string groupId, string userId) => SendGroupInviteGuardedAsync(groupId, userId, () => true);

    public long InvitationSession => Interlocked.Read(ref _publicationSession);
    public Task<bool> SendBulkManualInviteAsync(string groupId, string userId, Func<bool> canSend, CancellationToken token) => SendGroupInviteCoreAsync(groupId, userId, canSend, false, token, bulkManual: true);
    public Task<bool> SendGroupInviteGuardedAsync(string groupId, string userId, Func<bool> canSend) => SendGroupInviteCoreAsync(groupId, userId, canSend, false, CancellationToken.None);
    public Task<bool> SendAutomaticGroupInviteAsync(string groupId, string userId, Func<bool> canSend, CancellationToken cancellationToken) => SendGroupInviteCoreAsync(groupId, userId, canSend, true, cancellationToken);
    private async Task<bool> RetainsInvitePermissionAsync(string groupId, string? account, long generation, CancellationToken token)
    {
        if (!ApprovalPublisher.Id(groupId,"grp") || !ApprovalPublisher.Id(account,"usr")) return false;
        bool SameActor() => IsLoggedIn && CurrentUserId == account && InvitationSession == generation;
        try
        {
            await WaitForInviteThrottleAsync(token);
            await RateLimitAsync();
            if (!SameActor()) return false;
            using var response = await _httpClient.GetAsync($"users/{account}/groups/permissions?groupIds={groupId}&apiKey={ApiKey}", token);
            ObserveInviteThrottle(response);
            if (!response.IsSuccessStatusCode) return false;
            var permissions = JObject.Parse(await response.Content.ReadAsStringAsync(token))[groupId] as JArray;
            return SameActor() && permissions != null && permissions.Any(p => p.Type == JTokenType.String &&
                p.Value<string>() is "*" or "group-all" or "group-invites-manage");
        }
        catch { return false; }
    }

    private static async Task<bool> IsRecipientRefusalAsync(HttpResponseMessage response)
    {
        // VRChat also uses 403 for individual recipients. Unknown responses still
        // stop the session. Never retry, override a block, or log raw response text.
        try
        {
            var body = JObject.Parse(await response.Content.ReadAsStringAsync());
            var message = (body["error"]?["message"]?.Value<string>() ?? "")
                .Normalize(NormalizationForm.FormKC).Trim().TrimEnd('.', '!', 'ǃ').Replace('’', '\'');
            return message.Equals("You can't invite that user", StringComparison.OrdinalIgnoreCase)
                || message.Equals("You cannot invite that user", StringComparison.OrdinalIgnoreCase)
                || message.Equals("You can't invite this user", StringComparison.OrdinalIgnoreCase)
                || message.Equals("You cannot invite this user", StringComparison.OrdinalIgnoreCase)
                || message.Equals("User already invited", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private async Task<bool> SendGroupInviteCoreAsync(string groupId, string userId, Func<bool> canSend, bool automatic, CancellationToken cancellationToken, bool bulkManual = false)
    {
        if (string.IsNullOrWhiteSpace(groupId) || string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("Group and recipient are required");
        var actingUserId = CurrentUserId;
        var actingSession = InvitationSession;
        // Claim before pacing/dispatch. Storage failure fails closed without touching the API.
        if (!(automatic ? await _groupInviteLedger.TryClaimAutomaticAsync(groupId, userId) : await _groupInviteLedger.TryClaimAsync(groupId, userId)))
            throw new GroupInviteSuppressedException(await _groupInviteLedger.GetStateAsync(groupId, userId));
        var outcome = GroupInviteState.Unknown;
        var dispatched = false;
        var gateHeld = false;
        var denied = false;
        var rateLimited = false;
        var recipient = ApprovalPublisher.Id(userId, "usr") ? userId : "selected recipient";
        try
        {
            await _groupInviteDispatchGate.WaitAsync(cancellationToken);
            gateHeld = true;
            var backoff = GroupInviteRetryAfterUtc - DateTimeOffset.UtcNow;
            if (backoff > TimeSpan.Zero)
            {
                GroupInvitePresentation.WriteActivity($"Waiting {Math.Ceiling(backoff.TotalSeconds)}s for the VRChat rate limit before inviting {recipient}.");
                await WaitForInviteThrottleAsync(cancellationToken);
            }
            await Schedule.WaitAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"groups/{groupId}/invites?apiKey={ApiKey}")
            {
                Content = new StringContent(JsonConvert.SerializeObject(new { userId }), Encoding.UTF8, "application/json")
            };
            if (cancellationToken.IsCancellationRequested || !canSend() || !IsLoggedIn || InvitationSession != actingSession || CurrentUserId != actingUserId)
            {
                await _groupInviteLedger.CompleteAsync(groupId, userId, GroupInviteState.NotSent);
                throw new GroupInviteSuppressedException(GroupInviteState.NotSent);
            }
            dispatched = true;
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            GroupInvitePresentation.WriteActivity($"Invite for {recipient} returned HTTP {(int)response.StatusCode} ({response.StatusCode}).");
            ObserveInviteThrottle(response);
            rateLimited = (automatic || bulkManual) && response.StatusCode == HttpStatusCode.TooManyRequests;
            denied = response.StatusCode == HttpStatusCode.Unauthorized;
            if (automatic && response.StatusCode == HttpStatusCode.Forbidden && !await IsRecipientRefusalAsync(response))
            {
                denied = !await RetainsInvitePermissionAsync(groupId, actingUserId, actingSession, cancellationToken);
                GroupInvitePresentation.WriteActivity(denied
                    ? "Invitation denied. Could not verify continued group invite permission."
                    : "Invitation denied for this recipient. Group invite permission confirmed. No retry.");
            }
            // 5xx/408 can follow a server-side write: never automatically retry these.
            outcome = response.IsSuccessStatusCode ? GroupInviteState.Sent
                : rateLimited ? GroupInviteState.NotSent
                : response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.TooManyRequests
                    ? GroupInviteState.Failed : GroupInviteState.Unknown;
        }
        catch (GroupInviteSuppressedException) { throw; }
        catch (Exception ex)
        {
            // Only a dispatched timeout/disconnect is uncertain. Cancellation during pacing is proven NotSent.
            outcome = dispatched ? GroupInviteState.Unknown : GroupInviteState.NotSent;
            GroupInvitePresentation.WriteActivity($"Invite for {recipient}: {outcome} ({ex.GetType().Name}).");
        }
        finally { if (gateHeld) _groupInviteDispatchGate.Release(); }
        try { await _groupInviteLedger.CompleteAsync(groupId, userId, outcome); }
        catch (Exception) { throw new GroupInviteSuppressedException(GroupInviteState.InFlight); } // Durable claim remains; never label an accepted/uncertain write as rejected.
        if (rateLimited) throw new GroupInviteSuppressedException(outcome) { RateLimited = true };
        if (automatic && denied) throw new GroupInviteSuppressedException(outcome, accessDenied: true);
        if (outcome == GroupInviteState.Unknown) throw new GroupInviteSuppressedException(outcome);
        if (outcome == GroupInviteState.NotSent) throw new GroupInviteSuppressedException(outcome);
        return outcome == GroupInviteState.Sent;
    }

    public async Task<GroupPostResult?> CreateGroupPostAsync(string groupId, string title, string text, IEnumerable<string>? roleIds = null, string visibility = "public", bool sendNotification = true, string? imageId = null)
    {
        try
        {
            await RateLimitAsync();

            var payload = new Dictionary<string, object?>
            {
                ["title"] = title,
                ["text"] = text,
                ["visibility"] = visibility,
                ["sendNotification"] = sendNotification
            };

            if (roleIds != null && roleIds.Any())
            {
                payload["roleIds"] = roleIds.ToArray();
            }

            if (!string.IsNullOrWhiteSpace(imageId))
            {
                payload["imageId"] = imageId;
            }

            var postUrl = $"groups/{groupId}/posts?apiKey={ApiKey}";
            var response = await SendJsonAsync(HttpMethod.Post, postUrl, payload);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-POST", postUrl, response, content);
            Console.WriteLine($"[GROUP-POST] Status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[GROUP-POST] Request failed (response omitted).");
                return null;
            }

            try
            {
                var json = JsonConvert.DeserializeObject<JObject>(content);
                return new GroupPostResult
                {
                    Id = json?["id"]?.ToString(),
                    Title = json?["title"]?.ToString(),
                    Text = json?["text"]?.ToString(),
                    Visibility = json?["visibility"]?.ToString(),
                    ImageId = json?["imageId"]?.ToString()
                };
            }
            catch (Exception parseEx)
            {
                Console.WriteLine($"[GROUP-POST] Parse error: {parseEx.Message}");
                return new GroupPostResult();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-POST] Exception: {ex.Message}");
            return null;
        }
    }

    public async Task<List<GroupRole>> GetGroupRolesAsync(string groupId)
    {
        var roles = new List<GroupRole>();
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}/roles?apiKey={ApiKey}";
            var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("ROLES", url, response, content);
            if (!response.IsSuccessStatusCode)
            {
                return roles;
            }

            var data = JsonConvert.DeserializeObject<List<JObject>>(content);

            if (data != null)
            {
                foreach (var roleData in data)
                {
                    roles.Add(new GroupRole
                    {
                        RoleId = roleData["id"]?.ToString() ?? "",
                        Name = roleData["name"]?.ToString() ?? "Unknown",
                        Description = roleData["description"]?.ToString(),
                        Permissions = roleData["permissions"]?.ToObject<List<string>>() ?? new List<string>()
                    });
                }
            }
            Console.WriteLine($"[ROLES] Loaded {roles.Count} roles");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ROLES] Exception: {ex.Message}");
        }
        return roles;
    }

    public Task<bool> AssignGroupRoleAsync(string groupId, string userId, string roleId)
        => ChangeIncidentRoleAsync(groupId, userId, roleId, true, () => true);

    public Task<bool> RemoveGroupRoleAsync(string groupId, string userId, string roleId)
        => ChangeIncidentRoleAsync(groupId, userId, roleId, false, () => true);

    public async Task<bool> ChangeIncidentRoleAsync(string groupId, string userId, string roleId, bool assign, Func<bool> canChange)
    {
        try
        {
            var queuedSession = InvitationSession;
            await Schedule.WaitAsync(CancellationToken.None);
            var url = $"groups/{groupId}/members/{userId}/roles/{roleId}?apiKey={ApiKey}";
            using var request = new HttpRequestMessage(assign ? HttpMethod.Put : HttpMethod.Delete, url);
            if (!canChange() || queuedSession != InvitationSession) return false;
            using var response = await _httpClient.SendAsync(request);
            Console.WriteLine($"[GROUP_ROLE] {request.Method} returned HTTP {(int)response.StatusCode}");
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP_ROLE] {ex.GetType().Name}");
            return false;
        }
    }

    public async Task<List<string>> GetGroupMemberRolesAsync(string groupId, string userId)
    {
        try
        {
            var member = await GetGroupMemberAsync(groupId, userId);
            return member?.RoleIds ?? new List<string>();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GET_MEMBER_ROLES] Exception: {ex.Message}");
            return new List<string>();
        }
    }

    public async Task<bool> RemoveGroupMemberRoleAsync(string groupId, string userId, string roleId)
    {
        // Alias to RemoveGroupRoleAsync for clarity in security context
        return await RemoveGroupRoleAsync(groupId, userId, roleId);
    }

    public Task<bool> KickGroupMemberAsync(string groupId, string userId, string? reason = null, string? description = null)
        => KickGroupMemberCoreAsync(groupId, userId, () => true, reason, description);

    public Task<bool> KickGroupMemberGuardedAsync(string groupId, string userId, Func<bool> valid)
        => KickGroupMemberCoreAsync(groupId, userId, valid, null, null);

    private async Task<bool> KickGroupMemberCoreAsync(string groupId, string userId, Func<bool> valid, string? reason, string? description)
    {
        try
        {
            await RateLimitAsync();
            var request = new HttpRequestMessage(HttpMethod.Delete, $"groups/{groupId}/members/{userId}?apiKey={ApiKey}");
            if (!valid()) return false;
            var response = await _httpClient.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) ObserveBadgeThrottle(response);
            
            Console.WriteLine($"[KICK] User: {userId}, Reason: {reason ?? "N/A"}, Status: {response.StatusCode}");
            
            // Log to moderation database if reason provided
            if (response.IsSuccessStatusCode && !string.IsNullOrEmpty(reason))
            {
                try
                {
                    var moderationService = App.Services.GetService(typeof(IModerationService)) as IModerationService;
                    if (moderationService != null)
                    {
                        var moderationRequest = new Models.ModerationActionRequest
                        {
                            ActionType = "kick",
                            TargetUserId = userId,
                            TargetDisplayName = userId, // Will be updated by caller
                            Reason = reason,
                            Description = description,
                            DurationDays = -1
                        };
                        await moderationService.LogModerationActionAsync(groupId, moderationRequest, CurrentUserId ?? "unknown", CurrentUserDisplayName ?? "Unknown");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[KICK] Failed to log moderation action: {ex.Message}");
                }
            }
            
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[KICK] Exception: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> BanGroupMemberAsync(string groupId, string userId, string? reason = null, string? description = null)
    {
        try
        {
            await RateLimitAsync();
            var payload = JsonConvert.SerializeObject(new { userId });
            var request = new HttpRequestMessage(HttpMethod.Post, $"groups/{groupId}/bans?apiKey={ApiKey}")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
            var response = await _httpClient.SendAsync(request);
            
            Console.WriteLine($"[BAN] User: {userId}, Reason: {reason ?? "N/A"}, Status: {response.StatusCode}");
            
            // Log to moderation database if reason provided
            if (response.IsSuccessStatusCode && !string.IsNullOrEmpty(reason))
            {
                try
                {
                    var moderationService = App.Services.GetService(typeof(IModerationService)) as IModerationService;
                    if (moderationService != null)
                    {
                        var moderationRequest = new Models.ModerationActionRequest
                        {
                            ActionType = "ban",
                            TargetUserId = userId,
                            TargetDisplayName = userId, // Will be updated by caller
                            Reason = reason,
                            Description = description,
                            DurationDays = 0, // Permanent by default
                            AllowsAppeal = true
                        };
                        await moderationService.LogModerationActionAsync(groupId, moderationRequest, CurrentUserId ?? "unknown", CurrentUserDisplayName ?? "Unknown");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[BAN] Failed to log moderation action: {ex.Message}");
                }
            }
            
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[BAN] Exception: {ex.Message}");
            return false;
        }
    }

    public async Task<bool> WarnUserAsync(string groupId, string userId, string reason, string? description = null)
    {
        try
        {
            // Warnings are not a VRChat API action, only local logging
            var moderationService = App.Services.GetService(typeof(IModerationService)) as IModerationService;
            if (moderationService != null)
            {
                var moderationRequest = new Models.ModerationActionRequest
                {
                    ActionType = "warning",
                    TargetUserId = userId,
                    TargetDisplayName = userId, // Will be updated by caller
                    Reason = reason,
                    Description = description,
                    DurationDays = -1
                };
                await moderationService.LogModerationActionAsync(groupId, moderationRequest, CurrentUserId ?? "unknown", CurrentUserDisplayName ?? "Unknown");
                LoggingService.Info("API", $"Warning issued to {userId}: {reason}");
                return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WARN] Exception: {ex.Message}");
            return false;
        }
    }

    public Task<bool> UnbanGroupMemberAsync(string groupId, string userId)
        => UnbanGroupMemberCoreAsync(groupId, userId, () => true);

    public Task<bool> UnbanGroupMemberGuardedAsync(string groupId, string userId, Func<bool> valid)
        => UnbanGroupMemberCoreAsync(groupId, userId, valid);

    private async Task<bool> UnbanGroupMemberCoreAsync(string groupId, string userId, Func<bool> valid)
    {
        try
        {
            await RateLimitAsync();
            var request = new HttpRequestMessage(HttpMethod.Delete, $"groups/{groupId}/bans/{userId}?apiKey={ApiKey}");
            if (!valid()) return false;
            var response = await _httpClient.SendAsync(request);
            
            Console.WriteLine($"[UNBAN] User: {userId}, Status: {response.StatusCode}");
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[UNBAN] Exception: {ex.Message}");
            return false;
        }
    }

    private DateTimeOffset _auditRetryAfterUtc;

    public Task<JsonElement?> GetGroupAuditLogsAsync(string groupId, int count = 100, int offset = 0)
        => ReadAuditPageAsync(groupId, count, offset);

    public Task<JsonElement?> GetInstanceCreationsAsync(string groupId)
        => ReadAuditPageAsync(groupId, 100, 0, "group.instance.create");

    public Task<JsonElement?> GetInstanceClosuresAsync(string groupId)
        => ReadAuditPageAsync(groupId, 100, 0, "group.instance.close");

    private async Task<JsonElement?> ReadAuditPageAsync(string groupId, int count, int offset, string? eventFilter = null)
    {
        try
        {
            Console.WriteLine($"[AUDIT-API] ========== FETCHING AUDIT LOGS ==========");
            Console.WriteLine($"[AUDIT-API] Group: {groupId}");
            Console.WriteLine($"[AUDIT-API] Count: {count}, Offset: {offset}");
            if (_auditRetryAfterUtc > DateTimeOffset.UtcNow)
                throw new AuditLogFetchException($"VRChat requested a pause; audit requests resume after {_auditRetryAfterUtc:u}.");
            
            await RateLimitAsync();
            var url = $"groups/{groupId}/auditLogs?apiKey={ApiKey}&n={count}&offset={offset}";
            if (eventFilter != null) url += "&eventTypes=" + eventFilter;
            Console.WriteLine($"[AUDIT-API] Request: groups/{groupId}/auditLogs?n={count}&offset={offset}");
            
            using var response = await _httpClient.GetAsync(url);
            LoggingService.Debug("AUDIT-API", $"HTTP {(int)response.StatusCode}");
            
            if (!response.IsSuccessStatusCode)
            {
                var retry = response.Headers.RetryAfter;
                if (response.StatusCode == HttpStatusCode.TooManyRequests || retry != null)
                {
                    var now = DateTimeOffset.UtcNow;
                    var deadline = retry?.Date ?? now.Add(retry?.Delta ?? TimeSpan.FromSeconds(60));
                    _auditRetryAfterUtc = deadline > now ? deadline : now.AddSeconds(60);
                }
                var reason = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "HTTP 401. VRChat could not verify the session. Sign in again.",
                    HttpStatusCode.Forbidden => "HTTP 403. Check this account's audit log permissions for the selected group.",
                    HttpStatusCode.BadRequest or HttpStatusCode.NotFound => $"HTTP {(int)response.StatusCode}. Check the group ID and this account's access.",
                    HttpStatusCode.TooManyRequests => $"HTTP 429. VRChat rate limited audit requests. Retry after {_auditRetryAfterUtc:u}.",
                    _ => $"VRChat audit request failed (HTTP {(int)response.StatusCode} {response.StatusCode})."
                };
                throw new AuditLogFetchException(reason);
            }
            
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[AUDIT-API] Response length: {content.Length} chars");
            
            var json = System.Text.Json.JsonSerializer.Deserialize<JsonElement>(content);
            if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("results", out var entries)
                || entries.ValueKind != JsonValueKind.Array)
                throw new AuditLogFetchException("VRChat returned an invalid audit response (expected a results array).");
            
            Console.WriteLine($"[AUDIT-API] Results count: {entries.GetArrayLength()}");
            Console.WriteLine($"[AUDIT-API] ========================================");
            
            return json;
        }
        catch (Exception ex)
        {
            LoggingService.Warn("AUDIT-API", ex is AuditLogFetchException ? ex.Message : ex.GetType().Name);
            if (ex is AuditLogFetchException) throw;
            var message = ex switch
            {
                OperationCanceledException => "The VRChat audit request timed out.",
                HttpRequestException => "Could not connect to VRChat to check audit logs.",
                System.Text.Json.JsonException => "VRChat returned unreadable audit data.",
                _ => "The VRChat audit request could not be completed. See the application log for details."
            };
            throw new AuditLogFetchException(message, ex);
        }
    }

    public async Task<string?> UploadImageAsync(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                Console.WriteLine($"[EVENT-API] Image file missing: {filePath}");
                return null;
            }

            var bytes = await File.ReadAllBytesAsync(filePath);
            var mime = GetMimeType(filePath);
            var endpoints = new[] { "images", "image" }; // try both in case VRChat expects singular/plural

            foreach (var endpoint in endpoints)
            {
                try
                {
                    await RateLimitAsync();
                    using var content = new MultipartFormDataContent();
                    var fileContent = new ByteArrayContent(bytes);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue(mime);
                    content.Add(fileContent, "file", Path.GetFileName(filePath));

                    var response = await _httpClient.PostAsync($"{endpoint}?apiKey={ApiKey}", content);
                    var respText = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"[EVENT-API] Upload {endpoint} status: {response.StatusCode}");
                    if (!response.IsSuccessStatusCode)
                    {
                        Console.WriteLine($"[EVENT-API] Upload {endpoint} error: {respText}");
                        continue;
                    }

                    var obj = JsonConvert.DeserializeObject<JObject>(respText);
                    var imageId = obj?["id"]?.ToString() ?? obj?["imageId"]?.ToString() ?? obj?["file"]?["id"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(imageId))
                    {
                        Console.WriteLine($"[EVENT-API] Uploaded imageId: {imageId}");
                        return imageId;
                    }
                }
                catch (Exception inner)
                {
                    Console.WriteLine($"[EVENT-API] Upload endpoint {endpoint} exception: {inner.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EVENT-API] Upload failed: {ex.Message}");
        }

        return null;
    }

    public async Task<GroupCalendarEvent?> CreateGroupEventAsync(string groupId, GroupEventCreateRequest request)
    {
        try
        {
            var url = $"calendar/{groupId}/event?apiKey={ApiKey}";
            var response = await SendJsonAsync(HttpMethod.Post, url, request);
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[EVENT-API] Create status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[EVENT-API] Request failed (response omitted).");
                throw new InvalidOperationException($"VRChat create failed ({response.StatusCode}): {content}");
            }
            return System.Text.Json.JsonSerializer.Deserialize<GroupCalendarEvent>(content, _jsonOptions);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EVENT-API] Create exception: {ex.Message}");
            return null;
        }
    }

    public async Task<bool> DeleteGroupEventAsync(string groupId, string eventId)
    {
        try
        {
            var url = $"calendar/{groupId}/event/{eventId}?apiKey={ApiKey}";
            var response = await SendJsonAsync(HttpMethod.Delete, url, null);
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[EVENT-API] Delete status: {response.StatusCode}");
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Console.WriteLine("[EVENT-API] Delete: event already missing on VRChat.");
                // Try alternate endpoint by event id alone (some APIs allow this form)
                var altUrl = $"calendar/event/{eventId}?apiKey={ApiKey}";
                var altResp = await SendJsonAsync(HttpMethod.Delete, altUrl, null);
                var altContent = await altResp.Content.ReadAsStringAsync();
                Console.WriteLine($"[EVENT-API] Alt delete status: {altResp.StatusCode}");
                if (altResp.StatusCode == HttpStatusCode.NotFound)
                {
                    Console.WriteLine("[EVENT-API] Alt delete also reports missing; treating as deleted.");
                    return true;
                }
                if (!altResp.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[EVENT-API] Request failed (response omitted).");
                    return false;
                }
                return true;
            }
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[EVENT-API] Request failed (response omitted).");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EVENT-API] Delete exception: {ex.Message}");
            return false;
        }
    }

    public async Task<List<GroupPost>> GetGroupPostsAsync(string groupId, int n = 60, int offset = 0, bool publicOnly = false)
    {
        var posts = new List<GroupPost>();
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}/posts?apiKey={ApiKey}&n={n}&offset={offset}&publicOnly={publicOnly.ToString().ToLower()}";
            var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            response.EnsureSuccessStatusCode();
            if (JObject.Parse(content)["posts"] is not JArray postsArray)
                throw new Newtonsoft.Json.JsonException("Missing posts.");
            foreach (var p in postsArray)
            {
                if (string.IsNullOrWhiteSpace((string?)p["id"]) ||
                    ((string?)p["groupId"] is string group && group != groupId))
                    throw new Newtonsoft.Json.JsonException("Invalid post row.");
                var post = new GroupPost
                {
                    Id = p["id"]?.ToString() ?? string.Empty,
                    GroupId = p["groupId"]?.ToString() ?? string.Empty,
                    AuthorId = p["authorId"]?.ToString() ?? string.Empty,
                    EditorId = p["editorId"]?.ToString(),
                    Visibility = p["visibility"]?.ToString() ?? "public",
                    Title = p["title"]?.ToString() ?? string.Empty,
                    Text = p["text"]?.ToString() ?? string.Empty,
                    ImageId = p["imageId"]?.ToString(),
                    ImageUrl = p["imageUrl"]?.ToString()
                };

                if (p["roleId"] is JArray rolesArr)
                {
                    post.RoleIds = rolesArr.Select(r => r.ToString()).ToList();
                }

                if (DateTime.TryParse(p["createdAt"]?.ToString(), out var created))
                {
                    post.CreatedAt = created;
                }
                if (DateTime.TryParse(p["updatedAt"]?.ToString(), out var updated))
                {
                    post.UpdatedAt = updated;
                }

                posts.Add(post);
            }
        }
        catch (Exception ex)
        {
            LoggingService.Warn("GROUP-POSTS",ex.GetType().Name);
            throw;
        }
        return posts;
    }

    public Task<bool> DeleteGroupPostAsync(string groupId, string postId)
        => DeleteGroupPostCoreAsync(groupId, postId, () => true);

    public Task<bool> DeleteGroupPostGuardedAsync(string groupId, string postId, Func<bool> valid)
        => DeleteGroupPostCoreAsync(groupId, postId, valid);

    private async Task<bool> DeleteGroupPostCoreAsync(string groupId, string postId, Func<bool> valid)
    {
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}/posts/{postId}?apiKey={ApiKey}";
            var request = new HttpRequestMessage(HttpMethod.Delete, url);
            if (!valid()) return false;
            var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-POST-DELETE", url, response, content);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-POST-DELETE] Exception: {ex.Message}");
            return false;
        }
    }

    public async Task<GroupPost?> UpdateGroupPostAsync(string groupId, string postId, string title, string text, string visibility = "public", bool sendNotification = false)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["title"] = title,
                ["text"] = text,
                ["visibility"] = visibility,
                ["sendNotification"] = sendNotification
            };

            var updateUrl = $"groups/{groupId}/posts/{postId}?apiKey={ApiKey}";
            var response = await SendJsonAsync(HttpMethod.Put, updateUrl, payload);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-POST-UPDATE", updateUrl, response, content);
            Console.WriteLine($"[GROUP-POST-UPDATE] Status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[GROUP-POST-UPDATE] Request failed (response omitted).");
                return null;
            }

            var json = JObject.Parse(content);
            return new GroupPost
            {
                Id = json["id"]?.ToString() ?? string.Empty,
                GroupId = json["groupId"]?.ToString() ?? string.Empty,
                AuthorId = json["authorId"]?.ToString() ?? string.Empty,
                EditorId = json["editorId"]?.ToString(),
                Visibility = json["visibility"]?.ToString() ?? "public",
                Title = json["title"]?.ToString() ?? string.Empty,
                Text = json["text"]?.ToString() ?? string.Empty,
                ImageId = json["imageId"]?.ToString(),
                ImageUrl = json["imageUrl"]?.ToString(),
                CreatedAt = DateTime.TryParse(json["createdAt"]?.ToString(), out var created) ? created : DateTime.UtcNow,
                UpdatedAt = DateTime.TryParse(json["updatedAt"]?.ToString(), out var updated) ? updated : null
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-POST-UPDATE] Exception: {ex.Message}");
            return null;
        }
    }

    public async Task<List<GroupCalendarEvent>> GetGroupEventsAsync(string groupId)
    {
        var results = new List<GroupCalendarEvent>();
        const int pageSize = 100;
        var offset = 0;
        var date = DateTime.UtcNow.ToString("o");

        try
        {
            while (true)
            {
                var url = $"calendar/{groupId}?apiKey={ApiKey}&n={pageSize}&offset={offset}&date={Uri.EscapeDataString(date)}";
                var response = await SendJsonAsync(HttpMethod.Get, url, null);
                var content = await response.Content.ReadAsStringAsync();
                LogHttp("EVENT-API", url, response, content, $"offset={offset}");
                if (!response.IsSuccessStatusCode)
                {
                    break;
                }

                // VRChat may return either a bare array or a wrapped object with "results" and "hasNext".
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(content);
                    if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        var parsedList = System.Text.Json.JsonSerializer.Deserialize<List<GroupCalendarEvent>>(content, _jsonOptions) ?? new List<GroupCalendarEvent>();
                        results.AddRange(parsedList);
                        if (parsedList.Count < pageSize)
                        {
                            break;
                        }
                        offset += pageSize;
                        continue;
                    }

                    if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        var parsedWrapped = System.Text.Json.JsonSerializer.Deserialize<GroupEventListResponse>(content, _jsonOptions);
                        if (parsedWrapped != null)
                        {
                            results.AddRange(parsedWrapped.Results ?? new List<GroupCalendarEvent>());
                            if (!parsedWrapped.HasNext || (parsedWrapped.Results?.Count ?? 0) < pageSize)
                            {
                                break;
                            }
                            offset += pageSize;
                            continue;
                        }
                    }
                }
                catch (Exception parseEx)
                {
                    Console.WriteLine($"[EVENT-API] Parse error: {parseEx.Message}");
                }

                // Unknown shape
                Console.WriteLine("[EVENT-API] Unexpected list response shape; stopping.");
                break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EVENT-API] List exception: {ex.Message}");
        }

        return results;
    }

    public async Task<WorldInfo?> GetWorldAsync(string worldId)
    {
        try
        {
            await RateLimitAsync();
            var response = await _httpClient.GetAsync($"worlds/{worldId}?apiKey={ApiKey}");
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[WORLD-API] GetWorld status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[WORLD-API] Request failed (response omitted).");
                return null;
            }
            return JsonConvert.DeserializeObject<WorldInfo>(content);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WORLD-API] Exception: {ex.Message}");
            return null;
        }
    }

    public async Task<List<WorldInfo>> SearchWorldsAsync(string query, int n = 20, int offset = 0, string sort = "relevance")
    {
        var results = new List<WorldInfo>();
        try
        {
            await RateLimitAsync();
            var url = $"worlds?apiKey={ApiKey}&n={n}&offset={offset}&sort={sort}&search={Uri.EscapeDataString(query ?? string.Empty)}&tag=system_approved";
            var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[WORLD-API] Search status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[WORLD-API] Request failed (response omitted).");
                return results;
            }
            var parsed = JsonConvert.DeserializeObject<List<WorldInfo>>(content);
            if (parsed != null) results = parsed;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[WORLD-API] Search exception: {ex.Message}");
        }
        return results;
    }

    public async Task<bool> SelfInviteAsync(string worldId, string instanceId, string? shortName = null, string? userId = null)
    {
        try
        {
            await RateLimitAsync();

            // Preserve the raw worldId:instanceId path; keep it unencoded and pass shortName as a query param only.
            var url = $"invite/myself/to/{worldId}:{instanceId}";
            if (!string.IsNullOrWhiteSpace(shortName))
            {
                url += $"?shortName={Uri.EscapeDataString(shortName)}";
            }

            var response = await _httpClient.PostAsync(url, null);
            var content = await response.Content.ReadAsStringAsync();
            Console.WriteLine($"[INVITE-API] SelfInvite status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[INVITE-API] Request failed (response omitted).");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[INVITE-API] Exception: {ex.Message}");
            return false;
        }
    }

    public async Task<InstanceCreateResult?> CreateInstanceAsync(
        string worldId,
        string region,
        string groupId,
        string groupAccessType,
        bool ageGate,
        bool queueEnabled,
        string? displayName = null,
        string? shortName = null,
        bool canRequestInvite = false,
        IEnumerable<string>? roleIds = null,
        string type = "group")
    {
        try
        {
            await RateLimitAsync();

            // Let the API build the instanceId; send only the access/ownership fields.
            var payload = new Dictionary<string, object?>
            {
                ["worldId"] = worldId,
                ["type"] = type,
                ["region"] = region,
                ["ownerId"] = groupId,
                ["groupAccessType"] = groupAccessType,
                ["queueEnabled"] = queueEnabled
            };

            if (ageGate)
            {
                payload["ageGate"] = true;
            }
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                payload["displayName"] = displayName;
            }
            if (!string.IsNullOrWhiteSpace(shortName))
            {
                payload["shortName"] = shortName;
            }
            if (canRequestInvite)
            {
                payload["canRequestInvite"] = true;
            }
            if (roleIds != null && roleIds.Any())
            {
                payload["roleIds"] = roleIds.ToArray();
            }

            var instanceUrl = $"instances?apiKey={ApiKey}";
            var response = await SendJsonAsync(HttpMethod.Post, instanceUrl, payload);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("INSTANCE-API", instanceUrl, response, content);
            Console.WriteLine($"[INSTANCE-API] Create status: {response.StatusCode}");
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[INSTANCE-API] Request failed (response omitted).");
                return null;
            }

            try
            {
                var json = JsonConvert.DeserializeObject<JObject>(content);
                return new InstanceCreateResult
                {
                    Location = json?["location"]?.ToString(),
                    WorldId = json?["worldId"]?.ToString(),
                    InstanceId = json?["instanceId"]?.ToString(),
                    ShortName = json?["shortName"]?.ToString(),
                    SecureName = json?["secureName"]?.ToString(),
                    DisplayName = json?["displayName"]?.ToString()
                };
            }
            catch (Exception parseEx)
            {
                Console.WriteLine($"[INSTANCE-API] Parse error: {parseEx.Message}");
                return new InstanceCreateResult();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[INSTANCE-API] Exception: {ex.Message}");
            return null;
        }
    }

    public Task<LoginResult> RestoreSessionAsync(string authCookie, string? twoFactorCookie) =>
        RestoreSessionCoreAsync(authCookie, twoFactorCookie, interactive: false);

    public Task<LoginResult> ResumeForVerificationAsync(string authCookie, string? twoFactorCookie) =>
        RestoreSessionCoreAsync(authCookie, twoFactorCookie, interactive: true);

    private async Task<LoginResult> RestoreSessionCoreAsync(string authCookie, string? twoFactorCookie, bool interactive)
    {
        Logout();
        try
        {
            Console.WriteLine("[API] Attempting to restore session from cached cookies");
            
            // Set cookies
            var baseUri = new Uri(BaseUrl);
            _cookieContainer.Add(baseUri, new Cookie("auth", authCookie, "/", ".vrchat.cloud"));
            if (!string.IsNullOrEmpty(twoFactorCookie))
            {
                _cookieContainer.Add(baseUri, new Cookie("twoFactorAuth", twoFactorCookie, "/", ".vrchat.cloud"));
            }
            
            _authToken = authCookie;
            _twoFactorToken = twoFactorCookie;
            
            // Try to get current user to validate session
            await RateLimitAsync();
            var response = await _httpClient.GetAsync($"auth/user?apiKey={ApiKey}");
            var content = await response.Content.ReadAsStringAsync();
            
            Console.WriteLine($"[API] Session restore status: {response.StatusCode}");
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine("[API] Session restore failed - session expired");
                Logout();
                return new LoginResult
                {
                    Success = false,
                    Message = "Session expired"
                };
            }
            
            var data = JsonConvert.DeserializeObject<JObject>(content);
            
            // Check if 2FA is still required (session partially valid)
            if (data?["requiresTwoFactorAuth"] != null)
            {
                // Only an interactive, isolated sign-in client may keep a pending challenge.
                var methods = TwoFactorMethods.Supported(data["requiresTwoFactorAuth"]!.ToObject<List<string>>() ?? []);
                if (!interactive || methods.Count == 0) Logout();
                else
                {
                    _twoFactorToken = null;
                    foreach (Cookie cookie in _cookieContainer.GetAllCookies())
                        if (cookie.Name == "twoFactorAuth") cookie.Expired = true;
                }
                return new LoginResult
                {
                    Success = false,
                    Requires2FA = true,
                    TwoFactorTypes = methods,
                    Message = "Session requires re-authentication"
                };
            }
            
            if (!ApprovalPublisher.Id(data?["id"]?.ToString() ?? "", "usr"))
            {
                Logout();
                return new LoginResult { Message = "Could not verify the signed-in account." };
            }
            CurrentUserId = data!["id"]!.ToString();
            CurrentUserDisplayName = data?["displayName"]?.ToString();
            // Prefer userIcon over avatar thumbnail
            CurrentUserProfilePicUrl = data?["userIcon"]?.ToString();
            if (string.IsNullOrEmpty(CurrentUserProfilePicUrl))
            {
                CurrentUserProfilePicUrl = data?["currentAvatarThumbnailImageUrl"]?.ToString()
                    ?? data?["currentAvatarImageUrl"]?.ToString();
            }
            IsLoggedIn = true;
            
            Console.WriteLine($"[API] Session restored for: {CurrentUserDisplayName}");
            
            return new LoginResult
            {
                Success = true,
                UserId = CurrentUserId,
                DisplayName = CurrentUserDisplayName,
                Message = "Session restored"
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[API] Session restore exception: {ex.Message}");
            Logout();
            return new LoginResult
            {
                Success = false,
                Message = $"Session restore failed: {ex.Message}"
            };
        }
    }

    public string? GetAuthCookie()
    {
        try
        {
            var cookies = _cookieContainer.GetCookies(new Uri(BaseUrl));
            foreach (Cookie cookie in cookies)
            {
                if (cookie.Name == "auth")
                    return cookie.Value;
            }
        }
        catch { }
        return _authToken;
    }

    public string? GetTwoFactorCookie()
    {
        try
        {
            var cookies = _cookieContainer.GetCookies(new Uri(BaseUrl));
            foreach (Cookie cookie in cookies)
            {
                if (cookie.Name == "twoFactorAuth")
                    return cookie.Value;
            }
        }
        catch { }
        return _twoFactorToken;
    }

    public void Logout()
    {
        IsLoggedIn = false;
        CurrentUserId = null;
        CurrentUserDisplayName = null;
        CurrentUserProfilePicUrl = null;
        CurrentGroupId = null;
        _authToken = null;
        _twoFactorToken = null;
        foreach (Cookie cookie in _cookieContainer.GetAllCookies()) cookie.Expired = true;
    }

    public async Task<List<FriendInfo>> GetFriendsAsync(bool onlineOnly = false, int n = 100, int offset = 0)
    {
        var friends = new List<FriendInfo>();
        try
        {
            await RateLimitAsync();
            
            var url = onlineOnly
                ? $"auth/user/friends?apiKey={ApiKey}&offline=false&n={n}&offset={offset}"
                : $"auth/user/friends?apiKey={ApiKey}&n={n}&offset={offset}";
            
            var response = await _httpClient.GetAsync(url);
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[FRIENDS-API] Error: {response.StatusCode}");
                return friends;
            }

            var content = await response.Content.ReadAsStringAsync();
            var users = JsonConvert.DeserializeObject<List<JObject>>(content) ?? new List<JObject>();

            foreach (var user in users)
            {
                var profilePic = user["userIcon"]?.ToString();
                if (string.IsNullOrEmpty(profilePic))
                {
                    profilePic = user["currentAvatarThumbnailImageUrl"]?.ToString();
                }

                var tags = user["tags"]?.ToObject<List<string>>() ?? new List<string>();
                var isAgeVerified = tags.Contains("system_age_verified") || tags.Contains("system_age_verification_approved");
                
                friends.Add(new FriendInfo
                {
                    UserId = user["id"]?.ToString() ?? string.Empty,
                    DisplayName = user["displayName"]?.ToString() ?? string.Empty,
                    ProfilePicUrl = profilePic,
                    StatusDescription = user["statusDescription"]?.ToString(),
                    Status = user["status"]?.ToString() ?? "offline",
                    Location = user["location"]?.ToString() ?? string.Empty,
                    IsAgeVerified = isAgeVerified,
                    Tags = tags
                });
            }

            Console.WriteLine($"[FRIENDS-API] Retrieved {friends.Count} friends");
            return friends;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FRIENDS-API] Exception: {ex.Message}");
            return friends;
        }
    }

    public async Task<InstanceDetails?> GetInstanceAsync(string worldId, string instanceId)
    {
        try
        {
            await RateLimitAsync();
            
            var url = $"instances/{worldId}:{instanceId}?apiKey={ApiKey}";
            var response = await _httpClient.GetAsync(url);
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[INSTANCE-API] Error: {response.StatusCode}");
                return null;
            }

            var content = await response.Content.ReadAsStringAsync();
            var data = JsonConvert.DeserializeObject<JObject>(content);

            if (data == null)
                return null;

            return new InstanceDetails
            {
                Access = data["type"]?.ToString() ?? "",
                InstanceId = data["id"]?.ToString() ?? data["instanceId"]?.ToString() ?? string.Empty,
                WorldId = data["worldId"]?.ToString() ?? string.Empty,
                Name = data["name"]?.ToString() ?? string.Empty,
                Region = data["region"]?.ToString() ?? string.Empty,
                Capacity = data["capacity"]?.Value<int>() ?? 0,
                UserCount = data["n_users"]?.Value<int>() ?? 0,
                OwnerId = data["ownerId"]?.ToString(),
                Tags = data["tags"]?.ToObject<List<string>>() ?? new List<string>()
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[INSTANCE-API] Exception: {ex.Message}");
            return null;
        }
    }

    /// <summary>The guard runs after API pacing, immediately before HTTP dispatch. Exceptions imply an unknown outcome.</summary>
    public async Task<bool> InviteUserToInstanceGuardedAsync(string userId, string worldId, string instanceId, Func<bool> canSend)
    {
        var queuedSession = InvitationSession;
        await Schedule.WaitAsync(CancellationToken.None);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"invite/{userId}?apiKey={ApiKey}")
        {
            Content = new StringContent(JsonConvert.SerializeObject(new { instanceId = $"{worldId}:{instanceId}" }), Encoding.UTF8, "application/json")
        };
        if (!canSend() || queuedSession != InvitationSession) throw new InstanceInviteNotSentException();
        using var response = await _httpClient.SendAsync(request);
        // Do not log bodies or exception messages: they may contain a private location or token.
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> InviteUserToInstanceAsync(string userId, string worldId, string instanceId)
    {
        try
        {
            await RateLimitAsync();

            var payload = new
            {
                instanceId = $"{worldId}:{instanceId}"
            };

            var request = new HttpRequestMessage(HttpMethod.Post, $"invite/{userId}?apiKey={ApiKey}")
            {
                Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            
            Console.WriteLine($"[INVITE-API] Invite status: {response.StatusCode}");
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[INVITE-API] Request failed (response omitted).");
                return false;
            }
            
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[INVITE-API] Exception: {ex.Message}");
            return false;
        }
    }

    public async Task<List<GroupJoinRequest>> GetGroupJoinRequestsAsync(string groupId)
    {
        try
        {
            await RateLimitAsync();
            var url = $"groups/{groupId}/requests?apiKey={ApiKey}";
            var response = await _httpClient.GetAsync(url);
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

            var requests = new List<GroupJoinRequest>();
            foreach (var item in json)
            {
                var userObj = item["user"] as JObject;
                if (userObj == null || string.IsNullOrWhiteSpace(userObj["id"]?.ToString()))
                    throw new Newtonsoft.Json.JsonException("Incomplete join request.");

                var tags = userObj["tags"]?.ToObject<List<string>>() ?? new List<string>();
                var isAgeVerified = tags.Any(t => t.Contains("system_age_verified") || t.Contains("age_verified"));

                requests.Add(new GroupJoinRequest
                {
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

    public async Task<List<GroupInstanceDetails>> GetGroupInstancesAsync(string groupId)
    {
        var instances = new List<GroupInstanceDetails>();
        
        try
        {
            await RateLimitAsync();
            
            var url = $"groups/{groupId}/instances?apiKey={ApiKey}";
            Console.WriteLine($"[GROUP-INSTANCES] Fetching instances for group: {groupId}");
            
            var response = await _httpClient.GetAsync(url);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-INSTANCES", url, response, content);
            
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"[GROUP-INSTANCES] Failed to get instances: {response.StatusCode}");
                response.EnsureSuccessStatusCode();
            }
            
            var json = JArray.Parse(content);
            
            foreach (var item in json)
            {
                try
                {
                    var location = (item["location"] ?? item["id"])?.ToString().Split(':', 2);
                    var instanceId = item["instanceId"]?.ToString() ?? location?.LastOrDefault() ?? "";
                    var instance = new GroupInstanceDetails
                    {
                        FullLocation = location?.Length == 2 ? string.Join(":", location) : null,
                        InstanceId = instanceId,
                        WorldId = item["worldId"]?.ToString() ?? (location?.Length == 2 ? location[0] : (item["world"] as JObject)?["id"]?.ToString() ?? ""),
                        Region = ExtractRegion(item),
                        HasUserCount = (item["userCount"]?.Value<int?>() ?? item["n_users"]?.Value<int?>() ?? item["memberCount"]?.Value<int?>()) >= 0,
                        UserCount = item["userCount"]?.Value<int>() ?? item["n_users"]?.Value<int>() ?? item["memberCount"]?.Value<int>() ?? 0,
                        OwnerId = item["ownerId"]?.ToString() ?? "",
                        QueueEnabled = item["queueEnabled"]?.Value<bool>() ?? false
                    };
                    
                    // The compact group listing may only expose ageGate in the location.
                    instance.AgeGated = item["ageGate"]?.Value<bool?>() ?? item["ageVerified"]?.Value<bool?>()
                        ?? instanceId.Split('~').Contains("ageGate");
                    
                    instance.WorldName = (item["world"] as JObject)?["name"]?.Value<string>()
                        ?? item["worldName"]?.Value<string>() ?? "";
                    instance.OwnerName = (item["owner"] as JObject)?["displayName"]?.Value<string>()
                        ?? item["ownerDisplayName"]?.Value<string>() ?? "";

                    // Try to get creation time
                    if (item["createdAt"] != null || item["created_at"] != null)
                    {
                        var createdAtStr = item["createdAt"]?.ToString() ?? item["created_at"]?.ToString();
                        if (DateTime.TryParse(createdAtStr, out var createdAt))
                        {
                            instance.CreatedAt = createdAt;
                        }
                    }
                    
                    // Get access type. VRChat exposes the group access type as a top-level field
                    // on the user-instances endpoint, but the group-instances endpoint only carries
                    // it inside the location string (~groupAccessType(public|plus|members)). Parse
                    // both (plus the type field) so a public instance is never left as "unknown".
                    instance.AccessType = ExtractAccessType(item);
                    LoggingService.Debug("GROUP-INSTANCES", $"Parsed instance '{instance.InstanceId}' -> accessType='{instance.AccessType ?? "unknown"}', region='{instance.Region}', location='{item["location"]?.ToString() ?? item["id"]?.ToString() ?? "-"}'");

                    instances.Add(instance);
                }
                catch (Exception parseEx)
                {
                    Console.WriteLine($"[GROUP-INSTANCES] Failed to parse instance: {parseEx.Message}");
                    throw;
                }
            }
            
            Console.WriteLine($"[GROUP-INSTANCES] Found {instances.Count} instances");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-INSTANCES] Exception: {ex.Message}");
            throw;
        }
        
        return instances;
    }

    /// <summary>
    /// Extracts the instance access type from a VRChat instance JSON object. VRChat exposes it as
    /// a top-level field on some endpoints and only inside the location string on others
    /// (~group(grp_x)~groupAccessType(public|plus|members)), so we check the field, then the
    /// location string, then the instance type field.
    /// </summary>
    private static string? ExtractAccessType(JToken item)
    {
        // 1. Top-level groupAccessType / accessType field
        var field = (item["groupAccessType"] ?? item["accessType"])?.ToString();
        if (!string.IsNullOrWhiteSpace(field))
        {
            return field;
        }

        // 2. Parse from the location string: ...~group(grp_x)~groupAccessType(public)
        var location = item["location"]?.ToString() ?? item["id"]?.ToString();
        if (!string.IsNullOrWhiteSpace(location))
        {
            var match = System.Text.RegularExpressions.Regex.Match(location, @"groupAccessType\(([^)]+)\)");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        // 3. Fall back to the instance type field (public / group / ...)
        return item["type"]?.ToString();
    }

    /// <summary>
    /// Extracts the instance region from a VRChat instance JSON object. The region is a top-level
    /// field on some endpoints but only inside the location string on the group-instances endpoint
    /// (~region(us|eu|jp)), so we check the field first, then the location string, then "unknown".
    /// </summary>
    private static string ExtractRegion(JToken item)
    {
        var field = item["region"]?.ToString();
        if (!string.IsNullOrWhiteSpace(field))
        {
            return field;
        }
        var location = item["location"]?.ToString() ?? item["id"]?.ToString();
        if (!string.IsNullOrWhiteSpace(location))
        {
            var match = System.Text.RegularExpressions.Regex.Match(location, @"region\(([^)]+)\)");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }
        return "unknown";
    }

    public Task<CloseInstanceResult> CloseGroupInstanceAsync(string worldId, string instanceId)
        => CloseGroupInstanceGuardedAsync(worldId, instanceId, () => true);

    public async Task<CloseInstanceResult> CloseGroupInstanceGuardedAsync(string worldId, string instanceId, Func<bool> canClose)
    {
        try
        {
            await RateLimitAsync();
            
            if (string.IsNullOrEmpty(worldId) || string.IsNullOrEmpty(instanceId))
            {
                Console.WriteLine($"[GROUP-INSTANCE-CLOSE] WorldId or InstanceId is empty");
                return CloseInstanceResult.Failed;
            }
            
            // Correct VRChat endpoint: DELETE /instances/{worldId}:{instanceId}
            // (the groups/{groupId}/instances/{id} route is not implemented by VRChat and 404s).
            var url = $"instances/{worldId}:{instanceId}?apiKey={ApiKey}";
            Console.WriteLine($"[GROUP-INSTANCE-CLOSE] Closing instance: {instanceId}");
            
            using var request = new HttpRequestMessage(HttpMethod.Delete, url);
            if (!canClose()) return CloseInstanceResult.Failed;
            using var response = await _httpClient.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            LogHttp("GROUP-INSTANCE-CLOSE", url, response, content);
            
            if (!response.IsSuccessStatusCode)
            {
                // VRChat answers 403 with "already closed" when the instance is already
                // soft-closed (by us earlier, a group member, or another tool). That is a
                // no-op, not a failure — report it distinctly so callers can skip it
                // instead of re-attempting (and re-logging) every polling cycle.
                if (content != null && content.IndexOf("already closed", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Console.WriteLine($"[GROUP-INSTANCE-CLOSE] Instance already closed (no-op): {instanceId}");
                    return CloseInstanceResult.AlreadyClosed;
                }
                Console.WriteLine($"[GROUP-INSTANCE-CLOSE] Failed to close instance: {response.StatusCode}");
                return CloseInstanceResult.Failed;
            }
            
            Console.WriteLine($"[GROUP-INSTANCE-CLOSE] Successfully closed instance: {instanceId}");
            return CloseInstanceResult.Closed;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GROUP-INSTANCE-CLOSE] Exception: {ex.Message}");
            return CloseInstanceResult.Failed;
        }
    }
}

public class LoginResult
{
    public bool Success { get; set; }
    public bool Requires2FA { get; set; }
    public List<string> TwoFactorTypes { get; set; } = new();
    public string? UserId { get; set; }
    public string? DisplayName { get; set; }
    public string? Message { get; set; }
}

public class GroupMember
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? JoinedAt { get; set; }
    public List<string> RoleIds { get; set; } = new();
    public bool? IsAgeVerified { get; set; }

    [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public string RoleSummary { get; internal set; } = "";
    [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public string RoleOutcome { get; internal set; } = "";
}

public class GroupBanEntry
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string? BannedAt { get; set; }
    public string? ExpiresAt { get; set; }
    public bool IsInstanceBan { get; set; }
    public bool WasMember { get; set; }
    
    public string BanTypeDisplay => IsInstanceBan ? "Instance Ban" : "Group Ban";
    public string MembershipDisplay => WasMember ? "Was Member" : "Not Member";
    
    // DateTime property for proper sorting
    public DateTime BannedAtDateTime 
    { 
        get
        {
            if (DateTime.TryParse(BannedAt, out var date))
                return date;
            return DateTime.MinValue;
        }
    }
}

public enum JoinDecision { Confirmed, Rejected, Unknown, Stopped }

public class GroupJoinRequest
{
    public string? RequestId { get; set; }
    public string? Identity => !string.IsNullOrWhiteSpace(CreatedAt) ? CreatedAt :
        !string.IsNullOrWhiteSpace(RequestId) ? "request:" + RequestId : null;
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ProfilePicUrl { get; set; }
    public string? CreatedAt { get; set; }
    public bool IsAgeVerified { get; set; }
    public List<string> Tags { get; set; } = new();
}

public class GroupRole
{
    public string RoleId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public List<string> Permissions { get; set; } = new();
}

public class UserDetails
{
    public bool? VerificationEvidence { get; set; }
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Bio { get; set; }
    public string? ProfilePicUrl { get; set; }
    public List<string> Badges { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public bool IsAgeVerified { get; set; }
    /// <summary>Number of friends. -1 when the API did not expose it.</summary>
    public int FriendCount { get; set; } = -1;
    /// <summary>Account creation time (UTC) if the API exposes it; null otherwise.</summary>
    public DateTime? CreatedUtc { get; set; }
}

public class UserSearchResult
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? ProfilePicUrl { get; set; }
    public string? StatusDescription { get; set; }
    public bool IsAgeVerified { get; set; }
    public List<string> Tags { get; set; } = new();
}

public class GroupMemberApiResult
{
    public bool IsVerifiedMember { get; set; }
    public bool HasVerifiedRoles { get; set; }
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? JoinedAt { get; set; }
    public List<string> RoleIds { get; set; } = new();
    public bool IsRepresenting { get; set; }
}

public class GroupEventCreateRequest
{
    [JsonProperty("title")]
    public string Title { get; set; } = string.Empty;

    [JsonProperty("startsAt")]
    public DateTime StartsAt { get; set; }

    [JsonProperty("description")]
    public string Description { get; set; } = string.Empty;

    [JsonProperty("endsAt")]
    public DateTime EndsAt { get; set; }

    [JsonProperty("category")]
    public string Category { get; set; } = string.Empty;

    [JsonProperty("sendCreationNotification")]
    public bool SendCreationNotification { get; set; }

    [JsonProperty("accessType")]
    public string AccessType { get; set; } = "public";

    [JsonProperty("languages")]
    public List<string>? Languages { get; set; }

    [JsonProperty("platforms")]
    public List<string>? Platforms { get; set; }

    [JsonProperty("tags")]
    public List<string>? Tags { get; set; }

    [JsonProperty("imageId")]
    public string? ImageId { get; set; }
}

public class GroupCalendarEvent
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string AccessType { get; set; } = "public";
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string? ImageId { get; set; }
    public string? ImageUrl { get; set; }
    public bool SendCreationNotification { get; set; }
    public bool IsDraft { get; set; }
    public List<string> Languages { get; set; } = new();
    public List<string> Platforms { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public List<string> RoleIds { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

internal class GroupEventListResponse
{
    public List<GroupCalendarEvent> Results { get; set; } = new();
    public int TotalCount { get; set; }
    public bool HasNext { get; set; }
}

public class WorldInfo
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("name")]
    public string Name { get; set; } = string.Empty;

    [JsonProperty("authorName")]
    public string AuthorName { get; set; } = string.Empty;

    [JsonProperty("capacity")]
    public int Capacity { get; set; }

    [JsonProperty("imageUrl")]
    public string? ImageUrl { get; set; }

    [JsonProperty("thumbnailImageUrl")]
    public string? ThumbnailImageUrl { get; set; }
}

public class FriendInfo
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ProfilePicUrl { get; set; }
    public string? StatusDescription { get; set; }
    public string Status { get; set; } = "offline";
    public string Location { get; set; } = string.Empty;
    public bool IsAgeVerified { get; set; }
    public List<string> Tags { get; set; } = new();
    
    public bool IsOnline => Status == "active" || Status == "join me" || Status == "ask me";
    public bool IsInInstance => !string.IsNullOrEmpty(Location) && Location != "offline" && Location != "private";
}

public class InstanceDetails
{
    public string Access {get;set;} = "";
    public string InstanceId { get; set; } = string.Empty;
    public string WorldId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public int UserCount { get; set; }
    public string? OwnerId { get; set; }
    public List<string> Tags { get; set; } = new();
}
