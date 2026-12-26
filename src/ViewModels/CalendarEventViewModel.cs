using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public partial class CalendarEventViewModel : ObservableObject
{
    private readonly ICalendarEventService _eventService;
    private readonly IVRChatApiService _apiService;
    private readonly Func<string> _currentGroup;
    private readonly Func<List<string>> _groups;

    [ObservableProperty]
    private ObservableCollection<CalendarEvent> _events = new();

    [ObservableProperty]
    private ObservableCollection<EventTemplate> _templates = new();

    [ObservableProperty]
    private CalendarEvent _draft = new()
    {
        StartTime = DateTime.Now.AddHours(1),
        EndTime = DateTime.Now.AddHours(2),
        Visibility = "Public",
        Category = "Hangout"
    };

    [ObservableProperty]
    private string _draftRecurrenceType = "None";

    [ObservableProperty] private bool _recMon;
    [ObservableProperty] private bool _recTue;
    [ObservableProperty] private bool _recWed;
    [ObservableProperty] private bool _recThu;
    [ObservableProperty] private bool _recFri;
    [ObservableProperty] private bool _recSat;
    [ObservableProperty] private bool _recSun;

    [ObservableProperty]
    private string _draftMonthDaysText = "";

    [ObservableProperty]
    private DateTime? _draftRecurrenceUntil;

    [ObservableProperty]
    private DateTime? _draftSpecificDate;

    [ObservableProperty]
    private ObservableCollection<DateTime> _draftSpecificDates = new();

    [ObservableProperty]
    private string _draftTagsText = "";

    [ObservableProperty] private bool _draftPlatformWindows;
    [ObservableProperty] private bool _draftPlatformAndroid;
    [ObservableProperty] private bool _draftPlatformIos;

    [ObservableProperty]
    private EventTemplate _templateDraft = new()
    {
        Duration = TimeSpan.FromHours(1),
        Visibility = "Public",
        Category = "Hangout"
    };

    [ObservableProperty]
    private string _templateTagsText = "";

    [ObservableProperty] private bool _templatePlatformWindows;
    [ObservableProperty] private bool _templatePlatformAndroid;
    [ObservableProperty] private bool _templatePlatformIos;

    [ObservableProperty]
    private CalendarEvent? _selectedEvent;

    [ObservableProperty]
    private EventTemplate? _selectedTemplate;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _recurrenceHint = "Choose recurrence pattern";

    // Automation
    [ObservableProperty] private ObservableCollection<EventAutomationRule> _automationRules = new();
    [ObservableProperty] private EventAutomationRule? _selectedAutomationRule;
    [ObservableProperty] private ObservableCollection<string> _availableTimeZones = new();
    [ObservableProperty] private ObservableCollection<string> _managedGroupIds = new();

    // Language search for Events
    [ObservableProperty] private string _languageSearchText = "";
    [ObservableProperty] private bool _showLanguageSuggestions;
    public ObservableCollection<LanguageOption> SelectedLanguages { get; } = new();
    public ObservableCollection<LanguageOption> FilteredLanguages { get; } = new();

    // Language search for Templates  
    [ObservableProperty] private string _templateLanguageSearchText = "";
    [ObservableProperty] private bool _showTemplateLanguageSuggestions;
    public ObservableCollection<LanguageOption> SelectedTemplateLanguages { get; } = new();
    public ObservableCollection<LanguageOption> FilteredTemplateLanguages { get; } = new();

    // All available languages (internal use)
    private readonly List<LanguageOption> _allLanguages = new();

    public ObservableCollection<LanguageOption> LanguageOptions { get; } = new();
    public ObservableCollection<LanguageOption> TemplateLanguageOptions { get; } = new();

    public IReadOnlyList<string> VisibilityOptions { get; } = new[] { "Public", "Group" };
    
    public IReadOnlyList<AutomationTriggerType> TriggerTypes { get; } = Enum.GetValues<AutomationTriggerType>().Cast<AutomationTriggerType>().ToList();

    public IReadOnlyList<string> Categories { get; } = new[]
    {
        "Music", "Gaming", "Hangout", "Exploring", "Avatars", "Film & Media",
        "Dance", "Roleplaying", "Performance", "Wellness", "Arts", "Education", "Other"
    };

    public IReadOnlyList<string> RecurrenceTypes { get; } = new[] { "None", "Weekly", "Monthly", "SpecificDates" };

    public CalendarEventViewModel() : this(App.Services.GetRequiredService<ICalendarEventService>(),
        App.Services.GetRequiredService<IVRChatApiService>(),
        () => App.Services.GetRequiredService<MainViewModel>().GroupId,
        () => App.Services.GetRequiredService<MainViewModel>().ManagedGroups.Select(g => g.GroupId).ToList()) { }

    public CalendarEventViewModel(ICalendarEventService events, IVRChatApiService api, Func<string> currentGroup, Func<List<string>> groups)
    {
        _eventService = events;
        _apiService = api;
        _currentGroup = currentGroup;
        _groups = groups;
        InitializeLanguages();
        InitializeTimeZones();
        SyncDraftUi(Draft);
        SyncTemplateUi(TemplateDraft);
    }

    private void InitializeTimeZones()
    {
        var zones = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).ToList();
        AvailableTimeZones = new ObservableCollection<string>(zones);
    }
    
    private void RefreshGroups()
    {
        var groups = _groups();
        // Add current group if not in list
        if (!string.IsNullOrEmpty(_currentGroup()) && !groups.Contains(_currentGroup()))
        {
            groups.Add(_currentGroup());
        }
        ManagedGroupIds = new ObservableCollection<string>(groups);
    }

    partial void OnLanguageSearchTextChanged(string value)
    {
        UpdateFilteredLanguages(value, FilteredLanguages, SelectedLanguages);
        ShowLanguageSuggestions = !string.IsNullOrWhiteSpace(value) && FilteredLanguages.Count > 0;
    }

    partial void OnTemplateLanguageSearchTextChanged(string value)
    {
        UpdateFilteredLanguages(value, FilteredTemplateLanguages, SelectedTemplateLanguages);
        ShowTemplateLanguageSuggestions = !string.IsNullOrWhiteSpace(value) && FilteredTemplateLanguages.Count > 0;
    }

    private void UpdateFilteredLanguages(string searchText, ObservableCollection<LanguageOption> filtered, ObservableCollection<LanguageOption> selected)
    {
        filtered.Clear();
        if (string.IsNullOrWhiteSpace(searchText)) return;

        var selectedCodes = selected.Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = _allLanguages
            .Where(l => !selectedCodes.Contains(l.Code))
            .Where(l => l.Display.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                        l.Code.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            .Take(10);

        foreach (var match in matches)
        {
            filtered.Add(match);
        }
    }

    [RelayCommand]
    private void AddLanguage(LanguageOption? lang)
    {
        if (lang == null) return;
        if (!SelectedLanguages.Any(l => l.Code.Equals(lang.Code, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedLanguages.Add(new LanguageOption(lang.Code, lang.Display));
        }
        LanguageSearchText = "";
        ShowLanguageSuggestions = false;
    }

    [RelayCommand]
    private void RemoveLanguage(LanguageOption? lang)
    {
        if (lang == null) return;
        var toRemove = SelectedLanguages.FirstOrDefault(l => l.Code.Equals(lang.Code, StringComparison.OrdinalIgnoreCase));
        if (toRemove != null) SelectedLanguages.Remove(toRemove);
    }

    [RelayCommand]
    private void AddFirstLanguageMatch()
    {
        var first = FilteredLanguages.FirstOrDefault();
        if (first != null) AddLanguage(first);
    }

    [RelayCommand]
    private void AddTemplateLanguage(LanguageOption? lang)
    {
        if (lang == null) return;
        if (!SelectedTemplateLanguages.Any(l => l.Code.Equals(lang.Code, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedTemplateLanguages.Add(new LanguageOption(lang.Code, lang.Display));
        }
        TemplateLanguageSearchText = "";
        ShowTemplateLanguageSuggestions = false;
    }

    [RelayCommand]
    private void RemoveTemplateLanguage(LanguageOption? lang)
    {
        if (lang == null) return;
        var toRemove = SelectedTemplateLanguages.FirstOrDefault(l => l.Code.Equals(lang.Code, StringComparison.OrdinalIgnoreCase));
        if (toRemove != null) SelectedTemplateLanguages.Remove(toRemove);
    }

    [RelayCommand]
    private void AddFirstTemplateLanguageMatch()
    {
        var first = FilteredTemplateLanguages.FirstOrDefault();
        if (first != null) AddTemplateLanguage(first);
    }

    partial void OnDraftChanged(CalendarEvent value) => SyncDraftUi(value);
    partial void OnTemplateDraftChanged(EventTemplate value) => SyncTemplateUi(value);

    public async Task InitializeAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        IsBusy = true;
        RefreshGroups();
        
        var events = await _eventService.GetEventsAsync();
        var templates = await _eventService.GetTemplatesAsync();
        var rules = await _eventService.GetAutomationRulesAsync();
        
        Events = new ObservableCollection<CalendarEvent>(events);
        Templates = new ObservableCollection<EventTemplate>(templates);
        AutomationRules = new ObservableCollection<EventAutomationRule>(rules);
        PendingPosts = new(await _eventService.GetPendingPostsAsync());
        
        IsBusy = false;
    }

    [RelayCommand]
    private async Task SaveEventAsync()
    {
        if (!TryApplyScheduleFields()) { StatusMessage = "Choose start/end dates and valid 24-hour HH:mm clocks."; return; }
        ApplyDraftUiToModel();
        Draft.Visibility = NormalizeVisibility(Draft.Visibility);
        Draft.Category = NormalizeCategory(Draft.Category);

        if (string.IsNullOrWhiteSpace(Draft.Name))
        {
            StatusMessage = "Please enter an event name.";
            return;
        }

        if (!ScheduleTime.TryUtc(Draft.StartTime, Draft.TimeZoneId, out var startUtc) ||
            !ScheduleTime.TryUtc(Draft.EndTime, Draft.TimeZoneId, out var endUtc))
        {
            StatusMessage = "Select a valid timezone and unambiguous local times (DST gap/fold needs explicit correction).";
            return;
        }
        if (endUtc <= startUtc)
        {
            StatusMessage = "End time must be after start time.";
            return;
        }

        IsBusy = true;
        try
        {
        // Ensure GroupId is set if not already
        if (string.IsNullOrEmpty(Draft.GroupId))
        {
            Draft.GroupId = _currentGroup();
        }
        
        var draft=Draft;
        var children=(await _eventService.GetEventsAsync()).Where(e=>e.SeriesId==draft.Id && e.GroupId==draft.GroupId &&
            ScheduleTime.TryUtc(e.StartTime,e.TimeZoneId,out var at) && at>DateTime.UtcNow).ToList();
        if (children.Count>0)
        {
            var hosts=await new PeopleRecords(()=>new(),draft.GroupId).GetAsync("event-hosts",new Dictionary<Guid,string>());
            var editable=children.Where(e=>e.SeriesLabel=="Occurrence" && e.ExecutedRuleIds?.Count==0).ToList();
            var preview=$"Recalculate {editable.Count} upcoming dates and preserve {children.Count-editable.Count} exceptions?\n"+
                $"{editable.Count(e=>hosts.ContainsKey(e.Id))} dates have hosts. Matching dates keep their hosts. Removed dates lose their slots. Review overlaps in Dashboard.\nNo posts will be sent.";
            if (System.Windows.MessageBox.Show(preview,"Update series",System.Windows.MessageBoxButton.OKCancel,
                System.Windows.MessageBoxImage.Question,System.Windows.MessageBoxResult.Cancel)!=System.Windows.MessageBoxResult.OK) return;
        }
        if (!ReferenceEquals(draft,Draft)) return;
        await _eventService.AddOrUpdateEventAsync(draft);
        // Saving schedules is local only. Publishing requires the separate per-item artwork/content approval workflow.
        // Never let an edit or recurrence refresh implicitly upload or create a VRChat event.
        await _eventService.GenerateRecurringEventsAsync();
        await LoadAsync();
        StatusMessage = "Event saved locally (not published). Scheduled posts are approval-only drafts.";
        Draft = new CalendarEvent
        {
            StartTime = DateTime.Now.AddHours(1),
            EndTime = DateTime.Now.AddHours(2),
            Visibility = Draft.Visibility,
            Category = Draft.Category,
            Recurrence = new RecurrenceOptions { Type = "None", Enabled = false }
        };
        DraftRecurrenceType = "None";
        RecSun = RecMon = RecTue = RecWed = RecThu = RecFri = RecSat = false;
        DraftMonthDaysText = "";
        DraftRecurrenceUntil = null;
        DraftSpecificDates = new ObservableCollection<DateTime>();
        SyncLanguageSelections(LanguageOptions, Draft.Languages);
        SelectedLanguages.Clear();
        LanguageSearchText = "";
        }
        catch { StatusMessage = "Could not save local schedule. Check storage permissions/data; nothing was published."; }
        finally { IsBusy = false; }
    }
    
    [ObservableProperty] private ObservableCollection<ScheduledPostDraft> _pendingPosts = new();
    [RelayCommand]
    private async Task PrepareDuePostsAsync()
    {
        try
        {
            await _eventService.RunAutomationChecksAsync();
            PendingPosts = new(await _eventService.GetPendingPostsAsync());
            StatusMessage = "Due drafts prepared locally. Nothing published or sent to Discord; approve each item separately before manual publication.";
        }
        catch { StatusMessage = "Draft preparation failed. Existing schedules/history retained; no external actions performed."; }
    }

    [RelayCommand]
    private void StartDraftChecks()
    {
        if (_eventService is CalendarEventService service) service.StartAutomationService();
        StatusMessage = "Local draft checks started for this session (60 seconds). No unattended VRChat or Discord publication.";
    }
    [RelayCommand]
    private void PauseDraftChecks()
    {
        if (_eventService is CalendarEventService service) service.StopAutomationService();
        StatusMessage = "Local draft checks paused.";
    }

    [RelayCommand]
    private async Task AddAutomationRuleAsync()
    {
        var rule = new EventAutomationRule { Name = "New Rule", FilterGroupId = _currentGroup(), Enabled = false };
        await _eventService.AddOrUpdateAutomationRuleAsync(rule);
        await LoadAsync();
        SelectedAutomationRule = AutomationRules.FirstOrDefault(r => r.Id == rule.Id);
    }
    
    [RelayCommand]
    private async Task SaveAutomationRuleAsync()
    {
        if (SelectedAutomationRule == null) return;
        await _eventService.AddOrUpdateAutomationRuleAsync(SelectedAutomationRule);
        StatusMessage = "Rule saved.";
        await LoadAsync();
    }
    
    [RelayCommand]
    private async Task DeleteAutomationRuleAsync()
    {
        if (SelectedAutomationRule == null) return;
        await _eventService.DeleteAutomationRuleAsync(SelectedAutomationRule.Id);
        await LoadAsync();
        SelectedAutomationRule = null;
    }
    
    [RelayCommand]
    private async Task ExportDataAsync()
    {
        var dialog = new SaveFileDialog { Filter = "JSON files (*.json)|*.json", FileName = "VRCGroupTools_Events.json" };
        if (dialog.ShowDialog() == true)
        {
            await _eventService.ExportDataAsync(dialog.FileName);
            StatusMessage = "Export complete.";
        }
    }
    
    [RelayCommand]
    private async Task ImportDataAsync()
    {
        var dialog = new OpenFileDialog { Filter = "JSON files (*.json)|*.json" };
        if (dialog.ShowDialog() == true)
        {
            if (System.Windows.MessageBox.Show("Importing data will merge with existing events. Continue?", "Import", System.Windows.MessageBoxButton.YesNo) == System.Windows.MessageBoxResult.Yes)
            {
                await _eventService.ImportDataAsync(dialog.FileName);
                await LoadAsync();
                StatusMessage = "Import complete.";
            }
        }
    }
    
    [RelayCommand]
    private void UploadImageForDraft()
    {
        BrowseEventThumbnail();
        StatusMessage = "Artwork selected locally. Upload happens only after exact event preview approval.";
    }

    [RelayCommand]
    private async Task DeleteEventAsync(CalendarEvent? evt)
    {
        if (evt == null) return;
        var groupId = _currentGroup();
        IsBusy = true;
        // Local deletion only; never implicitly delete a remote event.
        await _eventService.DeleteEventAsync(evt.Id);
        await LoadAsync();
        StatusMessage = "Event deleted.";
        IsBusy = false;
    }

    [RelayCommand]
    private void EditEvent(CalendarEvent? evt)
    {
        if (evt == null) return;
        // Deep clone via JSON
        var json = System.Text.Json.JsonSerializer.Serialize(evt);
        var clone = System.Text.Json.JsonSerializer.Deserialize<CalendarEvent>(json);
        if (clone != null)
        {
            Draft = clone;
            StatusMessage = "Event loaded for editing.";
        }
    }

    [RelayCommand]
    private async Task DuplicateEventAsync(CalendarEvent? evt)
    {
        if (evt == null) return;
        var duration = evt.EndTime - evt.StartTime;
        var newStart = evt.StartTime.AddDays(7);
        var newEnd = newStart.Add(duration);
        IsBusy = true;
        await _eventService.DuplicateEventAsync(evt.Id, newStart, newEnd);
        await LoadAsync();
        StatusMessage = "Event duplicated +7 days.";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task SaveTemplateAsync()
    {
        if (string.IsNullOrWhiteSpace(TemplateDraft.Name))
        {
            StatusMessage = "Template needs a name.";
            return;
        }
        ApplyTemplateUiToModel();
        IsBusy = true;
        await _eventService.AddOrUpdateTemplateAsync(TemplateDraft);
        await LoadAsync();
        StatusMessage = "Template saved.";
        TemplateDraft = new EventTemplate
        {
            Duration = TimeSpan.FromHours(1),
            Visibility = TemplateDraft.Visibility,
            Category = TemplateDraft.Category
        };
        SyncLanguageSelections(TemplateLanguageOptions, TemplateDraft.Languages);
        IsBusy = false;
    }

    [RelayCommand]
    private async Task DeleteTemplateAsync(EventTemplate? template)
    {
        if (template == null) return;
        IsBusy = true;
        await _eventService.DeleteTemplateAsync(template.Id);
        await LoadAsync();
        StatusMessage = "Template deleted.";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task CreateFromTemplateAsync(EventTemplate? template)
    {
        if (template == null) return;
        var start = DateTime.Now.AddDays(1).Date.AddHours(18);
        var end = start.Add(template.Duration);
        IsBusy = true;
        await _eventService.CreateFromTemplateAsync(template.Id, start, end);
        await LoadAsync();
        StatusMessage = "Event created from template.";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        await _eventService.GenerateRecurringEventsAsync();
        await LoadAsync();
        StatusMessage = "Events refreshed.";
        IsBusy = false;
    }

    [RelayCommand]
    private async Task SyncFromVrChatAsync()
    {
        var groupId = _currentGroup();
        if (string.IsNullOrWhiteSpace(groupId))
        {
            StatusMessage = "Set a Group ID first (sidebar).";
            return;
        }

        IsBusy = true;
        try
        {
            var remote = await _apiService.GetGroupEventsAsync(groupId);
            if (remote.Count == 0)
            {
                StatusMessage = "No events found on VRChat for this group.";
                return;
            }
            foreach (var evt in remote)
            {
                var mapped = new CalendarEvent
                {
                    GroupId = groupId,
                    TimeZoneId = TimeZoneInfo.Local.Id,
                    ExternalId = evt.Id,
                    ExternalImageId = evt.ImageId,
                    Name = evt.Title,
                    Description = evt.Description,
                    Category = NormalizeCategory(evt.Category),
                    Visibility = NormalizeVisibility(evt.AccessType.Equals("group", StringComparison.OrdinalIgnoreCase) ? "Group" : "Public"),
                    StartTime = evt.StartsAt.ToLocalTime(),
                    EndTime = evt.EndsAt.ToLocalTime(),
                    Languages = evt.Languages ?? new List<string>(),
                    Platforms = evt.Platforms ?? new List<string>(),
                    Tags = evt.Tags ?? new List<string>(),
                    SendNotification = evt.SendCreationNotification,
                    Recurrence = new RecurrenceOptions { Enabled = false, Type = "None" }
                };
                await _eventService.AddOrUpdateEventAsync(mapped);
            }
            await LoadAsync();
            StatusMessage = $"Synced {Events.Count} events from VRChat.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Sync failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void AddSpecificDate()
    {
        if (DraftSpecificDate.HasValue)
        {
            var date = DraftSpecificDate.Value.Date;
            if (!DraftSpecificDates.Contains(date))
            {
                DraftSpecificDates.Add(date);
                DraftSpecificDates = new ObservableCollection<DateTime>(DraftSpecificDates.OrderBy(d => d));
            }
            DraftSpecificDate = null;
        }
    }

    [RelayCommand]
    private void RemoveSpecificDate(DateTime? date)
    {
        if (!date.HasValue) return;
        if (DraftSpecificDates.Contains(date.Value))
        {
            DraftSpecificDates.Remove(date.Value);
            DraftSpecificDates = new ObservableCollection<DateTime>(DraftSpecificDates.OrderBy(d => d));
        }
    }

    [RelayCommand]
    private void BrowseEventThumbnail()
    {
        var dialog = BuildImageDialog();
        if (dialog.ShowDialog() == true)
        {
            Draft.ThumbnailPath = dialog.FileName;
            OnPropertyChanged(nameof(Draft));
        }
    }

    [RelayCommand]
    private void BrowseTemplateThumbnail()
    {
        var dialog = BuildImageDialog();
        if (dialog.ShowDialog() == true)
        {
            TemplateDraft.ThumbnailPath = dialog.FileName;
            OnPropertyChanged(nameof(TemplateDraft));
        }
    }

    private void ApplyDraftUiToModel()
    {
        Draft.Languages = SelectedLanguages.Select(l => l.Code).ToList();
        Draft.Tags = ParseCsv(DraftTagsText);
        Draft.Platforms = BuildPlatforms(DraftPlatformWindows, DraftPlatformAndroid, DraftPlatformIos);
        var rec = Draft.Recurrence ??= new RecurrenceOptions();
        rec.Enabled = Draft.Recurrence.Enabled && DraftRecurrenceType != "None";
        rec.Type = DraftRecurrenceType;
        rec.DaysOfWeek = BuildSelectedDays();
        rec.MonthDays = ParseMonthDays(DraftMonthDaysText);
        rec.SpecificDates = DraftSpecificDates.ToList();
        rec.Until = DraftRecurrenceUntil;
        if (!rec.Enabled)
        {
            rec.Type = "None";
            rec.DaysOfWeek.Clear();
            rec.MonthDays.Clear();
            rec.SpecificDates.Clear();
            rec.Until = null;
        }
        Draft.Recurrence = rec;
    }

    private void ApplyTemplateUiToModel()
    {
        TemplateDraft.Languages = SelectedTemplateLanguages.Select(l => l.Code).ToList();
        TemplateDraft.Tags = ParseCsv(TemplateTagsText);
        TemplateDraft.Platforms = BuildPlatforms(TemplatePlatformWindows, TemplatePlatformAndroid, TemplatePlatformIos);
        TemplateDraft.Visibility = NormalizeVisibility(TemplateDraft.Visibility);
        TemplateDraft.Category = NormalizeCategory(TemplateDraft.Category);
    }

    private void SyncDraftUi(CalendarEvent value)
    {
        SyncScheduleFields(value);
        value.Languages ??= new List<string>();
        value.Tags ??= new List<string>();
        value.Platforms ??= new List<string>();
        value.Recurrence ??= new RecurrenceOptions();
        value.Recurrence.DaysOfWeek ??= new List<DayOfWeek>();
        value.Recurrence.MonthDays ??= new List<int>();
        value.Recurrence.SpecificDates ??= new List<DateTime>();
        DraftTagsText = string.Join(", ", value.Tags);
        DraftPlatformWindows = value.Platforms.Contains("Windows", StringComparer.OrdinalIgnoreCase);
        DraftPlatformAndroid = value.Platforms.Contains("Android", StringComparer.OrdinalIgnoreCase);
        DraftPlatformIos = value.Platforms.Contains("iOS", StringComparer.OrdinalIgnoreCase);

        SyncLanguageSelections(LanguageOptions, value.Languages);
        SyncLanguageSelectionsToNew(SelectedLanguages, value.Languages);

        DraftRecurrenceType = string.IsNullOrWhiteSpace(value.Recurrence.Type) ? "None" : value.Recurrence.Type;
        RecSun = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Sunday);
        RecMon = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Monday);
        RecTue = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Tuesday);
        RecWed = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Wednesday);
        RecThu = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Thursday);
        RecFri = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Friday);
        RecSat = value.Recurrence.DaysOfWeek.Contains(DayOfWeek.Saturday);
        DraftMonthDaysText = string.Join(", ", value.Recurrence.MonthDays);
        DraftRecurrenceUntil = value.Recurrence.Until;
        DraftSpecificDates = new ObservableCollection<DateTime>(value.Recurrence.SpecificDates.OrderBy(d => d));
    }

    private void SyncTemplateUi(EventTemplate value)
    {
        value.Languages ??= new List<string>();
        value.Tags ??= new List<string>();
        value.Platforms ??= new List<string>();
        TemplateTagsText = string.Join(", ", value.Tags);
        TemplatePlatformWindows = value.Platforms.Contains("Windows", StringComparer.OrdinalIgnoreCase);
        TemplatePlatformAndroid = value.Platforms.Contains("Android", StringComparer.OrdinalIgnoreCase);
        TemplatePlatformIos = value.Platforms.Contains("iOS", StringComparer.OrdinalIgnoreCase);
        SyncLanguageSelections(TemplateLanguageOptions, value.Languages);
        SyncLanguageSelectionsToNew(SelectedTemplateLanguages, value.Languages);
    }

    private static List<string> ParseCsv(string text)
    {
        return text
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> BuildPlatforms(bool win, bool android, bool ios)
    {
        var list = new List<string>();
        if (win) list.Add("Windows");
        if (android) list.Add("Android");
        if (ios) list.Add("iOS");
        return list;
    }

    private List<DayOfWeek> BuildSelectedDays()
    {
        var list = new List<DayOfWeek>();
        if (RecSun) list.Add(DayOfWeek.Sunday);
        if (RecMon) list.Add(DayOfWeek.Monday);
        if (RecTue) list.Add(DayOfWeek.Tuesday);
        if (RecWed) list.Add(DayOfWeek.Wednesday);
        if (RecThu) list.Add(DayOfWeek.Thursday);
        if (RecFri) list.Add(DayOfWeek.Friday);
        if (RecSat) list.Add(DayOfWeek.Saturday);
        return list;
    }

    private static List<int> ParseMonthDays(string text)
    {
        return text
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Select(t => int.TryParse(t, out var n) ? n : -1)
            .Where(n => n >= 1 && n <= 31)
            .Distinct()
            .OrderBy(n => n)
            .ToList();
    }



    private string NormalizeVisibility(string visibility)
    {
        return VisibilityOptions.Contains(visibility) ? visibility : "Public";
    }

    private string NormalizeCategory(string category)
    {
        return Categories.Contains(category) ? category : "Other";
    }

    private static List<string>? MapPlatforms(List<string>? platforms)
    {
        if (platforms == null || platforms.Count == 0) return null;
        var mapped = new List<string>();
        foreach (var p in platforms)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            var key = p.Trim().ToLowerInvariant();
            switch (key)
            {
                case "windows":
                case "pc":
                case "standalonewindows":
                    mapped.Add("standalonewindows");
                    break;
                case "android":
                case "quest":
                    mapped.Add("android");
                    break;
                case "ios":
                    mapped.Add("ios");
                    break;
            }
        }
        return mapped.Count == 0 ? null : mapped.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly Dictionary<string, string> LanguageMap = new(StringComparer.OrdinalIgnoreCase)
    {
        { "english", "eng" }, { "en", "eng" }, { "eng", "eng" },
        { "spanish", "spa" }, { "es", "spa" }, { "spa", "spa" },
        { "japanese", "jpn" }, { "jp", "jpn" }, { "jpn", "jpn" },
        { "chinese", "zho" }, { "zh", "zho" }, { "zho", "zho" },
        { "german", "deu" }, { "de", "deu" }, { "deu", "deu" },
        { "french", "fra" }, { "fr", "fra" }, { "fra", "fra" },
        { "russian", "rus" }, { "ru", "rus" }, { "rus", "rus" },
        { "portuguese", "por" }, { "pt", "por" }, { "por", "por" },
        { "korean", "kor" }, { "ko", "kor" }, { "kor", "kor" },
        { "polish", "pol" }, { "pl", "pol" }, { "pol", "pol" },
        { "italian", "ita" }, { "it", "ita" }, { "ita", "ita" },
        { "thai", "tha" }, { "th", "tha" }, { "tha", "tha" },
        { "dutch", "nld" }, { "nl", "nld" }, { "nld", "nld" },
        { "arabic", "ara" }, { "ar", "ara" }, { "ara", "ara" },
        { "swedish", "swe" }, { "sv", "swe" }, { "swe", "swe" },
        { "norwegian", "nor" }, { "no", "nor" }, { "nor", "nor" },
        { "turkish", "tur" }, { "tr", "tur" }, { "tur", "tur" },
        { "danish", "dan" }, { "da", "dan" }, { "dan", "dan" },
        { "ukrainian", "ukr" }, { "uk", "ukr" }, { "ukr", "ukr" },
        { "indonesian", "ind" }, { "id", "ind" }, { "ind", "ind" },
        { "vietnamese", "vie" }, { "vi", "vie" }, { "vie", "vie" },
        { "czech", "ces" }, { "cs", "ces" }, { "ces", "ces" },
        { "croatian", "hrv" }, { "hr", "hrv" }, { "hrv", "hrv" },
        { "finnish", "fin" }, { "fi", "fin" }, { "fin", "fin" },
        { "romanian", "ron" }, { "ro", "ron" }, { "ron", "ron" },
        { "hungarian", "hun" }, { "hu", "hun" }, { "hun", "hun" },
        { "hebrew", "heb" }, { "he", "heb" }, { "heb", "heb" },
        { "afrikaans", "afr" }, { "af", "afr" }, { "afr", "afr" },
        { "bengali", "ben" }, { "bn", "ben" }, { "ben", "ben" },
        { "bulgarian", "bul" }, { "bg", "bul" }, { "bul", "bul" },
        { "welsh", "cym" }, { "cy", "cym" }, { "cym", "cym" },
        { "greek", "ell" }, { "el", "ell" }, { "ell", "ell" },
        { "estonian", "est" }, { "et", "est" }, { "est", "est" },
        { "filipino", "fil" }, { "tl", "fil" }, { "fil", "fil" },
        { "hindi", "hin" }, { "hi", "hin" }, { "hin", "hin" },
        { "icelandic", "isl" }, { "is", "isl" }, { "isl", "isl" },
        { "latvian", "lav" }, { "lv", "lav" }, { "lav", "lav" },
        { "lithuanian", "lit" }, { "lt", "lit" }, { "lit", "lit" },
        { "luxembourgish", "ltz" }, { "lb", "ltz" }, { "ltz", "ltz" },
        { "marathi", "mar" }, { "mr", "mar" }, { "mar", "mar" },
        { "macedonian", "mkd" }, { "mk", "mkd" }, { "mkd", "mkd" },
        { "malay", "msa" }, { "ms", "msa" }, { "msa", "msa" },
        { "slovak", "slk" }, { "sk", "slk" }, { "slk", "slk" },
        { "slovenian", "slv" }, { "sl", "slv" }, { "slv", "slv" },
        { "telugu", "tel" }, { "te", "tel" }, { "tel", "tel" },
        { "maori", "mri" }, { "mi", "mri" }, { "mri", "mri" },
        { "esperanto", "epo" }, { "eo", "epo" }, { "epo", "epo" },
        { "toki pona", "tok" }, { "tok", "tok" }
    };

    private static List<string>? MapLanguages(List<string>? languages)
    {
        if (languages == null || languages.Count == 0) return null;
        var mapped = new List<string>();
        foreach (var lang in languages)
        {
            if (string.IsNullOrWhiteSpace(lang)) continue;
            var key = lang.Trim();
            if (LanguageMap.TryGetValue(key, out var code))
            {
                mapped.Add(code);
            }
        }
        return mapped.Count == 0 ? null : mapped.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void SeedLanguages(ObservableCollection<LanguageOption> target)
    {
        target.Clear();
        foreach (var kvp in LanguageMap)
        {
            if (kvp.Key.Length != 3) continue; // only canonical codes
            if (target.Any(o => string.Equals(o.Code, kvp.Key, StringComparison.OrdinalIgnoreCase))) continue;
            target.Add(new LanguageOption(kvp.Key, kvp.Key.ToUpperInvariant()));
        }
    }

    private void InitializeLanguages()
    {
        _allLanguages.Clear();
        // Add all languages with friendly names
        var languageNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "eng", "English" }, { "spa", "Spanish" }, { "jpn", "Japanese" },
            { "zho", "Chinese" }, { "deu", "German" }, { "fra", "French" },
            { "rus", "Russian" }, { "por", "Portuguese" }, { "kor", "Korean" },
            { "pol", "Polish" }, { "ita", "Italian" }, { "tha", "Thai" },
            { "nld", "Dutch" }, { "ara", "Arabic" }, { "swe", "Swedish" },
            { "nor", "Norwegian" }, { "tur", "Turkish" }, { "dan", "Danish" },
            { "ukr", "Ukrainian" }, { "ind", "Indonesian" }, { "vie", "Vietnamese" },
            { "ces", "Czech" }, { "hrv", "Croatian" }, { "fin", "Finnish" },
            { "ron", "Romanian" }, { "hun", "Hungarian" }, { "heb", "Hebrew" },
            { "afr", "Afrikaans" }, { "ben", "Bengali" }, { "bul", "Bulgarian" },
            { "cym", "Welsh" }, { "ell", "Greek" }, { "est", "Estonian" },
            { "fil", "Filipino" }, { "hin", "Hindi" }, { "isl", "Icelandic" },
            { "lav", "Latvian" }, { "lit", "Lithuanian" }, { "ltz", "Luxembourgish" },
            { "mar", "Marathi" }, { "mkd", "Macedonian" }, { "msa", "Malay" },
            { "slk", "Slovak" }, { "slv", "Slovenian" }, { "tel", "Telugu" },
            { "mri", "Maori" }, { "epo", "Esperanto" }, { "tok", "Toki Pona" }
        };

        foreach (var kvp in languageNames.OrderBy(x => x.Value))
        {
            _allLanguages.Add(new LanguageOption(kvp.Key, kvp.Value));
        }

        // Also seed old collections for backward compatibility
        SeedLanguages(LanguageOptions);
        SeedLanguages(TemplateLanguageOptions);
    }

    private void SyncLanguageSelectionsToNew(ObservableCollection<LanguageOption> selected, List<string> languageCodes)
    {
        selected.Clear();
        if (languageCodes == null) return;
        foreach (var code in languageCodes)
        {
            var lang = _allLanguages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (lang != null)
            {
                selected.Add(new LanguageOption(lang.Code, lang.Display));
            }
            else
            {
                selected.Add(new LanguageOption(code, code.ToUpperInvariant()));
            }
        }
    }

    private static void SyncLanguageSelections(ObservableCollection<LanguageOption> options, List<string> selected)
    {
        var set = selected?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var opt in options)
        {
            opt.IsSelected = set.Contains(opt.Code);
        }
    }

    private static List<string> SelectedLanguageCodes(ObservableCollection<LanguageOption> options)
    {
        return options.Where(o => o.IsSelected).Select(o => o.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static OpenFileDialog BuildImageDialog()
    {
        return new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.webp;*.gif|All Files|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
    }
}

public class LanguageOption : ObservableObject
{
    public string Code { get; }

    private string _display;
    public string Display
    {
        get => _display;
        set => SetProperty(ref _display, value);
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public LanguageOption(string code, string display)
    {
        Code = code;
        _display = display;
    }
}
