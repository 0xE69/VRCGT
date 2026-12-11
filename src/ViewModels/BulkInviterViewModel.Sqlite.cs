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
    [ObservableProperty] private string _databasePath = "";
    [ObservableProperty] private SqliteInviteTable? _selectedTable;
    [ObservableProperty] private string? _selectedColumn;
    [ObservableProperty] private bool _isLoadingSource;
    [ObservableProperty] private string _scanStatus = "Select a database, table and user-ID column.";
    public ObservableCollection<SqliteInviteTable> Tables { get; } = new();
    public ObservableCollection<string> Columns { get; } = new();
    public string PacingDescription => BulkInvitePacer.Description;
    public bool CanEditSource => !IsRunning && !IsLoadingSource;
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
    private bool ContextValid(BulkInviteContext context) => IsRunning && _runCancel?.IsCancellationRequested == false && ReadContext() == context;
    private void BeginRun()
    {
        _runCancel?.Dispose(); _runCancel = new(); IsRunning = true; Results.Clear();
        InvitedCount = SkippedCount = FailedCount = TotalCount = 0; SummaryText = "";
    }
    private void EndRun()
    {
        IsRunning = false;
        SummaryText = $"Sent {InvitedCount} · Skipped {SkippedCount} · Unsuccessful {FailedCount}";
    }
    [RelayCommand(CanExecute = nameof(CanStartSqlite))]
    private async Task StartSqliteAsync()
    {
        var context = ReadContext();
        if (context == null) { StatusText = "Log in and select a group first."; return; }
        var path = DatabasePath; var table = SelectedTable!.Name; var column = SelectedColumn!;
        if (!ConfirmSqlite($"Group: {context.GroupId}\nAccount: {context.AccountId}\nDatabase: {path}\nSource: {table}.{column}\n\nScan every 60 seconds and queue existing and future user IDs. Already invited users are skipped using the same history as the rest of Invite Hub.\n18+ only: {Only18Plus}; skip New: {SkipNewUsers}, User: {SkipUsers}, Known: {SkipKnown}.\n\n{PacingDescription}\n\nMonitoring continues while VRCGT is open. Stop cancels the queue; in-flight requests may still complete.")) return;
        if (ReadContext() != context || DatabasePath != path || SelectedTable?.Name != table || SelectedColumn != column) return;
        BeginRun(); StatusText = "Monitoring SQLite; waiting for eligible users.";
        _sqliteSession = new(token => _source.ReadAsync(path, table, column, token),
            () => ContextValid(context) && DatabasePath == path && SelectedTable?.Name == table && SelectedColumn == column,
            (id, token) => ProcessRecipientAsync(id, context, true, token),
            message => { ScanStatus = message; TotalCount = _sqliteSession?.DiscoveredCount ?? 0; });
        try { await _sqliteSession.RunAsync(); }
        finally { _sqliteSession = null; EndRun(); }
    }
    [RelayCommand]
    private void Stop()
    {
        if (!IsRunning) return;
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
    private async Task ProcessRecipientAsync(string id, BulkInviteContext context, bool automatic, CancellationToken token)
    {
        if (!ContextValid(context)) { Stop(); return; }
        var row = new BulkInviteResult { UserId = id };
        void Skip(string reason) { MarkSkipped(row, reason); AddResult(row); }
        if (!ApprovalPublisher.Id(id, "usr") || id == context.AccountId) { Skip("Invalid user ID or your own account."); return; }
        var prior = await _ledger.GetStateAsync(context.GroupId, id);
        if (prior is GroupInviteState.Sent or GroupInviteState.InFlight or GroupInviteState.Unknown || automatic && prior == GroupInviteState.Failed)
        { Skip($"Shared Invite Hub history: {prior}. No duplicate invite sent."); return; }

        // Wait before profile/membership requests too; a source full of filtered users must
        // not burst API lookups. Confirmed sends alone count toward milestone pauses.
        await _pacer.WaitAsync(token);
        if (!ContextValid(context)) { Stop(); return; }
        var attempted = false;
        try
        {
            var profile = await _apiService.GetExactUserIdentityAsync(id);
            if (!ContextValid(context)) { Stop(); return; }
            if (profile?.UserId != id) { Skip("Exact user profile unavailable; not invited."); return; }
            row.DisplayName = profile.DisplayName; row.ProfilePicUrl = profile.ProfilePicUrl;
            row.TrustLevel = GetTrustLevel(profile.Tags); row.IsAgeVerified = profile.IsAgeVerified;
            if (context.Only18Plus && !profile.IsAgeVerified || context.SkipNewUsers && row.TrustLevel == "New User"
                || context.SkipUsers && row.TrustLevel == "User" || context.SkipKnown && row.TrustLevel == "Known User")
            { Skip("Excluded by selected age/trust filters."); return; }
            var membership = await _apiService.CheckAutomaticMembershipAsync(context.GroupId, id, token);
            if (!ContextValid(context)) { Stop(); return; }
            if (membership != GroupMembershipState.CachedNonMember) { Skip($"Membership: {membership}; not invited."); return; }
            StatusText = $"Inviting {row.DisplayName}…";
            attempted = true;
            var sent = automatic
                ? await _apiService.SendAutomaticGroupInviteAsync(context.GroupId, id, () => ContextValid(context) && !token.IsCancellationRequested, token)
                : await _apiService.SendGroupInviteGuardedAsync(context.GroupId, id, () => ContextValid(context) && !token.IsCancellationRequested);
            var wait = _pacer.RecordAttempt(sent);
            row.InviteSuccessful = sent; row.Outcome = sent ? "Sent" : "Failed";
            row.Detail = sent ? "Recorded in shared Invite Hub history." : "Rejected; no automatic retry.";
            if (sent) InvitedCount++; else FailedCount++;
            StatusText = ContextValid(context) ? $"{row.Outcome}: {row.DisplayName} · Next invite in at least {wait}s"
                : $"Stopped · final request: {row.Outcome} for {row.DisplayName}";
            AddResult(row);
        }
        catch (GroupInviteSuppressedException ex)
        {
            _pacer.RecordAttempt(false);
            row.Outcome = ex.State.ToString(); row.Detail = ex.Message; SkippedCount++; AddResult(row);
            if (ex.RateLimited || ex.AccessDenied || ex.State is GroupInviteState.Unknown or GroupInviteState.InFlight)
            { Stop(); StatusText = ex.RateLimited ? "Paused by VRChat rate limit. Start again after the server cooldown." : "Stopped: check shared invite history and account permissions."; }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _pacer.RecordAttempt(false); row.Outcome = attempted ? "Unknown" : "Failed";
            row.Detail = ex.Message; FailedCount++; AddResult(row); Stop();
        }
        finally
        {
            if (!attempted) _pacer.RecordAttempt(false);
        }
    }
}
