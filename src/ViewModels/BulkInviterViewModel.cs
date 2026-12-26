using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.Services;

namespace VRCGroupTools.ViewModels;

/// <summary>
/// Bulk group inviter: paste a text list of VRChat user IDs (one per line) and send
/// group invites in one run. Dedupes against the shared exact-group invitation ledger and
/// applies the same trust-level / 18+ filters used by the Instance Inviter
/// (new users / users / known users / non-18+).
/// </summary>
public partial class BulkInviterViewModel : ObservableObject
{
    private readonly IVRChatApiService _apiService;
    private readonly Func<string?> _group;
    private readonly GroupInviteLedger _ledger;

    [ObservableProperty] private string _userIdsText = string.Empty;

    // Skip filters. Defaults mirror the Instance Inviter defaults.
    [ObservableProperty] private bool _skipAlreadyInvited = true;
    [ObservableProperty] private bool _only18Plus = true;
    [ObservableProperty] private bool _skipNewUsers;
    [ObservableProperty] private bool _skipUsers;
    [ObservableProperty] private bool _skipKnown;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _statusText = "Paste one VRChat user ID per line, then run the bulk invite.";
    [ObservableProperty] private string _summaryText = string.Empty;

    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _invitedCount;
    [ObservableProperty] private int _skippedCount;
    [ObservableProperty] private int _failedCount;

    public ObservableCollection<BulkInviteResult> Results { get; } = new();

    public BulkInviterViewModel() : this(App.Services.GetRequiredService<IVRChatApiService>(),
        () => App.Services.GetRequiredService<MainViewModel>().GroupId, new GroupInviteLedger(), cache: App.Services.GetRequiredService<ICacheService>()) { }

    public BulkInviterViewModel(IVRChatApiService api, Func<string?> group, GroupInviteLedger ledger,
        BulkInvitePacer? pacer = null, ICacheService? cache = null, Func<IVRChatApiService>? accountFactory = null,
        Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _now = now ?? (() => DateTimeOffset.UtcNow); _delay = delay ?? Task.Delay;
        _apiService = api; _group = group; _ledger = ledger; _pacer = pacer ?? new();
        _accountStore = cache == null ? null : new(cache); _accountFactory = accountFactory ?? (() => new VRChatApiService(_ledger));
    }

