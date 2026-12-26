using System.Net;
using System.Net.Http;
using VRCGroupTools.Services;

internal static class ApiPacing
{
    internal static void Hold(VRChatApiService api, int milliseconds)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(milliseconds));
        api.Schedule.Observe(response);
    }
}
