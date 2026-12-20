using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed record BulkInviteContext(string GroupId, string AccountId, long LoginSession,
    bool Only18Plus, bool SkipNewUsers, bool SkipUsers, bool SkipKnown);

public partial class BulkInviterViewModel
{
    private readonly SqliteInviteSource _source = new();
    private readonly BulkInvitePacer _pacer;
    private CancellationTokenSource? _runCancel;
    private SqliteBulkInviteSession? _sqliteSession;
    [ObservableProperty] private int _sourceTabIndex;
    [ObservableProperty] private string _databasePath = "";
    [ObservableProperty] private SqliteInviteTable? _selectedTable;
    [ObservableProperty] private string? _selectedColumn;
    [ObservableProperty] private bool _isLoadingSource;
    [ObservableProperty] private string _scanStatus = "Select a database, table and user-ID column.";
    public ObservableCollection<SqliteInviteTable> Tables { get; } = new();
    public ObservableCollection<string> Columns { get; } = new();
    public string PacingDescription => BulkInvitePacer.Description;
    public bool CanEditSource => !IsRunning && !IsLoadingSource && !IsManagingAccounts;
    public bool WatchingDatabase => _sqliteSession != null;
    public string? LastRunGroup { get; private set; }
    private SqliteRunIssue _finishedIssue;
    public SqliteRunIssue RunIssue => _sqliteSession?.Issue ?? _finishedIssue;
    public DateTime? LastScanUtc => _sqliteSession?.LastScanUtc;
    private bool CanChangeSource() => CanEditSource;
    private bool CanStartSqlite() => CanEditSource && !string.IsNullOrEmpty(DatabasePath)
        && SelectedTable != null && Columns.Contains(SelectedColumn ?? "");
    public Func<string, IEnumerable<string>, bool> ConfirmBatch { get; set; } = GroupInvitePresentation.Confirm;
    public Func<string, bool> ConfirmSqlite { get; set; } = text =>
        Views.HistoryInviteConfirmation.Ask("Start SQLite invitations?", text, "Start monitoring");

    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private async Task SelectDatabaseAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Select SQLite invitation source",
            Filter = "SQLite databases|*.db;*.sqlite;*.sqlite3;*.db3|All files|*.*", CheckFileExists = true };
        if (dialog.ShowDialog() == true) await LoadDatabaseAsync(dialog.FileName);
    }
    public async Task LoadDatabaseAsync(string path)
    {
        if (!CanEditSource) return;
        IsLoadingSource = true;
        try
        {
            Tables.Clear(); Columns.Clear(); SelectedTable = null; SelectedColumn = null; DatabasePath = "";
            var tables = await _source.InspectAsync(path);
            DatabasePath = Path.GetFullPath(path);
            foreach (var table in tables) Tables.Add(table);
            SelectedTable = tables.FirstOrDefault(t => t.Columns.Any(IsUserColumn)) ?? tables.FirstOrDefault();
            ScanStatus = tables.Count > 0 ? "Ready. Existing and newly added users will be checked against shared invite history." : "No readable tables found.";
            StatusText = tables.Count > 0 ? "Select the user-ID column, then start monitoring." : "Select another database.";
        }
        catch (Exception ex) { ScanStatus = $"Could not open database: {ex.Message}"; }
        finally { IsLoadingSource = false; }
    }
    private static bool IsUserColumn(string column) => column.Replace("_", "").Equals("userid", StringComparison.OrdinalIgnoreCase);
    partial void OnSelectedTableChanged(SqliteInviteTable? value)
    {
        Stop(); Columns.Clear();
        if (value != null) foreach (var column in value.Columns) Columns.Add(column);
        SelectedColumn = Columns.FirstOrDefault(IsUserColumn) ?? Columns.FirstOrDefault();
        StartSqliteCommand.NotifyCanExecuteChanged();
    }
    partial void OnSelectedColumnChanged(string? value) { Stop(); StartSqliteCommand.NotifyCanExecuteChanged(); }
    partial void OnDatabasePathChanged(string value) { Stop(); StartSqliteCommand.NotifyCanExecuteChanged(); }
    partial void OnIsLoadingSourceChanged(bool value)
    {
        NotifyAccountCommands();
        OnPropertyChanged(nameof(CanEditSource)); StartSqliteCommand.NotifyCanExecuteChanged();
        RunBulkCommand.NotifyCanExecuteChanged(); SelectDatabaseCommand.NotifyCanExecuteChanged();
        LoadFromFileCommand.NotifyCanExecuteChanged();
    }
    partial void OnOnly18PlusChanged(bool value) => Stop();
    partial void OnSkipNewUsersChanged(bool value) => Stop();
    partial void OnSkipUsersChanged(bool value) => Stop();
    partial void OnSkipKnownChanged(bool value) => Stop();

    private BulkInviteContext? ReadContext()
    {
        var group = _group(); var account = _apiService.CurrentUserId;
        return _apiService.IsLoggedIn && ApprovalPublisher.Id(group, "grp") && ApprovalPublisher.Id(account, "usr")
            ? new(group!, account!, _apiService.InvitationSession, Only18Plus, SkipNewUsers, SkipUsers, SkipKnown) : null;
    }
    private bool ContextValid(BulkInviteContext context) => IsRunning && _runCancel?.IsCancellationRequested == false && ReadContext() == context
        && _activeWorkers.All(w => w.Account.IsSelected && w.Account.Api.IsLoggedIn && w.Account.Api.CurrentUserId == w.AccountId && w.Account.Api.InvitationSession == w.LoginSession);
    private void BeginRun(BulkInviteWorker[] workers)
    {
        LastRunGroup = _group();
        _finishedIssue = SqliteRunIssue.None;
        _activeWorkers = workers;
        _runCancel?.Dispose(); _runCancel = new(); IsRunning = true; Results.Clear();
        InvitedCount = SkippedCount = FailedCount = TotalCount = 0; SummaryText = "";
        foreach (var account in Accounts) { account.Sent = 0; if (account.IsSelected) account.Status = "Ready"; }
    }
    private void EndRun()
    {
        IsRunning = false;
        _activeWorkers = Array.Empty<BulkInviteWorker>();
        SummaryText = $"Sent {InvitedCount} · Skipped {SkippedCount} · Unsuccessful {FailedCount}";
    }
    [RelayCommand(CanExecute = nameof(CanStartSqlite))]
    private async Task StartSqliteAsync()
    {
        var context = ReadContext();
        if (context == null) { StatusText = "Log in and select a group first."; return; }
        var workers = SelectedWorkers(); if (workers.Length == 0) return;
        var path = DatabasePath; var table = SelectedTable!.Name; var column = SelectedColumn!;
        if (!ConfirmSqlite($"Group: {context.GroupId}\nAccounts:\n{DescribeWorkers(workers)}\nDatabase: {path}\nSource: {table}.{column}\n\nScan every 60 seconds and queue existing and future user IDs. Each selected account takes different users from the shared queue and uses its own timer and milestone pauses. Already invited users are skipped using shared Invite Hub history.\n18+ only: {Only18Plus}; skip New: {SkipNewUsers}, User: {SkipUsers}, Known: {SkipKnown}.\n\n{PacingDescription}\n\nMonitoring continues while VRCGT is open. Stop cancels all account queues; in-flight requests may still complete.")) return;
        if (ReadContext() != context || DatabasePath != path || SelectedTable?.Name != table || SelectedColumn != column) return;
        BeginRun(workers); StatusText = "Monitoring SQLite; waiting for eligible users.";
        try
        {
            if (!await CheckWorkersAsync(context, workers)) return;
            _sqliteSession = new(token => _source.ReadAsync(path, table, column, token),
                () => workers.All(worker => ContextValid(context, worker)) && DatabasePath == path && SelectedTable?.Name == table && SelectedColumn == column,
                workers.Select(worker => (Func<string, CancellationToken, Task>)((id, token) => ProcessRecipientAsync(id, context, worker, true, token))).ToArray(),
                message => { ScanStatus = message; TotalCount = _sqliteSession?.DiscoveredCount ?? 0; });
            await _sqliteSession.RunAsync();
        }
        catch (OperationCanceledException) when (_runCancel?.IsCancellationRequested == true) { StatusText = "Stopped."; }
        finally
        {
            if (_sqliteSession?.Issue is SqliteRunIssue.ReadFailed or SqliteRunIssue.SenderFailed)
                _finishedIssue = _sqliteSession.Issue;
            _sqliteSession = null;
            EndRun();
        }
    }
    [RelayCommand]
    private void Stop()
    {
        _accountLoadCancel?.Cancel();
        if (!IsRunning || _runCancel?.IsCancellationRequested == true) return;
        _runCancel?.Cancel(); _sqliteSession?.Stop();
        StatusText = "Stopped. An in-flight invite may still complete; its outcome is recorded in shared history.";
    }
    private void AddResult(BulkInviteResult result)
    {
        Results.Add(result);
        // Long-running monitoring keeps only the latest rows in the UI; the ledger retains sends.
        while (Results.Count > 500) Results.RemoveAt(0);
        SummaryText = $"Sent {InvitedCount} · Skipped {SkippedCount} · Unsuccessful {FailedCount}";
    }
    private async Task ProcessRecipientAsync(string id, BulkInviteContext context, BulkInviteWorker worker, bool automatic, CancellationToken token)
    {
        bool Valid() => ContextValid(context, worker) && !token.IsCancellationRequested;
        var api = worker.Account.Api; var pacer = worker.Account.Pacer;
        while (await WaitForSendersAsync(context, token))
        {
            var row = new BulkInviteResult { UserId = id, Sender = worker.Account.DisplayName };
            void Skip(string reason) { MarkSkipped(row, reason); AddResult(row); }
            if (!ApprovalPublisher.Id(id, "usr") || id == worker.AccountId) { Skip("Invalid user ID or your own account."); return; }
            var prior = await _ledger.GetStateAsync(context.GroupId, id);
            if (prior is GroupInviteState.Sent or GroupInviteState.InFlight or GroupInviteState.Unknown || automatic && prior == GroupInviteState.Failed)
            { Skip($"Shared Invite Hub history: {prior}. No duplicate invite sent."); return; }

            var attempted = false;
            try
            {
                if (Paused()) continue;
                var profile = await api.GetExactUserIdentityAsync(id);
                if (!Valid()) { Stop(); return; }
                if (Paused()) continue;
                if (profile?.UserId != id) { Skip("Exact user profile unavailable; not invited."); return; }
                row.DisplayName = profile.DisplayName; row.ProfilePicUrl = profile.ProfilePicUrl;
                row.TrustLevel = GetTrustLevel(profile.Tags); row.IsAgeVerified = profile.IsAgeVerified;
                if (context.Only18Plus && !profile.IsAgeVerified || context.SkipNewUsers && row.TrustLevel == "New User"
                    || context.SkipUsers && row.TrustLevel == "User" || context.SkipKnown && row.TrustLevel == "Known User")
                { Skip("Excluded by selected age/trust filters."); return; }
                var membership = await api.CheckAutomaticMembershipAsync(context.GroupId, id, token);
                if (!Valid()) { Stop(); return; }
                if (Paused()) continue;
                if (membership != GroupMembershipState.CachedNonMember) { Skip($"Membership: {membership}; not invited."); return; }
                // Skipped users do not wait on or reset invite pacing. Any cooldown from the
                // last actual invite remains due before the next eligible recipient is sent.
                await pacer.WaitAsync(token);
                if (!Valid()) { Stop(); return; }
                if (Paused()) continue;
                StatusText = $"Inviting {row.DisplayName}…";
                worker.Account.Status = $"Inviting {row.DisplayName}…";
                attempted = true;
                var sent = automatic
                    ? await api.SendAutomaticGroupInviteAsync(context.GroupId, id, () => Valid() && !Paused(), token)
                    : await api.SendBulkManualInviteAsync(context.GroupId, id, () => Valid() && !Paused(), token);
                var wait = pacer.RecordAttempt(sent);
                row.InviteSuccessful = sent; row.Outcome = sent ? "Sent" : "Failed";
                row.Detail = sent ? "Recorded in shared Invite Hub history." : "Rejected; no automatic retry.";
                if (sent) { InvitedCount++; worker.Account.Sent++; } else FailedCount++;
                worker.Account.Status = Valid() ? $"{row.Outcome} · Next invite in at least {wait}s" : $"Stopped · {row.Outcome}";
                StatusText = Valid() ? $"{row.Outcome}: {row.DisplayName} · {worker.Account.DisplayName}: next invite in at least {wait}s"
                    : $"Stopped · final request: {row.Outcome} for {row.DisplayName}";
                AddResult(row);
            }
            catch (GroupInviteSuppressedException ex)
            {
                // Only repeat a proven non-send. A concurrent pause can also veto the final dispatch guard.
                if (ex.State == GroupInviteState.NotSent && !ex.AccessDenied && Paused(ex.RateLimited)) continue;
                row.Outcome = ex.State.ToString(); row.Detail = ex.Message; SkippedCount++; AddResult(row);
                worker.Account.Status = ex.State.ToString();
                if (ex.RateLimited || ex.AccessDenied || ex.State is GroupInviteState.Unknown or GroupInviteState.InFlight)
                { Stop(); StatusText = "Stopped: check shared invite history and account permissions."; }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                if (attempted) pacer.RecordAttempt(false);
                row.Outcome = attempted ? "Unknown" : "Failed";
                row.Detail = ex.Message; FailedCount++; AddResult(row); Stop();
            }
            if (Valid() && Paused()) await WaitForSendersAsync(context, token);
            return;
        }
    }
}
