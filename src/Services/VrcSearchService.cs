using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace VRCGroupTools.Services;

public sealed record MemberHistoryPoint(
    [property: JsonPropertyName("ts")] long Timestamp,
    [property: JsonPropertyName("new_member_count")] int? Members);

public sealed record VrcMemberHistory(List<MemberHistoryPoint>? Points);

public sealed record VrcGroupStats(
    [property: JsonPropertyName("group_id")] string GroupId,
    [property: JsonPropertyName("member_count")] int? Members,
    [property: JsonPropertyName("online_member_count")] int? Online,
    [property: JsonPropertyName("post_count")] int? Posts,
    [property: JsonPropertyName("avg_daily_growth_90d")] double? DailyGrowth,
    [property: JsonPropertyName("last_scanned_at")] DateTimeOffset? LastScan,
    [property: JsonPropertyName("member_history")] VrcMemberHistory? History);

public interface IVrcSearchService
{
    Task<VrcGroupStats> GetAsync(string groupId);
}

public sealed class VrcSearchService : IVrcSearchService, IDisposable
{
    private readonly HttpClient _client = new() { BaseAddress = new Uri("https://search.vrcwwt.com/"), Timeout = TimeSpan.FromSeconds(12) };
    private DateTimeOffset _nextRequest;
    private readonly object _gate = new();

    public VrcSearchService()
    {
        _client.DefaultRequestHeaders.UserAgent.ParseAdd($"VRCGT/{App.Version} (+https://github.com/0xE69/VRCGT)");
    }

    public async Task<VrcGroupStats> GetAsync(string groupId)
    {
        if (!groupId.StartsWith("grp_", StringComparison.Ordinal) || !Guid.TryParseExact(groupId[4..], "D", out _))
            throw new InvalidOperationException("Select a valid group first.");
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow < _nextRequest)
                throw new InvalidOperationException($"Refresh available at {_nextRequest.LocalDateTime:T}.");
            _nextRequest = DateTimeOffset.UtcNow.AddSeconds(13);
        }

        using var response = await _client.GetAsync($"api/groups/{groupId}");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("VRC Search has no public listing for this group.");
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            var until = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(1));
            lock (_gate) { if (until > _nextRequest) _nextRequest = until; }
            throw new InvalidOperationException($"VRC Search is busy. Try again after {until.LocalDateTime:T}.");
        }
        response.EnsureSuccessStatusCode();
        var stats = await response.Content.ReadFromJsonAsync<VrcGroupStats>();
        return stats?.GroupId == groupId ? stats : throw new InvalidOperationException("Unexpected group in the VRC Search response.");
    }

    public void Dispose() => _client.Dispose();
}
