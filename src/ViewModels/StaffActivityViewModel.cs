using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using VRCGroupTools.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed partial class StaffRoleOption(string id, string name, bool selected) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    [ObservableProperty] private bool _selected = selected;
}

public sealed record StaffMemberOption(string Id, string Name)
{
    public string Label => $"{Name}  ·  {Id}";
}

public sealed record AvatarReviewRow(string Id, string? Note, int References, DateTime? LastUtc)
{
    public string Review => Note ?? "Not listed";
    public string LastSeen => LastUtc?.ToLocalTime().ToString("dd MMM HH:mm") ?? "—";
}

public sealed partial class StaffActivityViewModel : ObservableObject
{
    private readonly IVRChatApiService _api;
    private readonly ISettingsService _settings;
    private readonly ICacheService _cache;
    private readonly string _logDirectory;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
    private GroupConfiguration? _group;
    private CancellationTokenSource _scope = new();
    private GroupActivityReader _reader = new();
    private List<GroupMember> _roster = [];
    private Dictionary<string, string> _staff = [];
    private List<StaffVisit> _visits = [];
    private List<AuditLogEntry> _events = [];
    private List<AvatarReference> _references = [];
    private DateTime _asOf;
    private bool _rolesLoaded;
    private string? _scanSummary;
    private bool Configured => _group != null && (_group.StaffRoles.Count > 0 || _group.StaffMembers.Count > 0);
    public bool TeamConfigured => Configured;
    public bool Monitoring => _timer.IsEnabled;
    public bool Paused { get; private set; }
    public DateTime? LastRefreshUtc { get; private set; }
    public void SetPaused(bool pause)
    {
        Paused = pause;
        if (pause)
        {
            _timer.Stop();
            if (Configured) Status = "Automatic refresh paused. Use Refresh for a manual check.";
        }
        else if (Configured)
        {
            _timer.Start();
            _ = RefreshCoreAsync(false);
        }
    }
    private static string Key(string group) => "staff_visits_v1_" + group;

    [ObservableProperty] private int _tab;
    [ObservableProperty] private int _period = 1;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _status = "Select a managed group.";
    [ObservableProperty] private StaffActivityReport _report = new([], TimeSpan.Zero);
    [ObservableProperty] private StaffRow? _selectedStaff;
    [ObservableProperty] private string _rosterStatus = "";
    [ObservableProperty] private List<StaffRoleOption> _roles = [];
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private List<StaffMemberOption> _matches = [];
    [ObservableProperty] private StaffMemberOption? _selectedMember;
    [ObservableProperty] private string _avatarId = "";
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private string _avatarStatus = "";
    [ObservableProperty] private List<AvatarReviewRow> _avatars = [];
    [ObservableProperty] private AvatarReviewRow? _selectedAvatar;
    [ObservableProperty] private bool _watchlistOnly;
    public ObservableCollection<StaffMemberOption> Individuals { get; } = [];

    public StaffActivityViewModel(IVRChatApiService api, ISettingsService settings, ICacheService cache, string? logDirectory = null)
    {
        _api = api;
        _settings = settings;
        _cache = cache;
        _logDirectory = logDirectory ?? LocalEncounterHistoryReader.DefaultDirectory;
        _timer.Tick += async (_, _) => await RefreshCoreAsync(false);
    }

    public void ChangeGroup(string? id)
    {
        _timer.Stop();
        _scope.Cancel();
        _scope.Dispose();
        _scope = new();
        _reader = new();
        _group = string.IsNullOrEmpty(id) ? null : _settings.GetGroupConfig(id);
        _roster = []; _staff = []; _visits = []; _events = []; _references = [];
        _asOf = DateTime.UtcNow;
        LastRefreshUtc = null;
        Busy = _rolesLoaded = false;
        _scanSummary = null;
        WatchlistOnly = false;
        SelectedStaff = null; SelectedMember = null; SelectedAvatar = null;
        Query = AvatarId = Note = RosterStatus = "";
        Matches = []; Roles = []; Individuals.Clear();
        Report = new([], TimeSpan.Zero);
        Status = "Select a managed group.";
        AvatarStatus = "Scan local logs for avatar IDs referenced during visits to this group.";
        Avatars = [];
        if (_group == null) return;
        foreach (var (user, name) in _group.StaffMembers) Individuals.Add(new(user, name));
        Roles = _group.StaffRoles.Select(r => new StaffRoleOption(r.Key, r.Value, true)).ToList();
        UpdateAvatars();
        Status = "Choose roles or people under Staff setup to start a report.";
        if (Configured && !Paused)
        {
            _timer.Start();
            _ = RefreshCoreAsync(false);
        }
        else if (Configured) Status = "Automatic refresh paused in Activity centre.";
    }

