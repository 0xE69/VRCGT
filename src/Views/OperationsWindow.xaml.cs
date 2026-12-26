using System.IO;
using System.Windows;
using System.Windows.Controls;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public partial class OperationsWindow : Window
{
    private readonly MainViewModel _main;
    private readonly WorkspaceDatabase _db;
    private readonly RecoveryService _recovery;
    private BulkInviterViewModel Bulk => _main.InviterHubVM!.BulkInviterVM!;
    private bool _ready;
    private bool _checking;

    public OperationsWindow(MainViewModel main, WorkspaceDatabase db)
    {
        _main = main;
        _db = db;
        _recovery = ReferenceEquals(db, WorkspaceDatabase.Current) ? RecoveryService.Current : new(db);
        DataContext = main;
        InitializeComponent();
        _ready = true;
    }

    public void OpenPage(int page, string? user = null)
    {
        if (Pages.SelectedIndex != page) Pages.SelectedIndex = page;
        else LoadPage();
        if (user != null && People.Content is PeopleDesk desk) desk.FocusUser(user);
    }

    private void PageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && e.OriginalSource == Pages) LoadPage();
    }

    private void LoadPage()
    {
        switch (Pages.SelectedIndex)
        {
            case 0: People.Content ??= new PeopleDesk(_main); break;
            case 1: Insights.Content ??= new InsightsDesk(_main); break;
            case 2: Rules.Content ??= new RulesDesk(_main); break;
            case 3:
                if (Bulk.LoadAccountsCommand.CanExecute(null)) Bulk.LoadAccountsCommand.Execute(null);
                break;
            case 4: _ = Storage(() => "Rehearse recovery to compare schema, table counts and cached roles in a disposable workspace.", true); break;
        }
    }

    private async void Session_Click(object sender, RoutedEventArgs e)
    {
        if (_checking || !Bulk.CanEditSource) return;
        if (Accounts.SelectedItem is not BulkInviteAccount row) { CheckStatus.Text = "Choose an account first."; return; }
        if (!row.IsSignedIn) { CheckStatus.Text = "Sign in again before checking this account."; return; }
        if (row.Api.GroupInviteRetryAfterUtc > DateTimeOffset.UtcNow) { CheckStatus.Text = "Wait for the account cooldown."; return; }
        try
        {
            _checking = true;
            CheckStatus.Text = "Checking sign-in…";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var result = await row.CheckAsync(timeout.Token);
            CheckStatus.Text = result == SessionCheck.Changed || !Bulk.Accounts.Contains(row)
                ? "Account changed. Check again."
                : $"{row.DisplayName}   ·   {row.SessionHealth}   ·   Last verified {row.LastLogin}";
        }
        finally { _checking = false; }
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_checking || !Bulk.CanEditSource) return;
        if (Accounts.SelectedItem is not BulkInviteAccount row) { CheckStatus.Text = "Choose an account first."; return; }
        if (!row.IsSignedIn) { CheckStatus.Text = "Sign in again before checking this account."; return; }
        var group = _main.GroupId;
        if (string.IsNullOrWhiteSpace(group)) { CheckStatus.Text = "Choose a group first."; return; }
        var api = row.Api;
        var cooldown = api.GroupInviteRetryAfterUtc;
        if (cooldown > DateTimeOffset.UtcNow) { CheckStatus.Text = $"Cooldown until {cooldown.LocalDateTime:T}"; return; }
        try
        {
            _checking = true;
            CheckStatus.Text = "Checking permission…";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var allowed = await api.CanSendGroupInvitesAsync(group, timeout.Token).WaitAsync(timeout.Token);
            CheckStatus.Text = row.Api != api || !Bulk.Accounts.Contains(row) || _main.GroupId != group
                ? "Account or group changed. Check again."
                : $"{row.DisplayName}   ·   {DateTime.Now:T}   ·   " + (allowed ? "Invite permission verified." : "Permission could not be verified. Check sign-in and group roles.");
        }
        catch { CheckStatus.Text = "Check unavailable. Try again later."; }
        finally { _checking = false; }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BulkInviteAccount row } && !row.IsMain && Bulk.CanEditSource &&
            MessageBox.Show(this, $"Forget {row.DisplayName} on this device?", "Remove account", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes && Bulk.CanEditSource)
            Bulk.RemoveAccountCommand.Execute(row);
    }

    private async Task Storage(Func<string> action, bool reset = false)
    {
        if (!Copies.IsEnabled) return;
        Copies.IsEnabled = false;
        Result.Text = "Checking storage…";
        var selected = (Copies.SelectedItem as RecoveryCopy)?.File;
        try
        {
            var (message, policy, copies, size) = await Task.Run(() =>
                (action(), _recovery.Read(), _recovery.List(), new FileInfo(_db.DatabasePath).Length));
            if (reset)
            {
                Frequency.SelectedIndex = policy.Days switch { 1 => 1, 7 => 2, _ => 0 };
                Before.IsChecked = policy.BeforeRemoval;
                Rotate.IsChecked = policy.Rotate;
            }
            Last.Text = $"Database {size / 1048576d:N1} MB   ·   Last regular backup {policy.LastUtc?.ToLocalTime().ToString("g") ?? "never"}   ·   {copies.Length} saved copies ({copies.Sum(c => c.Bytes) / 1048576d:N1} MB)";
            Last.Text += "\n" + _recovery.Forecast(policy.Days, policy.Rotate);
            Last.ToolTip = _db.Backups;
            Copies.ItemsSource = copies;
            Copies.SelectedItem = copies.FirstOrDefault(c => c.File == selected) ?? copies.FirstOrDefault();
            Result.Text = message;
        }
        catch (Exception ex) { Result.Text = $"Storage operation failed. {ex.Message}"; }
        finally { Copies.IsEnabled = true; }
    }

    private async void Schedule_Click(object sender, RoutedEventArgs e)
    {
        var days = Frequency.SelectedIndex switch { 1 => 1, 2 => 7, _ => 0 };
        var before = Before.IsChecked == true;
        var rotate = Rotate.IsChecked == true;
        await Storage(() => { _recovery.Configure(days, before, rotate); return "Schedule saved. Due backups run within five minutes."; });
    }
    private async void Backup_Click(object sender, RoutedEventArgs e) =>
        await Storage(() => "Verified and encrypted   ·   " + Path.GetFileName(_recovery.Run(manual:true)));
    private async void Verify_Click(object sender, RoutedEventArgs e) =>
        await Storage(() => { WorkspaceDatabase.Verify(_db.DatabasePath); return "SQLite integrity and workspace schema verified."; });
    private async void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (Copies.SelectedItem is RecoveryCopy copy) await Storage(() => _recovery.Compare(copy.File));
        else Result.Text = "Select a backup first.";
    }
    private async void Recover_Click(object sender, RoutedEventArgs e)
    {
        if (Copies.SelectedItem is not RecoveryCopy copy) { Result.Text = "Select a backup first."; return; }
        if (MessageBox.Show(this, $"Create a new, unencrypted working copy of all groups and saved settings from {copy.Created:g}? Keep this file private.",
            "Recover a copy", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Storage(() => "Use Settings to switch after restart. Verified working copy saved at " + _recovery.Recover(copy.File));
    }
    private void Settings_Click(object sender, RoutedEventArgs e) { _main.SelectModuleCommand.Execute("AppSettings"); Close(); }
    private void Roles_Click(object sender, RoutedEventArgs e)
    {
        _main.SelectModuleCommand.Execute("KillSwitch");
        _main.KillSwitchVM!.RestoreTabActive = true;
        Close();
    }
}
