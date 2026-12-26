using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed partial class DashboardViewModel(MainViewModel main, IVRChatApiService api, ICacheService cache,
    ISecurityMonitorService security, ICalendarEventService? calendar = null) : ObservableObject
{
    [ObservableProperty] private string _nextEvents = "—";
    [ObservableProperty] private string _staffCoverage = "—";
    [ObservableProperty] private string _openCases = "—";
    internal Func<VRCGroupTools.Data.AppDbContext> OpenHistory { get; set; } = () => new();
    public MainViewModel Main { get; } = main;
    [ObservableProperty] private string _background = "Checking…";
    [ObservableProperty] private string _backgroundNote = "View activity";
    [ObservableProperty] private string _refreshProblem = "";
    private int _generation;
    private string? _group;
    private DateTimeOffset? _lastSuccess;
    private DateTimeOffset? _checked;
    public DateTime? LastCheckUtc => _checked?.UtcDateTime;
    public DateTime? NextCheckUtc { get; private set; }
    private List<GroupSample> _samples = [];
    private List<AuditLogEntry>? _audit;
    private int? _count;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(5) };
    [ObservableProperty] private string _members = "—";
    [ObservableProperty] private string _online = "—";
    [ObservableProperty] private string _occupancy = "Waiting for data";
    [ObservableProperty] private string _rooms = "—";
    [ObservableProperty] private string _requests = "—";
    [ObservableProperty] private string _incidents = "—";
    [ObservableProperty] private string _change = "No prior day saved";
    [ObservableProperty] private string _connection = "Not checked";
    [ObservableProperty] private string _lastContact = "No successful check";
    [ObservableProperty] private string _status = "Select a managed group to get started.";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private int _metric;
    [ObservableProperty] private int _period;
    [ObservableProperty] private VrcMemberHistory _history = new([]);
    [ObservableProperty] private string _source = "";
    [ObservableProperty] private string _empty = "No observations yet";
    [ObservableProperty] private bool _automatic = true;

    partial void OnMetricChanged(int value) => Plot();
    partial void OnPeriodChanged(int value) => Plot();
    partial void OnAutomaticChanged(bool value) => SetVisible(Main.CurrentModule == "Dashboard");

    public void SetVisible(bool visible)
    {
        _timer.Stop();
        NextCheckUtc = null;
        _timer.Tick -= OnTick;
        if (!visible || string.IsNullOrEmpty(_group)) return;
        if (Automatic)
        {
            _timer.Tick += OnTick;
            _timer.Start();
            NextCheckUtc = DateTime.UtcNow + _timer.Interval;
            if (_checked == null || DateTimeOffset.Now - _checked >= TimeSpan.FromMinutes(1)) _ = RefreshAsync();
        }
        Plot();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        if (!Automatic || Main.CurrentModule != "Dashboard") return;
        NextCheckUtc = DateTime.UtcNow + _timer.Interval;
        _ = RefreshAsync();
    }

    public void ChangeGroup(string? id)
    {
        NextEvents = StaffCoverage = OpenCases = "—";
        _generation++;
        _group = id;
        Busy = false;
        _lastSuccess = _checked = null;
        _count = null;
        _audit = null;
        _samples = [];
        Members = Online = Rooms = Requests = Incidents = "—";
        Occupancy = "Waiting for data";
        Connection = "Not checked";
        RefreshProblem = "";
        LastContact = "No successful check";
        Status = string.IsNullOrEmpty(id) ? "Select a managed group to get started."
            : Automatic ? "Ready to refresh." : "Automatic refresh paused. Choose Refresh for a snapshot.";
        Plot();
        SetVisible(Main.CurrentModule == "Dashboard");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var group = _group;
        if (Busy || string.IsNullOrWhiteSpace(group) || api.CurrentGroupId != group || Main.GroupInfoVM == null) return;
        if (GroupAccess.ParseId(group) != group)
        {
            Connection = "Invalid group ID";
            RefreshProblem = GroupAccess.InvalidGroup;
            Status = "Check the active group";
            _checked = DateTimeOffset.Now;
            LoggingService.Warn("DASHBOARD", "Invalid group ID");
            return;
        }
        var generation = _generation;
        bool Current() => generation == _generation && api.CurrentGroupId == group;
        Busy = true;
        Status = "Checking group activity…";
        RefreshProblem = "";
        var problems = new List<(string Area, string Reason)>();
        var checks = 0;
        bool saved = true;
        void Success()
        {
            _lastSuccess = DateTimeOffset.Now;
            checks++;
        }
        try
        {
            var key = $"dashboard_hours_v1_{group}";
            List<GroupSample>? samples = null;
            try { samples = await cache.LoadAsync<List<GroupSample>>(key); }
            catch { saved = false; }
            if (!Current()) return;
            await Main.GroupInfoVM.RefreshCommand.ExecuteAsync(null);
            if (!Current()) return;
            var info = Main.GroupInfoVM.LatestProfile;
            GroupSample? fresh = null;
            _count = null;
            Members = Online = "—";
            if (info?.Id == group)
            {
                Success();
                _count = info.HasMemberCount ? info.MemberCount : null;
                fresh = new(DateTimeOffset.Now, _count, info.HasOnlineCount ? info.OnlineCount : null);
                Members = _count?.ToString("N0") ?? "—";
                Online = fresh.Online?.ToString("N0") ?? "—";
            }
            else problems.Add(("Group info", string.IsNullOrEmpty(Main.GroupInfoVM.ErrorMessage)
                ? "Check the group ID." : Main.GroupInfoVM.ErrorMessage));
            _samples = DashboardHistory.Merge(samples ?? _samples, fresh, DateTimeOffset.Now);
            if (fresh != null && saved)
            {
                try { await cache.SaveAsync(key, _samples); }
                catch { saved = false; }
                if (!Current()) return;
            }
            Plot();
            if (Main.SelectedGroup is { } selected && selected.GroupId == group)
            {
                var shift = await ShiftHandover.LoadAsync(selected, cache, calendar, OpenHistory);
                if (!Current()) return;
                (NextEvents, StaffCoverage, OpenCases) = (shift.Events, shift.Coverage, shift.Cases);
            }
            var rooms = await Read(() => api.GetGroupInstancesAsync(group), reason => problems.Add(("Instances", reason)));
            if (!Current()) return;
            if (rooms != null) Success();
            Rooms = rooms?.Count.ToString("N0") ?? "—";
            Occupancy = rooms == null || rooms.Any(r => !r.HasUserCount) ? "Occupancy unavailable"
                : $"{rooms.Sum(r => (long)r.UserCount):N0} in instances";
            var requests = await Read(() => api.GetGroupJoinRequestsAsync(group), reason => problems.Add(("Join requests", reason)));
            if (!Current()) return;
            if (requests != null) Success();
            Requests = requests?.Count.ToString("N0") ?? "—";
            var incidents = await Read(() => security.GetRecentIncidentsAsync(group, 30));
            if (!Current()) return;
            Incidents = incidents?.Count(i => i.GroupId == group && !i.IsResolved).ToString("N0") ?? "—";
            var logs = await Read(() => cache.SearchAuditLogsAsync(group, eventType: "group.user.",
                fromDate: DateTime.Today.AddDays(-29).ToUniversalTime()));
            if (!Current()) return;
            _audit = logs;
            _checked = DateTimeOffset.Now;
            RefreshProblem = string.Join("  ·  ", problems.GroupBy(p => p.Reason)
                .Select(issue => $"{string.Join(", ", issue.Select(p => p.Area))} — {issue.Key}"));
            Connection = checks switch { 3 => "Connected", 0 => "Unavailable", _ => $"{checks}/3 checks passed" };
            LastContact = _lastSuccess is { } last ? $"Last success {last:dd MMM HH:mm:ss}" : "No successful check";
            Status = $"Checked {_checked:HH:mm:ss}" + (checks < 3 || incidents == null || logs == null ? "  ·  Some data unavailable" : "")
                + (saved ? "" : "  ·  History save failed");
            Plot();
        }
        catch (Exception e)
        {
            if (Current())
            {
                _checked = DateTimeOffset.Now;
                Status = "Refresh failed";
                RefreshProblem = GroupAccess.Explain(e);
                Connection = "Check failed";
            }
            LoggingService.Warn("DASHBOARD", e.GetType().Name);
        }
        finally { if (generation == _generation) Busy = false; }
    }

    private static async Task<T?> Read<T>(Func<Task<T>> query, Action<string>? report = null) where T : class?
    {
        try { return await query(); }
        catch (Exception ex)
        {
            var reason = GroupAccess.Explain(ex);
            report?.Invoke(reason);
            LoggingService.Warn("DASHBOARD", $"{reason} {ex.GetType().Name}");
            return null;
        }
    }

    public void Plot()
    {
        var now = DateTimeOffset.Now;
        var start = now.LocalDateTime.Date.AddDays(Period == 0 ? -6 : -29);
        var stats = _group == null ? null : Main.GroupInfoVM?.Statistics;
        var members = DashboardHistory.Members(_samples, stats?.GroupId == _group ? stats?.History : null, now);
        Change = DashboardHistory.Change(members, _count, now.LocalDateTime.Date);
        if (Metric is 1 or 2)
        {
            History = DashboardHistory.Events(_audit ?? [], Metric == 1 ? "group.user.join" : "group.user.leave", start, now.LocalDateTime);
            Source = _audit == null ? "Saved audit unavailable" :
                $"{History.Points!.Sum(p => p.Members):N0} recorded  ·  Local audit entries only" +
                (_audit.Count >= 10000 ? "  ·  Partial history" : "");
            Empty = "No matching audit entries saved for this period";
        }
        else
        {
            var online = Metric == 3;
            var points = online ? _samples.Where(s => s.Online.HasValue)
                .Select(s => new MemberHistoryPoint(s.At.ToUnixTimeSeconds(), s.Online)) : members.AsEnumerable();
            History = new(points.Where(p => p.Timestamp >= new DateTimeOffset(start).ToUnixTimeSeconds()).ToList());
            Source = online ? "Online members  ·  Hourly readings on this PC" : "Membership  ·  Public history and local readings";
            if (History.Points is { Count: > 0 } readings)
                Source += $"  ·  Latest {DateTimeOffset.FromUnixTimeSeconds(readings.Max(p => p.Timestamp)).LocalDateTime:g}";
            Empty = "No saved readings for this period";
        }
    }
}
