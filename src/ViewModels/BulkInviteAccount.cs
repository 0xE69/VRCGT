using CommunityToolkit.Mvvm.ComponentModel;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BulkInviteAccount : ObservableObject
{
    public IVRChatApiService Api { get; private set; }
    public BulkInvitePacer Pacer { get; }
    public bool IsMain { get; }
    public bool CanRemove => !IsMain;
    private bool _blocked;
    public bool IsSignedIn => !_blocked && Api.IsLoggedIn && Api.CurrentUserId == AccountId;
    [ObservableProperty] private string _sessionHealth = "Not checked";
    public async Task<SessionCheck> CheckAsync(CancellationToken token)
    {
        var api = Api;
        var session = api.InvitationSession;
        SessionCheck result;
        try { result = await api.CheckSessionAsync(AccountId, token); }
        catch { result = SessionCheck.Unavailable; }
        if (api != Api || api.InvitationSession != session || api.CurrentUserId != AccountId ||
            !api.IsLoggedIn || result == SessionCheck.Changed) return SessionCheck.Changed;
        if (token.IsCancellationRequested) result = SessionCheck.Unavailable;
        SessionHealth = result switch
        {
            SessionCheck.Verified => "Verified",
            SessionCheck.SignInRequired => "Sign in again",
            SessionCheck.AccountMismatch => "Wrong account",
            SessionCheck.RateLimited => "Rate limited",
            _ => "Unavailable"
        };
        if (result == SessionCheck.Verified)
        {
            VerifiedAt = DateTime.Now;
            OnPropertyChanged(nameof(LastLogin));
        }
        if (result is SessionCheck.AccountMismatch or SessionCheck.SignInRequired)
        {
            _blocked = true;
            IsSelected = false;
            Status = SessionHealth;
            OnPropertyChanged(nameof(IsSignedIn));
        }
        return result;
    }
    public DateTime? VerifiedAt { get; private set; }
    public string LastLogin => VerifiedAt?.ToString("g") ?? "Unverified";
    public string AccountId { get; }
    public string DisplayName { get; private set; }
    public string Label => DisplayName + (IsMain ? " (current account)" : "");
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _status = "Ready";
    [ObservableProperty] private int _sent;
    // Keep the same row, selection, counts and pacing state across a new sign-in.
    internal void ReplaceLogin(IVRChatApiService api)
    {
        var previous = Api;
        Api = api;
        _blocked = false;
        SessionHealth = "Verified";
        VerifiedAt = api.AuthenticatedAt?.LocalDateTime ?? DateTime.Now;
        OnPropertyChanged(nameof(LastLogin));
        DisplayName = api.CurrentUserDisplayName ?? DisplayName;
        Status = IsSelected ? "Ready" : "Ready — select to use";
        OnPropertyChanged(nameof(Api));
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Label));
        previous.Logout();
        (previous as IDisposable)?.Dispose();
    }

    public BulkInviteAccount(IVRChatApiService api, bool isMain, BulkInvitePacer? pacer = null,
        string? accountId = null, string? displayName = null)
    {
        Api = api; IsMain = isMain; Pacer = pacer ?? new();
        AccountId = accountId ?? api.CurrentUserId ?? "";
        DisplayName = displayName ?? api.CurrentUserDisplayName ?? AccountId;
        IsSelected = api.IsLoggedIn;
        if (IsSignedIn) VerifiedAt = api.AuthenticatedAt?.LocalDateTime;
        SessionHealth = !IsSignedIn ? "Sign in again" : VerifiedAt.HasValue ? "Verified" : "Not checked";
    }
}

public sealed record BulkInviteWorker(BulkInviteAccount Account, string AccountId, long LoginSession);
