namespace VRCGroupTools.Services;

public enum GroupMembershipState { Unknown, CachedMember, CachedNonMember, ApiError, Blocked }
public sealed record GroupMembershipSnapshot(string GroupId, HashSet<string> MemberIds, DateTime CapturedUtc, bool IsComplete, string? ExcludedUserId = null, DateTime? FailedUtc = null, string? Failure = null,
    bool? RolesComplete = null, int? Added = null, int? Removed = null, int? RoleChanges = null,
    DateTime? AttemptUtc = null, long Revision = 0, HashSet<string>? Held = null,
    string[]? RecentChanges = null, DateTime? ConflictUtc = null)
{
    internal GroupMembershipSnapshot Record(string message) => this with
    {
        RecentChanges = new[] { $"{DateTime.UtcNow:u} · r{Revision} · {message}" }
            .Concat(RecentChanges ?? []).Take(12).ToArray()
    };
}

internal sealed class SavedRoster : List<GroupMember>
{
    internal bool Persisted { get; set; }
}
public static class GroupInviteEligibility
{
    public static GroupMembershipState Membership(string userId, GroupMembershipSnapshot? snapshot) =>
        string.IsNullOrWhiteSpace(userId) || snapshot == null ? GroupMembershipState.Unknown :
        snapshot.Held?.Contains(userId) == true ? GroupMembershipState.Unknown :
        snapshot.MemberIds.Contains(userId) ? GroupMembershipState.CachedMember :
        snapshot.IsComplete && snapshot.CapturedUtc != default && userId != snapshot.ExcludedUserId ? GroupMembershipState.CachedNonMember : GroupMembershipState.Unknown;
    public static bool CanSelect(string userId, GroupMembershipState membership, GroupInviteState invite) =>
        !string.IsNullOrWhiteSpace(userId) && membership == GroupMembershipState.CachedNonMember && invite is GroupInviteState.None or GroupInviteState.Failed or GroupInviteState.NotSent;
}
