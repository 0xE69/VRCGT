using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public sealed class RosterHealthText : TextBlock
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private MainViewModel? _main;
    private int _generation;
    public RosterHealthText()
    {
        FontSize = 12;
        TextTrimming = TextTrimming.CharacterEllipsis;
        SetResourceReference(ForegroundProperty, "VrcMuted");
        Text = "Roster · Checking local snapshot";
        _clock.Tick += (_,_) => Refresh();
        Loaded += (_,_) =>
        {
            _main = App.Services.GetService<MainViewModel>();
            if (_main == null) return;
            _main.PropertyChanged += Changed;
            GroupInviteLedger.MembershipChanged += Saved;
            _clock.Start();
            Refresh();
        };
        Unloaded += (_,_) =>
        {
            _generation++;
            _clock.Stop();
            GroupInviteLedger.MembershipChanged -= Saved;
            if (_main != null) _main.PropertyChanged -= Changed;
            _main = null;
        };
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.GroupId)) Refresh();
    }
    private void Saved(string group) => Dispatcher.InvokeAsync(() => { if (group == _main?.GroupId) Refresh(); });
    internal static string Describe(GroupMembershipSnapshot? snapshot, DateTime now)
    {
        if (snapshot == null) return "Roster · No snapshot · Refresh in Members";
        var last = snapshot.CapturedUtc;
        var minutes = Math.Max(0,(int)(now-last).TotalMinutes);
        var age = minutes < 60 ? $"{minutes} min ago" : minutes < 1440 ? $"{minutes/60} h ago" : $"{minutes/1440} d ago";
        var stale = !snapshot.IsComplete || last == default;
        var failure = snapshot.FailedUtc is DateTime at ? $" · {snapshot.Failure} at {at.ToLocalTime():dd MMM HH:mm}" : "";
        var roles = snapshot.RolesComplete == true ? "roles checked" : "role coverage unknown";
        var delta = snapshot.Added.HasValue ? $" · +{snapshot.Added} / −{snapshot.Removed} · {snapshot.RoleChanges} role changes" : "";
        return $"Roster r{snapshot.Revision} · {(snapshot.ConflictUtc != null ? "Refresh conflict · " : "")}{(stale ? "Stale or incomplete" : "Complete")} · {snapshot.MemberIds.Count:N0} IDs · {roles}{delta} · " +
            (last == default ? "No successful refresh" : $"Last success {last.ToLocalTime():dd MMM HH:mm} ({age})") + failure;
    }
    private async void Refresh()
    {
        int version = ++_generation;
        var group = _main?.GroupId;
        Text = "Roster · No group selected";
        ToolTip = null;
        if (string.IsNullOrWhiteSpace(group)) return;
        string summary, history = "";
        try
        {
            var ledger = App.Services.GetService<GroupInviteLedger>() ?? new GroupInviteLedger();
            var snapshot = await Task.Run(() => ledger.ReadMembershipAsync(group));
            summary = Describe(snapshot,DateTime.UtcNow);
            if (snapshot != null)
                history = $"\n{snapshot.Held?.Count ?? 0} invitation holds · Removed accounts stay on hold until verified rejoin.\nRecent roster activity\n" +
                    string.Join("\n", snapshot.RecentChanges ?? []);
        }
        catch { summary = "Roster · Local snapshot unavailable"; }
        if (version != _generation || group != _main?.GroupId) return;
        Text = summary;
        ToolTip = summary + $"\nGroup {group} · VRChat member list compared with previous local cache.\nRefresh in Members. Cached absence alone does not confirm eligibility." + history;
    }
}
