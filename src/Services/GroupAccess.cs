using System.Net.Http;

namespace VRCGroupTools.Services;

public static class GroupAccess
{
    public const string InvalidGroup = "Check the saved group. In Manage groups, add its full grp_ ID or VRChat group link.";

    public static string? ParseId(string? input)
    {
        var value = input?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (Uri.TryCreate(value, UriKind.Absolute, out var link))
        {
            if (link.Scheme != "https" || link.Host is not ("vrchat.com" or "www.vrchat.com") || link.UserInfo.Length != 0) return null;
            var parts = link.AbsolutePath.Trim('/').Split('/');
            if (parts is not ["home", "group", _, ..]) return null;
            value = parts[2];
        }
        return value.Length == 40 && value.StartsWith("grp_", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(value.AsSpan(4), "D", out var id) ? $"grp_{id:D}" : null;
    }

    // These messages are shared by the dashboard and the background service list.
    // Never include a response body, group ID, request URL or exception message.
    public static string Explain(Exception failure) => failure switch
    {
        HttpRequestException { StatusCode: { } code } => (int)code switch
        {
            401 => "HTTP 401. Sign in to VRChat again.",
            403 => "HTTP 403. Check this account’s group permissions.",
            400 or 404 => $"HTTP {(int)code}. Check the group ID and this account’s access.",
            429 => "HTTP 429. VRChat is limiting requests. Wait before refreshing.",
            >= 500 => $"HTTP {(int)code}. VRChat is unavailable. Try again later.",
            _ => $"VRChat returned HTTP {(int)code}."
        },
        OperationCanceledException or TimeoutException => "VRChat timed out. Try again later.",
        HttpRequestException => "Could not reach VRChat. Check your connection.",
        _ => "Could not read the response. Try again later."
    };
}
