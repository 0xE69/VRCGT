using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public sealed class PeopleDesk : UserControl
{
    private readonly MainViewModel _main;
    private readonly string _group;
    private readonly PeopleRecords? _store;
    private readonly ICacheService _cache;
    private readonly IVRChatApiService _api;
    private readonly TextBlock _status = Label("Select a person or enter a full VRChat user ID.");
    private readonly TextBlock _profile = Label("");
    private readonly TextBox _detail = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        MaxHeight = 295, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(4) };
    private readonly TextBox _historySearch = Input("Event ID, name or reason", 255);
    private readonly CheckBox _moderation = new() { Content = "Moderation only", Margin = new(10, 10, 4, 4) };
    private readonly ComboBox _choices = new() { Width = 320, Margin = new(4), DisplayMemberPath = "Label",
        ToolTip = "Choose a local decision to review" };
    private readonly Button _link;
    private int _historyLimit = 200;
    private PeopleEvent[] _history = [];
    private readonly TextBlock _case = Label("");
    private readonly TextBlock _coverage = Label("");
    private readonly TextBox _query = Input("Name or user ID", 225);
    private readonly ComboBox _results = new() { Width = 240, DisplayMemberPath = "Label", Margin = new(4) };
    private readonly ComboBox _period = new() { ItemsSource = new[] { "7 days", "30 days" }, SelectedIndex = 0, Width = 108, Margin = new(4) };
    private readonly ComboBox _kind = new() { ItemsSource = new[] { "Note", "Report" }, SelectedIndex = 0, Width = 100, Margin = new(4) };
    private readonly TextBox _body = Input("Local note or incident description", 280, 2500);
    private readonly TextBox _avatar = Input("Optional avatar ID", 175);
    private readonly TextBox _target = Input("Presence hours", 90);
    private readonly TextBox _hosting = Input("Host hours", 90);
    private readonly TextBox _filter = Input("Filter by user, avatar or report text", 260);
    private readonly DatePicker _start = new() { Margin = new(4), Width = 130 };
    private readonly DatePicker _end = new() { Margin = new(4), Width = 130 };
    private readonly DataGrid _events = Table(("When", "Local time", 135), ("Source", "Source", 130), ("Summary", "Activity", 0));
    private readonly DataGrid _reports = Table(("When", "Filed", 134), ("State", "Status", 95), ("Subject", "User ID", 150), ("Summary", "Report", 0));
    private readonly DataGrid _team = Table(("Member", "Staff", 0), ("Observed", "Observed", 92), ("Hosting", "Hosting", 86), ("Visits", "Visits", 55),
        ("Warnings", "Warn", 54), ("Kicks", "Kick", 46), ("Bans", "Ban", 46), ("Leave", "Leave", 135), ("Progress", "Goals", 115));
    private readonly TabControl _tabs = new();
    private readonly Button _attach;
    private readonly StackPanel _content = new();
    private Dictionary<string, StaffLeave> _leave = [];
    private List<GroupMember> _roster = [];
    private List<PeopleRecord> _entries = [];
    private MemberRoleDirectory _roles = new([]);
    private string _user = "", _evidence = "";
    private bool _busy, _initialized;
    private bool Current => _store != null && _group == _main.GroupId && _group == _api.CurrentGroupId;

    public PeopleDesk(MainViewModel main) : this(main, () => new AppDbContext()) { }

    public PeopleDesk(MainViewModel main, Func<AppDbContext> open)
    {
        _main = main;
        _group = main.GroupId;
        if (VrcId.Is(_group, "grp")) _store = new(open, _group);
        _cache = App.Services.GetRequiredService<ICacheService>();
        _api = App.Services.GetRequiredService<IVRChatApiService>();
        _attach = ActionButton("Attach text", Attach);
        SetResourceReference(ForegroundProperty, "VrcText");
        var root = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        _content.Children.Add(_tabs);
        _tabs.SelectionChanged += (_,e) =>
        {
            if (e.OriginalSource != _tabs || !_initialized) return;
            _status.Text = _tabs.SelectedIndex switch
            {
                1 => "Measured attendance and hosting   ·   Select a staff member to review leave.",
                2 => "Local reports   ·   Select a report to review the description and evidence.",
                _ => "Member history   ·   Select a person or enter a full VRChat user ID."
            };
        };
        _body.AcceptsReturn = true;
        _body.TextWrapping = TextWrapping.Wrap;
        _body.MaxHeight = 100;
        _body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _query.TextChanged += (_, _) => Search();
        _filter.TextChanged += (_, _) => FilterReports();
        _link = ActionButton("Link decision", ChangeLink);
        _historySearch.TextChanged += (_, _) => FilterHistory();
        _moderation.Click += (_, _) => FilterHistory();
        _events.SelectionChanged += (_, _) => ShowEvent();
        ShowEvent();
        _reports.SelectionChanged += (_, _) => DescribeReport();
        _team.SelectionChanged += (_, _) =>
        {
            var leave = _team.SelectedItem is TeamResult row ? _leave.GetValueOrDefault(row.Id) : null;
            _start.SelectedDate = leave?.Start;
            _end.SelectedDate = leave?.End;
        };
        _period.SelectionChanged += (_, _) => Run(LoadTeam);
        Page("Member history",
            Line(_query, _results, ActionButton("Open member", Open), ActionButton("VRChat profile", Profile), ActionButton("Reload", Load)),
            _profile, Line(_historySearch, _moderation, ActionButton("Open receipt", OpenReceipt), ActionButton("Load 200 more", () => { _historyLimit += 200; return Open(); })), _events, _detail, Line(_choices, _link),
            Label("Save privately in this workspace. Reports are unverified and never trigger moderation."),
            Line(_kind, _body, _avatar, _attach, ActionButton("Save", Save)));
        Page("Staff goals",
            Line(_period, Label("Observed hours"), _target, Label("Host hours"), _hosting, ActionButton("Save goals", SaveGoals), ActionButton("Reload", LoadTeam)),
            _coverage, _team,
            Label("Review means both targets were observed. Check coverage and context before a promotion. Moderation counts cover local actions."),
            Line(Label("Leave"), _start, Label("to"), _end, ActionButton("Save leave", () => SetLeave(false)),
                ActionButton("Clear", () => SetLeave(true)), ActionButton("Profile", () => Go((_team.SelectedItem as TeamResult)?.Id))));
        Page("Safety reports",
            Line(_filter, ActionButton("Reload", Load), ActionButton("Case timeline", () => Go((_reports.SelectedItem as PeopleRecord)?.Subject))),
            _reports, _case, Line(ActionButton("Mark reviewed", () => Review("Reviewed")),
                ActionButton("Dismiss", () => Review("Dismissed")), ActionButton("Reopen", () => Review("Open"))),
            Label("Avatar IDs are supplied by reporters. A repeat report does not confirm misconduct."));
        Loaded += (_, _) =>
        {
            if (!Current) { Invalidate(); return; }
            if (!_initialized) Run(Load);
        };
        System.ComponentModel.PropertyChangedEventManager.AddHandler(main, GroupChanged, nameof(MainViewModel.GroupId));
    }
    private void GroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (_main.GroupId != _group) Invalidate();

    }

    private void Invalidate()
    {
        _content.Visibility = Visibility.Collapsed;
        _status.Text = "The group changed. Reopen People for the new group.";
    }

    public void FocusUser(string userId)
    {
        _tabs.SelectedIndex = 0;
        _query.Text = userId;
        if (IsLoaded && !_busy) Run(Open);
    }

    private async void Run(Func<Task> work)
    {
        if (_busy || !Current) return;
        _busy = true;
        _content.IsEnabled = false;
        _status.Text = "Reading local records…";
        try { await work(); }
        catch (ArgumentException ex) { _status.Text = ex.Message; }
        catch (Exception) { _status.Text = "Could not complete the operation. Check local storage and reload."; }
        finally
        {
            if (!Current) Invalidate();
            _busy = false;
            _content.IsEnabled = true;
        }
    }

    public async Task Load()
    {
        _roster = await _cache.LoadAsync<List<GroupMember>>("group_members_" + _group) ?? [];
        _roles = new(await MemberRoleDirectory.ReadCacheAsync(_cache, _group));
        _entries = await Task.Run(_store!.EntriesAsync);
        _initialized = true;
        Search();
        FilterReports();
        await LoadTeam();
        _status.Text = $"{_roster.Count:N0} cached members   ·   {_entries.Count(e => e.Kind == "Report" && e.State == "Open")} open reports   ·   Refresh the roster in Members.";
        if (InstanceOpeners.IsUserId(_query.Text.Trim())) await Open();
    }

    private void Search()
    {
        var query = _query.Text.Trim();
        _results.ItemsSource = query.Length == 0 ? Array.Empty<StaffMemberOption>() :
            _roster.Where(m => m.DisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
                m.UserId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                .Take(75).Select(m => new StaffMemberOption(m.UserId, m.DisplayName)).ToArray();
        if (_results.Items.Count == 1) _results.SelectedIndex = 0;
    }

    private Task Go(string? user)
    {
        if (user == null) throw new ArgumentException("Select a row first.");
        _tabs.SelectedIndex = 0;
        _query.Text = user;
        return Open();
    }

    private async Task Open()
    {
        var id = _query.Text.Trim();
        if (!InstanceOpeners.IsUserId(id)) id = (_results.SelectedItem as StaffMemberOption)?.Id ?? "";
        if (!InstanceOpeners.IsUserId(id)) throw new ArgumentException("Select one cached member or enter a full user ID.");
        id = id.ToLowerInvariant();
        var person = _roster.FirstOrDefault(m => m.UserId == id);
        if (_user != id) _historyLimit = 200;
        var timeline = await Task.Run(() => _store!.TimelineAsync(id, _historyLimit));
        var archive = await _cache.LoadAsync<InstanceArchive>("instance_history_v1_" + _group);
        if (archive?.GroupId == _group)
            timeline.AddRange(archive.Rooms.SelectMany(r => r.Joins.Where(j => j.UserId == id)
                .Select(j => new PeopleEvent(j.AtUtc, "Local join", r.WorldName))));
        var ledger = App.Services.GetService<GroupInviteLedger>() ?? new GroupInviteLedger();
        var invite = await ledger.GetStateAsync(_group, id);
        timeline.AddRange(_entries.Where(e => e.Subject == id).Select(e =>
            new PeopleEvent(e.Created, e.Kind + " · " + e.State, e.Text + "   " + e.Author + "\n" + e.Evidence) { Moderation = e.Kind == "Report" }));
        timeline.AddRange(_entries.Where(e => e.Subject == id && e.Reviewed.HasValue).Select(e =>
            new PeopleEvent(e.Reviewed!.Value, "Case · " + e.State, $"{e.Summary} · {e.Reviewer}") { Moderation = true }));
        if (!Current) return;
        if (_user != id) { ClearDraft(); _historySearch.Clear(); }
        _user = id;
        _profile.Text = $"{person?.DisplayName ?? "Outside cached roster"}   ·   {id}\nJoined  {person?.JoinedAt ?? "Unknown"}   ·   Saved roles  {_roles.Summary(person?.RoleIds)}   ·   Invitation  {invite}";
        _history = timeline.OrderByDescending(e => e.Utc).ToArray();
        FilterHistory();
        _status.Text = $"Local history   ·   {timeline.Count} records, including up to {_historyLimit:N0} recent audit events.";
    }

    private async Task OpenReceipt()
    {
        var user = _user;
        var reference = _historySearch.Text.Trim();
        if (reference.Length == 0 && _events.SelectedItem is PeopleEvent row)
            reference = row.DecisionId ?? row.AuditId ?? "";
        if (reference.Length == 0 || string.IsNullOrEmpty(user)) throw new ArgumentException("Select a decision or enter a receipt or linked audit ID.");
        var detail = await _store!.LookupAsync(user, reference);
        if (Current && user == _user)
            MessageBox.Show(detail ?? "No matching receipt or reviewed audit link for this member.", "Moderation receipt", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void FilterHistory()
    {
        var query = _historySearch.Text.Trim();
        _events.ItemsSource = _history.Where(e => (_moderation.IsChecked != true || e.Moderation) &&
            (e.Source + " " + e.Detail).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _events.SelectedIndex = _events.Items.Count == 0 ? -1 : 0;
        ShowEvent();
    }

    private void ShowEvent()
    {
        var row = _events.SelectedItem as PeopleEvent;
        _detail.Text = row?.Detail ?? "";
        _detail.ScrollToHome();
        _detail.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
        _choices.ItemsSource = row?.Choices;
        bool choose = row?.Choices.Length > 0;
        _choices.Visibility = choose ? Visibility.Visible : Visibility.Collapsed;
        _link.Visibility = choose || row is { AuditId: not null, DecisionId: not null }
            ? Visibility.Visible : Visibility.Collapsed;
        _link.Content = choose ? "Review link" : "Unlink decision";
        if (choose) _choices.SelectedIndex = 0;
    }

    private async Task ChangeLink()
    {
        if (_events.SelectedItem is not PeopleEvent { AuditId: string audit } row) return;
        var choice = _choices.SelectedItem as DecisionChoice;
        var id = row.DecisionId ?? choice?.Id ?? throw new ArgumentException("Select a decision first.");
        bool remove = row.DecisionId != null;
        string title = remove ? "Unlink decision" : "Link decision";
        if (MessageBox.Show($"{row.Detail}\n\n{choice?.Label}\n\n{title} in local history? This will not change VRChat permissions.",
            title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes || !Current) return;
        await _store!.SetDecisionLinkAsync(_user, audit, id, remove);
        if (!Current) return;
        _query.Text = _user;
        await Open();
        _events.SelectedItem = _events.Items.OfType<PeopleEvent>().FirstOrDefault(e => e.AuditId == audit);
    }

    private Task Profile()
    {
        if (!InstanceOpeners.IsUserId(_user)) throw new ArgumentException("Open a member first.");
        var member = _roster.FirstOrDefault(m => m.UserId == _user);
        var membership = member == null ? null : new ProfileMembership(
            _main.SelectedGroup?.GroupName ?? "Group", member.JoinedAt,
            MemberRoleDirectory.Assigned(member.RoleIds).Select(_roles.Name).ToArray(), member.DisplayName);
        new UserProfileWindow(new UserProfileViewModel(_user, _api, membership)) { Owner = Window.GetWindow(this) }.ShowDialog();
        _status.Text = $"Showing local history for {_user}.";
        return Task.CompletedTask;
    }

    private void ClearDraft()
    {
        _body.Clear(); _avatar.Clear(); _evidence = "";
        _attach.Content = "Attach text";
    }

    private async Task Attach()
    {
        if (_evidence.Length > 0) { _evidence = ""; _attach.Content = "Attach text"; }
        else
        {
            var file = new Microsoft.Win32.OpenFileDialog { Filter = "Text evidence|*.txt" };
            if (file.ShowDialog() == true)
            {
                if (new FileInfo(file.FileName).Length > 32768) throw new ArgumentException("Choose a text file under 32 KB.");
                _evidence = await File.ReadAllTextAsync(file.FileName);
                _attach.Content = "Remove text";
            }
        }
        _status.Text = "Only attach reviewed text without personal details, tokens or passwords.";
    }

    private async Task Save()
    {
        if (!InstanceOpeners.IsUserId(_user) || ((_results.SelectedItem as StaffMemberOption)?.Id ?? _query.Text.Trim().ToLowerInvariant()) != _user) throw new ArgumentException("Open the selected member before saving.");
        var record = new PeopleRecord(_user, (string)_kind.SelectedItem, _body.Text.Trim(), _api.CurrentUserId ?? "",
            _avatar.Text.Trim(), _evidence, _kind.SelectedIndex == 0 ? "Saved" : "Open");
        await Task.Run(() => _store!.SaveAsync(record));
        ClearDraft();
        _entries.Insert(0, record);
        FilterReports();
        await Go(_user);
        _status.Text = $"{record.Kind} saved locally for {_user}.";
    }

    private void FilterReports()
    {
        var term = _filter.Text.Trim();
        _reports.ItemsSource = _entries.Where(e => e.Kind == "Report" &&
            (e.Subject + e.Avatar + e.Text).Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void DescribeReport()
    {
        if (_reports.SelectedItem is not PeopleRecord e) { _case.Text = ""; return; }
        int repeats = _entries.Count(r => r.Kind == "Report" && r.State != "Dismissed" && r.Subject == e.Subject);
        _case.Text = $"{e.Subject}   ·   {repeats} non-dismissed reports   ·   {e.Avatar}\nFiled by {e.Author}\n{e.Text}\n{e.Evidence}" +
            (e.Reviewed == null ? "" : $"\n{e.State} by {e.Reviewer} on {e.Reviewed.Value.ToLocalTime():g}");
    }

    private async Task Review(string state)
    {
        if (_reports.SelectedItem is not PeopleRecord e) throw new ArgumentException("Select a report.");
        var actor = _api.CurrentUserId ?? "";
        await Task.Run(() => _store!.ReviewAsync(e, actor, state));
        _entries = await Task.Run(_store!.EntriesAsync);
        FilterReports();
        _reports.SelectedItem = _entries.FirstOrDefault(x => x.Id == e.Id);
        _status.Text = $"Report updated to {state}. No group action was taken.";
    }

    private int Days => _period.SelectedIndex == 0 ? 7 : 30;
    private async Task LoadTeam()
    {
        var group = _main.SelectedGroup;
        if (group?.GroupId != _group) return;
        var staff = new Dictionary<string, string>(group.StaffMembers);
        foreach (var member in _roster.Where(m => m.RoleIds?.Any(group.StaffRoles.ContainsKey) == true))
            staff[member.UserId] = member.DisplayName;
        var days = Days;
        var goals = await _store!.GetAsync("goals." + days, new TeamGoals(days, days == 7 ? 3 : 12, 0));
        _target.Text = goals.TargetHours.ToString();
        _hosting.Text = goals.HostingHours.ToString();
        _leave = await _store.GetAsync("leave", new Dictionary<string, StaffLeave>());
        var now = DateTime.UtcNow;
        var start = now.ToLocalTime().Date.AddDays(1 - days).ToUniversalTime();
        if (group.StaffHistoryFromUtc is { } reset && reset > start) start = reset;
        var visits = await _cache.LoadAsync<List<StaffVisit>>("staff_visits_v1_" + _group) ?? [];
        var logs = await _cache.SearchAuditLogsAsync(_group, eventType: "group.instance.", fromDate: start.AddDays(-1)) ?? [];
        var report = await Task.Run(() => StaffActivityReport.Build(_group, staff, visits, logs, start, now));
        _team.ItemsSource = await Task.Run(() => _store.TeamAsync(report, goals, _leave, start, now));
        _coverage.Text = $"Observed coverage   {report.CoverageText}   ·   Missing visits may reflect gaps in local logs. Configure roles in Staff activity.";
        _status.Text = $"{staff.Count:N0} configured staff   ·   Last {days} days through {now.ToLocalTime():g}";
    }

    private async Task SaveGoals()
    {
        if (!int.TryParse(_target.Text, out var hours) || !int.TryParse(_hosting.Text, out var host)
            || hours < 0 || host < 0 || hours > Days * 24 || host > Days * 24)
            throw new ArgumentException($"Use whole hours from 0 to {Days * 24}.");
        await _store!.PutAsync("goals." + Days, new TeamGoals(Days, hours, host));
        await LoadTeam();
    }

    private async Task SetLeave(bool clear)
    {
        if (_team.SelectedItem is not TeamResult row) throw new ArgumentException("Select a staff member.");
        var next = new Dictionary<string, StaffLeave>(_leave);
        if (clear) next.Remove(row.Id);
        else if (_start.SelectedDate is DateTime from && _end.SelectedDate is DateTime to && to >= from) next[row.Id] = new(from, to);
        else throw new ArgumentException("Choose a valid leave period.");
        await _store!.PutAsync("leave", next);
        await LoadTeam();
    }

    private Button ActionButton(string title, Func<Task> work)
    {
        var button = new Button { Content = title, Margin = new(4) };
        button.Click += (_, _) => Run(work);
        return button;
    }

    private void Page(string name, params UIElement[] items)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var item in items) panel.Children.Add(item);
        _tabs.Items.Add(new TabItem { Header = name, Content = panel });
    }

    private static WrapPanel Line(params UIElement[] children)
    {
        var panel = new WrapPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new(5, 7, 5, 7), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "VrcMuted");
        return label;
    }

    private static TextBox Input(string hint, int width, int limit = 200)
    {
        var input = new TextBox { Width = width, Margin = new(4,4,4,18), MaxLength = limit, ToolTip = hint };
        MaterialDesignThemes.Wpf.HintAssist.SetHint(input, hint);
        input.TextChanged += (_,_) => MaterialDesignThemes.Wpf.HintAssist.SetHint(input,
            input.Text.Length == 0 ? hint : "");
        return input;
    }

    private static DataGrid Table(params (string Path, string Header, int Width)[] columns)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, Height = 225,
            Margin = new(4), HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single };
        foreach (var (path, header, width) in columns)
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path), MinWidth = 75,
                Width = width == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width) });
        return grid;
    }
}
