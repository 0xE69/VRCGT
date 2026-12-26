using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed partial class InstanceHistoryViewModel(MainViewModel main, IVRChatApiService api,
    ICacheService cache, string? logDirectory = null) : ObservableObject
{
    private string? _group;
    private InstanceLogReader _reader = new();
    private CancellationTokenSource _lifetime = new();
    private InstanceArchive _archive = new();
    private readonly SemaphoreSlim _gate = new(1);
    private readonly HashSet<string> _attempted = [];
    private List<HistoryRoom> _all = [];

    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _status = "Select a group to load its instance history.";
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _filter = "All states";
    [ObservableProperty] private List<HistoryRoom> _rows = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanReopen))] private HistoryRoom? _selected;
    [ObservableProperty] private string _count = "";
    public string[] States { get; } = ["All states", "Open", "Closed", "Unknown"];
    internal async Task<List<string>?> TimelineAsync()
    {
        var room=Selected;
        var group=_group;
        if(room==null || group==null || group!=main.GroupId) return null;
        var notes=await cache.LoadAsync<List<CloserNote>>("closer_notes_"+group)??[];
        var visits=await cache.LoadAsync<List<StaffVisit>>("staff_visits_v1_"+group)??[];
        if(room!=Selected || group!=main.GroupId || !_all.Contains(room)) return null;
        var reset=main.ManagedGroups.FirstOrDefault(g=>g.GroupId==group)?.StaffHistoryFromUtc??DateTime.MinValue;
        var until=_all.Where(r=>r.Address.Key==room.Address.Key && r.OpenedUtc>room.OpenedUtc)
            .Select(r=>r.OpenedUtc).Min()??DateTime.UtcNow;
        return room.Timeline(visits.Where(v=>v.StartUtc>=reset),notes,until);
    }

    public bool CanReopen => Selected is { Live: false } && main.InstanceCreatorVM != null;

    public void ChangeGroup(string? group)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new();
        _reader = new();
        _archive = new();
        _attempted.Clear();
        _group = group;
        Busy = false;
        Selected = null;
        _all = [];
        Rows = [];
        Count = Query = "";
        Filter = States[0];
        Status = "Select a group to load its instance history.";
    }

    private bool Current(string? group, CancellationToken token) =>
        !token.IsCancellationRequested && group == _group && group == main.GroupId;

    public Task OpenAsync() => Busy ? Task.CompletedTask : ReadAsync(syncAudit: false);

    [RelayCommand]
    private Task RefreshAsync() => ReadAsync(syncAudit: true);

    private async Task ReadAsync(bool syncAudit)
    {
        var group = _group;
        var token = _lifetime.Token;
        if (Busy || !VrcId.Is(group, "grp") || !Current(group, token)) return;
        Busy = true;
        Status = "Reading saved audit events and local VRChat logs…";
        try
        {
            await _gate.WaitAsync(token);
            try
            {
                var key = "instance_history_v1_" + group;
                var archive = await cache.LoadAsync<InstanceArchive>(key) ?? new();
                if (!Current(group, token)) return;
                var audit = await cache.SearchAuditLogsAsync(group!, eventType: "group.instance.");
                token.ThrowIfCancellationRequested();
                var auditStatus = "Saved audit";
                if (syncAudit)
                {
                    Status = "Checking recent opening and closing events…";
                    try
                    {
                        audit.AddRange(InstanceHistory.AuditPage(await api.GetInstanceCreationsAsync(group!), group!));
                        token.ThrowIfCancellationRequested();
                        audit.AddRange(InstanceHistory.AuditPage(await api.GetInstanceClosuresAsync(group!), group!));
                        auditStatus = "Audit updated";
                    }
                    catch (Exception) when (!token.IsCancellationRequested)
                    {
                        auditStatus = "Audit unavailable · saved events";
                    }
                    token.ThrowIfCancellationRequested();
                }
                var reader = _reader;
                RoomScan scan;
                try { scan = await Task.Run(() => reader.Scan(logDirectory ?? LocalEncounterHistoryReader.DefaultDirectory, group!, token), token); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { scan = new([], 0, 1); }
                token.ThrowIfCancellationRequested();
                var offline = false;
                List<GroupInstanceDetails> active;
                Status = "Checking open instances…";
                try { active = await api.GetGroupInstancesAsync(group!); }
                catch { offline = true; active = []; }
                if (!Current(group, token)) return;
                var rooms = await Task.Run(() =>
                {
                    archive.Merge(scan);
                    return InstanceHistory.Build(group!, audit, archive, active, DateTime.UtcNow);
                }, token);
                if (!Current(group, token)) return;
                _archive = archive;
                _attempted.Clear();
                SetRows(rooms);
                var logs = scan.Files == 0 ? "No local logs found" : $"{scan.Files} local files";
                Status = $"{(offline ? "Live check unavailable" : $"Checked {DateTime.Now:HH:mm}")}   ·   {auditStatus}   ·   {logs}" +
                    (scan.Skipped > 0 ? $"   ·   {scan.Skipped} skipped" : "") + "   ·   Local time";
                await cache.SaveAsync(key, archive);
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (Current(group, token)) Status = "History refresh incomplete. Check the database and retry.";
            Console.WriteLine($"[HISTORY] Refresh failed ({ex.GetType().Name})");
        }
        finally { if (Current(group, token)) Busy = false; }

        if (Current(group, token)) await LoadWorldsAsync(8);
    }

    partial void OnQueryChanged(string value) => ApplyFilter();
    partial void OnFilterChanged(string value) => ApplyFilter();
    partial void OnSelectedChanged(HistoryRoom? value)
    {
        if (!Busy && value is { World: null }) _ = LoadWorldsAsync(1);
    }

    public void SetRows(IEnumerable<HistoryRoom> rooms)
    {
        _all = rooms.ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var term = Query.Trim();
        bool Match(string? text) => text?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        var before = Selected;
        Rows = _all.Where(r => (Filter == States[0] || r.State == Filter) &&
            (term == "" || Match(r.WorldName) || Match(r.Address.WorldId) || Match(r.Summary) || Match(r.Opener)
            || Match(r.OpenerId) || r.Joins.Any(j => Match(j.Name) || Match(j.UserId)))).ToList();
        Count = $"{Rows.Count} of {_all.Count} instances";
        Selected = Rows.FirstOrDefault(r => r.Address.Key == before?.Address.Key && r.OpenedUtc == before.OpenedUtc)
            ?? Rows.FirstOrDefault();
    }

    // Fetch a small initial batch. Give newly selected rooms priority without parallel API requests.
    private async Task LoadWorldsAsync(int limit)
    {
        var group = _group;
        var token = _lifetime.Token;
        if (!Current(group, token) || group == null) return;
        try
        {
            await _gate.WaitAsync(token);
            try
            {
                var changed = false;
                for (int i = 0; i < limit && Current(group, token); i++)
                {
                    var next = Rows.Prepend(Selected).FirstOrDefault(r => r is { World: null } &&
                        !_attempted.Contains(r.Address.WorldId) && VrcId.Is(r.Address.WorldId, "wrld"));
                    if (next == null) break;
                    var id = next.Address.WorldId;
                    _attempted.Add(id);
                    var world = await api.GetWorldAsync(id);
                    if (!Current(group, token)) return;
                    if (world?.Id != id || string.IsNullOrWhiteSpace(world.Name)) break;
                    _archive.Worlds[id] = world;
                    foreach (var r in _all.Where(r => r.Address.WorldId == id)) r.World = world;
                    changed = true;
                    if (i + 1 < limit) await Task.Delay(750, token);
                }
                if (changed && Current(group, token))
                {
                    await cache.SaveAsync("instance_history_v1_" + group, _archive);
                    if (Current(group, token) && Query.Length > 0) ApplyFilter();
                }
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Console.WriteLine($"[HISTORY] World metadata unavailable ({ex.GetType().Name})"); }
    }

    [RelayCommand]
    private void QuickReopen()
    {
        if (!CanReopen || Selected is not { } room || !_all.Contains(room) || _group != main.GroupId ||
            !VrcId.Is(_group, "grp") || !VrcId.Is(room.Address.WorldId, "wrld")) return;
        main.InstanceCreatorVM!.PrepareReopen(room);
        main.SelectModuleCommand.Execute("InstanceCreator");
    }
}
