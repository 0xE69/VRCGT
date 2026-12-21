using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class BadgeScannerViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly ISettingsService _settingsService;
    private readonly ICacheService _cacheService;
    private CancellationTokenSource? _cancellationTokenSource;

    [ObservableProperty]
    private string _groupId = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeScan))]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusMessage = "Ready to scan";

    [ObservableProperty]
    private int _totalMembers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownCount))]
    private int _scannedMembers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownCount))]
    private int _verifiedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownCount))]
    private int _unverifiedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownCount))]
    private int _kickedCount;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _filterMode = "All";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeScan))]
    private bool _isKicking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeScan))]
    private bool _isLoading;

    [ObservableProperty]
    private int _selectedCount;

    public int UnknownCount => Math.Max(0, ScannedMembers - VerifiedCount - UnverifiedCount - KickedCount);

    public bool CanChangeScan => !IsScanning && !IsKicking && !IsLoading;

    public ObservableCollection<MemberScanResult> AllResults { get; } = new();
    public ObservableCollection<MemberScanResult> FilteredResults { get; } = new();

    public BadgeScannerViewModel()
    {
        _apiService = App.Services.GetRequiredService<IVRChatApiService>();
        _settingsService = App.Services.GetRequiredService<ISettingsService>();
        _cacheService = App.Services.GetRequiredService<ICacheService>();
        GroupId = _settingsService.Settings.GroupId ?? "";
    }

    partial void OnFilterModeChanged(string value)
    {
        ApplyFilter();
    }

    private bool MatchesFilter(MemberScanResult row) => FilterMode switch
    {
        "Verified" => !row.WasKicked && row.IsAgeVerified == true,
        "Unverified" => !row.WasKicked && row.IsAgeVerified == false,
        "Unknown" => !row.WasKicked && row.IsAgeVerified == null,
        _ => true
    };

    private void ApplyFilter()
    {
        FilteredResults.Clear();
        foreach (var row in AllResults.Where(MatchesFilter))
            FilteredResults.Add(row);
    }

    private void ResetResults()
    {
        foreach (var row in AllResults)
            row.PropertyChanged -= ResultChanged;
        AllResults.Clear();
        FilteredResults.Clear();
        SelectedCount = 0;
    }

    private void AddResult(MemberScanResult row)
    {
        // Cached rows must never restore a previous moderation selection.
        row.IsSelected = false;
        row.PropertyChanged += ResultChanged;
        AllResults.Add(row);
        if (MatchesFilter(row))
            FilteredResults.Add(row);
    }

    private void ResultChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MemberScanResult.IsSelected) && sender is MemberScanResult row)
            SelectedCount += row.IsSelected ? 1 : -1;
    }

    private void MarkKicked(MemberScanResult row)
    {
        row.IsSelected = false;
        row.WasKicked = true;
        KickedCount++;
        if (row.IsAgeVerified == true) VerifiedCount--;
        if (row.IsAgeVerified == false) UnverifiedCount--;
    }

    private sealed record ScanScope(string Group, string? Actor, long Session, long Generation);
    private long _generation;
    private ScanScope? _ready;
    private DateTimeOffset RetryUntil => (_apiService as VRChatApiService)?.BadgeRetryUntil ?? default;

    partial void OnGroupIdChanged(string value) => InvalidateScan();

    public void InvalidateScan()
    {
        Interlocked.Increment(ref _generation);
        _ready = null;
        _cancellationTokenSource?.Cancel();
        ResetResults();
        VerifiedCount = UnverifiedCount = KickedCount = ScannedMembers = TotalMembers = 0;
        ProgressPercent = 0;
        StatusMessage = "Ready to scan";
    }

    private ScanScope? BeginScan()
    {
        if (!CanChangeScan) return null;
        InvalidateScan();
        var group = NormalizeGroupId(GroupId);
        if (!ApprovalPublisher.Id(group, "grp"))
        {
            StatusMessage = "Enter a valid group ID or group URL";
            return null;
        }
        return new(group, _apiService.CurrentUserId, _apiService.InvitationSession, _generation);
    }

    private bool Current(ScanScope scope) =>
        scope.Generation == Interlocked.Read(ref _generation) && scope.Actor == _apiService.CurrentUserId &&
        scope.Session == _apiService.InvitationSession && scope.Group == NormalizeGroupId(GroupId);

    private bool CanModerate(ScanScope scope) => Current(scope) && scope == _ready &&
        _apiService.IsLoggedIn && ApprovalPublisher.Id(scope.Actor, "usr") &&
        scope.Group == _apiService.CurrentGroupId;

    private static string CacheKey(ScanScope scope) => $"badge_scan_v2_{scope.Group}";

    private async Task<UserDetails?> ReadProfileAsync(ScanScope scope, string id, CancellationToken token)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            while (RetryUntil > DateTimeOffset.UtcNow)
            {
                StatusMessage = $"Rate limited · waiting until {RetryUntil.ToLocalTime():g} · {ScannedMembers:N0} scanned";
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp((RetryUntil - DateTimeOffset.UtcNow).TotalMilliseconds, 1, 60000)), token);
            }
            token.ThrowIfCancellationRequested();
            if (!Current(scope)) return null;
            var user = await _apiService.GetUserAsync(id);
            token.ThrowIfCancellationRequested();
            if (user != null || RetryUntil <= DateTimeOffset.UtcNow)
                return user?.UserId == id ? user : null;
        }
        throw new InvalidOperationException("Repeated rate limits. Scan stopped and previous cache retained.");
    }

    [RelayCommand]
    private async Task StartScanAsync()
    {
        if (BeginScan() is not { } scope) return;
        IsScanning = true;
        using var cancellation = new CancellationTokenSource();
        _cancellationTokenSource = cancellation;
        var token = cancellation.Token;
        StatusMessage = "Fetching group members...";
        try
        {
            var members = await _apiService.GetGroupMembersAsync(scope.Group, (count, _) =>
            {
                if (Current(scope) && !token.IsCancellationRequested)
                    StatusMessage = $"Found {count} members...";
            }, requireComplete: true);
            token.ThrowIfCancellationRequested();
            if (!Current(scope)) return;
            if (members.Count == 0 || members.Any(m => !ApprovalPublisher.Id(m.UserId, "usr")) ||
                members.Select(m => m.UserId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != members.Count)
            {
                StatusMessage = "Empty or inconsistent member list. Previous cache retained.";
                return;
            }
            TotalMembers = members.Count;
            var missing = 0;
            foreach (var member in members)
            {
                if (ScannedMembers > 0 && ScannedMembers % 100 == 0)
                    await Task.Delay(3000, token);
                var user = await ReadProfileAsync(scope, member.UserId, token);
                if (!Current(scope)) return;
                if (user == null) missing++;
                AddResult(new MemberScanResult
                {
                    UserId = member.UserId,
                    DisplayName = user?.DisplayName ?? member.DisplayName,
                    IsAgeVerified = user?.VerificationEvidence,
                    Badges = user?.Badges ?? new()
                });
                if (user?.VerificationEvidence == true) VerifiedCount++;
                if (user?.VerificationEvidence == false) UnverifiedCount++;
                ScannedMembers++;
                ProgressPercent = (double)ScannedMembers / TotalMembers * 100;
                StatusMessage = $"Scanned {ScannedMembers:N0} of {TotalMembers:N0} members";
            }

            if (missing > 0)
            {
                StatusMessage = $"{missing:N0} profiles unavailable · previous cache retained · rescan before moderation";
                return;
            }
            await _cacheService.SaveAsync(CacheKey(scope), AllResults.ToList());
            token.ThrowIfCancellationRequested();
            if (!Current(scope)) return;
            _ready = scope;
            StatusMessage = $"Scan complete · {ScannedMembers:N0} members";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (Current(scope)) StatusMessage = "Scan cancelled";
        }
        catch (Exception ex)
        {
            if (Current(scope)) StatusMessage = $"Scan stopped: {ex.Message}";
        }
        finally
        {
            _cancellationTokenSource = null;
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void StopScan()
    {
        _cancellationTokenSource?.Cancel();
        StatusMessage = "Scan cancelled";
    }

    [RelayCommand]
    private async Task LoadFromCacheAsync()
    {
        if (BeginScan() is not { } scope) return;
        StatusMessage = "Loading cached scan results...";
        IsLoading = true;
        try
        {
            var cached = await _cacheService.LoadAsync<List<MemberScanResult>>(CacheKey(scope));
            if (!Current(scope)) return;
            var legacy = cached == null;
            if (legacy)
                cached = await _cacheService.LoadAsync<List<MemberScanResult>>($"badge_scan_{scope.Group}");
            if (!Current(scope)) return;
            if (cached == null || cached.Count == 0)
            {
                StatusMessage = "No cached scan results found";
                return;
            }
            foreach (var item in cached)
            {
                // Older versions stored missing evidence as false.
                if (legacy && item.IsAgeVerified == false) item.IsAgeVerified = null;
                AddResult(item);
            }
            TotalMembers = ScannedMembers = AllResults.Count;
            VerifiedCount = AllResults.Count(r => !r.WasKicked && r.IsAgeVerified == true);
            UnverifiedCount = AllResults.Count(r => !r.WasKicked && r.IsAgeVerified == false);
            KickedCount = AllResults.Count(r => r.WasKicked);
            ProgressPercent = 100;
            if (!legacy) _ready = scope;
            StatusMessage = legacy ? "Legacy results · scan again before moderation" : $"Loaded {AllResults.Count:N0} cached results";
        }
        catch (Exception ex)
        {
            if (Current(scope)) StatusMessage = $"Could not load cached results. {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static string NormalizeGroupId(string groupId)
    {
        var cleanGroupId = groupId.Trim();
        if (groupId.Contains("vrchat.com"))
        {
            var match = System.Text.RegularExpressions.Regex.Match(groupId, @"grp_[a-f0-9-]+");
            if (match.Success)
                cleanGroupId = match.Value;
        }

        return cleanGroupId;
    }

    [RelayCommand]
    private void SelectAllUnverified()
    {
        foreach (var result in AllResults.Where(r => r.IsAgeVerified == false && !r.WasKicked))
        {
            result.IsSelected = true;
        }
        StatusMessage = $"{SelectedCount:N0} selected across all filters";
    }

    [RelayCommand]
    private void UnselectAll()
    {
        foreach (var result in AllResults)
        {
            result.IsSelected = false;
        }
        StatusMessage = "Cleared selection";
    }

    [RelayCommand]
    private void CopyUnverifiedToClipboard()
    {
        var unverified = AllResults.Where(r => r.IsAgeVerified == false && !r.WasKicked).ToList();
        if (unverified.Count == 0)
        {
            StatusMessage = "No unverified members to copy";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Unverified Members ({unverified.Count}):");
        sb.AppendLine(new string('-', 50));
        
        foreach (var member in unverified)
        {
            sb.AppendLine($"{member.DisplayName} | {member.UserId}");
        }

        try
        {
            System.Windows.Clipboard.SetText(sb.ToString());
            StatusMessage = $"Copied {unverified.Count} unverified members to clipboard";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to copy to clipboard: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CopyFilteredToClipboard()
    {
        if (FilteredResults.Count == 0)
        {
            StatusMessage = "No results to copy";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Filtered Results ({FilteredResults.Count}):");
        sb.AppendLine(new string('-', 50));
        
        foreach (var member in FilteredResults)
        {
            var status = member.VerificationStatus;
            sb.AppendLine($"{member.DisplayName} | {member.UserId} | {status}");
        }

        try
        {
            System.Windows.Clipboard.SetText(sb.ToString());
            StatusMessage = $"Copied {FilteredResults.Count} results to clipboard";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to copy to clipboard: {ex.Message}";
        }
    }

    [RelayCommand]
    private Task KickSelectedAsync() => KickAsync(selectedOnly: true);

    [RelayCommand]
    private Task KickAllUnverifiedAsync() => KickAsync(selectedOnly: false);

    private static bool ConfirmKicks(string group, string[] targets)
    {
        var dialog = new Window
        {
            Owner = Application.Current.MainWindow, Title = "Review member removals",
            Width = 630, Height = 480, MinWidth = 440, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "VrcSurface");
        dialog.SetResourceReference(Window.ForegroundProperty, "VrcText");
        var panel = new DockPanel { Margin = new Thickness(20) };
        dialog.Content = panel;
        var heading = new TextBlock
        {
            Text = $"Kick up to {targets.Length:N0} members from {group}?\n" +
                "This includes members hidden by filters. Each profile will be checked again. Removed members must rejoin.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14)
        };
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 92 };
        var confirm = new Button { Content = $"Kick {targets.Length:N0} members", Margin = new Thickness(10, 0, 0, 0) };
        confirm.SetResourceReference(Button.StyleProperty, "VrcDangerButton");
        confirm.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        var list = new ListBox { ItemsSource = targets };
        list.SetResourceReference(ListBox.BackgroundProperty, "VrcInput");
        list.SetResourceReference(ListBox.ForegroundProperty, "VrcText");
        panel.Children.Add(list);
        return dialog.ShowDialog() == true;
    }

    private async Task KickAsync(bool selectedOnly)
    {
        if (!CanChangeScan) return;
        if (_ready is not { } scope || !CanModerate(scope))
        {
            StatusMessage = "Complete a scan or load current results for the active group before moderation.";
            return;
        }
        var targets = AllResults.Where(r => r.CanSelect && (!selectedOnly || r.IsSelected) &&
                !string.Equals(r.UserId, scope.Actor, StringComparison.OrdinalIgnoreCase) && ApprovalPublisher.Id(r.UserId, "usr"))
            .DistinctBy(r => r.UserId, StringComparer.OrdinalIgnoreCase)
            .Select(r => (Row: r, Id: r.UserId, Name: r.DisplayName)).ToArray();
        if (targets.Length == 0)
        {
            StatusMessage = "No eligible members. Only explicitly unverified members can be removed.";
            return;
        }

        IsKicking = true;
        int kicked = 0, skipped = 0;
        try
        {
            if (!ConfirmKicks(scope.Group, targets.Select(t => $"{t.Id}   ·   {t.Name}").ToArray()))
            {
                if (Current(scope)) StatusMessage = "Removal cancelled";
                return;
            }
            foreach (var target in targets)
            {
                bool Valid() => CanModerate(scope) && target.Row.UserId == target.Id &&
                    target.Row.CanSelect && (!selectedOnly || target.Row.IsSelected) &&
                    RetryUntil <= DateTimeOffset.UtcNow;
                if (!Valid()) break;
                StatusMessage = $"Rechecking profiles · {kicked} kicked · {skipped} skipped";
                var user = await _apiService.GetUserAsync(target.Id);
                if (!Valid()) break;
                if (user?.UserId != target.Id || user.VerificationEvidence != false)
                {
                    skipped++;
                    continue;
                }
                var success = await _apiService.KickGroupMemberGuardedAsync(scope.Group, target.Id, Valid);
                if (!Current(scope)) return;
                if (!success) break;
                MarkKicked(target.Row);
                kicked++;
                await Task.Delay(500);
            }
            if (!Current(scope)) return;
            if (kicked > 0)
            {
                ApplyFilter();
                await _cacheService.SaveAsync(CacheKey(scope), AllResults.ToList());
            }
            if (Current(scope))
            {
                var outcome = kicked + skipped == targets.Length ? "Complete" :
                    RetryUntil > DateTimeOffset.UtcNow ? "Stopped · rate limited" : "Stopped · review before retrying";
                StatusMessage = $"{outcome} · {kicked} kicked · {skipped} skipped";
            }
        }
        catch (Exception ex)
        {
            if (Current(scope)) StatusMessage = $"Stopped · {kicked} kicked · {ex.Message}";
        }
        finally { IsKicking = false; }
    }

    [RelayCommand]
    private void ExportToCSV()
    {
        if (AllResults.Count == 0)
        {
            StatusMessage = "No results to export";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"VRC_AgeVerification_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = _settingsService.Settings.LastExportPath ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("User ID,Display Name,Age Verified,Kicked,Badges");

                foreach (var result in AllResults)
                {
                    var verified = result.IsAgeVerified switch
                    {
                        true => "Yes",
                        false => "No",
                        _ => "Unknown"
                    };
                    var kicked = result.WasKicked ? "Yes" : "No";
                    var badges = string.Join("; ", result.Badges);
                    sb.AppendLine($"\"{result.UserId}\",\"{result.DisplayName}\",\"{verified}\",\"{kicked}\",\"{badges}\"");
                }

                File.WriteAllText(dialog.FileName, sb.ToString());
                _settingsService.Settings.LastExportPath = Path.GetDirectoryName(dialog.FileName);
                _settingsService.Save();

                StatusMessage = $"Exported {AllResults.Count} results to {Path.GetFileName(dialog.FileName)}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Export failed: {ex.Message}";
            }
        }
    }
}

public partial class MemberScanResult : ObservableObject
{
    public string UserId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool? IsAgeVerified { get; set; }
    public List<string> Badges { get; set; } = new();
    
    [ObservableProperty]
    private bool _isSelected;
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VerificationStatus))]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private bool _wasKicked;

    public bool CanSelect => !WasKicked && IsAgeVerified == false;

    public string VerificationStatus => WasKicked ? "Kicked" : IsAgeVerified switch
    {
        true => "Verified 18+",
        false => "Not verified",
        _ => "Unknown"
    };
}
