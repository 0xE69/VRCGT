using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed record ProfileMembership(string GroupName, string? JoinedAt, IReadOnlyList<string> Roles, string DisplayName)
{
    public string Joined => DateTime.TryParse(JoinedAt, out var date) ? $"Joined {date:dd MMM yyyy}" : "";
    public string[] RoleLabels => Roles.Count == 0 ? ["No assigned roles"] : Roles.ToArray();
}

public partial class UserProfileViewModel : ObservableObject
{
    private readonly IVRChatApiService? _apiService;

    [ObservableProperty]
    private string _userId = string.Empty;

    [ObservableProperty]
    private UserDetails? _user;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _trustRank = "Loading...";

    [ObservableProperty]
    private Brush _trustRankBrush = new SolidColorBrush(Colors.Gray);

    public ProfileMembership? Membership { get; }
    public string DisplayName => User?.DisplayName ?? Membership?.DisplayName ?? "VRChat user";
    public string Bio => string.IsNullOrWhiteSpace(User?.Bio) ? "No public bio." : User.Bio.Trim();
    [ObservableProperty] private bool _loadFailed;
    [ObservableProperty] private string _copyLabel = "Copy ID";

    partial void OnUserChanged(UserDetails? value)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Bio));
    }

    public UserProfileViewModel(UserDetails user, ProfileMembership? membership = null)
    {
        Membership = membership;
        User = user;
        UserId = user.UserId;
        UpdateDisplays();
    }

    public UserProfileViewModel(string userId, IVRChatApiService apiService, ProfileMembership? membership = null)
    {
        Membership = membership;
        UserId = userId;
        _apiService = apiService;
        _ = LoadUserAsync();
    }

    [RelayCommand]
    private async Task LoadUserAsync()
    {
        if (_apiService == null || IsLoading) return;
        
        try 
        {
            IsLoading = true;
            LoadFailed = false;
            TrustRank = "Loading...";
            
            var user = await _apiService.GetUserAsync(UserId);
            if (user != null)
            {
                User = user;
                UpdateDisplays();
            }
            else
            {
                TrustRank = "Profile unavailable";
                LoadFailed = true;
            }
        }
        catch (Exception)
        {
            TrustRank = "Profile unavailable";
            LoadFailed = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateDisplays()
    {
        if (User == null) return;

        // Calculate Trust Rank
        CalculateTrustRank();
    }

    private void CalculateTrustRank()
    {
        if (User == null || User.Tags == null)
        {
            TrustRank = "Visitor";
            TrustRankBrush = new SolidColorBrush(Color.FromRgb(149, 165, 166));
            return;
        }

        var tags = User.Tags;

        if (tags.Contains("system_trust_legend")) { TrustRank = "Trusted User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(138, 43, 226)); return; }
        if (tags.Contains("system_trust_veteran")) { TrustRank = "Trusted User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(138, 43, 226)); return; }
        if (tags.Contains("system_trust_trusted")) { TrustRank = "Known User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(255, 123, 0)); return; }
        if (tags.Contains("system_trust_known")) { TrustRank = "User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(46, 204, 113)); return; }
        if (tags.Contains("system_trust_basic")) { TrustRank = "New User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(52, 152, 219)); return; }

        var tagsLower = tags.Select(t => t.ToLowerInvariant()).ToList();
        if (tagsLower.Any(t => t.Contains("legend") || t.Contains("veteran"))) { TrustRank = "Trusted User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(138, 43, 226)); return; }
        if (tagsLower.Any(t => t.Contains("trusted"))) { TrustRank = "Known User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(255, 123, 0)); return; }
        if (tagsLower.Any(t => t.Contains("known"))) { TrustRank = "User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(46, 204, 113)); return; }
        if (tagsLower.Any(t => t.Contains("basic"))) { TrustRank = "New User"; TrustRankBrush = new SolidColorBrush(Color.FromRgb(52, 152, 219)); return; }

        TrustRank = "Visitor";
        TrustRankBrush = new SolidColorBrush(Color.FromRgb(149, 165, 166));
    }

    [RelayCommand]
    private async Task CopyIdAsync()
    {
        try { Clipboard.SetText(UserId); CopyLabel = "Copied"; }
        catch (System.Runtime.InteropServices.ExternalException) { CopyLabel = "Try again"; }
        await Task.Delay(1600);
        CopyLabel = "Copy ID";
    }

    [RelayCommand]
    private void OpenWebProfile()
    {
        if (string.IsNullOrEmpty(UserId)) return;
        var url = $"https://vrchat.com/home/user/{UserId}";
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to open profile: {ex.Message}");
        }
    }
}
