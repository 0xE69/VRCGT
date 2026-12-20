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
    public Task ResumeAsync(Func<Task<LoginResult>> resume) => AuthenticateAsync(resume, restoring: true);
    public void UsePassword()
    {
        if (IsBusy || _cancelled) return;
        api.Logout();
        NeedsTwoFactor = false;
        AuthTypes = new();
        Status = "Enter the username and password for this account.";
    }
    public Task LoginAsync(string username, string password) => AuthenticateAsync(() => api.LoginAsync(username, password));
    public Task VerifyAsync(string code) => AuthenticateAsync(() => api.Verify2FAAsync(code, SelectedAuthType));
    partial void OnSelectedAuthTypeChanged(string value) { if (NeedsTwoFactor) Status = VerificationPrompt(); }
    private string VerificationPrompt() => TwoFactorMethods.Normalize(SelectedAuthType) == "emailotp"
        ? "Enter the code VRChat emailed to this account. Check your spam folder if needed."
        : "Enter the verification code for this account.";
    private async Task AuthenticateAsync(Func<Task<LoginResult>> authenticate, bool restoring = false)
    {
        if (IsBusy || _cancelled) return;
        IsBusy = true; Status = restoring ? "Checking saved sign-in…" : "Signing in…";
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
                AuthTypes = TwoFactorMethods.Supported(result.TwoFactorTypes);
                NeedsTwoFactor = AuthTypes.Count > 0;
                SelectedAuthType = AuthTypes.Contains("totp") ? "totp" : AuthTypes.FirstOrDefault() ?? "";
                Status = NeedsTwoFactor ? VerificationPrompt() : "This verification method is unsupported.";
            }
            else if (restoring)
            {
                api.Logout();
                Status = "Could not resume the saved sign-in. Check your connection or sign in with your password.";
            }
            else Status = result.Message ?? "Sign-in failed.";
        }
        catch (Exception ex) { Status = $"Sign-in failed: {ex.Message}"; }
        finally { IsBusy = false; }
    }
}