    public async Task OpenAsync()
    {
        var group = _group;
        var token = _scope.Token;
        if (group == null) return;
        if (!_rolesLoaded)
        {
            try
            {
                var roles = await _api.GetGroupRolesAsync(group.GroupId);
                if (token.IsCancellationRequested) return;
                var choices = Roles.ToDictionary(r => r.Id, r => r.Selected);
                var all = roles.Where(r => ApprovalPublisher.Id(r.RoleId, "grol"))
                    .Select(r => new StaffRoleOption(r.RoleId, r.Name, choices.GetValueOrDefault(r.RoleId))).ToList();
                _rolesLoaded = all.Count > 0;
                Roles = all.Concat(Roles).DistinctBy(r => r.Id).OrderBy(r => r.Name).ToList();
            }
            catch (Exception) { if (token.IsCancellationRequested) return; }
        }
        if (!Paused || !Configured) await RefreshCoreAsync(false);
    }

    private DateTime FromUtc => _asOf.ToLocalTime().Date.AddDays(Period switch { 0 => 0, 2 => -29, _ => -6 }).ToUniversalTime();
    partial void OnPeriodChanged(int value) { UpdateReport(); UpdateAvatars(); }
    partial void OnWatchlistOnlyChanged(bool value) => UpdateAvatars();
    partial void OnQueryChanged(string value) => FilterRoster();

