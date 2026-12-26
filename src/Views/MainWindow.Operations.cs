using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public partial class MainWindow
{
    private CompanionWindow? _companion;
    private void Companion_Click(object sender,RoutedEventArgs e)
    {
        if (_companion == null)
        {
            try
            {
                _companion = new CompanionWindow(_viewModel) {Owner=this};
                _companion.Closed += (_,_) =>
                {
                    _companion = null;
                    _viewModel.ActivityCentreVM!.CompanionOpen = false;
                    _viewModel.ActivityCentreVM.Refresh();
                };
                _companion.Show();
                _viewModel.ActivityCentreVM!.CompanionOpen = true;
                _viewModel.ActivityCentreVM.Refresh();
            }
            catch { _companion=null; MessageBox.Show("Cannot open Companion. Check your login and workspace storage."); }
        }
        else { _companion.WindowState=WindowState.Normal; _companion.Activate(); }
    }
    private OperationsWindow? _operations;
    private readonly DispatcherTimer _backups = new() { Interval = TimeSpan.FromMinutes(5) };
    private bool _runningBackup;
    private int _noticePage;
    private readonly List<string> _notifications = new();

    private void InitializeOperations()
    {
        PreviewKeyDown += (_, e) => {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            { e.Handled = true; QuickSearch(); }
        };
        void OpenCompanion() => Companion_Click(this, new RoutedEventArgs());
        _viewModel.ActivityCentreVM!.OpenCompanion += OpenCompanion;
        void CloseCompanion() => _companion?.Close();
        _viewModel.ActivityCentreVM!.StopCompanion += CloseCompanion;
        void OpenLocalChecks() => ShowOperations(2);
        _viewModel.ActivityCentreVM!.OpenOperations += OpenLocalChecks;
        _viewModel.PropertyChanged += GroupChanged;
        LocalRuleMonitor.Notified += OnNotice;
        Loaded += (_,_) =>
        {
            if (Application.Current is not App || _backups.IsEnabled) return;
            ServiceIndicator.Watch(this, NetworkHealth, false);
            LocalRuleMonitor.Start(_viewModel);
            _backups.Tick += BackupTick;
            _backups.Start();
            BackupTick(null, EventArgs.Empty);
        };
        Closed += (_,_) =>
        {
            _backups.Stop();
            LocalRuleMonitor.Stop(_viewModel);
            LocalRuleMonitor.Notified -= OnNotice;
            _viewModel.ActivityCentreVM!.OpenCompanion -= OpenCompanion;
            _viewModel.ActivityCentreVM!.StopCompanion -= CloseCompanion;
            _viewModel.ActivityCentreVM!.OpenOperations -= OpenLocalChecks;
            _viewModel.PropertyChanged -= GroupChanged;
        };
    }

    private async void BackupTick(object? sender, EventArgs e)
    {
        if (_runningBackup || _viewModel.ActivityCentreVM?.LocalChecksPaused == true) return;
        _runningBackup = true;
        try
        {
            if (await Task.Run(() => RecoveryService.Current.Run()) != null) Notify(4,"Scheduled backup verified.");
        }
        catch (Exception ex) { Notify(4, "Backup failed. " + ex.Message); }
        finally { _runningBackup = false; }
    }
    private void GroupChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.GroupId)) return;
        _operations?.Close();
        _companion?.Close();
        _notifications.Clear();
        Notice.Visibility = Visibility.Collapsed;
    }
    private void OnNotice(string group, string message)
    {
        if (group == _viewModel.GroupId) Notify(2, message);
    }
    private void Notify(int page, string message)
    {
        _noticePage = page;
        _notifications.Insert(0, $"{DateTime.Now:t}   {message}");
        if (_notifications.Count > 30) _notifications.RemoveAt(30);
        Notice.Content = $"Alerts ({_notifications.Count})";
        Notice.ToolTip = string.Join("\n", _notifications.Take(5));
        Notice.Visibility = Visibility.Visible;
    }
    private void Notice_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, string.Join("\n", _notifications) + "\n\nOpen the latest alert?", "Recent notifications",
            MessageBoxButton.YesNo) == MessageBoxResult.Yes) ShowOperations(_noticePage);
        _notifications.Clear();
        Notice.Visibility = Visibility.Collapsed;
    }
    private void Sidebar_Click(object sender, RoutedEventArgs e)
    {
        var hide = Navigation.Visibility == Visibility.Visible;
        Navigation.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        NavWidth.Width = new GridLength(hide ? 0 : 232);
    }
    private void Operations_Click(object sender, RoutedEventArgs e) => ShowOperations(0);
    internal void ShowOperations(int page, string? user = null)
    {
        if (_operations == null)
        {
            var store = App.Services.GetService<WorkspaceDatabase>() ?? WorkspaceDatabase.Current;
            _operations = new OperationsWindow(_viewModel, store) { Owner = this };
            _operations.Closed += (_,_) => _operations = null;
            _operations.Show();
        }
        _operations.OpenPage(page,user);
        if (_operations.WindowState == WindowState.Minimized) _operations.WindowState = WindowState.Normal;
        _operations.Activate();
    }

    private void Search_Click(object sender, RoutedEventArgs e) => QuickSearch();
    private void QuickSearch()
    {
        var search = new TextBox { Margin = new Thickness(0,10,0,10) };
        var results = new ListBox { DisplayMemberPath = "Label" };
        var title = new TextBlock { Text = "Find a page, member, friend, world, avatar or group", FontSize = 18, FontWeight = FontWeights.SemiBold };
        var panel = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(search, Dock.Top);
        panel.Children.Add(title); panel.Children.Add(search); panel.Children.Add(results);
        var dialog = new Window { Owner=this, Title="Quick search", Content=panel, Width=560, Height=460,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=Background };
        panel.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"VrcText");
        results.SetResourceReference(BackgroundProperty,"VrcSurface");
        results.SetResourceReference(ForegroundProperty,"VrcText");
        var actions = new List<SearchEntry>();
        void Collect(DependencyObject root)
        {
            if (root is Button b && b.Command == _viewModel.SelectModuleCommand && b.CommandParameter is string module)
                actions.Add(new(b.ToolTip?.ToString() ?? module, () => _viewModel.SelectModuleCommand.Execute(module)));
            foreach (var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) Collect(item);
        }
        Collect(this);
        var actor = App.Services.GetRequiredService<IVRChatApiService>().CurrentUserId;
        CompanionLibrary? local = null;
        try
        {
            if(actor != null && CompanionLibrary.Id(actor)==actor)
                local = System.Text.Json.JsonSerializer.Deserialize<CompanionLibrary>(
                    (App.Services.GetService<WorkspaceDatabase>() ?? WorkspaceDatabase.Current).Read("companion-v1-"+actor)??"{}");
        }
        catch { /* Keep navigation available if the library cannot be read. */ }
        void OpenLibrary(string? id)
        {
            if (App.Services.GetRequiredService<IVRChatApiService>().CurrentUserId!=actor)return;
            Companion_Click(this,new RoutedEventArgs());
            if(id!=null)_companion?.Reveal(id);
        }
        actions.Add(new("Companion · Library",()=>OpenLibrary(null)));
        string[] labels = ["People, notes, leave and safety reports","Analytics and live rooms","Security simulation and rules","Account connections","Recovery and database backups"];
        for (var i=0; i<labels.Length; i++) { var page=i; actions.Add(new(labels[i],()=> ShowOperations(page))); }
        actions.Add(new("Toggle compact layout", () =>
        {
            if (Content is FrameworkElement frame)
                frame.LayoutTransform = frame.LayoutTransform.Value.IsIdentity ? new System.Windows.Media.ScaleTransform(.9,.9) : System.Windows.Media.Transform.Identity;
        }));
        void Filter()
        {
            var query = search.Text.Trim();
            var hits = actions.Where(a=>a.Label.Contains(query,StringComparison.OrdinalIgnoreCase)).ToList();
            if (query.Length > 0 && _viewModel.MembersListVM is { } members)
                hits.AddRange(members.Members.Where(m => m.DisplayName?.Contains(query,StringComparison.OrdinalIgnoreCase)==true ||
                    m.UserId?.Contains(query,StringComparison.OrdinalIgnoreCase)==true).Take(40)
                    .Select(m=>new SearchEntry($"{m.DisplayName}    ·    {m.UserId}",()=>ShowOperations(0,m.UserId))));
            if(query.Length>0 && local!=null)
            {
                if(CompanionLibrary.Id(query) is string id && !local.Entries.ContainsKey(id))
                    hits.Insert(0,new("Look up "+id,()=>OpenLibrary(id)));
                hits.AddRange(local.Find(query).Take(35).Select(x=>new SearchEntry($"{x.Kind}    ·    {x.Name}",()=>OpenLibrary(x.Id))));
            }
            results.ItemsSource = hits;
            results.SelectedIndex = 0;
        }
        search.TextChanged += (_,_) => Filter();
        void Choose()
        {
            if (results.SelectedItem is SearchEntry entry) { dialog.Close(); entry.Activate(); }
        }
        results.MouseDoubleClick += (_,_)=> Choose();
        dialog.PreviewKeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
            else if (e.Key == Key.Enter) Choose();
            else if (e.Key is Key.Down or Key.Up && results.Items.Count > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Down ? 1 : -1),0,results.Items.Count-1);
                results.ScrollIntoView(results.SelectedItem);
            }
            else return;
            e.Handled = true;
        };
        Filter();
        dialog.Loaded += (_,_)=> search.Focus();
        dialog.ShowDialog();
    }
    private sealed record SearchEntry(string Label, Action Activate);
}
