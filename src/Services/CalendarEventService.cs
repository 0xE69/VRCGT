using System.Collections.ObjectModel;
using System.Text.Json;
using System.IO;
using System.Linq;

namespace VRCGroupTools.Services;

public class CalendarEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Other";
    public string Description { get; set; } = string.Empty;
    public string Visibility { get; set; } = "Public"; // Public/Group
    public string GroupId { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public List<string> Languages { get; set; } = new();
    public List<string> Platforms { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public Guid? SeriesId { get; set; }
    public DateTime? OccurrenceDate { get; set; }
    public bool EditedOccurrence { get; set; }
    public List<DateTime> SkippedDates { get; set; } = [];
    public string? PublishedFingerprint { get; set; }
    public Dictionary<string,string>? PublishedFields { get; set; }
    internal Dictionary<string,string> FieldHashes() => new Dictionary<string,object?> {
        ["title"]=Name,["schedule"]=new {StartTime.Ticks,End=EndTime.Ticks,TimeZoneId},
        ["description"]=Description,["artwork path"]=ThumbnailPath,["visibility"]=Visibility,
        ["classification"]=new {Category,Tags,Languages,Platforms},["notification"]=SendNotification
    }.ToDictionary(k=>k.Key,k=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(k.Value))));
    internal string ChangedFields() => PublishedFields == null ? "" :
        " · " + string.Join(", ",FieldHashes().Where(f=>PublishedFields.GetValueOrDefault(f.Key)!=f.Value).Select(f=>f.Key));
    internal string SeriesLabel => SeriesId == null ? Recurrence?.Enabled == true ? "Series" : "" :
        EditedOccurrence || !string.IsNullOrEmpty(ExternalId) || Followed ? "Exception" : "Occurrence";
    internal string Fingerprint() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { GroupId,Name,Category,Description,Visibility,TimeZoneId,
            Languages,Platforms,Tags,Start=StartTime.Ticks,End=EndTime.Ticks,ThumbnailPath,SendNotification })));
    public string? ExternalId { get; set; }
    public string? ExternalImageId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string? ThumbnailPath { get; set; }
    public bool SendNotification { get; set; }
    public bool Followed { get; set; }
    public RecurrenceOptions Recurrence { get; set; } = new();
    public List<Guid> ExecutedRuleIds { get; set; } = new();
}

public class RecurrenceOptions
{
    public bool Enabled { get; set; }
    public string Type { get; set; } = "None"; // None, Weekly, Monthly, SpecificDates, LegacyInterval
    public int IntervalDays { get; set; } = 7; // legacy fallback
    public List<DayOfWeek> DaysOfWeek { get; set; } = new();
    public List<int> MonthDays { get; set; } = new();
    public List<DateTime> SpecificDates { get; set; } = new();
    public DateTime? Until { get; set; }
}

public class EventTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "Other";
    public string Description { get; set; } = string.Empty;
    public string Visibility { get; set; } = "Public";
    public string GroupId { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public List<string> Languages { get; set; } = new();
    public List<string> Platforms { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public TimeSpan Duration { get; set; } = TimeSpan.FromHours(1);
    public bool SendNotification { get; set; }
    public string? ThumbnailPath { get; set; }
}

public enum AutomationTriggerType
{
    BeforeEventStart,
    AfterEventEnd
}

public class EventAutomationRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New Rule";
    public bool Enabled { get; set; } = false; // New rules are explicitly opt-in; loaded rules are preserved.
    public AutomationTriggerType TriggerType { get; set; }
    public TimeSpan TimeOffset { get; set; } // e.g. 30 mins
    public string? FilterGroupId { get; set; }
    
    // Action
    public string PostTitle { get; set; } = string.Empty;
    public string PostBody { get; set; } = string.Empty;
    public string? PostImageId { get; set; }
    public bool SendToDiscord { get; set; }
}

public interface ICalendarEventService
{
    Task<IReadOnlyList<CalendarEvent>> GetEventsAsync();
    Task<IReadOnlyList<EventTemplate>> GetTemplatesAsync();
    Task<IReadOnlyList<EventAutomationRule>> GetAutomationRulesAsync();
    
