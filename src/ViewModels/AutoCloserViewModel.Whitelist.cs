using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed record OpenerMember(string GroupId, string UserId, string Name);

public partial class AutoCloserViewModel
{
    private readonly ICacheService _cache;
    private GroupConfiguration? _group;
    private int _searchVersion;
    private int _refreshVersion;
    private List<GroupInstanceInfo> _lastInstances = new();

    [ObservableProperty] private string _memberQuery = "";
    [ObservableProperty] private string _whitelistStatus = "";
    [ObservableProperty] private IReadOnlyList<OpenerMember> _whitelistedMembers = [];
    [ObservableProperty] private IReadOnlyList<OpenerMember> _memberMatches = [];

    public void RefreshGroup(string? groupId)
    {
        _autoCloserService.StopMonitoring();
        _group = groupId == null ? null : _settingsService.GetGroupConfig(groupId);
        _refreshVersion++;
        _searchVersion++;
        MemberQuery = "";
        MemberMatches = [];
        _lastInstances = [];
        IsLoadingInstances = false;
        WhitelistStatus = _group == null ? "Select a managed group to add members." : "";
        StatusMessage = "Monitoring stopped";
        ClosedInstanceCount = 0;
        ReloadWhitelist();
    }

    private void ReloadWhitelist()
    {
        WhitelistedMembers = _group?.AutoCloserWhitelist?
            .Select(pair => new OpenerMember(_group.GroupId, pair.Key, pair.Value))
            .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() ?? [];
        ShowInstances(_lastInstances);
    }

    partial void OnMemberQueryChanged(string value)
    {
        _searchVersion++;
        MemberMatches = [];
        WhitelistStatus = "";
    }

    [RelayCommand]
    private async Task FindMembersAsync()
    {
        var group = _group;
        var query = MemberQuery.Trim();
        var version = ++_searchVersion;
        MemberMatches = [];
        if (group == null || group.GroupId != _apiService.CurrentGroupId)
        {
            WhitelistStatus = "Select a managed group first.";
            return;
        }
        if (query.Length == 0)
        {
            WhitelistStatus = "Enter a member name or a full VRChat user ID.";
            return;
        }

        try
        {
            WhitelistStatus = "Searching the saved roster…";
            var rows = await _cache.LoadAsync<List<GroupMember>>($"group_members_{group.GroupId}") ?? [];
            if (version != _searchVersion) return;
            var id = query.ToLowerInvariant();
            var exact = InstanceOpeners.IsUserId(id);
            var matches = rows.Where(m => InstanceOpeners.IsUserId(m.UserId) &&
                    (exact ? m.UserId.Equals(id, StringComparison.OrdinalIgnoreCase) :
                        m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        m.UserId.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .Select(m => new OpenerMember(group.GroupId, m.UserId.ToLowerInvariant(), m.DisplayName))
                .DistinctBy(m => m.UserId).Take(11).ToList();

            if (exact && matches.Count == 0)
            {
                WhitelistStatus = "Checking membership with VRChat…";
                var member = await _apiService.GetGroupMemberAsync(group.GroupId, id);
                if (version != _searchVersion) return;
                if (member is { IsVerifiedMember: true } && member.UserId == id)
                    matches.Add(new(group.GroupId, id, member.DisplayName));
            }
            MemberMatches = matches.Where(m => !WhitelistedMembers.Any(w => w.UserId == m.UserId)).Take(10).ToArray();
            WhitelistStatus = matches.Count switch
            {
                0 when exact => "Could not verify this user as a group member. Check the ID or refresh Members.",
                0 => "No saved match. Use Members → Refresh or search by full user ID.",
                > 10 => "Showing up to 10 matches. Narrow your search to see others.",
                _ when MemberMatches.Count == 0 => "Matching members are already whitelisted.",
                _ => "Select Add beside each member you want to protect."
            };
        }
        catch (Exception ex)
        {
            if (version == _searchVersion) WhitelistStatus = "Could not search members. Refresh Members and try again.";
            LoggingService.Warn("AUTO-CLOSER", $"Member search failed ({ex.GetType().Name}).");
        }
    }

    [RelayCommand]
    private void AddMe()
    {
        if (_group == null || !_apiService.IsLoggedIn || !InstanceOpeners.IsUserId(_apiService.CurrentUserId))
        {
            WhitelistStatus = "Sign in and select a managed group first.";
            return;
        }
        AddMember(new(_group.GroupId, _apiService.CurrentUserId!.ToLowerInvariant(),
            _apiService.CurrentUserDisplayName ?? "My account"));
    }

    [RelayCommand]
    private void AddMember(OpenerMember member) => UpdateWhitelist(member, true);

    [RelayCommand]
    private void RemoveMember(OpenerMember member) => UpdateWhitelist(member, false);

    private void UpdateWhitelist(OpenerMember member, bool add)
    {
        var group = _group;
        if (group == null || group.GroupId != member.GroupId || _apiService.CurrentGroupId != group.GroupId ||
            _settingsService.GetGroupConfig(group.GroupId) != group || !InstanceOpeners.IsUserId(member.UserId))
        {
            WhitelistStatus = "Group or member changed. Select the member again.";
            return;
        }

        // Publish a replacement so monitoring never enumerates a list while it is edited.
        var previous = group.AutoCloserWhitelist ?? new();
        var next = new Dictionary<string, string>(previous, StringComparer.OrdinalIgnoreCase);
        if (add ? !next.TryAdd(member.UserId, member.Name) : !next.Remove(member.UserId))
        {
            WhitelistStatus = add ? "Already whitelisted." : "Already removed.";
            return;
        }
        group.AutoCloserWhitelist = next;
        if (!_settingsService.TrySave())
        {
            group.AutoCloserWhitelist = previous;
            _autoCloserService.StopMonitoring();
            WhitelistStatus = "Could not save the whitelist. Changes were undone and monitoring stopped.";
            return;
        }
        ReloadWhitelist();
        MemberMatches = MemberMatches.Where(m => m.UserId != member.UserId).ToArray();
        if (MemberMatches.Count == 0) MemberQuery = "";
        WhitelistStatus = add ? $"{member.Name} is whitelisted for this group." : $"{member.Name} now follows the closing rules.";
    }
}
