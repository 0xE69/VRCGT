using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public sealed class InsightsDesk : UserControl
{
    private readonly MainViewModel _main;
    private readonly ComboBox _period = new() { ItemsSource = new[] { "Today", "7 days", "30 days", "90 days", "365 days" }, SelectedIndex = 2, Width = 115 };
    private readonly ComboBox _filter = new() { ItemsSource = new[] { "All rooms", "At capacity", "No staff seen", "Open 2h+", "Queue enabled" }, SelectedIndex = 0, Width = 155 };
    private readonly TextBlock _status = Label("", 12);
    private readonly TextBlock _retention = Label("", 12);
    private readonly TextBlock _summary = Label("", 12);
    private readonly TextBlock[] _metrics = Enumerable.Range(0, 4).Select(_ => Label("—", 20, "VrcText")).ToArray();
    private readonly Button _export = new() { Content = "Export daily CSV", IsEnabled = false };
    private readonly Button _refresh = new() { Content = "Refresh", Margin = new(8,0,0,0) };
    private readonly MemberHistoryChart _chart = new() { Height = 146 };
    private readonly TabControl _tabs = new();
    private readonly DataGrid _days = Table(("Date","Date",94),("Members","Members",90),("Joins","Joins",68),
        ("Leaves","Leaves",72),("Kicks","Kicks",64),("Bans","Bans",64),("Warns","Warnings",70),
        ("Invites","Invites",70),("Visits","Visits",66),("Staff h","StaffHours",80));
    private readonly DataGrid _worlds = Table(("World","Name",0),("Visits","Visits",95),("Rooms","Rooms",95),("Peak hour","Peak",120));
    private readonly DataGrid _live = Table(("World","Name",0),("Players","Population",90),("Opened by","Opener",135),
        ("Age","Age",78),("Staff","Staff",116),("Room / access","Details",185));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly Dictionary<string, WorldInfo> _worldCache = [];
    private string? _roomStatus;
    private int _generation;
    private GroupInsights? _report;
    private string? _group;

    public InsightsDesk(MainViewModel main)
    {
        _main = main;
        SetResourceReference(ForegroundProperty, "VrcText");
        var root = new DockPanel();
        Content = root;
        var toolbar = new DockPanel { Margin = new(0,0,0,10) };
        Top(root, toolbar);
        DockPanel.SetDock(_refresh, Dock.Right);
        DockPanel.SetDock(_export, Dock.Right);
        toolbar.Children.Add(_refresh);
        toolbar.Children.Add(_export);
        _period.Margin = new(0,0,12,0);
        toolbar.Children.Add(_period);
        toolbar.Children.Add(_status);
        var stats = new UniformGrid { Columns = 4, Margin = new(0,0,-8,10) };
        Top(root, stats);
        var titles = new[] { "Member change", "Recorded visits", "Peak local hour", "Joined after invite" };
        for (var i = 0; i < titles.Length; i++)
        {
            var stack = new StackPanel();
            stack.Children.Add(Label(titles[i],12));
            stack.Children.Add(_metrics[i]);
            var card = DialogLayout.Card(stack);
            card.Margin = new(0,0,8,0);
            stats.Children.Add(card);
        }
        var timeline = new DockPanel();
        Top(timeline, _chart);
        _retention.Margin = new(0,8,0,8);
        Top(timeline, _retention);
        timeline.Children.Add(_days);
        AddTab("Growth & activity", timeline);
        var worlds = new DockPanel();
        Top(worlds, Label("Recorded arrivals from local Instance history. Repeat visits count. Hours are local.",12));
        worlds.Children.Add(_worlds);
        AddTab("Worlds", worlds);
        var rooms = new DockPanel();
        var fields = new DockPanel { Margin = new(0,0,0,8) };
        Top(rooms, fields);
        DockPanel.SetDock(_filter, Dock.Right);
        fields.Children.Add(_filter);
        fields.Children.Add(_summary);
        var note = Label("Staff seen in the last 5 minutes of local logs. Unobserved does not establish absence. Capacity uses world metadata.",12);
        note.Margin = new(0,8,0,0);
        DockPanel.SetDock(note, Dock.Bottom);
        rooms.Children.Add(note);
        var actions = new DockPanel { Margin = new(0,8,0,0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        rooms.Children.Add(actions);
        var preview = new Image { Width = 78, Height = 44, Stretch = System.Windows.Media.Stretch.UniformToFill, Margin = new(0,0,10,0) };
        preview.SetBinding(Image.SourceProperty, new Binding("SelectedItem.Room.Thumbnail") { Source = _live, TargetNullValue = null });
        actions.Children.Add(preview);
        var policy = new Button { Content = "Auto closer", Command = main.SelectModuleCommand, CommandParameter = "AutoCloser" };
        policy.Click += (_,_) => { if (Window.GetWindow(this) is OperationsWindow owner) owner.Close(); };
        DockPanel.SetDock(policy, Dock.Right);
        actions.Children.Add(policy);
        var review = new Button { Content = "Review history", IsEnabled = false, Margin = new(8,0,8,0) };
        DockPanel.SetDock(review, Dock.Right);
        actions.Children.Add(review);
        var selected = Label("Select a room for details.", 12);
        actions.Children.Add(selected);
        _live.SelectionChanged += (_,_) =>
        {
            review.IsEnabled = _live.SelectedItem is LiveInsight;
            selected.Text = _live.SelectedItem is LiveInsight live
                ? $"{live.Name}   ·   {live.Details}   ·   {live.Room.Opened}"
                : "Select a room for details.";
        };
        review.Click += (_,_) =>
        {
            if (_live.SelectedItem is not LiveInsight live || _group != main.GroupId || main.InstanceHistoryVM is not { } history) return;
            history.Query = live.Room.Address.Number;
            history.Filter = "Open";
            main.SelectModuleCommand.Execute("InstanceHistory");
            if (Window.GetWindow(this) is OperationsWindow owner) owner.Close();
        };
        rooms.Children.Add(_live);
        AddTab("Live instances", rooms);
        root.Children.Add(_tabs);
        _refresh.Click += (_,_) => _ = ReloadAsync();
        _export.Click += async (_,_) => await ExportAsync();
        _period.SelectionChanged += (_,_) => { if (IsVisible) _ = ReloadAsync(); };
        _filter.SelectionChanged += (_,_) => ShowRooms();
        _tabs.SelectionChanged += (_,e) =>
        {
            if (e.OriginalSource != _tabs || !IsVisible) return;
            if (_tabs.SelectedIndex == 2) _ = ReloadAsync();
        };
        _timer.Tick += (_,_) => { if (IsVisible && _tabs.SelectedIndex == 2 && _refresh.IsEnabled) _ = ReloadAsync(); };
        IsVisibleChanged += (_,_) =>
        {
            if (IsVisible)
            {
                main.PropertyChanged += Changed;
                _timer.Start();
                _ = ReloadAsync();
            }
            else
            {
                main.PropertyChanged -= Changed;
                _timer.Stop();
                Clear();
            }
        };
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.GroupId)) _ = ReloadAsync();
    }

    private static TextBlock Label(string text, int size, string brush = "VrcMuted")
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    private static void Top(DockPanel parent, UIElement child)
    {
        DockPanel.SetDock(child, Dock.Top);
        parent.Children.Add(child);
    }

    private void AddTab(string title, FrameworkElement content)
    {
        content.Margin = new(0,10,0,0);
        _tabs.Items.Add(new TabItem { Header = title, Content = content });
    }

    private static DataGrid Table(params (string Name, string Field, int Width)[] columns)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, EnableRowVirtualization = true, RowHeight = 38 };
        foreach (var c in columns)
            grid.Columns.Add(new DataGridTextColumn { Header = c.Name, Binding = new Binding(c.Field), MinWidth = c.Width == 0 ? 145 : 50,
                Width = c.Width == 0 ? new DataGridLength(1,DataGridLengthUnitType.Star) : new DataGridLength(c.Width) });
        return grid;
    }

    private void Clear()
    {
        _generation++;
        _group = null;
        _worldCache.Clear();
        _roomStatus = null;
        _report = null;
        _chart.History = null;
        _days.ItemsSource = _worlds.ItemsSource = _live.ItemsSource = null;
        _export.IsEnabled = false;
        _refresh.IsEnabled = true;
        foreach (var metric in _metrics) metric.Text = "—";
        _summary.Text = _retention.Text = _status.Text = "";
    }

    private async Task ReloadAsync()
    {
        var group = _main.GroupId;
        if (group != _group) Clear();
        if (string.IsNullOrWhiteSpace(group)) { _status.Text = "Select a group."; return; }
        var generation = ++_generation;
        bool Current() => generation == _generation && _main.GroupId == group;
        _refresh.IsEnabled = _export.IsEnabled = false;
        _status.Text = "Reading group data…";
        int days = _period.SelectedIndex switch { 0 => 1, 1 => 7, 3 => 90, 4 => 365, _ => 30 };
        var checkLive = _tabs.SelectedIndex == 2;
        try
        {
            var cache = App.Services.GetRequiredService<ICacheService>();
            var api = App.Services.GetRequiredService<IVRChatApiService>();
            var now = DateTime.UtcNow;
            var history = _main.GroupInfoVM?.Statistics is { } stats && stats.GroupId == group ? stats.History : null;
            var logs = await cache.SearchAuditLogsAsync(group, fromDate: now.ToLocalTime().Date.AddDays(1-days).ToUniversalTime());
            var archive = await cache.LoadAsync<InstanceArchive>("instance_history_v1_" + group) ?? new();
            var visits = await cache.LoadAsync<List<StaffVisit>>("staff_visits_v1_" + group) ?? [];
            if (!Current()) return;
            List<GroupInstanceDetails> active = [];
            var offline = false;
            if (checkLive)
            {
                try { active = await api.GetGroupInstancesAsync(group); }
                catch { offline = true; }
            }
            if (!Current()) return;
            var rooms = await Task.Run(() => InstanceHistory.Build(group, logs, archive, active, now));
            if (!Current()) return;
            foreach (var room in rooms.Where(r => r.Live && r.World == null))
                room.World = _worldCache.GetValueOrDefault(room.Address.WorldId);
            foreach (var id in rooms.Where(r => r.Live && r.World == null).Select(r => r.Address.WorldId).Distinct().Take(6))
            {
                try
                {
                    var world = await api.GetWorldAsync(id);
                    if (!Current()) return;
                    if (world?.Id == id)
                    {
                        _worldCache[id] = world;
                        foreach (var room in rooms.Where(r => r.Address.WorldId == id)) room.World = world;
                    }
                }
                catch { break; }
            }
            var report = await Task.Run(() => GroupInsights.Build(now, days, logs, rooms, visits, history));
            if (!Current()) return;
            _roomStatus = offline ? "Live instances unavailable. Retry when connected." :
                checkLive && active.Count > report.Live.Count ? "Some rooms could not be matched." : null;
            Present(report);
            _status.Text = $"Saved audit & logs  ·  {now.ToLocalTime():HH:mm}";
            if (offline) _summary.Text = "Live instances unavailable. Retry when connected.";
            else if (checkLive && active.Count > report.Live.Count) _summary.Text += "  ·  Some rooms could not be matched.";
        }
        catch
        {
            if (!Current()) return;
            Clear();
            _status.Text = "Group data unavailable. Check storage and retry.";
        }
        finally { if (Current()) _refresh.IsEnabled = true; }
    }

    public void Present(GroupInsights report)
    {
        _report = report;
        _group = _main.GroupId;
        _chart.History = report.History;
        _metrics[0].Text = report.Growth;
        _metrics[1].Text = report.Days.Sum(d => d.Visits).ToString("N0");
        _metrics[2].Text = report.Peak;
        _metrics[3].Text = report.FollowThrough;
        _retention.Text = $"No recorded exit after joining  ·  {report.Retention}\nLocal records can be incomplete. Later joins do not confirm invite acceptance.";
        _days.ItemsSource = report.Days.AsEnumerable().Reverse().ToList();
        _worlds.ItemsSource = report.Worlds;
        _export.IsEnabled = true;
        ShowRooms();
    }

    private void ShowRooms()
    {
        if (_report == null) return;
        var rooms = _report.Live.Where(x => x.Matches(_filter.SelectedIndex)).ToList();
        var previous = (_live.SelectedItem as LiveInsight)?.Room.Address.Key;
        _live.ItemsSource = rooms;
        _live.SelectedItem = rooms.FirstOrDefault(x => x.Room.Address.Key == previous) ?? rooms.FirstOrDefault();
        _summary.Text = _roomStatus ?? $"{rooms.Count} of {_report.Live.Count} rooms   ·   Refreshes every minute";
    }

    private async Task ExportAsync()
    {
        if (_report == null || _group != _main.GroupId) return;
        var report = _report;
        var dialog = new SaveFileDialog { FileName = "Group-activity.csv", Filter = "CSV files|*.csv" };
        if (dialog.ShowDialog() != true || report != _report || _group != _main.GroupId) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, report.Csv());
            if (report == _report) _status.Text = "Daily CSV exported.";
        }
        catch (Exception) { if (report == _report) _status.Text = "Could not write the CSV."; }
    }
}