    Task AddOrUpdateEventAsync(CalendarEvent evt);
    Task DeleteEventAsync(Guid id);
    Task<CalendarEvent?> DuplicateEventAsync(Guid id, DateTime newStart, DateTime newEnd);
    
    Task AddOrUpdateTemplateAsync(EventTemplate template);
    Task DeleteTemplateAsync(Guid id);
    Task<CalendarEvent?> CreateFromTemplateAsync(Guid templateId, DateTime start, DateTime end);
    
    Task AddOrUpdateAutomationRuleAsync(EventAutomationRule rule);
    Task DeleteAutomationRuleAsync(Guid id);
    Task RunAutomationChecksAsync(System.Threading.CancellationToken cancellation = default);
    Task<IReadOnlyList<ScheduledPostDraft>> GetPendingPostsAsync();
    Task SavePostDraftAsync(ScheduledPostDraft post);
    
    Task GenerateRecurringEventsAsync(int daysAhead = 30);
    Task ExportDataAsync(string filePath);
    Task ImportDataAsync(string filePath);
}

public class CalendarEventService : ICalendarEventService, IDisposable
{
    private readonly string _eventPath;
    private readonly string _templatePath;
    private readonly string _automationPath;
    private readonly IVRChatApiService _apiService;
    private readonly IDiscordWebhookService _discordService;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private List<CalendarEvent> _events = new();
    private List<EventTemplate> _templates = new();
    private List<EventAutomationRule> _automationRules = new();
    private System.Timers.Timer? _automationTimer;
    private System.Threading.CancellationTokenSource? _scheduleRun;
    private bool _loadFailed;

    private readonly Func<DateTime> _utcNow;
    private readonly Data.WorkspaceDatabase? _workspace;

    public CalendarEventService(IVRChatApiService apiService, IDiscordWebhookService discordService)
        : this(apiService, discordService, Path.GetDirectoryName(Data.WorkspaceDatabase.Current.DatabasePath)!, () => DateTime.UtcNow, Data.WorkspaceDatabase.Current) { }

    // Construction never starts background work or rewrites existing schedules.
    public CalendarEventService(IVRChatApiService apiService, IDiscordWebhookService discordService, string appFolder, Func<DateTime> utcNow, Data.WorkspaceDatabase? workspace = null)
    {
        _workspace = workspace;
        _utcNow = utcNow;
        _apiService = apiService;
        _discordService = discordService;
        Directory.CreateDirectory(appFolder);
        _eventPath = Path.Combine(appFolder, "events.json");
        _templatePath = Path.Combine(appFolder, "event_templates.json");
        _automationPath = Path.Combine(appFolder, "event_automation.json");

        Load();
    }

    public bool ChecksRunning => _automationTimer?.Enabled == true;
    public DateTime? LastDraftCheckUtc { get; private set; }
    public bool DraftCheckFailed { get; private set; }
    public void StartAutomationService()
    {
        if (_automationTimer != null) return;
        LastDraftCheckUtc = null;
        DraftCheckFailed = false;
        _automationTimer = new System.Timers.Timer(60000); // Check every minute
        _scheduleRun = new();
        var token = _scheduleRun.Token;
        _automationTimer.Elapsed += async (s, e) =>
        {
            try
            {
                await RunAutomationChecksAsync(token);
                token.ThrowIfCancellationRequested();
                LastDraftCheckUtc = DateTime.UtcNow;
                DraftCheckFailed = false;
            }
            catch (OperationCanceledException) { }
            catch
            {
                if (token.IsCancellationRequested) return;
                DraftCheckFailed = true;
                LastDraftCheckUtc = DateTime.UtcNow;
                Console.WriteLine("[EVENTS] Draft check failed. Schedules retained.");
            }
        };
        _automationTimer.AutoReset = true;
        _automationTimer.Start();
        Console.WriteLine("[EVENTS] Automation service started.");
    }
    
