using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BulkInviterViewModel
{
    private readonly BulkInviteAccountStore? _accountStore;
    private readonly Func<IVRChatApiService> _accountFactory;
    private readonly List<SavedBulkInviteAccount> _savedAccounts = new();
    private bool _accountsLoaded;
    private bool _shuttingDown;
    private BulkInviteWorker[] _activeWorkers = Array.Empty<BulkInviteWorker>();
    private readonly Dictionary<string, BulkInvitePacer> _accountPacers = new(StringComparer.Ordinal);
    private bool _mainPacerAssigned;
    private CancellationTokenSource? _accountLoadCancel;
    public bool CanStop => IsRunning || IsManagingAccounts;
    [ObservableProperty] private bool _isManagingAccounts;
    [ObservableProperty] private string _accountStatus = "Use your current account, or add more accounts to send concurrently.";
    public ObservableCollection<BulkInviteAccount> Accounts { get; } = new();
    public Func<string, bool> ConfirmAccounts { get; set; } = text =>
        Views.HistoryInviteConfirmation.Ask("Start multi-account invitations?", text, "Start invitations");
    private void EnsureMainAccount()
    {
        var current = Accounts.FirstOrDefault(a => a.IsMain);
        if (current?.AccountId == _apiService.CurrentUserId) return;
        if (current != null) { _accountPacers[current.AccountId] = current.Pacer; Accounts.Remove(current); }
        var id = _apiService.CurrentUserId ?? "";
        var duplicate = Accounts.FirstOrDefault(a => a.AccountId == id);
        var pacer = duplicate?.Pacer ?? (_accountPacers.TryGetValue(id, out var retained) ? retained : _mainPacerAssigned ? new BulkInvitePacer() : _pacer);
        _mainPacerAssigned = true; _accountPacers[id] = pacer;
        if (duplicate != null) { Accounts.Remove(duplicate); (duplicate.Api as IDisposable)?.Dispose(); }
        var row = new BulkInviteAccount(_apiService, true, pacer);
        AttachAccount(row); Accounts.Insert(0, row);
    }
    private void AttachAccount(BulkInviteAccount row) => row.PropertyChanged += (_, e) =>
    { if (e.PropertyName == nameof(BulkInviteAccount.IsSelected)) Stop(); };
    partial void OnIsManagingAccountsChanged(bool value) => NotifyAccountCommands();
    private void NotifyAccountCommands()
    {
        OnPropertyChanged(nameof(CanEditSource));
        OnPropertyChanged(nameof(CanStop));
        AddAccountCommand.NotifyCanExecuteChanged(); LoadAccountsCommand.NotifyCanExecuteChanged(); RemoveAccountCommand.NotifyCanExecuteChanged();
        SignInAgainCommand.NotifyCanExecuteChanged();
        SelectReadyAccountsCommand.NotifyCanExecuteChanged(); ClearAccountSelectionCommand.NotifyCanExecuteChanged();
        RunBulkCommand.NotifyCanExecuteChanged(); StartSqliteCommand.NotifyCanExecuteChanged(); SelectDatabaseCommand.NotifyCanExecuteChanged(); LoadFromFileCommand.NotifyCanExecuteChanged();
    }
    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private async Task LoadAccountsAsync()
    {
        if (_accountsLoaded) { EnsureMainAccount(); return; }
        using var cancellation = new CancellationTokenSource(); _accountLoadCancel = cancellation;
        IsManagingAccounts = true;
        try
        {
            EnsureMainAccount();
            if (_accountStore != null)
            {
                var saved = await _accountStore.LoadAsync();
                _savedAccounts.Clear(); _savedAccounts.AddRange(saved.Where(a => ApprovalPublisher.Id(a.UserId, "usr")).DistinctBy(a => a.UserId));
                foreach (var item in _savedAccounts)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (Accounts.Any(a => a.AccountId == item.UserId)) continue;
                    AccountStatus = $"Restoring {item.DisplayName}…";
                    var api = _accountFactory();
                    LoginResult result;
                    try { result = await api.RestoreSessionAsync(item.AuthCookie, item.TwoFactorCookie).WaitAsync(cancellation.Token); }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                    { api.Logout(); (api as IDisposable)?.Dispose(); throw; }
                    catch { result = new LoginResult(); }
                    var valid = result.Success && api.IsLoggedIn && api.CurrentUserId == item.UserId;
                    if (!valid) api.Logout();
                    var row = new BulkInviteAccount(api, false, accountId: item.UserId, displayName: item.DisplayName)
                        { IsSelected = false, Status = valid ? "Ready — select to use" : "Sign-in required" };
                    AttachAccount(row); Accounts.Add(row);
                }
            }
            _accountsLoaded = true;
            AccountStatus = Accounts.Any(a => !a.IsMain && !a.Api.IsLoggedIn)
                ? "Choose Sign in again beside any account that needs verification."
                : "Each selected account uses its own timer. All accounts share one queue and invite history.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { AccountStatus = "Account loading cancelled. Load again to continue."; }
        catch (Exception ex) { AccountStatus = $"Could not load accounts: {ex.Message}"; }
        finally { _accountLoadCancel = null; IsManagingAccounts = false; }
    }
    public Func<IVRChatApiService, BulkInviteAccount?, Func<Task<LoginResult>>?, (bool Accepted, bool Remember)> RequestAccountLogin { get; set; } =
        Views.BulkAccountLoginWindow.Prompt;

    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private async Task AddAccountAsync()
    {
        await LoadAccountsAsync();
        if (_accountsLoaded) await PromptForAccountAsync(null);
    }

    private bool CanSignInAgain(BulkInviteAccount? account) =>
        CanEditSource && !_shuttingDown && account is { IsMain: false } && Accounts.Contains(account) &&
        account.AccountId != _apiService.CurrentUserId && (_accountStore == null || _accountsLoaded);

    [RelayCommand(CanExecute = nameof(CanSignInAgain))]
    private async Task SignInAgainAsync(BulkInviteAccount? account)
    {
        if (account == null || !CanSignInAgain(account)) return;
        if (account.Api.GroupInviteRetryAfterUtc > DateTimeOffset.UtcNow)
        {
            AccountStatus = "Wait for this account’s VRChat cooldown to end before signing in again.";
            return;
        }
        await PromptForAccountAsync(account);
    }

    private async Task PromptForAccountAsync(BulkInviteAccount? target)
    {
        IsManagingAccounts = true;
        IVRChatApiService? api = null;
        var accepted = false;
        try
        {
            var mainSession = _apiService.InvitationSession;
            api = _accountFactory();
            var saved = target == null ? null : _savedAccounts.FirstOrDefault(a => a.UserId == target.AccountId);
            var result = RequestAccountLogin(api, target, saved == null ? null :
                () => api.ResumeForVerificationAsync(saved.AuthCookie, saved.TwoFactorCookie));
            if (!result.Accepted)
            {
                AccountStatus = "Sign-in cancelled. Your accounts are unchanged.";
                return;
            }
            if (_shuttingDown || IsRunning || mainSession != _apiService.InvitationSession)
            {
                AccountStatus = "Your main session changed. Please sign in again.";
                return;
            }
            accepted = target == null
                ? await AddAuthenticatedAccountAsync(api, result.Remember)
                : await RenewAccountAsync(target, api);
        }
        catch (Exception)
        {
            AccountStatus = "Could not finish signing in. Check your connection and local storage, then try again.";
        }
        finally
        {
            IsManagingAccounts = false;
            if (!accepted && api != null)
            {
                api.Logout();
                (api as IDisposable)?.Dispose();
            }
        }
    }

    private async Task<bool> RenewAccountAsync(BulkInviteAccount target, IVRChatApiService api)
    {
        if (!Accounts.Contains(target) || target.IsMain || !api.IsLoggedIn ||
            !ApprovalPublisher.Id(api.CurrentUserId, "usr") || api.CurrentUserId != target.AccountId ||
            api.CurrentUserId == _apiService.CurrentUserId)
        {
            AccountStatus = $"Sign in as {target.DisplayName}. The account you used did not match this row.";
            return false;
        }

        // A session-only account stays session-only. Commit saved data before replacing the working login.
        var index = _savedAccounts.FindIndex(a => a.UserId == target.AccountId);
        if (index >= 0)
        {
            var cookie = api.GetAuthCookie();
            if (string.IsNullOrWhiteSpace(cookie) || _accountStore == null)
            {
                AccountStatus = "VRChat did not return a reusable sign-in. Your saved account is unchanged.";
                return false;
            }
            var updated = _savedAccounts.ToArray();
            updated[index] = new(target.AccountId, api.CurrentUserDisplayName ?? target.DisplayName, cookie, api.GetTwoFactorCookie());
            await _accountStore.SaveAsync(updated);
            _savedAccounts[index] = updated[index];
        }

        if (_shuttingDown) return false;
        target.ReplaceLogin(api);
        AccountStatus = index >= 0 ? $"Updated the saved sign-in for {target.DisplayName}."
            : $"Signed in as {target.DisplayName} for this app session.";
        return true;
    }

    public async Task<bool> AddAuthenticatedAccountAsync(IVRChatApiService api, bool remember, BulkInvitePacer? pacer = null)
    {
        if (IsRunning || !api.IsLoggedIn || !ApprovalPublisher.Id(api.CurrentUserId, "usr")) return false;
        if (_accountStore != null && !_accountsLoaded) { await LoadAccountsAsync(); if (!_accountsLoaded) return false; }
        EnsureMainAccount();
        var existing = Accounts.FirstOrDefault(a => a.AccountId == api.CurrentUserId);
        if (existing?.IsMain == true || existing?.Api.IsLoggedIn == true)
        { AccountStatus = "That account is already in the list."; return false; }
        var next = _savedAccounts.Where(a => a.UserId != api.CurrentUserId).ToList();
        var cookie = remember && _accountStore != null ? api.GetAuthCookie() : null;
        if (!string.IsNullOrEmpty(cookie)) next.Add(new(api.CurrentUserId!, api.CurrentUserDisplayName ?? api.CurrentUserId!, cookie, api.GetTwoFactorCookie()));
        if (_accountStore != null) await _accountStore.SaveAsync(next);
        _savedAccounts.Clear(); _savedAccounts.AddRange(next);
        if (existing != null) { Accounts.Remove(existing); (existing.Api as IDisposable)?.Dispose(); }
        var accountPacer = pacer ?? existing?.Pacer ?? (_accountPacers.TryGetValue(api.CurrentUserId!, out var retained) ? retained : new BulkInvitePacer());
        _accountPacers[api.CurrentUserId!] = accountPacer;
        var row = new BulkInviteAccount(api, false, accountPacer); AttachAccount(row); Accounts.Add(row);
        AccountStatus = string.IsNullOrEmpty(cookie) ? "Account added for this app session." : "Account added. Its session is saved securely for this Windows login.";
        return true;
    }
    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private void SelectReadyAccounts()
    {
        EnsureMainAccount();
        foreach (var account in Accounts) account.IsSelected = account.IsSignedIn;
    }
    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private void ClearAccountSelection() { foreach (var account in Accounts) account.IsSelected = false; }
    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private async Task RemoveAccountAsync(BulkInviteAccount? account)
    {
        if (account == null || account.IsMain) return;
        IsManagingAccounts = true;
        try
        {
            var next = _savedAccounts.Where(a => a.UserId != account.AccountId).ToList();
            if (_accountStore != null) await _accountStore.SaveAsync(next);
            _savedAccounts.Clear(); _savedAccounts.AddRange(next);
            Accounts.Remove(account); account.Api.Logout(); (account.Api as IDisposable)?.Dispose();
            AccountStatus = "Account removed from Bulk Inviter.";
        }
        catch (Exception ex) { AccountStatus = $"Could not remove account: {ex.Message}"; }
        finally { IsManagingAccounts = false; }
    }
    private BulkInviteWorker[] SelectedWorkers()
    {
        EnsureMainAccount();
        var selected = Accounts.Where(a => a.IsSelected).ToArray();
        if (selected.Length == 0 || selected.Any(a => !a.IsSignedIn))
        { StatusText = "Select a signed-in account. For expired sign-ins, open Sending accounts and choose Sign in again."; return Array.Empty<BulkInviteWorker>(); }
        return selected.Select(a => new BulkInviteWorker(a, a.AccountId, a.Api.InvitationSession)).ToArray();
    }
    private bool ContextValid(BulkInviteContext context, BulkInviteWorker worker) => ContextValid(context)
        && worker.Account.IsSelected && worker.Account.Api.IsLoggedIn && worker.Account.Api.CurrentUserId == worker.AccountId
        && worker.Account.Api.InvitationSession == worker.LoginSession;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _pauseLock = new();
    private DateTimeOffset _resumeAt;
    private DateTimeOffset _observedRetry;

    // Shared by every worker and retained across Stop/Start in this workspace.
    private bool Paused(bool newRejection = false)
    {
        lock (_pauseLock)
        {
            var now = _now();
            var retry = _activeWorkers.Select(w => w.Account.Api.GroupInviteRetryAfterUtc).DefaultIfEmpty().Max();
            if (newRejection || (retry > now && retry > _observedRetry))
            {
                if (retry > _observedRetry) _observedRetry = retry;
                var minimum = now.AddMinutes(72);
                if (_resumeAt < minimum) _resumeAt = minimum;
                if (_resumeAt < retry) _resumeAt = retry;
            }
            return _resumeAt > now;
        }
    }

    private async Task<bool> WaitForSendersAsync(BulkInviteContext context, CancellationToken token)
    {
        while (ContextValid(context) && !token.IsCancellationRequested && Paused())
        {
            DateTimeOffset resume;
            lock (_pauseLock) resume = _resumeAt;
            StatusText = $"VRChat rate limit · All senders paused until {resume.ToLocalTime():g}. Resumes automatically.";
            foreach (var w in _activeWorkers) w.Account.Status = $"Paused until {resume.ToLocalTime():g}";
            var remaining = resume - _now();
            if (remaining > TimeSpan.Zero)
                await _delay(remaining > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : remaining, token);
            if (!Paused() && ContextValid(context) && !token.IsCancellationRequested)
            {
                StatusText = "Rate limit pause complete. Resuming invitations.";
                foreach (var w in _activeWorkers) w.Account.Status = "Ready";
            }
        }
        if (ContextValid(context) && !token.IsCancellationRequested) return true;
        Stop();
        return false;
    }

    private async Task<bool> CheckWorkersAsync(BulkInviteContext context, BulkInviteWorker[] workers)
    {
        var token = _runCancel!.Token;
        if (!await WaitForSendersAsync(context, token)) return false;
        if (workers.Length == 1 && workers[0].Account.IsMain) return ContextValid(context, workers[0]);
        foreach (var worker in workers)
        {
            while (await WaitForSendersAsync(context, token))
            {
                worker.Account.Status = "Checking group invite permission…";
                var allowed = await worker.Account.Api.CanSendGroupInvitesAsync(context.GroupId, token);
                if (!ContextValid(context, worker)) { Stop(); return false; }
                if (Paused()) continue;
                if (!allowed)
                {
                    Stop(); worker.Account.Status = "Invite permission could not be verified";
                    StatusText = $"Stopped: check {worker.Account.DisplayName}'s invite permission for this group.";
                    return false;
                }
                worker.Account.Status = "Ready";
                break;
            }
        }
        return ContextValid(context);
    }
    private string DescribeWorkers(BulkInviteWorker[] workers) => string.Join("\n", workers.Select(w => $"{w.Account.DisplayName} ({w.AccountId})"));
    public void ShutdownAccounts()
    {
        _shuttingDown = true;
        Stop();
        foreach (var account in Accounts.Where(a => !a.IsMain)) (account.Api as IDisposable)?.Dispose();
    }
}
