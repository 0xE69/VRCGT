using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

public sealed partial class ServiceActivity(string key, string name, string module) : ObservableObject
{
    internal Action? StopJob { get; init; }
    internal Action? ResumeJob { get; init; }
    internal Action? OpenJob { get; init; }
    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Module { get; } = module;
    public ObservableCollection<string> History { get; } = [];
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string _changed = "—";
    [ObservableProperty] private string _next = "—";
    [ObservableProperty] private bool _active;
    [ObservableProperty] private string _action = "";
    [ObservableProperty] private bool _canControl;
    private DateTime? _last;
    private int _lastSignal;

    public void Update(string state, string detail, string next, bool active = false, string action = "",
        DateTime? check = null, int signal = 0)
    {
        // Keep only approved summaries, never raw exception messages, IDs or webhook addresses.
        if (State != state || Detail != detail || check != _last || signal != _lastSignal)
        {
            var changed = State.Length > 0 && State != state;
            var stamp = !changed && check != null && check != _last ? check.Value.ToLocalTime() : DateTime.Now;
            if (changed || active || state == "Error" || check != null || State.Length > 0)
            {
                Changed = stamp.ToString("HH:mm:ss");
                History.Insert(0, $"{Changed}   {state}   ·   {detail}");
                if (History.Count > 30) History.RemoveAt(History.Count - 1);
            }
            _last = check;
            _lastSignal = signal;
            State = state;
            Detail = detail;
        }
        Next = next;
        Active = active;
        Action = action;
        CanControl = action.Length > 0;
    }
}