    public void StopAutomationService()
    {
        _scheduleRun?.Cancel();
        _scheduleRun?.Dispose();
        _scheduleRun = null;
        _automationTimer?.Stop();
        _automationTimer?.Dispose();
        _automationTimer = null;
    }

    public void Dispose() => StopAutomationService();

    private string? ReadDocument(string path) => _workspace != null
        ? _workspace.Read(Path.GetFileName(path))
        : File.Exists(path) ? File.ReadAllText(path) : null;

    private void Load()
    {
        try
        {
            if (ReadDocument(_eventPath) is string eventJson)
            {
                _events = JsonSerializer.Deserialize<List<CalendarEvent>>(eventJson, _jsonOptions) ?? new();
            }
            if (ReadDocument(_templatePath) is string templateJson)
            {
                _templates = JsonSerializer.Deserialize<List<EventTemplate>>(templateJson, _jsonOptions) ?? new();
            }
            if (ReadDocument(_automationPath) is string automationJson)
            {
                _automationRules = JsonSerializer.Deserialize<List<EventAutomationRule>>(automationJson, _jsonOptions) ?? new();
            }
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            Console.WriteLine($"[EVENTS] Failed to load: {ex.Message}");
            _events ??= new();
            _templates ??= new();
            _automationRules ??= new();
        }
    }

    private void Save()
    {
        if (_loadFailed) throw new InvalidDataException("Schedule data could not be loaded; refusing to overwrite existing files.");
        if (_workspace != null)
        {
            _workspace.Write(
                (Path.GetFileName(_eventPath), JsonSerializer.Serialize(_events, _jsonOptions)),
                (Path.GetFileName(_templatePath), JsonSerializer.Serialize(_templates, _jsonOptions)),
                (Path.GetFileName(_automationPath), JsonSerializer.Serialize(_automationRules, _jsonOptions)));
            return;
        }
        AtomicWrite(_eventPath, JsonSerializer.Serialize(_events, _jsonOptions));
        AtomicWrite(_templatePath, JsonSerializer.Serialize(_templates, _jsonOptions));
        AtomicWrite(_automationPath, JsonSerializer.Serialize(_automationRules, _jsonOptions));
    }

    private readonly object _calendarGate = new();

