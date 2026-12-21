using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;
using VRCGroupTools.Helpers;
using VRCGroupTools.Models;

namespace VRCGroupTools.ViewModels;

public partial class BansListViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly MainViewModel _mainViewModel;
    private readonly IModerationService _moderationService;
    private readonly IDiscordWebhookService _discordService;
    private readonly ICacheService _cacheService;

    [ObservableProperty] private ObservableCollection<GroupBanEntry> _bans = new();
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _filter = string.Empty;
    [ObservableProperty] private bool _showInstanceBans = true;
    [ObservableProperty] private bool _showGroupBans = true;
    [ObservableProperty] private bool _showMemberBans = true;
    [ObservableProperty] private bool _showNonMemberBans = true;
    
    // User search for banning
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private ObservableCollection<UserSearchResult> _searchResults = new();
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private string _banReason = string.Empty;
    [ObservableProperty] private UserSearchResult? _selectedSearchResult;

    public BansListViewModel()
    {
        _apiService = App.Services.GetRequiredService<IVRChatApiService>();
        _mainViewModel = App.Services.GetRequiredService<MainViewModel>();
        _moderationService = (App.Services.GetService(typeof(IModerationService)) as IModerationService)!;
        _discordService = (App.Services.GetService(typeof(IDiscordWebhookService)) as IDiscordWebhookService)!;
        _cacheService = App.Services.GetRequiredService<ICacheService>();
    }

    public IEnumerable<GroupBanEntry> FilteredBans
    {
        get
        {
            var filtered = Bans.AsEnumerable();
            
            // Filter by ban type
            if (!ShowInstanceBans || !ShowGroupBans)
            {
                filtered = filtered.Where(b =>
                    (b.IsInstanceBan && ShowInstanceBans) ||
                    (!b.IsInstanceBan && ShowGroupBans));
            }
            
            // Filter by membership status
            if (!ShowMemberBans || !ShowNonMemberBans)
            {
                filtered = filtered.Where(b =>
                    (b.WasMember && ShowMemberBans) ||
                    (!b.WasMember && ShowNonMemberBans));
            }
            
            // Text filter
            if (!string.IsNullOrWhiteSpace(Filter))
            {
                filtered = filtered.Where(b =>
                    (b.DisplayName ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
                    (b.UserId ?? string.Empty).Contains(Filter, StringComparison.OrdinalIgnoreCase));
            }
            
            return filtered;
        }
    }

    private long _generation;
    private ReviewScope? _source;
    private ReviewScope Current => new(_mainViewModel.GroupId, _apiService.CurrentUserId, _apiService.InvitationSession, _generation);
    private bool Valid(ReviewScope scope) => scope.Matches(_mainViewModel, _apiService, _generation);
    internal Func<string, bool> Confirm { get; set; } = ReviewScope.Confirm;

    public void ResetGroup()
    {
        _generation++;
        _source = null;
        IsBusy = false;
        _searchScope = null;
        IsSearching = false;
        ClearSearch();
        Filter = "";
        Bans.Clear();
        OnPropertyChanged(nameof(FilteredBans));
    }

    private ReviewScope? _searchScope;
    [RelayCommand] private Task RefreshAsync() => LoadAsync(false);
    [RelayCommand] private Task LoadFromCacheAsync() => LoadAsync(true);

    private async Task LoadAsync(bool cached)
    {
        var scope = Current;
        if (IsBusy || !Valid(scope)) return;
        IsBusy = true;
        Status = "Loading bans…";
        try
        {
            var key = $"group_bans_{scope.Group}";
            var rows = cached ? await _cacheService.LoadAsync<List<GroupBanEntry>>(key)
                : await _apiService.GetGroupBansAsync(scope.Group);
            if (!Valid(scope)) return;
            if (rows == null) { Status = "No cached bans found."; return; }
            if (!cached) await _cacheService.SaveAsync(key, rows);
            if (!Valid(scope)) return;
            Bans = new(rows);
            _source = scope;
            OnPropertyChanged(nameof(FilteredBans));
            Status = cached ? $"Loaded {rows.Count} cached bans." : $"Synced {rows.Count} bans at {DateTime.Now:t}.";
        }
        catch { if (Valid(scope)) Status = "Unable to load bans. Previous results retained."; }
        finally { if (_generation == scope.Generation) IsBusy = false; }
    }

    [RelayCommand]
    private async Task UnbanAsync(GroupBanEntry? entry)
    {
        var scope = Current;
        if (entry == null || IsBusy  || string.IsNullOrWhiteSpace(entry.UserId)) return;
        var id = entry.UserId;
        bool Ready() => Valid(scope) && _source == scope && Bans.Contains(entry) && entry.UserId == id;
        if (!Ready()) return;
        IsBusy = true;
        try
        {
            if (!Confirm($"Unban {entry.DisplayName} ({id})?\n{_mainViewModel.SelectedGroup?.GroupName} ({scope.Group})") || !Ready()) return;
            var accepted = await _apiService.UnbanGroupMemberGuardedAsync(scope.Group, id, Ready);
            if (!Ready()) return;
            if (!accepted) { Status = "Action failed. Refresh to verify."; return; }
            Bans.Remove(entry);
            OnPropertyChanged(nameof(FilteredBans));
            Status = "User unbanned.";
            try { await _cacheService.SaveAsync($"group_bans_{scope.Group}", Bans.ToList()); }
            catch { if (Valid(scope)) Status = "User unbanned. Cache update failed."; }
        }
        catch { if (Valid(scope)) Status = "Action unconfirmed. Refresh to verify."; }
        finally { if (_generation == scope.Generation) IsBusy = false; }
    }

    partial void OnFilterChanged(string value)
    {
        OnPropertyChanged(nameof(FilteredBans));
    }

    partial void OnShowInstanceBansChanged(bool value)
    {
        OnPropertyChanged(nameof(FilteredBans));
    }

    partial void OnShowGroupBansChanged(bool value)
    {
        OnPropertyChanged(nameof(FilteredBans));
    }

    partial void OnShowMemberBansChanged(bool value)
    {
        OnPropertyChanged(nameof(FilteredBans));
    }

    partial void OnShowNonMemberBansChanged(bool value)
    {
        OnPropertyChanged(nameof(FilteredBans));
    }

    [RelayCommand]
    private async Task SearchUsersAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchQuery) || SearchQuery.Length < 3)
        {
            Status = "Enter at least 3 characters to search.";
            return;
        }

        var scope = Current;
        if (!Valid(scope)) return;
        _searchScope = null;
        SelectedSearchResult = null;
        IsSearching = true;
        Status = $"Searching for '{SearchQuery}'...";
        SearchResults.Clear();

        try
        {
            var results = await ModerationUserSearch.SearchAsync(SearchQuery, _apiService.LookupUserByIdAsync, _apiService.SearchUsersAsync);
            if (!Valid(scope)) return;
            _searchScope = scope;
            foreach (var user in results) SearchResults.Add(user);
            Status = results.Count == 0 ? "User not found (or no name matches)." : $"Found {results.Count} users. Verify exact User ID and selected group before banning.";
        }
        catch (ArgumentException ex) { Status = ex.Message; }
        catch (Exception ex) { Status = $"User lookup API error (not a not-found result): {ex.Message}"; }
        finally { if (_generation == scope.Generation) IsSearching = false; }
    }

    [RelayCommand]
    private async Task BanSelectedUserAsync()
    {
        if (SelectedSearchResult == null)
        {
            Status = "Select a user to ban.";
            return;
        }

        var groupId = _mainViewModel.GroupId;
        if (string.IsNullOrWhiteSpace(groupId))
        {
            Status = "Set a Group ID first.";
            return;
        }

        var scope = Current;
        if (IsBusy || !Valid(scope) || _searchScope != scope || !SearchResults.Contains(SelectedSearchResult)) return;
        var selected = SelectedSearchResult;
        var target = new GroupBanTarget(groupId, selected.UserId, selected.DisplayName, _apiService.CurrentUserId ?? "");
        IsBusy = true;
        try
        {
            Status = await GroupBanWorkflow.RunAsync(target,
                () => !Valid(scope) || SelectedSearchResult != selected || SelectedSearchResult == null ? null : new GroupBanTarget(_mainViewModel.GroupId ?? "", SelectedSearchResult.UserId, SelectedSearchResult.DisplayName, _apiService.CurrentUserId ?? ""),
                t => GroupBanWorkflow.CanBanAsync(_apiService, t),
                async t =>
                {
                    if (System.Windows.MessageBox.Show($"Ban {t.DisplayName} ({t.UserId}) from {t.GroupId}?", "Confirm group ban", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return null;
                    return await ModerationDialogHelper.ShowModerationDialogAsync("ban", t.GroupId, t.UserId, t.DisplayName);
                },
                (t, request) => ModerationDialogHelper.ExecuteModerationActionAsync(t.GroupId, request, _apiService, _moderationService));
        }
        catch (Exception ex) { Status = $"Ban not confirmed: {ex.Message}"; }
        finally { if (_generation == scope.Generation) IsBusy = false; }
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchQuery = string.Empty;
        SearchResults.Clear();
        BanReason = string.Empty;
        SelectedSearchResult = null;
        Status = string.Empty;
    }

    [RelayCommand]
    private void SelectSearchResult(UserSearchResult? result)
    {
        SelectedSearchResult = result;
        if (result != null)
        {
            Status = $"Selected: {result.DisplayName}. Enter ban reason and click 'Ban User'.";
        }
    }
}
