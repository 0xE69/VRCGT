using CommunityToolkit.Mvvm.ComponentModel;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BulkInviteAccount : ObservableObject
{
    public IVRChatApiService Api { get; private set; }
    public BulkInvitePacer Pacer { get; }
    public bool IsMain { get; }
    public bool CanRemove => !IsMain;
    public bool IsSignedIn => Api.IsLoggedIn && Api.CurrentUserId == AccountId;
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
        VerifiedAt = DateTime.Now;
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
        if (IsSignedIn) VerifiedAt = DateTime.Now;
    }
}

public sealed record BulkInviteWorker(BulkInviteAccount Account, string AccountId, long LoginSession);
