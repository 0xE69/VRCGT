using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VRCGroupTools.ViewModels;

public sealed partial class EncounterInstance : ObservableObject
{
    internal string Key { get; }
    public string InstanceId { get; }
    public string WorldId { get; }
    public DateTime LastSeen { get; }
    public string When => LastSeen == DateTime.MinValue ? "" : LastSeen.ToString("dd MMM · HH:mm");
    public IReadOnlyList<InstanceUserViewModel> Members { get; }
    [ObservableProperty] private bool _isExpanded;

    internal EncounterInstance(string key, IReadOnlyList<InstanceUserViewModel> members)
    {
        Key = key;
        var parts = key.Split(':');
        WorldId = parts[0];
        InstanceId = parts[1];
        Members = members;
        LastSeen = members.Max(r => r.User.SeenInInstances[key]);
    }
}

public partial class InstanceInviterViewModel
{
    [ObservableProperty] private IReadOnlyList<EncounterInstance> _instanceGroups = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutoInviteInstructions))]
    [NotifyPropertyChangedFor(nameof(CanIncludeFuture))]
    private bool _browseInstances = true;
    public bool CanIncludeFuture => !BrowseInstances || CurrentInstanceOnly;

    partial void OnBrowseInstancesChanged(bool value)
    {
        StopAutoInvite("Auto Invite off. Review the new list before sending.");
        SetSelection(InstanceUsers, false);
        if (!IsLoading) StatusMessage = value ? "Choose an instance below." : "Showing all retained people matching your filters.";
    }
    private bool _refreshingInstances;

    // While browsing, follow local room transitions without requesting profiles or sending invites.
    public async Task RefreshInstanceListAsync()
    {
        if (!BrowseInstances || _disposed || _refreshingInstances || IsLoading || AutoInviteEnabled) return;
        _refreshingInstances = true;
        try
        {
            await DiscoverAutoUsersAsync();
            if (CurrentInstanceOnly) UpdateCurrentInstance();
        }
        catch (Exception ex) { StatusMessage = $"Could not refresh instances. {ex.Message}"; }
        finally { _refreshingInstances = false; }
    }

    private void RebuildInstanceGroups(List<InstanceUserViewModel> visible)
    {
        // Reuse the main list's rows, so selecting a person in two rooms still yields one invitation.
        var existing = InstanceGroups.ToDictionary(g => g.Key);
        var groups = visible.SelectMany(row => row.User.SeenInInstances.Keys.Select(key => (key, row)))
            .GroupBy(item => item.key).Select(group =>
            {
                var members = group.Select(item => item.row).OrderBy(r => r.User.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                var next = new EncounterInstance(group.Key, members);
                if (existing.TryGetValue(group.Key, out var old))
                {
                    if (old.LastSeen == next.LastSeen && old.Members.SequenceEqual(members)) return old;
                    next.IsExpanded = old.IsExpanded;
                }
                return next;
            }).OrderByDescending(g => g.LastSeen).ThenBy(g => g.InstanceId).ToList();
        if (!groups.SequenceEqual(InstanceGroups)) InstanceGroups = groups;
    }

    [RelayCommand]
    private void SelectInstance(EncounterInstance room)
    {
        if (!IsLoading && InstanceGroups.Contains(room)) SetSelection(room.Members, true);
    }

    [RelayCommand]
    private Task InviteInstanceGroupAsync(EncounterInstance room) =>
        room != null && InstanceGroups.Contains(room) ? InviteBatchAsync(room) : Task.CompletedTask;
}