public sealed partial class ActivityCentreViewModel(MainViewModel main, ISettingsService settings, IAuditLogService audit,
    IAutoCloserService closer, ICalendarEventService calendar, OpenInstanceAnnouncementService announcements) : ObservableObject
{
    [ObservableProperty] private bool _localChecksPaused;
    public event Action? OpenOperations;
    public event Action? OpenCompanion;
    internal bool CompanionOpen { get; set; }
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? _group;
    [ObservableProperty] private List<ServiceActivity> _services = [];
    [ObservableProperty] private ServiceActivity? _selected;
    [ObservableProperty] private string _summary = "Select a group to view session activity.";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _hasGroup;
    [ObservableProperty] private string _apiHealth = "";

    public void ChangeGroup(string? id)
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        _group = id;
        ApiHealth = "";
        Message = "";
        Summary = "Select a group to view session activity.";
        HasGroup = !string.IsNullOrEmpty(id);
        Selected = null;
        Services = [];
        if (main.DashboardVM != null)
        {
            main.DashboardVM.Background = "—";
            main.DashboardVM.BackgroundNote = "View activity";
        }
        if (!HasGroup) return;
        Services =
        [
            new("audit", "Audit monitor", "AuditLogs") { StopJob = () => main.AuditLogVM!.Pause() },
            new("security", "Security monitor", "Security"),
            new("discord", "Audit webhooks", "Discord"),
            new("closer", "Auto closer", "AutoCloser") { StopJob = () => closer.StopMonitoring() },
            new("bulk", "Bulk inviter", "InviterHub") { StopJob = () => main.InviterHubVM!.BulkInviterVM!.StopCommand.Execute(null) },
            new("auto", "Instance auto invite", "InviterHub") { StopJob = () => main.InviterHubVM!.InstanceInviterVM!.StopAutoInvite() },
            new("requests", "Join requests", "GroupJoinRequests") { StopJob = () => { main.GroupJoinRequestsVM!.StopRemainingCommand.Execute(null); main.GroupJoinRequestsVM.IsMonitoring = false; } },
            new("staff", "Staff attendance", "StaffActivity") { StopJob = () => main.StaffActivityVM!.SetPaused(true), ResumeJob = () => main.StaffActivityVM!.SetPaused(false) },
            new("previews", "Instance previews", "Discord") { StopJob = () => main.DiscordSettingsVM!.OpenInstances.PauseCommand.Execute(null) },
            new("drafts", "Calendar drafts", "CalendarEvents") { StopJob = () => main.CalendarEventVM!.PauseDraftChecksCommand.Execute(null) },
            new("dashboard", "Dashboard refresh", "Dashboard") { StopJob = () => main.DashboardVM!.Automatic = false, ResumeJob = () => main.DashboardVM!.Automatic = true },
            new("operations", "Local checks", "Operations") { StopJob = () => LocalChecksPaused = true, ResumeJob = () => LocalChecksPaused = false, OpenJob = () => OpenOperations?.Invoke() },
            new("companion", "Companion", "Companion") { StopJob = () => StopCompanion?.Invoke(), OpenJob = () => OpenCompanion?.Invoke() },
            new("backup", "Member backup", "MemberBackup")
        ];
        Refresh();
        Selected = Services.FirstOrDefault(s => s.State == "Error") ?? Services.First();
        _timer.Tick += Tick;
        _timer.Start();
    }

    private void Tick(object? sender, EventArgs args) => Refresh();

    private static string Due(DateTime? utc, string other) => utc is { } when ? when.ToLocalTime().ToString("HH:mm:ss") : other;

    [RelayCommand]
    public void Refresh()
    {
        if (!HasGroup || _group != main.GroupId) return;
        ApiHealth = main.ApiActivity;
        ServiceActivity Row(string key) => Services.First(r => r.Key == key);
        var auditInfo = audit as AuditLogService;
        var polling = audit.IsPolling;
        var auditFailed = main.AuditLogVM!.StartFailed || polling && auditInfo?.CheckFailed == true;
        var loading = main.AuditLogVM.IsLoading && !main.AuditLogVM.Paused;
        var security = settings.Settings.SecurityMonitoringEnabled;
        var webhook = main.DiscordSettingsVM!.ActiveAuditCategories > 0;
        var missing = main.DiscordSettingsVM.MissingAuditWebhooks;
        Row("audit").Update(auditFailed ? "Error" : polling ? "Running" : loading ? "Starting" : "Paused",
            auditFailed ? (main.AuditLogVM.StartFailed ? main.AuditLogVM.StatusMessage :
                auditInfo?.LastFailure ?? "Audit check failed. Review Audit logs.") :
            polling ? $"{audit.TotalLogCount:N0} saved entries. Pausing also stops security checks and audit webhooks." :
            loading ? "Loading saved audit records." : "Resume polling in Audit logs.",
            polling ? Due(auditInfo?.NextCheckUtc, "Scheduled") : "—", polling || loading,
            polling || loading ? "Pause" : "", auditInfo?.LastCheckUtc);
        Row("security").Update(!security ? "Off" : !polling ? "Paused" : auditFailed ? "Blocked" : "Listening",
            !security ? "Security monitoring is disabled." : "Checks new audit events using the saved security rules.",
            security && polling ? "On audit" : "—", check: security ? auditInfo?.LastCheckUtc : null);
        var failed = auditInfo?.DeliveryFailures > 0;
        Row("discord").Update(missing > 0 ? "Error" : !webhook ? "Off" : !polling ? "Paused" : failed ? "Error" : auditFailed ? "Blocked" : "Listening",
            missing > 0 ? $"{missing} enabled categories need a webhook in Discord settings." :
            !webhook ? "No group audit webhook enabled." : failed ? $"{auditInfo!.DeliveryPending} pending · {auditInfo.DeliveryConfirmed} delivered · {auditInfo.DeliveryFailures} failed last batch. Check Discord settings." :
            auditInfo?.LastDeliveryUtc != null || auditInfo?.DeliveryPending > 0
                ? $"{auditInfo.DeliveryPending} pending · {auditInfo.DeliveryConfirmed} delivered last batch · {auditInfo.LastDeliveryUtc?.ToLocalTime():g}"
                : "Uses enabled event types and configured destinations. Pauses with the audit monitor.",
            webhook && polling ? "On event" : "—", check: auditInfo?.LastDeliveryUtc);

        var active = closer.IsMonitoring;
        var closerInfo = closer as AutoCloserService;
        var fault = active && main.AutoCloserVM!.StatusMessage.StartsWith("✗");
        Row("closer").Update(fault ? "Error" : active ? "Running" : "Stopped",
            fault ? "Instance check failed. Check permissions and connectivity." : active ?
            $"Checks instance rules every {settings.Settings.AutoCloserCheckIntervalSeconds}s." : "Review rules and exemptions before starting.",
            active ? Due(closerInfo?.NextCheckUtc, "Checking") : "—", active, active ? "Stop" : "", active ? closerInfo?.LastCheckUtc : null);

        var bulk = main.InviterHubVM!.BulkInviterVM!;
        var invite = main.InviterHubVM.InstanceInviterVM!;
        var sameGroup = bulk.LastRunGroup == _group;
        var stoppedOnError = sameGroup && (bulk.StatusText.StartsWith("Bulk invite stopped:", StringComparison.OrdinalIgnoreCase)
            || bulk.StatusText.StartsWith("Paused by VRChat") || bulk.StatusText.StartsWith("Stopped: check"));
        var issue = sameGroup ? bulk.RunIssue : SqliteRunIssue.None;
        Row("bulk").Update(issue != SqliteRunIssue.None || stoppedOnError ? "Error" : bulk.IsRunning ? "Running" : "Stopped",
            issue == SqliteRunIssue.DatabaseBusy ? "The source database is busy. The queue is retained for the next scan." :
            issue == SqliteRunIssue.ReadFailed ? "Database scan stopped. Check the source in Bulk inviter." :
            issue == SqliteRunIssue.SenderFailed ? "A sender stopped. Review the account and run details in Bulk inviter." :
            !sameGroup ? "Start a run from Bulk inviter." : stoppedOnError ? "Run interrupted. Check the source and account in Bulk inviter." :
            $"{bulk.InvitedCount} sent · {bulk.SkippedCount} skipped · {bulk.FailedCount} unsuccessful",
            bulk.IsRunning ? bulk.WatchingDatabase ? Due(bulk.LastScanUtc?.AddSeconds(60), "Checking") : "Queue" : "—",
            bulk.IsRunning, bulk.IsRunning ? "Stop" : "", sameGroup ? bulk.LastScanUtc : null,
            signal: HashCode.Combine(bulk.StatusText, bulk.ScanStatus));
        Row("auto").Update(invite.AutoInviteEnabled ? "Running" : "Stopped", "Uses the approved instance invitation scope.",
            invite.AutoInviteEnabled ? "On activity" : "—", invite.AutoInviteEnabled, invite.AutoInviteEnabled ? "Stop" : "",
            signal: invite.AutoInviteEnabled ? invite.StatusMessage?.GetHashCode() ?? 0 : 0);

        var joins = main.GroupJoinRequestsVM!;
        active = joins.IsMonitoring || joins.Reviewing;
        Row("requests").Update(!active ? "Stopped" : joins.LastCheckFailed ? "Error" : "Running",
            active && joins.LastCheckFailed ? "Check failed. Verify request access." :
            joins.ReviewSummary,
            active ? Due(joins.NextCheckUtc, "Checking") : "—", active, active ? "Stop" : "", joins.LastCheckUtc);

        var staff = main.StaffActivityVM!;
        active = staff.Monitoring;
        fault = active && staff.Status.StartsWith("Refresh failed");
        Row("staff").Update(!staff.TeamConfigured ? "Off" : fault ? "Error" : active ? "Running" : "Paused",
            !staff.TeamConfigured ? "Select a staff team to enable attendance." : fault ? "Check local logs and roster access." :
            "Reads saved group visits and local observations once a minute.",
            active ? "Every 60s" : "—", active, staff.TeamConfigured ? active ? "Pause" : "Resume" : "", staff.LastRefreshUtc);

        active = announcements.IsRunning;
        fault = announcements.CheckFailed;
        Row("previews").Update(fault ? "Error" : active ? "Running" : "Paused",
            fault ? active ? "Preview check failed. Waiting for the next discovery attempt." : "Preview check paused. Review the saved configuration."
                : "Prepares local Discord previews for approval.",
            active ? Due(announcements.NextCheckUtc, "Checking") : "—", active, active ? "Pause" : "", active ? announcements.LastCheckUtc : null);
        var drafts = calendar as CalendarEventService;
        active = drafts?.ChecksRunning == true;
        fault = active && drafts?.DraftCheckFailed == true;
        Row("drafts").Update(fault ? "Error" : active ? "Running" : "Paused",
            fault ? "Local draft check failed. Review your schedules." : "Checks draft schedules locally. Publishing requires review.",
            active ? "Every 60s" : "—", active, active ? "Pause" : "", active ? drafts?.LastDraftCheckUtc : null);

        var dashboard = main.DashboardVM!;
        active = dashboard.Automatic && main.CurrentModule == "Dashboard";
        fault = dashboard.LastCheckUtc != null && dashboard.Connection != "Connected";
        Row("dashboard").Update(!dashboard.Automatic ? "Paused" : fault ? "Error" : active ? "Running" : "Standby",
            fault ? (string.IsNullOrEmpty(dashboard.RefreshProblem) ? "Some group data was unavailable at the last check." : dashboard.RefreshProblem) : "Automatic checks run every five minutes while the Dashboard is open.",
            active ? Due(dashboard.NextCheckUtc, "Checking") : dashboard.Automatic ? "On return" : "—",
            active, dashboard.Automatic ? "Pause" : "Resume", dashboard.LastCheckUtc);
        Row("operations").Update(LocalChecksPaused ? "Paused" : "Standby",
            "Checks enabled local rules each minute and the workspace backup schedule every five minutes.",
            LocalChecksPaused ? "—" : "Scheduled", false, LocalChecksPaused ? "Resume" : "Pause");
        Row("companion").Update(CompanionOpen ? "Running" : "Closed",
            "Closing Companion stops its feed, photo monitoring, app launches and crash recovery.",
            CompanionOpen ? "While open" : "—", CompanionOpen, CompanionOpen ? "Close" : "");
        var backup = main.MemberBackupVM!;
        var manual = backup.IsRestoringBackup || backup.IsCreatingBackup;
        Row("backup").Update(manual ? "In progress" : "Manual", "Manual backups and restores are independent of automation.", "Manual");

        var count = Services.Count(r => r.Active);
        var errors = Services.Count(r => r.State == "Error");
        var listening = Services.Count(r => r.State == "Listening");
        Summary = $"{count} active  ·  {Services.Count(r => r.State == "Paused")} paused  ·  {errors} errors  ·  Updated {DateTime.Now:HH:mm:ss}";
        dashboard.Background = $"{count} active";
        dashboard.BackgroundNote = errors > 0 ? $"{errors} need attention" : $"{listening} listening  ·  View activity";
    }

    [RelayCommand]
    private void Open(ServiceActivity? row)
    {
        if (row == null || !Services.Contains(row)) return;
        if (row.OpenJob != null) { row.OpenJob(); return; }
        if (row.Key is "bulk" or "auto")
            main.InviterHubVM!.SelectModeCommand.Execute(row.Key == "bulk" ? "BulkInviter" : "InstanceInviter");
        main.SelectModuleCommand.Execute(row.Module);
        if (row.Key=="discord" && main.DiscordSettingsVM is { } discord)
        {
            discord.DiscordTab=2;
            if (discord.LoadDeliveriesCommand.CanExecute(null)) discord.LoadDeliveriesCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void Control(ServiceActivity? row)
    {
        if (row == null || !Services.Contains(row) || !row.CanControl) return;
        if (row.Action == "Resume") row.ResumeJob?.Invoke();
        else row.StopJob?.Invoke();
        Selected = row;
        Refresh();
        Message = $"{row.Name}  ·  {row.State}";
    }

    public event Action? StopCompanion;

    [RelayCommand]
    private void StopAll() => ConfirmStop(() => MessageBox.Show(
        "Stop background automation for this session? This includes audits, security checks, webhook delivery, invitations and scheduled checks. Companion will close, stopping photo monitoring, app launches and crash recovery. Manual actions and requests already sent may still finish. Saved settings stay unchanged.",
        "Stop all automation", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);

    public void ConfirmStop(Func<bool> confirm)
    {
        if (!HasGroup || !confirm()) return;
        var failures = 0;
        foreach (var row in Services)
        {
            try { row.StopJob?.Invoke(); }
            catch (Exception e) { failures++; LoggingService.Warn("ACTIVITY", $"Stop {row.Key} failed ({e.GetType().Name})."); }
        }
        Refresh();
        Message = failures == 0 ? "Stop requested. In-flight requests may finish. Saved settings are unchanged."
            : $"Could not stop {failures} services. Check the active rows.";
    }
}