    private T Copy<T>(T data) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(data, _jsonOptions), _jsonOptions)!;

    // Stage the entire calendar while readers are excluded. A failed write restores the last committed objects.
    private Task<T> Edit<T>(Func<T> operation)
    {
        lock (_calendarGate)
        {
            if (_loadFailed) throw new InvalidDataException("Repair calendar data before making changes.");
            var previous = (_events, _templates, _automationRules);
            try
            {
                (_events, _templates, _automationRules) = (Copy(_events), Copy(_templates), Copy(_automationRules));
                var result = operation();
                var committed = (Copy(_events), Copy(_templates), Copy(_automationRules));
                Save();
                (_events, _templates, _automationRules) = committed;
                return Task.FromResult(result);
            }
            catch
            {
                (_events, _templates, _automationRules) = previous;
                throw;
            }
        }
    }

    private Task Edit(Action operation) => Edit(() => { operation(); return true; });

    public Task<IReadOnlyList<CalendarEvent>> GetEventsAsync()
    {
        lock (_calendarGate) return Task.FromResult<IReadOnlyList<CalendarEvent>>(Copy(_events.OrderBy(e => e.StartTime).ToList()));
    }

    public Task<IReadOnlyList<EventTemplate>> GetTemplatesAsync()
    {
        lock (_calendarGate) return Task.FromResult<IReadOnlyList<EventTemplate>>(Copy(_templates.OrderBy(t => t.Name).ToList()));
    }

    public Task<IReadOnlyList<EventAutomationRule>> GetAutomationRulesAsync()
    {
        lock (_calendarGate) return Task.FromResult<IReadOnlyList<EventAutomationRule>>(Copy(_automationRules.ToList()));
    }

    public Task AddOrUpdateEventAsync(CalendarEvent evt)
        => Edit(() =>
        {
            evt = Copy(evt);
            var existing = _events.FirstOrDefault(e => e.Id == evt.Id);
            if (existing?.SeriesId != null)
            {
                evt.SeriesId = existing.SeriesId;
                evt.OccurrenceDate = existing.OccurrenceDate;
                evt.EditedOccurrence = true;
            }
            if (evt.Recurrence is { Enabled:true, Type:"None" or "" }) evt.Recurrence.Enabled = false;
            if (existing != null && existing.GroupId != evt.GroupId && !string.IsNullOrEmpty(existing.GroupId))
                throw new InvalidDataException("This event belongs to a different group.");
            if (existing != null)
            {
                evt.SkippedDates = existing.SkippedDates;
                evt.PublishedFingerprint ??= existing.PublishedFingerprint;
                evt.PublishedFields ??= existing.PublishedFields;
            }
            if (existing is null)
            {
                _events.Add(evt);
            }
            else
            {
                var idx = _events.IndexOf(existing);
                _events[idx] = evt;
                if (evt.SeriesId==null && (existing.Recurrence?.Enabled==true || evt.Recurrence?.Enabled==true))
                    GenerateRecurringEventsInternal(366,evt.Id,existing);
            }
        });

    public Task DeleteEventAsync(Guid id)
        => Edit(() =>
        {
            var removed = _events.Find(e=>e.Id==id);
            if (removed?.SeriesId is Guid series && removed.OccurrenceDate is DateTime date)
                _events.Find(e=>e.Id==series)?.SkippedDates.Add(date);
            _events.RemoveAll(e => e.Id == id);
        });

    public Task<CalendarEvent?> DuplicateEventAsync(Guid id, DateTime newStart, DateTime newEnd)
        => Edit<CalendarEvent?>(() =>
        {
            var source = _events.FirstOrDefault(e => e.Id == id);
            if (source is null) return null;

            // Ensure lists are initialized
            source.Languages ??= new List<string>();
            source.Platforms ??= new List<string>();
            source.Tags ??= new List<string>();
            source.Recurrence ??= new RecurrenceOptions();

            var clone = new CalendarEvent
            {
                Id = Guid.NewGuid(),
                Name = source.Name,
                Category = source.Category,
                Description = source.Description,
                Visibility = source.Visibility,
                GroupId = source.GroupId,
                TimeZoneId = source.TimeZoneId,
                Languages = new List<string>(source.Languages),
                Platforms = new List<string>(source.Platforms),
                Tags = new List<string>(source.Tags),
                ThumbnailPath = source.ThumbnailPath,
                ExternalImageId = source.ExternalImageId,
                SendNotification = source.SendNotification,
                Followed = false,
                StartTime = newStart,
                EndTime = newEnd,
                Recurrence = new RecurrenceOptions
                {
                    Enabled = source.Recurrence.Enabled,
                    IntervalDays = source.Recurrence.IntervalDays,
                    DaysOfWeek = new List<DayOfWeek>(source.Recurrence.DaysOfWeek ?? new()),
                    MonthDays = new List<int>(source.Recurrence.MonthDays ?? new()),
                    SpecificDates = new List<DateTime>(source.Recurrence.SpecificDates ?? new()),
                    Type = source.Recurrence.Type,
                    Until = source.Recurrence.Until
                }
            };
            _events.Add(clone);
            return clone;
        });

    public Task AddOrUpdateTemplateAsync(EventTemplate template)
        => Edit(() =>
        {
            var existing = _templates.FirstOrDefault(t => t.Id == template.Id);
            if (existing is null)
            {
                _templates.Add(template);
            }
            else
            {
                var idx = _templates.IndexOf(existing);
                _templates[idx] = template;
            }
        });

    public Task DeleteTemplateAsync(Guid id)
        => Edit(() =>
        {
            _templates.RemoveAll(t => t.Id == id);
        });

    public Task<CalendarEvent?> CreateFromTemplateAsync(Guid templateId, DateTime start, DateTime end)
        => Edit<CalendarEvent?>(() =>
        {
            var template = _templates.FirstOrDefault(t => t.Id == templateId);
            if (template is null) return null;
            template.Languages ??= new List<string>();
            template.Platforms ??= new List<string>();
            template.Tags ??= new List<string>();

            var evt = new CalendarEvent
            {
                Id = Guid.NewGuid(),
                Name = template.Name,
                Category = template.Category,
                Description = template.Description,
                Visibility = template.Visibility,
                GroupId = template.GroupId,
                TimeZoneId = template.TimeZoneId,
                Languages = new List<string>(template.Languages),
                Platforms = new List<string>(template.Platforms),
                Tags = new List<string>(template.Tags),
                ThumbnailPath = template.ThumbnailPath,
                ExternalImageId = null,
                SendNotification = template.SendNotification,
                StartTime = start,
                EndTime = end
            };
            _events.Add(evt);
            return evt;
        });

    public Task AddOrUpdateAutomationRuleAsync(EventAutomationRule rule)
        => Edit(() =>
        {
            var existing = _automationRules.FirstOrDefault(r => r.Id == rule.Id);
            if (existing is null)
            {
                _automationRules.Add(rule);
            }
            else
            {
                var idx = _automationRules.IndexOf(existing);
                _automationRules[idx] = rule;
            }
        });

    public Task DeleteAutomationRuleAsync(Guid id)
        => Edit(() =>
        {
            _automationRules.RemoveAll(r => r.Id == id);
        });

    // Scheduling only prepares drafts; publication always requires separate per-item approval.
    public async Task RunAutomationChecksAsync(System.Threading.CancellationToken cancellation = default)
    {
        await _scheduleGate.WaitAsync(cancellation);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using var fileLock = new FileStream((_workspace?.DatabasePath ?? _pendingPath) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var now = _utcNow();
            var pending = ReadPendingPosts();
            lock (_calendarGate)
            foreach (var rule in _automationRules.Where(r => r.Enabled))
            foreach (var evt in _events)
            {
                if (string.IsNullOrWhiteSpace(evt.GroupId) ||
                    (!string.IsNullOrEmpty(rule.FilterGroupId) && rule.FilterGroupId != evt.GroupId) ||
                    (evt.ExecutedRuleIds?.Contains(rule.Id) ?? false)) continue;
                if (!ScheduleTime.TryUtc(evt.StartTime, evt.TimeZoneId, out var start) ||
                    !ScheduleTime.TryUtc(evt.EndTime, evt.TimeZoneId, out var end) || end <= start) continue;
                var due = rule.TriggerType == AutomationTriggerType.BeforeEventStart
                    ? start - rule.TimeOffset : end + rule.TimeOffset;
                if (now < due || now - due > TimeSpan.FromHours(24) ||
                    (rule.TriggerType == AutomationTriggerType.BeforeEventStart && now >= start)) continue;
                var key = $"{evt.Id}:{rule.Id}";
                if (pending.Any(p => p.Key == key)) continue;
                if (string.IsNullOrWhiteSpace(rule.PostTitle) || string.IsNullOrWhiteSpace(rule.PostBody)) continue;
                pending.Add(new ScheduledPostDraft(key, evt.GroupId,
                    rule.PostTitle.Replace("{EventName}", evt.Name).Replace("{StartTime}", evt.StartTime.ToString("g")),
                    rule.PostBody.Replace("{EventName}", evt.Name).Replace("{Description}", evt.Description),
                    rule.PostImageId, due));
            }
            cancellation.ThrowIfCancellationRequested();
            var payload = JsonSerializer.Serialize(pending, _jsonOptions);
            if (_workspace != null) _workspace.Write((Path.GetFileName(_pendingPath), payload));
            else AtomicWrite(_pendingPath, payload);
        }
        finally { _scheduleGate.Release(); }
    }

    private static readonly System.Threading.SemaphoreSlim _scheduleGate = new(1, 1);
    private string _pendingPath => _eventPath + ".pending-posts.json";
    private List<ScheduledPostDraft> ReadPendingPosts() => ReadDocument(_pendingPath) is string json
        ? JsonSerializer.Deserialize<List<ScheduledPostDraft>>(json, _jsonOptions) ?? new()
        : new();
    public async Task<IReadOnlyList<ScheduledPostDraft>> GetPendingPostsAsync()
    {
        await _scheduleGate.WaitAsync();
        try { return ReadPendingPosts(); }
        finally { _scheduleGate.Release(); }
    }
    public async Task SavePostDraftAsync(ScheduledPostDraft post)
    {
        if (!VrcId.Is(post.GroupId, "grp") || string.IsNullOrWhiteSpace(post.Key)) throw new ArgumentException("Select the exact group and draft.");
        await _scheduleGate.WaitAsync();
        try
        {
            using var fileLock = new FileStream((_workspace?.DatabasePath ?? _pendingPath) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var pending = ReadPendingPosts();
            pending.RemoveAll(p => p.Key == post.Key && p.GroupId == post.GroupId);
            pending.Add(post);
            var payload = JsonSerializer.Serialize(pending, _jsonOptions);
            if (_workspace != null) _workspace.Write((Path.GetFileName(_pendingPath), payload));
            else AtomicWrite(_pendingPath, payload);
        }
        finally { _scheduleGate.Release(); }
    }
    private static void AtomicWrite(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, true);
    }

    public Task ExportDataAsync(string filePath)
    {
        lock (_calendarGate)
        {
            var data = new
            {
                Events = _events,
                Templates = _templates,
                Rules = _automationRules
            };
            var json = JsonSerializer.Serialize(data, _jsonOptions);
            File.WriteAllText(filePath, json);
        }
        return Task.CompletedTask;
    }
    
    public Task ImportDataAsync(string filePath)
        => Edit(() =>
        {
            if (!File.Exists(filePath)) return;
            try
            {
                var json = File.ReadAllText(filePath);
                var data = JsonSerializer.Deserialize<ExportData>(json, _jsonOptions);

                if (data?.Events != null) _events.AddRange(data.Events);
                if (data?.Templates != null) _templates.AddRange(data.Templates);
                if (data?.Rules != null) _automationRules.AddRange(data.Rules);

                // Deduplicate by ID
                _events = _events.GroupBy(e => e.Id).Select(g => g.First()).ToList();
                _templates = _templates.GroupBy(t => t.Id).Select(g => g.First()).ToList();
                _automationRules = _automationRules.GroupBy(r => r.Id).Select(r => r.First()).ToList();

            }
            catch (Exception ex)
            {
                throw new InvalidDataException("Calendar import failed.", ex);
            }
        });

    public Task GenerateRecurringEventsAsync(int daysAhead = 30)
        => Edit(() =>
        {
            GenerateRecurringEventsInternal(daysAhead);

        });

    private bool GenerateRecurringEventsInternal(int daysAhead,Guid? only=null,CalendarEvent? priorParent=null)
    {
        var utcNow = _utcNow();
        var newEvents = new List<CalendarEvent>();

        var originals = _events.Where(e=>e.SeriesId == null && (!only.HasValue || e.Id==only)).ToArray();
        var previous = new Dictionary<(Guid,DateTime),Guid>();
        foreach (var occurrence in _events.Where(e=>e.SeriesId.HasValue && !e.EditedOccurrence &&
            string.IsNullOrEmpty(e.ExternalId) && !e.Followed && e.ExecutedRuleIds?.Count == 0).ToArray())
        {
            if (occurrence.SeriesId is not Guid parent || !originals.Any(e=>e.Id==parent) ||
                !ScheduleTime.TryUtc(occurrence.StartTime,occurrence.TimeZoneId,out var at) ||
                at <= utcNow || at > utcNow.AddDays(Math.Clamp(daysAhead,0,366))) continue;
            previous[(parent,occurrence.OccurrenceDate ?? occurrence.StartTime.Date)] = occurrence.Id;
            _events.Remove(occurrence);
        }
        // On edit regenerate through the last materialized date, with a minimum of one month.
        if (priorParent != null) daysAhead=Math.Clamp((int)Math.Ceiling((previous.Keys.Select(x=>x.Item2).DefaultIfEmpty(utcNow).Max()-utcNow).TotalDays)+2,30,366);
        foreach (var evt in originals.Where(e => e.Recurrence?.Enabled == true))
        {
            var rec = evt.Recurrence ?? new RecurrenceOptions();
            rec.Type ??= "None";
            rec.DaysOfWeek ??= new List<DayOfWeek>();
            rec.MonthDays ??= new List<int>();
            rec.SpecificDates ??= new List<DateTime>();
            evt.Languages ??= new List<string>();
            evt.Platforms ??= new List<string>();
            evt.Tags ??= new List<string>();

            // Ensure timezone consistency - base recurring generation on StartTime's local time logic
            // or explicit standard? We'll assume StartTime is the "base" local time for the recurrence.
            
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(evt.TimeZoneId); }
            catch (TimeZoneNotFoundException) { continue; }
            catch (InvalidTimeZoneException) { continue; }
            var now = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
            var horizon = now.AddDays(Math.Clamp(daysAhead, 0, 366));
            var baseStart = evt.StartTime.Kind == DateTimeKind.Utc ? TimeZoneInfo.ConvertTimeFromUtc(evt.StartTime, zone) : DateTime.SpecifyKind(evt.StartTime, DateTimeKind.Unspecified);
            var baseEnd = evt.EndTime.Kind == DateTimeKind.Utc ? TimeZoneInfo.ConvertTimeFromUtc(evt.EndTime, zone) : DateTime.SpecifyKind(evt.EndTime, DateTimeKind.Unspecified);
            var duration = baseEnd - baseStart;
            var baseTime = baseStart.TimeOfDay;
            var startFloor = baseStart > now ? baseStart : now;

            IEnumerable<DateTime> occurrences = rec.Type switch
            {
                "Weekly" => GetWeeklyOccurrences(rec, startFloor, horizon, baseTime),
                "Monthly" => GetMonthlyOccurrences(rec, startFloor, horizon, baseTime),
                "SpecificDates" => GetSpecificDateOccurrences(rec, startFloor, horizon, baseTime),
                "LegacyInterval" => GetLegacyIntervalOccurrences(baseStart, rec, horizon),
                _ => Array.Empty<DateTime>()
            };

            foreach (var nextStart in occurrences)
            {
                if (nextStart <= baseStart || nextStart < startFloor || nextStart > horizon) continue;
                
                if (evt.SkippedDates.Contains(nextStart.Date) || _events.Any(e=>e.SeriesId==evt.Id &&
                    e.OccurrenceDate==nextStart.Date)) continue;
                // Do not create duplicates
                if (_events.Concat(newEvents).Any(e => e.StartTime == nextStart && e.Name == evt.Name && e.GroupId == evt.GroupId && e.TimeZoneId == evt.TimeZoneId))
                {
                    continue;
                }
                
                var nextEnd = nextStart.Add(duration);
                if (!ScheduleTime.TryUtc(nextStart, evt.TimeZoneId, out _) || !ScheduleTime.TryUtc(nextEnd, evt.TimeZoneId, out _)) continue;

                newEvents.Add(new CalendarEvent
                {
                    Id = previous.TryGetValue((evt.Id,nextStart.Date),out var prior) ? prior : Guid.NewGuid(),
                    SeriesId = evt.Id,
                    OccurrenceDate = nextStart.Date,
                    Name = evt.Name,
                    Category = evt.Category,
                    Description = evt.Description,
                    Visibility = evt.Visibility,
                    GroupId = evt.GroupId,
                    TimeZoneId = evt.TimeZoneId,
                    Languages = new List<string>(evt.Languages),
                    Platforms = new List<string>(evt.Platforms),
                    Tags = new List<string>(evt.Tags),
                    ThumbnailPath = evt.ThumbnailPath,
                    ExternalImageId = evt.ExternalImageId,
                    SendNotification = evt.SendNotification,
                    Followed = evt.Followed,
                    StartTime = nextStart,
                    EndTime = nextEnd,
                    Recurrence = new RecurrenceOptions { Enabled = false }
                });
            }
        }

        if (newEvents.Count > 0)
        {
            _events.AddRange(newEvents);
            return true;
        }

        return false;
    }

    private static IEnumerable<DateTime> GetWeeklyOccurrences(RecurrenceOptions rec, DateTime startFloor, DateTime horizon, TimeSpan baseTime)
    {
        if (!rec.Enabled || rec.DaysOfWeek.Count == 0) yield break;

        var cursor = startFloor.Date;
        var untilDate = rec.Until?.Date;
        while (cursor <= horizon.Date)
        {
            if (untilDate.HasValue && cursor > untilDate.Value) yield break;
            if (rec.DaysOfWeek.Contains(cursor.DayOfWeek))
            {
                yield return cursor + baseTime;
            }
            cursor = cursor.AddDays(1);
        }
    }

    private static IEnumerable<DateTime> GetMonthlyOccurrences(RecurrenceOptions rec, DateTime startFloor, DateTime horizon, TimeSpan baseTime)
    {
        if (!rec.Enabled || rec.MonthDays.Count == 0) yield break;
        var untilDate = rec.Until?.Date;
        var monthDays = rec.MonthDays.Distinct().Where(d => d >= 1 && d <= 31).OrderBy(d => d).ToList();
        var cursor = new DateTime(startFloor.Year, startFloor.Month, 1);
        var horizonMonth = new DateTime(horizon.Year, horizon.Month, 1);

        while (cursor <= horizonMonth)
        {
            foreach (var day in monthDays)
            {
                DateTime candidate;
                try
                {
                    candidate = new DateTime(cursor.Year, cursor.Month, day).Add(baseTime);
                }
                catch
                {
                    continue;
                }

                if (candidate < startFloor) continue;
                if (untilDate.HasValue && candidate.Date > untilDate.Value) yield break;
                if (candidate > horizon) yield break;
                yield return candidate;
            }
            cursor = cursor.AddMonths(1);
        }
    }

    private static IEnumerable<DateTime> GetSpecificDateOccurrences(RecurrenceOptions rec, DateTime startFloor, DateTime horizon, TimeSpan baseTime)
    {
        if (!rec.Enabled || rec.SpecificDates.Count == 0) yield break;
        var untilDate = rec.Until?.Date;
        foreach (var date in rec.SpecificDates.OrderBy(d => d))
        {
            var candidate = date.Date.Add(baseTime);
            if (candidate < startFloor) continue;
            if (untilDate.HasValue && candidate.Date > untilDate.Value) yield break;
            if (candidate > horizon) yield break;
            yield return candidate;
        }
    }

    private static IEnumerable<DateTime> GetLegacyIntervalOccurrences(DateTime start, RecurrenceOptions recurrence, DateTime horizon)
    {
        if (!recurrence.Enabled) yield break;
        var lastStart = start;
        while (true)
        {
            var next = lastStart.AddDays(Math.Max(1, recurrence.IntervalDays));
            if (recurrence.Until.HasValue && next > recurrence.Until.Value) yield break;
            if (next > horizon) yield break;
            yield return next;
            lastStart = next;
        }
    }

    private static RecurrenceOptions CloneRecurrence(RecurrenceOptions? source)
    {
        source ??= new RecurrenceOptions();
        source.Type ??= "None";
        source.DaysOfWeek ??= new List<DayOfWeek>();
        source.MonthDays ??= new List<int>();
        source.SpecificDates ??= new List<DateTime>();

        return new RecurrenceOptions
        {
            Enabled = source.Enabled,
            Type = source.Type,
            IntervalDays = source.IntervalDays,
            DaysOfWeek = new List<DayOfWeek>(source.DaysOfWeek),
            MonthDays = new List<int>(source.MonthDays),
            SpecificDates = new List<DateTime>(source.SpecificDates),
            Until = source.Until
        };
    }
    
    private class ExportData
    {
        public List<CalendarEvent>? Events { get; set; }
        public List<EventTemplate>? Templates { get; set; }
        public List<EventAutomationRule>? Rules { get; set; }
    }
}
