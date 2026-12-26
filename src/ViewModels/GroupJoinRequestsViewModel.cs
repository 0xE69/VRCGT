using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;
using Timer = System.Windows.Threading.DispatcherTimer;

namespace VRCGroupTools.ViewModels;

public partial class GroupJoinRequestsViewModel : ObservableObject
{
    internal JoinDecisionJournal Journal { get; set; } = new(() => new());
    private readonly IVRChatApiService _apiService;
    private readonly ISettingsService _settingsService;
    private Timer? _autoAcceptTimer;
    private int _session;
    private long _rosterSession;
    private string? _rosterActor;
    private string? _rosterGroup;
    private readonly Dictionary<(string User, string? Created), (string Action, JoinDecision Decision)> _results = new();
    internal Func<string,string,string[],string,bool> Review { get; set; } = Views.ActionReview.Confirm;
    private bool Current(string group) => _apiService.CurrentGroupId == group && !string.IsNullOrEmpty(_rosterActor) && _rosterGroup == group && ActiveGroup == group && _apiService.IsLoggedIn &&
        _apiService.CurrentUserId == _rosterActor && _apiService.InvitationSession == _rosterSession;

    private string ActiveGroup => string.IsNullOrEmpty(_settingsService.CurrentGroupId)
        ? _settingsService.Settings.GroupId ?? "" : _settingsService.CurrentGroupId;
    public DateTime? LastCheckUtc { get; private set; }
    public DateTime? NextCheckUtc { get; private set; }
    public bool LastCheckFailed { get; private set; }

    public void ResetGroup()
    {
        _paused = false;
        _results.Clear();
        _profiles.Clear();
        ++_enrichment;
        ProfileProgress = "";
        StopRemaining();
        _rosterGroup = null;
        IsMonitoring = false;
        AutoAcceptEnabled = false;
        _session++;
        LastCheckUtc = null;
        LastCheckFailed = false;
        JoinRequests.Clear();
        FilteredJoinRequests.Clear();
        TotalRequests = SelectedCount = 0;
        OnPropertyChanged(nameof(ReviewSummary));
        StatusMessage = "";
    }

    [ObservableProperty]
    private ObservableCollection<JoinRequestItemViewModel> _joinRequests = new();

    [ObservableProperty]
    private ObservableCollection<JoinRequestItemViewModel> _filteredJoinRequests = new();

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _only18Plus;

    [ObservableProperty]
    private bool _autoAcceptEnabled;

    [ObservableProperty]
    private bool _isMonitoring;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private int _totalRequests;

    [ObservableProperty]
    private int _autoAcceptIntervalSeconds = 30;

    public GroupJoinRequestsViewModel(
        IVRChatApiService apiService,
        ISettingsService settingsService)
    {
        _apiService = apiService;
        _settingsService = settingsService;
    }

    private int _filterVersion;
    private bool _paused;
    private int _batch;
    public bool Reviewing => JoinRequests.Any(r => r.IsProcessing || r.Outcome == Waiting);
    private const string Waiting = "Reviewed · waiting";

    [RelayCommand]
    private void StopRemaining()
    {
        ++_batch;
        AutoAcceptEnabled = false;
        FinishQueue();
        StatusMessage = "Remaining requests stopped. Submitted decisions may still complete.";
    }

    private void FinishQueue()
    {
        foreach (var row in JoinRequests.Where(r => r.Outcome == Waiting)) row.Outcome = "Stopped · not sent";
        OnPropertyChanged(nameof(ReviewSummary));
    }

    public string ReviewSummary => (Reviewing ? $"{JoinRequests.Count(r=>r.Outcome==Waiting)} waiting · {JoinRequests.Count(r=>r.IsProcessing)} checking or sending" :
        _paused ? "Paused after filter change" :
        AutoAcceptEnabled && IsMonitoring ? "Auto-accept" : "Manual review") +
        $" · {JoinRequests.Count(r=>r.Outcome.StartsWith("Unconfirmed"))} uncertain · {FilteredJoinRequests.Count:N0} visible · {JoinRequests.Count(x=>!x.Is18Plus):N0} without 18+ proof";
    partial void OnAutoAcceptEnabledChanged(bool value)
    {
        _filterVersion++;
        if (value) _paused = false;
        OnPropertyChanged(nameof(ReviewSummary));
    }