    /// <summary>Open a text file of VRChat user IDs (one per line, or CSV) and load it into the list.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeSource))]
    private void LoadFromFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select a text file with VRChat user IDs",
            Filter = "Text files (*.txt)|*.txt|Comma-separated (*.csv)|*.csv|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var text = File.ReadAllText(dlg.FileName);
            UserIdsText = text;
            StatusText = $"Loaded {Path.GetFileName(dlg.FileName)} — {ParsedIdCount} user ID(s) parsed.";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not read file: {ex.Message}";
        }
    }

    /// <summary>Live count of distinct IDs parsed from the text box.</summary>
    public int ParsedIdCount => ParseUserIds().Count;

    private bool CanRun() => CanEditSource && !string.IsNullOrWhiteSpace(UserIdsText);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunBulkAsync()
    {
        var context = ReadContext();
        var ids = ParseUserIds();
        if (context == null) { StatusText = "Log in and select a group first."; return; }
        if (ids.Count == 0) { StatusText = "Enter at least one user ID."; return; }
        var workers = SelectedWorkers(); if (workers.Length == 0) return;
        var confirmed = workers.Length == 1 && workers[0].Account.IsMain ? ConfirmBatch(context.GroupId, ids)
            : ConfirmAccounts($"Group: {context.GroupId}\nAccounts:\n{DescribeWorkers(workers)}\n\n{ids.Count} recipients shared across these accounts. Each account uses its own timing and milestone pauses.\n{PacingDescription}");
        if (!confirmed) { StatusText = "Cancelled."; return; }
        if (ReadContext() != context) { StatusText = "Account/group changed."; return; }
        BeginRun(workers); TotalCount = ids.Count;
        try
        {
            if (!await CheckWorkersAsync(context, workers)) return;
            var queue = new System.Collections.Concurrent.ConcurrentQueue<string>(ids);
            await Task.WhenAll(workers.Select(async worker =>
            {
                try
                {
                    while (ContextValid(context, worker) && queue.TryDequeue(out var id))
                        await ProcessRecipientAsync(id, context, worker, workers.Length > 1 || !worker.Account.IsMain, _runCancel!.Token);
                }
                catch { Stop(); throw; }
            }));
        }
        catch (OperationCanceledException) { StatusText = "Stopped."; }
        catch (Exception ex) { StatusText = $"Bulk invite stopped: {ex.Message}"; }
        finally { EndRun(); }
    }

    private void MarkSkipped(BulkInviteResult result, string reason)
    {
        result.Outcome = "Skipped";
        result.Detail = reason;
        SkippedCount++;
    }

    private static string LocalExclusion(string id, BulkInviteContext context, IEnumerable<string> senders,
        GroupInviteState state, bool automatic)
    {
        if (!VrcId.Is(id, "usr")) return "Invalid user ID";
        if (id == context.AccountId || senders.Contains(id)) return "Sender account";
        return state is GroupInviteState.Sent or GroupInviteState.Unknown or GroupInviteState.InFlight ||
            automatic && state == GroupInviteState.Failed ? $"Invite history · {state}" : "";
    }

    internal Task PreviewListAsync() => PreviewSourceAsync(false);
    internal Task PreviewSqliteAsync() => PreviewSourceAsync(true);

    private async Task PreviewSourceAsync(bool sqlite)
    {
        if (!CanEditSource) return;
        if (ReadContext() is not { } context) { StatusText = "Log in and select a group first."; return; }
        if (sqlite && !CanStartSqlite()) { StatusText = "Select a database, table and user ID column."; return; }
        var input = UserIdsText;
        var path = DatabasePath;
        var table = SelectedTable;
        var column = SelectedColumn;
        IsLoadingSource = true;
        Results.Clear();
        StatusText = "Checking local eligibility…";
        try
        {
            var (ids, invalid, duplicates) = sqlite ? await _source.PreviewAsync(path, table!.Name, column!) : (ParseUserIds(), 0, 0);
            var history = (await _ledger.ReadAsync(context.GroupId)).ToDictionary(x => x.UserId, x => x.State);
            var roster = await _ledger.ReadMembershipAsync(context.GroupId);
            if (IsRunning || input != UserIdsText || ReadContext() != context ||
                path != DatabasePath || table != SelectedTable || column != SelectedColumn)
            { StatusText = "Source or account changed. Preview again."; return; }
            var senders = Accounts.Where(a => a.IsSelected).ToArray();
            DateTimeOffset until;
            lock (_pauseLock) until = _resumeAt;
            foreach (var sender in senders)
                if (sender.Api.GroupInviteRetryAfterUtc > until) until = sender.Api.GroupInviteRetryAfterUtc;
            var delay = until - DateTimeOffset.UtcNow;
            int held = 0;
            var counts = new Dictionary<string, int>();
            Results.Clear();
            foreach (var id in ids)
            {
                var reason = LocalExclusion(id, context, senders.Select(a => a.AccountId), history.GetValueOrDefault(id), sqlite);
                if (reason.Length == 0 && roster?.Held?.Contains(id) == true) reason = "Removed member · invitation on hold";
                if (reason.Length == 0 && roster?.MemberIds.Contains(id) == true) reason = "Member in local cache";
                if (reason.Length > 0) { held++; counts[reason] = counts.GetValueOrDefault(reason) + 1; }
                if (Results.Count < 500) Results.Add(new BulkInviteResult { UserId = id, Outcome = reason.Length > 0 ? "Hold" : "Review",
                    Detail = reason.Length > 0 ? reason : "Needs live membership and profile checks" });
            }
            StatusText = (sqlite ? $"SQLite · Invalid rows {invalid} · Duplicates {duplicates} · " : "") +
                string.Concat(counts.Select(c => $"{c.Key} {c.Value} · ")) +
                $"Needs live checks {ids.Count - held} · Local preview · {held} flagged of {ids.Count} unique IDs · first 500 shown · nothing sent · " +
                (delay > TimeSpan.Zero ? $"Cooldown {Math.Ceiling(delay.TotalMinutes)} min" : "No known cooldown");
        }
        catch { StatusText = "Source or local history unavailable. Nothing sent."; }
        finally { IsLoadingSource = false; }
    }

    private List<string> ParseUserIds()
    {
        if (string.IsNullOrWhiteSpace(UserIdsText))
            return new List<string>();

        return UserIdsText
            .Split(new[] { '\n', '\r', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Trust-level detection, replicated exactly from InstanceInviterViewModel so the
    /// bulk feature and the instance feature classify users identically.
    /// </summary>
    private static string GetTrustLevel(List<string> tags)
    {
        if (tags == null) tags = new List<string>();

        if (tags.Contains("system_trust_legend")) return "Trusted User";
        if (tags.Contains("system_trust_veteran")) return "Trusted User";
        if (tags.Contains("system_trust_trusted")) return "Known User";
        if (tags.Contains("system_trust_known")) return "User";
        if (tags.Contains("system_trust_basic")) return "New User";

        var tagsLower = tags.Select(t => t.ToLowerInvariant()).ToList();
        if (tagsLower.Any(t => t.Contains("legend"))) return "Trusted User";
        if (tagsLower.Any(t => t.Contains("veteran"))) return "Trusted User";
        if (tagsLower.Any(t => t.Contains("trusted"))) return "Known User";
        if (tagsLower.Any(t => t.Contains("known"))) return "User";
        if (tagsLower.Any(t => t.Contains("basic"))) return "New User";

        return "Visitor";
    }

    partial void OnIsRunningChanged(bool value)
    {
        NotifyAccountCommands();
        OnPropertyChanged(nameof(CanEditSource));
        RunBulkCommand.NotifyCanExecuteChanged(); StartSqliteCommand.NotifyCanExecuteChanged();
        LoadFromFileCommand.NotifyCanExecuteChanged(); SelectDatabaseCommand.NotifyCanExecuteChanged();
    }
    partial void OnUserIdsTextChanged(string value)
    { OnPropertyChanged(nameof(ParsedIdCount)); RunBulkCommand.NotifyCanExecuteChanged(); }
}

/// <summary>Per-user outcome row for the bulk invite results grid.</summary>
public class BulkInviteResult
{
    public string Sender { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ProfilePicUrl { get; set; }
    public string TrustLevel { get; set; } = string.Empty;
    public bool IsAgeVerified { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public bool InviteSuccessful { get; set; }

    /// <summary>Colored badge text for the grid.</summary>
    public string AgeDisplay => Outcome is "Review" or "Hold" ? "—" : IsAgeVerified.ToString();
    public string OutcomeDisplay => Outcome switch
    {
        "Invited" => "✓ Invited",
        "Skipped" => "⏭ Skipped",
        "Failed" => "✗ Failed",
        _ => Outcome
    };
}
