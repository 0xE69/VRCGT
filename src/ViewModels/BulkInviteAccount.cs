using CommunityToolkit.Mvvm.ComponentModel;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BulkInviteAccount : ObservableObject
{
    public IVRChatApiService Api { get; }
    public BulkInvitePacer Pacer { get; }
    public bool IsMain { get; }
    public bool CanRemove => !IsMain;
    public string AccountId { get; }
    public string DisplayName { get; }
    public string Label => DisplayName + (IsMain ? " (current account)" : "");
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _status = "Ready";
    [ObservableProperty] private int _sent;
    public BulkInviteAccount(IVRChatApiService api, bool isMain, BulkInvitePacer? pacer = null,
        string? accountId = null, string? displayName = null)
    {
        Api = api; IsMain = isMain; Pacer = pacer ?? new();
        AccountId = accountId ?? api.CurrentUserId ?? "";
        DisplayName = displayName ?? api.CurrentUserDisplayName ?? AccountId;
        IsSelected = api.IsLoggedIn;
    }
}

public sealed record BulkInviteWorker(BulkInviteAccount Account, string AccountId, long LoginSession);
