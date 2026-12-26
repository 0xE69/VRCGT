using VRCGroupTools.Models;
namespace VRCGroupTools.Services;

public sealed record GroupBanTarget(string GroupId, string UserId, string DisplayName, string ActingUserId);

public static class GroupBanWorkflow
{
    public static async Task<string> RunAsync(GroupBanTarget target, Func<GroupBanTarget?> current,
        Func<GroupBanTarget, Task<bool>> canBan,
        Func<GroupBanTarget, Task<ModerationActionRequest?>> confirm,
        Func<GroupBanTarget, ModerationActionRequest, Task<bool>> execute)
    {
        if (string.IsNullOrWhiteSpace(target.GroupId) || string.IsNullOrWhiteSpace(target.ActingUserId) || ModerationUserSearch.UserId(target.UserId) != target.UserId)
            return "Ban not sent: unresolved group/user/account identity.";
        if (current() != target || !await canBan(target)) return "Ban not sent: group/target changed or ban permission unavailable.";
        var request = await confirm(target);
        if (request == null) return "Ban cancelled.";
        if (request.ActionType != "ban" || request.TargetUserId != target.UserId) return "Ban not sent: confirmation target mismatch.";
        if (current() != target || !await canBan(target) || current() != target) return "Ban not sent: group/target/account or permission changed.";
        return await execute(target, request) ? $"Banned {target.DisplayName} ({target.UserId}) from {target.GroupId}." : "Ban was not confirmed successful. Check VRChat before retrying.";
    }

    public sealed record Permission(bool Allowed, string Reason);

    public static async Task<bool> CanBanAsync(IVRChatApiService api, GroupBanTarget target)
        => (await InspectAsync(api,target)).Allowed;

    public static async Task<Permission> InspectAsync(IVRChatApiService api, GroupBanTarget target)
    {
        try { return await VerifyAsync(api,target); }
        catch { return new(false, "Permission check unavailable. Check your connection and sign-in."); }
    }

    private static async Task<Permission> VerifyAsync(IVRChatApiService api, GroupBanTarget target)
    {
        var session = api.InvitationSession;
        bool Current() => api.IsLoggedIn && api.CurrentUserId == target.ActingUserId &&
            api.CurrentGroupId == target.GroupId && api.InvitationSession == session;
        if (!Current() || !VrcId.Is(target.ActingUserId,"usr") || !VrcId.Is(target.GroupId,"grp") || !VrcId.Is(target.UserId,"usr"))
            return new(false, "The group, account or selected user could not be verified.");
        var group = await api.GetGroupAsync(target.GroupId, true);
        if (!Current() || group?.Id != target.GroupId) return new(false, "The returned group or session changed.");
        if (group.OwnerId == target.ActingUserId) return new(true, "Verified group owner");
        var member = await api.GetGroupMemberAsync(target.GroupId, target.ActingUserId);
        if (!Current() || member?.UserId != target.ActingUserId || !member.IsVerifiedMember || !member.HasVerifiedRoles || member.RoleIds.Any(id=>!VrcId.Is(id,"grol")))
            return new(false, "Membership or assigned roles could not be verified.");
        var roles = await api.GetGroupRolesAsync(target.GroupId);
        if (!Current()) return new(false, "The account or group changed during verification.");
        var match = roles.FirstOrDefault(r => member.RoleIds.Contains(r.RoleId) &&
            (r.Permissions.Contains("group-bans-manage") || r.Permissions.Contains("*")));
        return match == null ? new(false,"No verified role grants permission to manage group bans.") :
            new(true, $"Verified ban permission · {(string.IsNullOrWhiteSpace(match.Name) ? "assigned role" : match.Name)}");
    }
}
