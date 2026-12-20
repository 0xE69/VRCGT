using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using VRCGroupTools.Data;
using VRCGroupTools.Data.Models;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Services;

public sealed record AuditRule(string Name, string Trigger, int Count, int Minutes, int Cooldown,
    string Exclude, bool Enabled, DateTime Since, bool TaskOnly = false)
{
    public string RoleId { get; init; } = "";
    public bool PauseInvites { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => $"{Name}   ·   {(Enabled ? "On" : "Off")}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Condition => $"{LocalRuleBook.Events.GetValueOrDefault(Trigger, Trigger)}  ·  {Count} in {Minutes} min  ·  {Cooldown} min cooldown";
}
public sealed record RuleNotice(Guid Rule, string Actor, string Text, DateTime Utc, DateTime Latest, bool TaskOnly, bool Done = false)
{
    public bool PauseInvites { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => $"{Utc.ToLocalTime():dd MMM HH:mm}   ·   {(Done ? "Reviewed" : TaskOnly ? "Task" : "Alert")}   ·   {Text}";
}
public sealed record RuleEvidence(string Actor, string Name, string Event, string Target, DateTime Utc);
public sealed record RuleResult(string Actor, string Name, int Count, DateTime Latest, string Evidence);
public sealed class RuleState
{
    public List<AuditRule> Rules { get; set; } = [];
    public List<RuleNotice> History { get; set; } = [];
    public Dictionary<string,DateTime> LastAlert { get; set; } = [];
}
public sealed record RuleOverview(RuleState State, string[] Incidents);

public sealed class LocalRuleBook(Func<AppDbContext> open)
{
    private static readonly SemaphoreSlim Gate = new(1);
    public static readonly Dictionary<string,string> Events = new()
    {
        ["group_ban"]="Group bans", ["instance_ban"]="Instance bans", ["group_kick"]="Group kicks",
        ["instance_kick"]="Instance kicks", ["role_remove"]="Role removals", ["preemptive_ban"]="Preemptive bans",
        ["post_delete"]="Content deletions", ["invite_reject"]="Rejected invites",
        ["group.user.join"]="Members joined", ["group.user.leave"]="Members left",
        ["group.instance.create"]="Instances opened", ["group.instance.delete"]="Instances closed"
    };
    public static bool Valid(AuditRule r) => Events.ContainsKey(r.Trigger) && r.Name.Trim().Length is > 0 and <= 64
        && r.Count is >= 1 and <= 10000 && r.Minutes is >= 1 and <= 1440 && r.Cooldown is >= 1 and <= 10080
        && (r.Exclude.Length == 0 || ApprovalPublisher.Id(r.Exclude, "usr"));

    private T Access<T>(string group, Func<AppDbContext,RuleState,T> action, bool save)
    {
        if (!ApprovalPublisher.Id(group, "grp")) throw new ArgumentException("Select a group first.");
        Gate.Wait();
        try
        {
            using var db = open();
            var key = "local-rules-v1:" + group;
            var entry = db.AppSettings.SingleOrDefault(a => a.Key == key);
            var state = entry == null ? new RuleState() : JsonSerializer.Deserialize<RuleState>(entry.Value)
                ?? throw new InvalidOperationException("Invalid rule data.");
            var before = save ? JsonSerializer.Serialize(state) : "";
            var result = action(db, state);
            var json = save ? JsonSerializer.Serialize(state) : "";
            if (json != before)
            {
                if (entry == null) { entry = new AppSettingEntity { Key = key }; db.AppSettings.Add(entry); }
                entry.Value = json;
                entry.LastUpdated = DateTime.UtcNow;
                db.SaveChanges();
            }
            return result;
        }
        finally { Gate.Release(); }
    }
    public RuleOverview Read(string group) => Access(group, (db,state) =>
    {
        var incidents = db.SecurityIncidents.AsNoTracking().Where(i => i.GroupId == group)
            .OrderByDescending(i => i.DetectedAt).Take(40).ToList()
            .Select(i => $"{i.DetectedAt.ToLocalTime():dd MMM HH:mm}   ·   {i.ActorDisplayName}   ·   {i.IncidentType.Replace('_',' ')}   ·   {i.ActionCount}/{i.Threshold} in {i.TimeframeMinutes} min   ·   {(i.RolesRemoved ? "Roles removed" : "No roles removed")}").ToArray();
        return new RuleOverview(state, incidents);
    },false);

    public void Save(string group, AuditRule rule)
    {
        if (!Valid(rule)) throw new ArgumentException("Check the rule values.");
        Access(group, (_,state) =>
        {
            if (state.Rules.Any(r => r.Id != rule.Id && string.Equals(rule.Name,r.Name,StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Choose a different rule name.");
            var index = state.Rules.FindIndex(r => r.Id == rule.Id);
            if (index < 0) state.Rules.Add(rule);
            else state.Rules[index] = rule;
            state.LastAlert.ClearRule(rule.Id);
            return true;
        },true);
    }
    public void Delete(string group, Guid id) => Access(group, (_,state) =>
    {
        state.LastAlert.ClearRule(id);
        return state.Rules.RemoveAll(r => r.Id == id);
    },true);
    public void Review(string group, RuleNotice notice) => Access(group, (_,state) =>
    {
        var index = state.History.IndexOf(notice);
        if (index >= 0) state.History[index] = notice with { Done = true };
        return index;
    },true);

    private static IEnumerable<RuleResult> Evaluate(AppDbContext db, string group, AuditRule rule, DateTime now)
    {
        var start = now.AddMinutes(-rule.Minutes);
        if (rule.Since > start) start = rule.Since;
        var aggregate = rule.Trigger is "group.user.join" or "group.user.leave";
        IEnumerable<RuleEvidence> events;
        if (rule.Trigger.StartsWith("group.", StringComparison.Ordinal))
        {
            var alias = rule.Trigger.Replace("group.user.", "group.member.");
            events = db.AuditLogs.AsNoTracking().Where(a => a.GroupId == group && a.CreatedAt >= start && a.CreatedAt <= now
                && (a.EventType == rule.Trigger || a.EventType == alias))
                .Select(a => new RuleEvidence(a.ActorId ?? "", a.ActorName ?? "", a.AuditLogId, a.TargetName ?? a.WorldName ?? a.TargetId ?? "", a.CreatedAt)).ToList();
        }
        else
        {
            // Use the monitor's classified events so that automated role removals,
            // preemptive bans and instance actions cannot inflate group ban counts.
            events = db.SecurityActions.AsNoTracking().Where(a => a.GroupId == group && a.ActionType == rule.Trigger &&
                a.AuditLogId != null && a.ActionTime >= start && a.ActionTime <= now)
                .Select(a => new RuleEvidence(a.ActorUserId, a.ActorDisplayName, a.AuditLogId!, a.TargetDisplayName ?? a.TargetUserId ?? "", a.ActionTime)).ToList();
        }
        HashSet<string>? actors = null;
        if (!string.IsNullOrEmpty(rule.RoleId))
        {
            var key = "group_members_" + group;
            var json = db.AppSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).SingleOrDefault();
            actors = (JsonSerializer.Deserialize<List<GroupMember>>(json ?? "[]") ?? [])
                .Where(m => m.RoleIds?.Contains(rule.RoleId) == true).Select(m => m.UserId).ToHashSet();
        }
        return events.Where(e => (actors == null || actors.Contains(e.Actor)) && !string.IsNullOrWhiteSpace(e.Event) && (aggregate || !string.IsNullOrEmpty(e.Actor))
                && (rule.Exclude.Length == 0 || e.Actor != rule.Exclude))
            .DistinctBy(e => e.Event).OrderByDescending(e => e.Utc).GroupBy(e => aggregate ? "*" : e.Actor)
            .Select(g => new RuleResult(g.Key, aggregate ? "Whole group" : string.IsNullOrEmpty(g.First().Name) ? g.Key : g.First().Name,
                g.Count(), g.First().Utc, string.Join("   ·   ",g.Take(4).Select(e => $"{e.Utc.ToLocalTime():HH:mm:ss} {e.Target}"))))
            .OrderByDescending(r => r.Count);
    }
    public RuleResult[] Simulate(string group, AuditRule rule, DateTime now) =>
        Access(group, (db,_) => Evaluate(db,group,rule with { Since = DateTime.MinValue },now).ToArray(),false);

    public RuleNotice[] Poll(string group, DateTime now) => Access(group, (db,state) =>
    {
        var alerts = new List<RuleNotice>();
        foreach (var key in state.LastAlert.Where(p => p.Value < now.AddDays(-7)).Select(p => p.Key).ToList()) state.LastAlert.Remove(key);
        foreach (var rule in state.Rules.Where(r => r.Enabled && Valid(r)))
        {
            foreach (var match in Evaluate(db,group,rule,now).Where(r => r.Count >= rule.Count))
            {
                var key = $"{rule.Id}/{match.Actor}";
                if (state.LastAlert.TryGetValue(key,out var prior) && (match.Latest <= prior || now < prior.AddMinutes(rule.Cooldown))) continue;
                state.LastAlert[key] = now;
                alerts.Add(new(rule.Id,match.Actor,$"{rule.Name} • {match.Name} • {match.Count} {Events[rule.Trigger].ToLowerInvariant()} in {rule.Minutes} min",
                    now,match.Latest,rule.TaskOnly) { PauseInvites = rule.PauseInvites });
            }
        }
        state.History.InsertRange(0,alerts);
        if (state.History.Count > 250) state.History.RemoveRange(250, state.History.Count - 250);
        return alerts.ToArray();
    },true);
}

internal static class LocalRuleKeys
{
    internal static void ClearRule(this Dictionary<string,DateTime> entries, Guid id)
    {
        foreach (var key in entries.Keys.Where(key => key.StartsWith($"{id}/",StringComparison.Ordinal)).ToArray()) entries.Remove(key);
    }
}

public static class LocalRuleMonitor
{
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private static MainViewModel? _main;
    private static bool _busy;
    public static event Action<string,string>? Notified;
    public static event Action<string>? Changed;
    static LocalRuleMonitor() => Timer.Tick += async (_,_) => await CheckAsync();
    public static void Start(MainViewModel main)
    {
        if (Application.Current is not App) return;
        _main = main;
        Timer.Start();
    }
    public static void Stop(MainViewModel main)
    {
        if (!ReferenceEquals(main,_main)) return;
        Timer.Stop();
        _main = null;
    }
    private static async Task CheckAsync()
    {
        var main = _main;
        var group = main?.GroupId;
        if (_busy || main == null || main.ActivityCentreVM?.LocalChecksPaused == true || !ApprovalPublisher.Id(group,"grp")) return;
        _busy = true;
        try
        {
            var alerts = await Task.Run(() => new LocalRuleBook(() => new AppDbContext()).Poll(group!,DateTime.UtcNow));
            if (main != _main || main.GroupId != group || alerts.Length == 0) return;
            if (main.ActivityCentreVM?.LocalChecksPaused == true) return;
            if (alerts.Any(a => a.PauseInvites))
            {
                main.InviterHubVM?.BulkInviterVM?.StopCommand.Execute(null);
                main.InviterHubVM?.InstanceInviterVM?.StopAutoInvite("Automatic invitations stopped by a local rule.");
                Notified?.Invoke(group!, "Rule requested a stop for bulk and automatic invitations. In-flight requests may finish.");
            }
            Changed?.Invoke(group!);
            var messages = alerts.Where(a => !a.TaskOnly).ToArray();
            if (messages.Length > 0) Notified?.Invoke(group!,messages.Length == 1 ? messages[0].Text : $"{messages.Length} alerts • Open Rules to review");
        }
        catch (Exception e) { Console.WriteLine($"[LOCAL RULES] {e.GetType().Name}"); }
        finally { _busy = false; }
    }
}
