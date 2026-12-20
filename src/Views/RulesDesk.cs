using System.Windows;
using System.Windows.Controls;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public sealed class RulesDesk : UserControl
{
    private readonly MainViewModel _main;
    private readonly LocalRuleBook _book;
    private string _group = "";
    private int _generation;
    private Guid? _editing;
    private readonly StackPanel _rules = new(), _history = new(), _incidents = new();
    private readonly TextBox _name = new() { MaxLength = 64 }, _count = new(), _window = new(), _cooldown = new(), _exclude = new();
    private readonly ComboBox _role = new() { DisplayMemberPath = "Value", SelectedValuePath = "Key" };
    private readonly ComboBox _trigger = new() { ItemsSource = LocalRuleBook.Events, DisplayMemberPath = "Value", SelectedValuePath = "Key" };
    private readonly ComboBox _action = new() { ItemsSource = new[] { "Local alert", "Review task" } };
    private readonly CheckBox _pause = new() { Content = "Stop bulk and auto invites on match" };
    private readonly CheckBox _enabled = new() { Content = "Enable after saving" };
    private readonly TextBlock _status = Text(""), _preview = Text(""), _title = Text("New rule","VrcText",16);
    private readonly Button _save;

    private static TextBlock Text(string value, string color = "VrcMuted", double size = 13)
    {
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = size,
            Margin = new Thickness(0,2,0,4), FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal };
        text.SetResourceReference(TextBlock.ForegroundProperty,color);
        return text;
    }
    private static Border Card(UIElement content) => new() { Child = content, Style = (Style)Application.Current.FindResource("VrcCompactCard"), Margin = new Thickness(0,0,0,10) };
    private static Button ActionButton(string title, Action click, string style = "VrcSecondaryButton")
    {
        var button = new Button { Content = title, Margin = new Thickness(0,4,6,2), Padding = new Thickness(11,4,11,4) };
        button.SetResourceReference(StyleProperty,style);
        button.Click += (_,_) => click();
        return button;
    }
    private static StackPanel Field(string title, Control input)
    {
        var panel = new StackPanel { Margin = new Thickness(0,6,6,2) };
        panel.Children.Add(Text(title,"VrcMuted",12));
        panel.Children.Add(input);
        return panel;
    }

    public RulesDesk(MainViewModel main, LocalRuleBook? book = null)
    {
        _main = main;
        _book = book ?? new LocalRuleBook(() =>
        {
            if (App.Services.GetService(typeof(WorkspaceDatabase)) is WorkspaceDatabase workspace)
            {
                var connection = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = workspace.DatabasePath };
                return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection.ToString()).Options);
            }
            return new AppDbContext();
        });
        var body = new StackPanel();
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var head = new DockPanel();
        var refresh = ActionButton("Refresh", () => Reload());
        DockPanel.SetDock(refresh,Dock.Right);
        head.Children.Add(refresh);
        head.Children.Add(Text("Local automation","VrcText",19));
        body.Children.Add(head);
        body.Children.Add(Text("Enabled rules check saved events every minute for the active group. Alerts and tasks stay on this PC. These rules never change roles or membership."));
        body.Children.Add(_status);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(1,GridUnitType.Star), MinWidth = 320 });
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(1.15,GridUnitType.Star) });
        body.Children.Add(columns);
        var builder = new StackPanel();
        var editor = Card(builder);
        editor.Margin = new Thickness(0,0,12,10);
        editor.VerticalAlignment = VerticalAlignment.Top;
        columns.Children.Add(editor);
        builder.Children.Add(_title);
        builder.Children.Add(Field("Rule name", _name));
        builder.Children.Add(Field("Watch for", _trigger));
        var inputs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        inputs.Children.Add(Field("Count", _count));
        inputs.Children.Add(Field("Window (min)", _window));
        inputs.Children.Add(Field("Cooldown (min)", _cooldown));
        builder.Children.Add(inputs);
        builder.Children.Add(Field("Actor role • uses cached membership and Staff activity roles", _role));
        builder.Children.Add(Field("Ignore actor ID (optional)", _exclude));
        builder.Children.Add(Field("Then create", _action));
        builder.Children.Add(_pause);
        builder.Children.Add(_enabled);
        var buttons = new WrapPanel();
        buttons.Children.Add(ActionButton("Simulate",Simulate));
        _save = ActionButton("Save rule",Save,"VrcPrimaryButton");
        buttons.Children.Add(_save);
        buttons.Children.Add(ActionButton("New",Reset,"VrcQuietButton"));
        builder.Children.Add(buttons);
        builder.Children.Add(_preview);
        builder.Children.Add(Text("Simulation uses the last window of recorded events, ignoring cooldowns. Security events require the corresponding monitor. Counts are per actor except joins and leaves.","VrcSubtle",12));

        var side = new StackPanel();
        Grid.SetColumn(side,1);
        columns.Children.Add(side);
        foreach (var (title,list) in new[] { ("Saved rules",_rules), ("Alerts & review tasks",_history), ("Security incident timeline",_incidents) })
        {
            var section = new StackPanel();
            section.Children.Add(Text(title,"VrcText",15));
            section.Children.Add(list);
            side.Children.Add(Card(section));
        }
        Reset();
        Loaded += (_,_) =>
        {
            _main.PropertyChanged += MainChanged;
            LocalRuleMonitor.Changed += OnUpdate;
            Reload();
        };
        Unloaded += (_,_) =>
        {
            _main.PropertyChanged -= MainChanged;
            LocalRuleMonitor.Changed -= OnUpdate;
            _generation++;
        };
    }

    private void MainChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.GroupId)) Reload();
    }
    private void OnUpdate(string group) { if (group == _group) Reload(); }
    private void Reset() => Edit(new AuditRule("", "group_ban",3,10,30,"",false,DateTime.UtcNow),true);
    private void Edit(AuditRule r,bool create = false)
    {
        _editing = create ? null : r.Id;
        _title.Text = create ? "New rule" : "Edit rule";
        _save.Content = create ? "Save rule" : "Save changes";
        _name.Text = r.Name;
        _trigger.SelectedValue = r.Trigger;
        _count.Text = r.Count.ToString();
        _window.Text = r.Minutes.ToString();
        _cooldown.Text = r.Cooldown.ToString();
        _exclude.Text = r.Exclude;
        var roles = new Dictionary<string,string> { [""] = "All actors" };
        if (_main.SelectedGroup is { } group)
            foreach (var role in group.StaffRoles) roles[role.Key] = role.Value;
        roles.TryAdd(r.RoleId, "Previously configured role");
        _role.ItemsSource = roles;
        _role.SelectedValue = r.RoleId;
        _pause.IsChecked = r.PauseInvites;
        _enabled.IsChecked = r.Enabled;
        _action.SelectedIndex = r.TaskOnly ? 1 : 0;
        _preview.Text = "";
    }
    private AuditRule? Draft(bool simulate)
    {
        int.TryParse(_count.Text,out var count);
        int.TryParse(_window.Text,out var window);
        int.TryParse(_cooldown.Text,out var cooldown);
        var rule = new AuditRule(simulate ? "Preview" : _name.Text.Trim(), _trigger.SelectedValue as string ?? "",
            count,window,cooldown,_exclude.Text.Trim(),_enabled.IsChecked == true, DateTime.UtcNow,_action.SelectedIndex == 1)
            { Id = _editing ?? Guid.NewGuid(), RoleId = _role.SelectedValue as string ?? "", PauseInvites = _pause.IsChecked == true };
        if (LocalRuleBook.Valid(rule)) return rule;
        _preview.Text = "Enter a name, count 1–10,000, window 1–1,440 and cooldown 1–10,080. Leave the actor blank or use a VRChat user ID.";
        return null;
    }
    private async void Simulate()
    {
        var rule = Draft(true);
        if (rule == null) return;
        var group = _group;
        var generation = ++_generation;
        IsEnabled = false;
        try
        {
            var results = await Task.Run(() => _book.Simulate(group,rule,DateTime.UtcNow));
            if (generation != _generation) return;
            _preview.Text = $"{LocalRuleBook.Events[rule.Trigger]} • {results.Count(r => r.Count >= rule.Count)} would trigger at {rule.Count} in {rule.Minutes} min."
                + (results.Length == 0 ? " No matching records." : "\n" + string.Join("\n",results.Take(5).Select(r => $"{r.Name} • {r.Count} observed\n{r.Evidence}")));
        }
        catch (Exception) { if (generation == _generation) _preview.Text = "Could not read events. Check your group and workspace."; }
        finally { if (generation == _generation) IsEnabled = true; }
    }
    private void Save()
    {
        var rule = Draft(false);
        if (rule != null) Reload(group => _book.Save(group,rule),true);
    }
    public async void Reload(Action<string>? change = null, bool reset = false)
    {
        var generation = ++_generation;
        var group = _main.GroupId;
        if (_group != group)
        {
            _group = group;
            Reset();
            _rules.Children.Clear(); _history.Children.Clear(); _incidents.Children.Clear();
        }
        _status.Text = "Reading local records…";
        if (string.IsNullOrWhiteSpace(group)) { IsEnabled = true; _status.Text = "Select a group first."; return; }
        IsEnabled = false;
        try
        {
            var overview = await Task.Run(() => { change?.Invoke(group); return _book.Read(group); });
            if (generation != _generation || _main.GroupId != group) return;
            if (reset) Reset();
            ShowOverview(overview);
        }
        catch (Exception e)
        {
            if (generation == _generation) _status.Text = e is ArgumentException ? e.Message : "Could not access local rules. Check your workspace and refresh.";
        }
        finally { if (generation == _generation) IsEnabled = true; }
    }
    public void ShowOverview(RuleOverview overview)
    {
        _group = _main.GroupId;
        var state = overview.State;
        _status.Text = $"{_main.SelectedGroup?.GroupName ?? _group}   •   {state.Rules.Count(r => r.Enabled)} enabled   •   {state.History.Count(h => !h.Done)} unreviewed";
        _rules.Children.Clear(); _history.Children.Clear(); _incidents.Children.Clear();
        if (state.Rules.Count == 0) _rules.Children.Add(Text("Simulate a condition before enabling your first rule."));
        foreach (var rule in state.Rules)
        {
            _rules.Children.Add(Text(rule.Label,rule.Enabled ? "VrcSuccess" : "VrcSubtle"));
            _rules.Children.Add(Text(rule.Condition));
            if (rule.PauseInvites) _rules.Children.Add(Text("Stops bulk and auto invites on match", "VrcWarning"));
            if (rule.RoleId.Length > 0) _rules.Children.Add(Text("Actor role   ·   " +
                (_main.SelectedGroup?.StaffRoles.GetValueOrDefault(rule.RoleId) ?? "Previously configured role")));
            var actions = new WrapPanel();
            actions.Children.Add(ActionButton("Edit",() => Edit(rule)));
            actions.Children.Add(ActionButton(rule.Enabled ? "Pause" : "Enable",() =>
                Reload(g => _book.Save(g,rule with { Enabled = !rule.Enabled, Since = DateTime.UtcNow }), _editing == rule.Id)));
            actions.Children.Add(ActionButton("Delete",() =>
            {
                if (MessageBox.Show("Delete this local rule? Its history will be retained.",rule.Name,MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No) == MessageBoxResult.Yes && _main.GroupId == _group)
                    Reload(g => _book.Delete(g,rule.Id), _editing == rule.Id);
            },"VrcQuietButton"));
            _rules.Children.Add(actions);
        }
        if (state.History.Count == 0) _history.Children.Add(Text("No alerts or tasks yet."));
        foreach (var notice in state.History)
        {
            var row = new DockPanel();
            if (!notice.Done)
            {
                var done = ActionButton("Mark read",() => Reload(g => _book.Review(g,notice)), "VrcQuietButton");
                DockPanel.SetDock(done,Dock.Right);
                row.Children.Add(done);
            }
            var text = Text(notice.Summary,notice.Done ? "VrcSubtle" : "VrcText");
            text.ToolTip = notice.Actor == "*" ? "Whole group" : notice.Actor;
            row.Children.Add(text);
            _history.Children.Add(row);
        }
        if (overview.Incidents.Length == 0) _incidents.Children.Add(Text("No security incidents recorded for this group."));
        foreach (var line in overview.Incidents) _incidents.Children.Add(Text(line));
    }
}
