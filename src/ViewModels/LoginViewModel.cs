using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;
using VRCGroupTools.Views;

namespace VRCGroupTools.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly ICacheService _cacheService;

    [ObservableProperty]
    private string _username = "";

    [ObservableProperty]
    private string _password = "";

    [ObservableProperty]
    private string _twoFactorCode = "";

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private string _statusColor = "White";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _showTwoFactor;

    [ObservableProperty]
    private bool _rememberMe = true;

    [ObservableProperty]
    private bool _isAutoLoggingIn;

    [ObservableProperty]
    private bool _showPassword;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TwoFactorPrompt))]
    private string _selectedAuthType = "totp";

    public string TwoFactorPrompt => TwoFactorMethods.Normalize(SelectedAuthType) switch
    {
        "emailotp" => "Enter the verification code VRChat emailed to your account.",
        "otp" => "Enter an unused recovery code from your VRChat account.",
        _ => "Enter the six-digit code from your authenticator app."
    };

    [ObservableProperty]
    private List<string> _availableAuthTypes = new() { "totp" };

    public event Action? LoginSuccessful;

    public LoginViewModel() : this(App.Services.GetRequiredService<IVRChatApiService>(), App.Services.GetRequiredService<ICacheService>()) { }

    public LoginViewModel(IVRChatApiService apiService, ICacheService cacheService)
    {
        _apiService = apiService;
        _cacheService = cacheService;
        Console.WriteLine("[DEBUG] LoginViewModel initialized");
    }

    public async Task TryAutoLoginAsync()
    {
        IsLoading = true;
        try
        {
            Console.WriteLine("[AUTO-LOGIN] Checking for cached session...");
            
            // First try to restore from cached session (most seamless)
            var cachedSession = await _cacheService.LoadAsync<CachedSession>("session");
            if (cachedSession != null && !string.IsNullOrEmpty(cachedSession.AuthCookie))
            {
                Console.WriteLine("[AUTO-LOGIN] Found cached session, attempting restore...");
                IsAutoLoggingIn = true;
                SetStatus("Restoring session...", "Orange");

                var result = await _apiService.RestoreSessionAsync(cachedSession.AuthCookie, cachedSession.TwoFactorAuth);
                
                if (result.Success && (string.IsNullOrEmpty(cachedSession.UserId) || cachedSession.UserId == result.UserId))
                {
                    Console.WriteLine("[AUTO-LOGIN] Session restored successfully!");
                    SetStatus($"Welcome back, {result.DisplayName}!", "Green");
                    await Task.Delay(1000);
                    LoginSuccessful?.Invoke();
                    return;
                }
                else
                {
                    Console.WriteLine($"[AUTO-LOGIN] Session restore failed: {result.Message}");
                    _apiService.Logout();
                    // Clear invalid session
                    await _cacheService.DeleteAsync("session");
                }
            }

            // Try to load saved credentials
            var credentialsJson = await _cacheService.LoadSecureAsync("credentials");
            if (!string.IsNullOrEmpty(credentialsJson))
            {
                var credentials = System.Text.Json.JsonSerializer.Deserialize<CachedCredentials>(credentialsJson);
                if (credentials != null && !string.IsNullOrEmpty(credentials.Username))
                {
                    Console.WriteLine("[AUTO-LOGIN] Found saved credentials");
                    Username = credentials.Username;
                    Password = credentials.Password;
                    RememberMe = true;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AUTO-LOGIN] Error: {ex.Message}");
        }
        finally
        {
            IsAutoLoggingIn = false;
            IsLoading = false;
            if (!_apiService.IsLoggedIn)
            {
                SetStatus("", "White");
            }
        }
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsLoading) return;
        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            Console.WriteLine("[DEBUG] Empty username or password");
            SetStatus("Please enter username and password", "Red");
            return;
        }

        IsLoading = true;
        SetStatus("Logging in...", "Orange");
        Console.WriteLine("[DEBUG] Calling API login...");

        try
        {
            var result = await _apiService.LoginAsync(Username, Password);
            Console.WriteLine($"[DEBUG] Login result - Success: {result.Success}, Requires2FA: {result.Requires2FA}, Message: {result.Message}");

            if (result.Success)
            {
                SetStatus("Login successful!", "Green");
                await SaveCredentialsAndSessionAsync();
                await Task.Delay(500);
                Console.WriteLine("[DEBUG] Invoking LoginSuccessful event");
                LoginSuccessful?.Invoke();
            }
            else if (result.Requires2FA)
            {
                Console.WriteLine($"[DEBUG] 2FA required, types: {string.Join(", ", result.TwoFactorTypes)}");
                AvailableAuthTypes = TwoFactorMethods.Supported(result.TwoFactorTypes);
                if (AvailableAuthTypes.Count == 0) { ShowTwoFactor = false; SetStatus("This verification method is unsupported.", "Red"); return; }
                SelectedAuthType = AvailableAuthTypes.Contains("totp") ? "totp" : AvailableAuthTypes.First();
                ShowTwoFactor = true;
                SetStatus("Enter your 2FA code", "White");
            }
            else
            {
                SetStatus(result.Message ?? "Login failed", "Red");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DEBUG] Login exception: {ex}");
            SetStatus($"Error: {ex.Message}", "Red");
        }
        finally { IsLoading = false; }
    }

    [RelayCommand]
    private async Task Verify2FAAsync()
    {
        if (IsLoading) return;
        if (string.IsNullOrWhiteSpace(TwoFactorCode))
        {
            SetStatus("Please enter your 2FA code", "Red");
            return;
        }

        if (TwoFactorMethods.Normalize(SelectedAuthType) != "otp" && (TwoFactorCode.Length != 6 || !TwoFactorCode.All(char.IsDigit)))
        {
            SetStatus("Code must be 6 digits", "Red");
            return;
        }

        IsLoading = true;
        SetStatus("Verifying...", "Orange");

        try
        {
            var result = await _apiService.Verify2FAAsync(TwoFactorCode, SelectedAuthType);
            Console.WriteLine($"[DEBUG] 2FA result - Success: {result.Success}, Message: {result.Message}");

            if (result.Success)
            {
                SetStatus("2FA verified!", "Green");
                await SaveCredentialsAndSessionAsync();
                await Task.Delay(500);
                Console.WriteLine("[DEBUG] About to invoke LoginSuccessful event...");
                Console.WriteLine($"[DEBUG] LoginSuccessful event has subscribers: {LoginSuccessful != null}");
                LoginSuccessful?.Invoke();
                Console.WriteLine("[DEBUG] LoginSuccessful event invoked");
            }
            else
            {
                SetStatus(result.Message ?? "Invalid code", "Red");
                TwoFactorCode = "";
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DEBUG] 2FA exception: {ex}");
            SetStatus($"Error: {ex.Message}", "Red");
        }
        finally { IsLoading = false; }
    }

    private async Task SaveCredentialsAndSessionAsync()
    {
        try
        {
            // Save credentials if Remember Me is checked
            if (RememberMe)
            {
                var credentials = new CachedCredentials
                {
                    Username = Username,
                    Password = Password
                };
                var json = System.Text.Json.JsonSerializer.Serialize(credentials);
                await _cacheService.SaveSecureAsync("credentials", json);
                Console.WriteLine("[CACHE] Credentials saved securely");
            }
            else
            {
                // Clear saved credentials
                await _cacheService.DeleteSecureAsync("credentials");
                await _cacheService.DeleteAsync("session");
                return;
            }

            // Never retain a previous account if this login issued no reusable cookie.
            var authCookie = _apiService.GetAuthCookie();
            var twoFactorCookie = _apiService.GetTwoFactorCookie();
            
            if (!string.IsNullOrEmpty(authCookie))
            {
                var session = new CachedSession
                {
                    AuthCookie = authCookie,
                    TwoFactorAuth = twoFactorCookie,
                    ExpiresAt = DateTime.UtcNow.AddDays(7),
                    UserId = _apiService.CurrentUserId ?? "",
                    DisplayName = _apiService.CurrentUserDisplayName ?? ""
                };
                await _cacheService.SaveAsync("session", session);
                Console.WriteLine("[CACHE] Session saved");
            }
            else await _cacheService.DeleteAsync("session");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CACHE] Error saving credentials/session: {ex.Message}");
        }
    }

    [RelayCommand]
    private void BackToLogin()
    {
        if (IsLoading) return;
        _apiService.Logout();
        ShowTwoFactor = false;
        TwoFactorCode = "";
        SetStatus("", "White");
    }

    [RelayCommand]
    private void ToggleShowPassword()
    {
        ShowPassword = !ShowPassword;
    }

    [RelayCommand]
    private async Task ClearSavedDataAsync()
    {
        await _cacheService.DeleteAsync("session");
        await _cacheService.DeleteSecureAsync("credentials");
        Username = "";
        Password = "";
        RememberMe = false;
        SetStatus("Saved login data cleared", "Green");
    }

    private void SetStatus(string message, string color)
    {
        Console.WriteLine($"[DEBUG] Status: {message} (color: {color})");
        StatusMessage = message;
        StatusColor = color;
    }
}
