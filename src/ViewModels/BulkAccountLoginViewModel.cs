using CommunityToolkit.Mvvm.ComponentModel;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BulkAccountLoginViewModel(IVRChatApiService api) : ObservableObject
{
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _needsTwoFactor;
    [ObservableProperty] private string _status = "Sign in to an additional account for Bulk Inviter.";
    [ObservableProperty] private List<string> _authTypes = new();
    [ObservableProperty] private string _selectedAuthType = "totp";
    private bool _cancelled;
    public event Action? SignedIn;
    public void Cancel() { _cancelled = true; api.Logout(); }
    public Task LoginAsync(string username, string password) => AuthenticateAsync(() => api.LoginAsync(username, password));
    public Task VerifyAsync(string code) => AuthenticateAsync(() => api.Verify2FAAsync(code, SelectedAuthType));
    private async Task AuthenticateAsync(Func<Task<LoginResult>> authenticate)
    {
        if (IsBusy || _cancelled) return;
        IsBusy = true; Status = "Signing in…";
        try
        {
            var result = await authenticate();
            if (_cancelled) { api.Logout(); return; }
            if (result.Success)
            {
                if (!api.IsLoggedIn || !ApprovalPublisher.Id(api.CurrentUserId, "usr") || result.UserId != api.CurrentUserId)
                { api.Logout(); Status = "Could not verify the signed-in account."; return; }
                Status = "Signed in."; SignedIn?.Invoke();
            }
            else if (result.Requires2FA)
            {
                AuthTypes = result.TwoFactorTypes.Where(t => t is "totp" or "emailotp" or "otp").ToList();
                NeedsTwoFactor = AuthTypes.Count > 0;
                SelectedAuthType = AuthTypes.Contains("totp") ? "totp" : AuthTypes.FirstOrDefault() ?? "";
                Status = NeedsTwoFactor ? "Enter the verification code for this account." : "This verification method is unsupported.";
            }
            else Status = result.Message ?? "Sign-in failed.";
        }
        catch (Exception ex) { Status = $"Sign-in failed: {ex.Message}"; }
        finally { IsBusy = false; }
    }
}
