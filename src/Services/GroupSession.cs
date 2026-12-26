namespace VRCGroupTools.Services;

internal readonly record struct GroupSession(string Group, string? Actor, long Session)
{
    internal static GroupSession Capture(IVRChatApiService api, string group) =>
        new(group, api.CurrentUserId, api.InvitationSession);

    internal bool Matches(IVRChatApiService api) => api.IsLoggedIn && !string.IsNullOrEmpty(Actor) &&
        api.CurrentGroupId == Group && api.CurrentUserId == Actor && api.InvitationSession == Session;
}