    partial void OnOnly18PlusChanged(bool value)
    {
        _filterVersion++;
        if (AutoAcceptEnabled)
        {
            _paused = true;
            AutoAcceptEnabled = false;
            StatusMessage = "Auto-accept paused. Review the new filter before enabling it again.";
        }
        ApplyFilters();
    }

    partial void OnIsMonitoringChanged(bool value)
    {
        _session++;
        _enrichment++;
        ProfileProgress = "";
        if (value)
        {
            StartMonitoring();
        }
        else
        {
            AutoAcceptEnabled = false;
            StopMonitoring();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadJoinRequestsAsync();
    }

    [RelayCommand]
    private void ToggleMonitoring()
    {
        IsMonitoring = !IsMonitoring;
    }

    private void StartMonitoring()
    {
        StatusMessage = "Monitoring started";
        
        // Initial load
        _ = LoadJoinRequestsAsync();

        // Setup auto-refresh timer
        var interval = TimeSpan.FromSeconds(Math.Max(1, AutoAcceptIntervalSeconds));
        NextCheckUtc = DateTime.UtcNow + interval;
        _autoAcceptTimer = new Timer { Interval = interval };
        _autoAcceptTimer.Tick += async (sender, _) =>
        {
            if (!IsMonitoring || !ReferenceEquals(_autoAcceptTimer, sender)) return;
            NextCheckUtc = DateTime.UtcNow + interval;
            await LoadJoinRequestsAsync();
        };
        _autoAcceptTimer.Start();
    }

    private void StopMonitoring()
    {
        StatusMessage = "Monitoring stopped";
        
        _autoAcceptTimer?.Stop();
        NextCheckUtc = null;
        _autoAcceptTimer = null;
    }

    private async Task LoadJoinRequestsAsync()
    {
        var session = _session;
        if (IsLoading)
            return;

        try
        {
            IsLoading = true;
            StatusMessage = "Loading join requests...";

            var groupId = _settingsService.CurrentGroupId;
            
            if (string.IsNullOrEmpty(groupId))
            {
                // Try fallback to Settings.GroupId
                groupId = _settingsService.Settings.GroupId;
            }

            if (string.IsNullOrEmpty(groupId))
            {
                StatusMessage = "No group configured";
                IsLoading = false;
                return;
            }

            var filter = _filterVersion;
            var login = _apiService.InvitationSession;
            var actor = _apiService.CurrentUserId;
            var requests = await _apiService.GetGroupJoinRequestsAsync(groupId);
            var recorded = requests.Count == 0 ? new Dictionary<string, string>() : await Journal.ReadAsync(groupId, requests);
            if (requests.Select(r => r.UserId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != requests.Count)
                throw new InvalidOperationException("Duplicate pending request");
            if (login != _apiService.InvitationSession || actor != _apiService.CurrentUserId) return;
            if (session != _session || groupId != ActiveGroup) return;
            LastCheckUtc = DateTime.UtcNow;
            LastCheckFailed = false;

            Application.Current.Dispatcher.Invoke(() =>
            {
                if (_rosterGroup != groupId || _rosterActor != actor) _results.Clear();
                _rosterGroup = groupId;
                _rosterSession = login;
                _rosterActor = actor;
                JoinRequests.Clear();
                foreach (var request in requests)
                {
                    var row = new JoinRequestItemViewModel(request, this);
                    if (recorded.TryGetValue(JoinDecisionJournal.Key(groupId, request.UserId, request.Identity), out var saved))
                    {
                        var parts = saved.Split('|');
                        _results[(request.UserId, request.Identity)] = (parts[0], parts.Last() switch
                        {
                            "confirmed" => JoinDecision.Confirmed,
                            "refused" => JoinDecision.Rejected,
                            _ => JoinDecision.Unknown
                        });
                    }
                    if (_results.TryGetValue((request.UserId, request.Identity), out var last))
                        row.Outcome = Describe(last.Action, last.Decision);
                    JoinRequests.Add(row);
                }

                TotalRequests = JoinRequests.Count;
                ApplyFilters();
            });

            StatusMessage = $"All pages loaded · {TotalRequests} requests";

            // Trigger enrichment in background
            if (Only18Plus && AutoAcceptEnabled) await EnrichRequestsAsync(session);
            else _ = EnrichRequestsAsync(session);

            // Auto-accept if enabled
            if (filter == _filterVersion && AutoAcceptEnabled && IsMonitoring)
            {
                await AutoAcceptPendingAsync(session, groupId);
            }
        }
        catch (Exception ex)
        {
            if (session != _session) return;
            LastCheckFailed = true;
            LastCheckUtc = DateTime.UtcNow;
            StatusMessage = "Join requests unavailable. Check access and refresh. Any displayed list is from an earlier check.";
            LoggingService.Warn("GROUP-REQUESTS", $"Request failed ({ex.GetType().Name}).");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private readonly Dictionary<string,(UserDetails User, DateTime Until)> _profiles = new();
    private int _enrichment;
    [ObservableProperty] private string _profileProgress = "";

    private async Task EnrichRequestsAsync(int session)
    {
        int job = ++_enrichment, done = 0;
        ProfileProgress = "";
        var requestsToEnrich = JoinRequests.Where(r => !r.IsEnriched).ToList();
        if (requestsToEnrich.Count == 0) return;

        foreach (var req in requestsToEnrich)
        {
            if (job != _enrichment || !JoinRequests.Contains(req) || session != _session || !Current(ActiveGroup)) return;

            try 
            {
                ProfileProgress = $"Checking profiles · {++done}/{requestsToEnrich.Count}";
                var key = $"{_rosterActor}:{_rosterSession}:{_rosterGroup}:{req.Request.UserId}";
                var user = !AutoAcceptEnabled && _profiles.TryGetValue(key, out var cached) && cached.Until > DateTime.UtcNow
                    ? cached.User : await _apiService.GetExactUserIdentityAsync(req.Request.UserId);
                if (job != _enrichment) return;
                if (session != _session || !JoinRequests.Contains(req) || !Current(ActiveGroup)) return;
                if (user?.UserId == req.Request.UserId && user != null)
                {
                    if (_profiles.Count >= 500) _profiles.Clear();
                    if (!_profiles.TryGetValue(key, out var prior) || prior.User != user)
                        _profiles[key] = (user, DateTime.UtcNow.AddSeconds(45));
                    req.UpdatedUserDetails(user);
                    
                    // Re-apply filters to update the view (e.g. for 18+ items popping in)
                    Application.Current.Dispatcher.Invoke(ApplyFilters);
                }
                
            }
            catch 
            {
                // Unverified evidence remains ineligible.
            }
        }
        if (job == _enrichment) ProfileProgress = "";
    }

    private void ApplyFilters()
    {
        FilteredJoinRequests.Clear();

        var filtered = JoinRequests.Where(r =>
        {
            // Apply 18+ filter
            if (Only18Plus && !r.Is18Plus)
                return false;

            return true;
        });

        foreach (var request in filtered)
        {
            FilteredJoinRequests.Add(request);
        }
        foreach (var row in JoinRequests.Where(r => r.IsSelected && Only18Plus && !r.Is18Plus))
            row.IsSelected = false;
        UpdateSelectedCount();
        OnPropertyChanged(nameof(ReviewSummary));
    }

    private async Task AutoAcceptPendingAsync(int session, string groupId)
    {
        var requestsToAccept = FilteredJoinRequests.Where(r => !r.IsProcessing && r.Outcome == "").ToList();
        
        if (requestsToAccept.Count == 0)
            return;

        StatusMessage = $"Auto-accepting {requestsToAccept.Count} requests...";
        var version = _filterVersion;
        bool CanSend() => version == _filterVersion && session == _session && IsMonitoring && AutoAcceptEnabled && Current(groupId);

        int skipped = 0, confirmed = 0;
        foreach (var row in requestsToAccept) row.Outcome = Waiting;
        try
        {
            foreach (var request in requestsToAccept)
            {
                if (!CanSend()) return;
                if (string.IsNullOrWhiteSpace(request.Request.Identity))
                {
                    request.Outcome = "Missing request identity · review manually";
                    skipped++;
                    continue;
                }
                var result = await Decide(request,groupId,"accept",CanSend);
                if (result == JoinDecision.Stopped && request.Outcome == Changed && CanSend()) { skipped++; continue; }
                if (result != JoinDecision.Confirmed) break;
                confirmed++;
                if (request != requestsToAccept[^1]) await Task.Delay(500);
            }
        }
        finally { FinishQueue(); }

        if (CanSend()) StatusMessage = $"{confirmed} confirmed · {skipped} need review · {requestsToAccept.Count-confirmed-skipped} stopped or unconfirmed";
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var request in FilteredJoinRequests)
        {
            request.IsSelected = true;
        }
        UpdateSelectedCount();
    }

    [RelayCommand]
    private void DeselectAll()
    {
        foreach (var request in JoinRequests)
        {
            request.IsSelected = false;
        }
        UpdateSelectedCount();
    }

    public void UpdateSelectedCount()
    {
        SelectedCount = FilteredJoinRequests.Count(r => r.IsSelected);
    }

    [RelayCommand]
    private Task ApproveSelectedAsync() => ApplyAsync("accept");

    [RelayCommand]
    private Task RejectSelectedAsync() => ApplyAsync("reject");

    private static string Describe(string action, JoinDecision result) => result switch
    {
        JoinDecision.Confirmed => action == "accept" ? "Approved" : "Rejected",
        JoinDecision.Rejected => $"Server refused {action} · Select to retry",
        JoinDecision.Unknown => "Unconfirmed · Check in VRChat",
        _ => ""
    };

    private async Task ApplyAsync(string action)
    {
        var group = ActiveGroup;
        var session = _session;
        var batch = _batch;
        bool Valid() => batch == _batch && session == _session && Current(group);
        if (IsLoading || LastCheckFailed || !Valid()) return;
        var rows = FilteredJoinRequests.Where(r => r.IsSelected && !r.IsProcessing).ToArray();
        if (rows.Length == 0) return;
        IsLoading = true;
        try
        {
            var targets = new List<JoinRequestItemViewModel>();
            foreach (var row in rows)
            {
                var key = (row.Request.UserId, row.Request.Identity);
                if (_results.TryGetValue(key, out var previous))
                {
                    if (previous.Decision != JoinDecision.Rejected || action != previous.Action ||
                        string.IsNullOrWhiteSpace(key.Identity)) continue;
                }
                targets.Add(row);
            }
            if (targets.Count == 0) { StatusMessage = "No eligible requests. Check unconfirmed decisions in VRChat."; return; }
            if (!Review(action == "accept" ? "Approve requests" : "Reject requests", group,
                targets.Select(r => $"{r.Request.DisplayName}  ·  {r.Request.UserId}").ToArray(),
                "Only the listed requests will be processed. Unconfirmed decisions are excluded.")) return;
            foreach (var row in targets) row.Outcome = Waiting;
            int confirmed = 0;
            foreach (var row in targets)
            {
                if (!Valid()) return;
                if (!row.IsSelected || !FilteredJoinRequests.Contains(row)) break;
                if (await Decide(row, group, action, () => Valid() && row.IsSelected) == JoinDecision.Confirmed) confirmed++;
                else break;
                if (row != targets[^1]) await Task.Delay(500);
            }
            if (Valid()) StatusMessage = $"{confirmed} of {targets.Count} confirmed. Review individual results before retrying.";
        }
        catch { if (Valid()) StatusMessage = "Could not verify pending requests. Refresh before retrying."; }
        finally { FinishQueue(); IsLoading = false; UpdateSelectedCount(); }
    }

    private const string Changed = "Changed or no longer eligible · refresh";
    private async Task<JoinDecision> Decide(JoinRequestItemViewModel row, string group, string action, Func<bool> valid)
    {
        var key = (row.Request.UserId, row.Request.Identity);
        bool Ready() => valid() && FilteredJoinRequests.Contains(row) && (!Only18Plus || row.Is18Plus) && key == (row.Request.UserId, row.Request.Identity);
        if (!Ready() || (_results.TryGetValue(key, out var prior) && prior.Decision != JoinDecision.Rejected))
            return JoinDecision.Stopped;
        row.IsProcessing = true;
        row.Outcome = "Checking request";
        OnPropertyChanged(nameof(ReviewSummary));
        bool verified = false;
        JoinDecision result;
        try
        {
            var live = await _apiService.GetGroupJoinRequestsAsync(group);
            var matches = live.Where(r => r.UserId == key.UserId).ToArray();
            if (!Ready() || string.IsNullOrWhiteSpace(key.Identity) || matches.Length != 1 ||
                matches[0].Identity != key.Identity || matches[0].RequestId != row.Request.RequestId || (Only18Plus && matches[0].ConflictingAge))
            {
                row.Outcome = Changed;
                return JoinDecision.Stopped;
            }
            verified = true;
            row.Outcome = "Submitting · awaiting response";
            result = await Journal.SendAsync(group, key.UserId, key.Identity, action, Ready, _apiService, row.Request.CreatedAt);
        }
        catch when (!verified) { row.Outcome = "Check failed · not sent"; return JoinDecision.Stopped; }
        catch { result = JoinDecision.Unknown; }
        finally { row.IsProcessing = false; }
        if (Current(group) && result != JoinDecision.Stopped) _results[key] = (action, result);
        row.Outcome = result == JoinDecision.Stopped ? "Stopped · not sent" : Describe(action, result);
        row.IsSelected = false;
        return result;
    }

    [RelayCommand]
    private void OpenUserProfile(string userId)
    {
        if (string.IsNullOrEmpty(userId))
            return;

        try
        {
            var vm = new UserProfileViewModel(userId, _apiService);
            var window = new VRCGroupTools.Views.UserProfileWindow(vm);
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to open profile: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public partial class JoinRequestItemViewModel : ObservableObject
{
    private readonly GroupJoinRequestsViewModel? _parent;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isProcessing;
    [ObservableProperty] private string _outcome = "";

    [ObservableProperty]
    private bool _isEnriched;

    public GroupJoinRequest Request { get; }

    // Cache enriched user details
    private UserDetails? _cachedUser;

    public JoinRequestItemViewModel(GroupJoinRequest request, GroupJoinRequestsViewModel? parent)
    {
        Request = request;
        _parent = parent;
        // If we already have tags from somewhere (cached), mark enriched? 
        // No, assume not enriched unless _cachedUser is set or we explicitly flag it.
    }

    partial void OnIsSelectedChanged(bool value)
    {
        _parent?.UpdateSelectedCount();
    }

    public void UpdatedUserDetails(UserDetails user)
    {
        _cachedUser = user;
        IsEnriched = true;
        
        Request.Tags = user.Tags;
        Request.IsAgeVerified = user.UserId == Request.UserId && user.IsAgeVerified && !Request.ConflictingAge;
        OnPropertyChanged(nameof(Eligibility));
        
        OnPropertyChanged(nameof(TrustLevel));
        OnPropertyChanged(nameof(TrustLevelBrush));
        OnPropertyChanged(nameof(Is18Plus));
    }

    public void UpdateTags(List<string> tags)
    {
        Request.Tags = tags;
        OnPropertyChanged(nameof(TrustLevel));
        OnPropertyChanged(nameof(TrustLevelBrush));
    }

    public bool Is18Plus => IsEnriched && Request.IsAgeVerified && !Request.ConflictingAge;
    public string Eligibility => Request.ConflictingAge ? "Conflicting or negative age evidence" :
        !IsEnriched ? "Awaiting verified profile" : Is18Plus ? "Verified adult profile" :
        _cachedUser?.UserId != Request.UserId ? "Profile identity mismatch" :
        _cachedUser?.AgeCheckReason ?? "No verified adult evidence";

    public string? TrustLevel
    {
        get
        {
            if (Request.Tags == null || Request.Tags.Count == 0)
                return "Visitor";

            if (Request.Tags.Contains("system_trust_legend")) return "Trusted User";
            if (Request.Tags.Contains("system_trust_veteran")) return "Trusted User";
            if (Request.Tags.Contains("system_trust_trusted")) return "Known User";
            if (Request.Tags.Contains("system_trust_known")) return "User";
            if (Request.Tags.Contains("system_trust_basic")) return "New User";

            var tagsLower = Request.Tags.Select(t => t.ToLowerInvariant()).ToList();
            if (tagsLower.Any(t => t.Contains("legend"))) return "Trusted User";
            if (tagsLower.Any(t => t.Contains("veteran"))) return "Trusted User";
            if (tagsLower.Any(t => t.Contains("trusted"))) return "Known User";
            if (tagsLower.Any(t => t.Contains("known"))) return "User";
            if (tagsLower.Any(t => t.Contains("basic"))) return "New User";

            return "Visitor";
        }
    }

    public Brush TrustLevelBrush
    {
        get
        {
            return TrustLevel switch
            {
                "Trusted User" => new SolidColorBrush(Color.FromRgb(138, 43, 226)),
                "Known User" => new SolidColorBrush(Color.FromRgb(255, 123, 0)),
                "User" => new SolidColorBrush(Color.FromRgb(46, 204, 113)),
                "New User" => new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                "Visitor" => new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                _ => new SolidColorBrush(Colors.Gray)
            };
        }
    }
}