    private void FilterRoster()
    {
        var query = Query.Trim();
        var selected = SelectedMember?.Id;
        Matches = query.Length == 0 ? [] : _roster.Where(m => InstanceOpeners.IsUserId(m.UserId) &&
            (m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) || m.UserId.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Select(m => new StaffMemberOption(m.UserId.ToLowerInvariant(), m.DisplayName))
            .DistinctBy(m => m.Id).Take(25).ToList();
        SelectedMember = Matches.Count == 1 ? Matches[0] : Matches.FirstOrDefault(m => m.Id == selected);
    }

    [RelayCommand]
    private void AddMember()
    {
        if (SelectedMember == null || !Matches.Contains(SelectedMember))
        {
            Status = "Choose a match from the saved roster. Refresh Members if a name is missing.";
            return;
        }
        if (!Individuals.Any(m => m.Id == SelectedMember.Id)) Individuals.Add(SelectedMember);
        Query = "";
        Status = "Choose Save team to apply your changes.";
    }

    [RelayCommand]
    private void AddMe()
    {
        if (!InstanceOpeners.IsUserId(_api.CurrentUserId) || !_api.IsLoggedIn || _group == null) return;
        var id = _api.CurrentUserId!.ToLowerInvariant();
        if (!Individuals.Any(m => m.Id == id)) Individuals.Add(new(id, _api.CurrentUserDisplayName ?? "My account"));
        Status = "Choose Save team to apply your changes.";
    }

    [RelayCommand]
    private void RemoveMember(StaffMemberOption member) => Individuals.Remove(member);

    [RelayCommand]
    private async Task SaveTeamAsync()
    {
        if (_group == null || Busy || _api.CurrentGroupId != _group.GroupId) return;
        var group = _group;
        var previous = (group.StaffRoles, group.StaffMembers);
        group.StaffRoles = Roles.Where(r => r.Selected).ToDictionary(r => r.Id, r => r.Name);
        group.StaffMembers = Individuals.ToDictionary(m => m.Id, m => m.Name);
        if (!_settings.TrySave())
        {
            (group.StaffRoles, group.StaffMembers) = previous;
            Status = "Could not save the team. The previous selection still applies.";
            return;
        }
        if (Configured && !Paused) _timer.Start(); else _timer.Stop();
        Tab = 0;
        await RefreshCoreAsync(false);
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        _rolesLoaded = false;
        return Paused && Configured ? RefreshCoreAsync(false) : OpenAsync();
    }

    [RelayCommand]
    private Task ScanAvatarsAsync() => RefreshCoreAsync(true);

    private async Task RefreshCoreAsync(bool avatars)
    {
        var group = _group;
        if (Busy || group == null || _api.CurrentGroupId != group.GroupId) return;
        Busy = true;
        var token = _scope.Token;
        var groupId = group.GroupId;
        var reader = _reader;
        try
        {
            var roster = await _cache.LoadAsync<List<GroupMember>>($"group_members_{groupId}") ?? [];
            if (token.IsCancellationRequested) return;
            _roster = roster;
            RosterStatus = roster.Count == 0 ? "No saved roster. Use Members → Refresh to enable role and name matching."
                : $"{roster.Count:N0} saved members. Use Members → Refresh after role changes.";
            if (!_rolesLoaded && Roles.Count == 0) RosterStatus += " No roles available. Check permissions and refresh.";
            if (!string.IsNullOrWhiteSpace(Query)) FilterRoster();
            var staff = new Dictionary<string, string>(group.StaffMembers);
            foreach (var member in roster)
                if (member.RoleIds?.Any(group.StaffRoles.ContainsKey) == true && InstanceOpeners.IsUserId(member.UserId))
                    staff[member.UserId.ToLowerInvariant()] = member.DisplayName;

            var now = DateTime.UtcNow;
            var month = now.ToLocalTime().Date.AddDays(-29).ToUniversalTime();
            var floor = group.StaffHistoryFromUtc is { } reset && reset > month ? reset : month;
            var scan = new GroupLogScan([], [], 0, 0);
            if (staff.Count > 0 || avatars)
            {
                Status = "Reading local group visits…";
                scan = await Task.Run(() => reader.Scan(_logDirectory, groupId, staff.Keys.ToHashSet(), month, now, avatars, token), token);
                if (token.IsCancellationRequested) return;
            }
            var history = await _cache.LoadAsync<List<StaffVisit>>(Key(groupId)) ?? [];
            if (token.IsCancellationRequested) return;
            var visits = StaffActivityReport.Merge(history, scan.Visits, floor, now);
            if (!history.SequenceEqual(visits)) await _cache.SaveAsync(Key(groupId), visits);
            if (token.IsCancellationRequested) return;
            var events = staff.Count == 0 ? [] :
                await _cache.SearchAuditLogsAsync(groupId, eventType: "group.instance.", fromDate: month.AddDays(-1));
            if (token.IsCancellationRequested) return;
            var previousDay = _asOf.ToLocalTime().Date;
            _asOf = now;
            LastRefreshUtc = now;
            _staff = staff; _visits = visits; _events = events;
            UpdateReport();
            if (avatars)
            {
                _references = scan.References;
                _scanSummary = $"{scan.Files} logs · {scan.Skipped} unreadable · {now.ToLocalTime():dd MMM HH:mm}";
            }
            if (avatars || previousDay != now.ToLocalTime().Date) UpdateAvatars();
            Status = !Configured ? "Choose roles or people under Staff setup to start a report."
                : staff.Count == 0 ? "No matching staff in the saved roster. Use Members → Refresh."
                : $"Updated {now.ToLocalTime():HH:mm:ss}  ·  {(Paused ? "Paused" : "Every 60s")}  ·  {staff.Count:N0} staff  ·  {scan.Files} local logs" +
                  (scan.Skipped > 0 ? $"  ·  {scan.Skipped} unreadable" : "") +
                  (events.Count == 10000 ? "  ·  Audit history truncated" : "") +
                  (roster.Count == 0 && group.StaffRoles.Count > 0 ? "  ·  Role roster unavailable" : "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                Status = "Refresh failed. Check access to local logs and the saved roster.";
                if (avatars) AvatarStatus = "Scan failed. Previous results may be out of date.";
                LoggingService.Warn("STAFF", $"Refresh failed ({ex.GetType().Name}).");
            }
        }
        finally { if (!token.IsCancellationRequested) Busy = false; }
    }

    private void UpdateReport()
    {
        if (_group == null) return;
        var id = SelectedStaff?.Id;
        var from = FromUtc;
        if (_group.StaffHistoryFromUtc is { } reset && reset > from) from = reset;
        Report = StaffActivityReport.Build(_group.GroupId, _staff, _visits, _events, from, _asOf);
        SelectedStaff = Report.Rows.FirstOrDefault(r => r.Id == id) ?? Report.Rows.FirstOrDefault();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (_group == null || Busy || MessageBox.Show("Clear saved staff time for this group and exclude earlier visits from future reports? VRChat logs and group audits will remain unchanged.",
            "Clear staff history", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var group = _group;
        var token = _scope.Token;
        var old = group.StaffHistoryFromUtc;
        group.StaffHistoryFromUtc = DateTime.UtcNow;
        if (!_settings.TrySave()) { group.StaffHistoryFromUtc = old; Status = "Could not save the reset date."; return; }
        Busy = true;
        _asOf = DateTime.UtcNow;
        _visits.Clear();
        UpdateReport();
        try
        {
            await _cache.DeleteAsync(Key(group.GroupId));
            if (!token.IsCancellationRequested) Status = "Staff history cleared for this group.";
        }
        catch { if (!token.IsCancellationRequested) Status = "Older records hidden. Saved history could not be deleted."; }
        finally { if (!token.IsCancellationRequested) Busy = false; }
    }

    [RelayCommand]
    private void Export()
    {
        if (Report.Rows.Count == 0) { Status = "Choose a team before exporting."; return; }
        var report = Report;
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"staff-{FromUtc.ToLocalTime():yyyyMMdd}-{_asOf.ToLocalTime():yyyyMMdd}.csv", Filter = "CSV files|*.csv" };
        if (dialog.ShowDialog() != true) return;
        try { File.WriteAllText(dialog.FileName, report.Csv(), new UTF8Encoding(true)); Status = "Staff summary exported."; }
        catch (Exception) { Status = "Could not write the CSV. Check the destination and try again."; }
    }

    partial void OnSelectedAvatarChanged(AvatarReviewRow? value)
    {
        if (value == null) return;
        AvatarId = value.Id;
        Note = value.Note ?? "";
    }

    private void UpdateAvatars()
    {
        if (_group == null) return;
        var list = _group.AvatarWatchlist;
        var refs = _references.Where(r => r.SeenUtc >= FromUtc).ToLookup(r => r.Id);
        Avatars = list.Keys.Union(refs.Select(g => g.Key))
            .Where(id => !WatchlistOnly || list.ContainsKey(id))
            .Select(id => new AvatarReviewRow(id, list.GetValueOrDefault(id), refs[id].Count(), refs[id].Max(r => (DateTime?)r.SeenUtc)))
            .OrderByDescending(a => a.Note != null && a.References > 0)
            .ThenByDescending(a => a.LastUtc).ThenBy(a => a.Id).ToList();
        if (_scanSummary != null)
            AvatarStatus = _scanSummary + $"  |  {refs.Count} IDs  ·  {list.Keys.Count(id => refs.Contains(id))} watchlist matches";
    }

    [RelayCommand] private void WatchAvatar() => SetWatch(true);
    [RelayCommand] private void RemoveAvatar() => SetWatch(false);
    private void SetWatch(bool add)
    {
        if (_group == null || Busy || _api.CurrentGroupId != _group.GroupId) return;
        var id = AvatarId.Trim().ToLowerInvariant();
        if (!ApprovalPublisher.Id(id, "avtr")) { AvatarStatus = "Enter a complete avtr_ ID or select a result."; return; }
        var previous = _group.AvatarWatchlist;
        var next = new Dictionary<string, string>(previous);
        if (add) next[id] = string.IsNullOrWhiteSpace(Note) ? "Review" : Note.Trim();
        else if (!next.Remove(id)) { AvatarStatus = "That ID is not on this group's list."; return; }
        _group.AvatarWatchlist = next;
        if (!_settings.TrySave()) { _group.AvatarWatchlist = previous; AvatarStatus = "Watchlist changes could not be saved."; return; }
        AvatarStatus = add ? "Watchlist saved for this group." : "Removed from this group's watchlist.";
        UpdateAvatars();
        SelectedAvatar = null;
        AvatarId = Note = "";
    }
}
