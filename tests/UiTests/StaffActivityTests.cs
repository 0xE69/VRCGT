using System.Globalization;
using System.IO;
using System.Reflection;
using VRCGroupTools.Data;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

internal static class StaffActivityTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static async Task Run(string root)
    {
        using var preview = new PreviewServices();
        var group = preview.Groups[0].GroupId;
        var other = "grp_99999999-9999-9999-9999-999999999999";
        var alice = "usr_11111111-1111-1111-1111-111111111111";
        var bob = "usr_22222222-2222-2222-2222-222222222222";
        var role = "grol_11111111-1111-1111-1111-111111111111";
        var avatar = "avtr_22222222-2222-2222-2222-222222222222";
        var location = $"wrld_33333333-3333-3333-3333-333333333333:123~group({group})~region(eu)~nonce(secret)";
        var staff = new Dictionary<string, string> { [alice] = "=Formula", [bob] = "Bob" };
        var directory = Directory.CreateDirectory(Path.Combine(root, "staff")).FullName;
        var file = Path.Combine(directory, "output_log_test.txt");
        var start = DateTime.Today.AddDays(-1).AddHours(12).ToUniversalTime();
        var until = start.AddHours(3);
        string Line(int minutes, string payload) => start.AddMinutes(minutes).ToLocalTime()
            .ToString("yyyy.MM.dd HH:mm:ss", CultureInfo.InvariantCulture) + " Log        -  " + payload + "\r\n";
        string Event(int t, string text) => Line(t, "[Behaviour] " + text);
        var log = Event(0, "Joining " + location) + Event(0, "Joining or Creating Room: Demo")
            + Event(0, "Successfully joined room") + Event(1, $"OnPlayerJoined Alice ({alice})")
            + Event(2, $"OnPlayerJoined Alice ({alice})") + Event(6, $"OnPlayerJoined Bob ({bob})")
            + Line(8, "Saving Avatar Data:" + avatar) + Event(8, "Player says Loading Avatar Data:" + avatar)
            + Event(11, $"OnPlayerLeft Alice ({alice})") + Event(16, "OnLeftRoom")
            + Event(17, "Joining " + location.Replace(group, other)) + Event(17, "Successfully joined room")
            + Event(17, $"OnPlayerJoined Alice ({alice})") + Line(18, "Loading Avatar Data:" + avatar)
            + Event(30, "OnDisconnected") + Event(31, "Joining " + location)
            + Event(32, $"OnPlayerJoined Alice ({alice})") + Event(33, "OnDisconnected");
        File.WriteAllText(file, log);
        var reader = new GroupActivityReader();
        GroupLogScan Scan(bool avatars) => reader.Scan(directory, group, staff.Keys.ToHashSet(), start, until, avatars);
        var first = Scan(false);
        Check(first.References.Count == 0 && first.Visits.Count == 2, "Leaked unjoined or other group events");
        Check(first.Visits.All(v => !v.Room.Contains("secret") && !v.Room.Contains("~")), "Raw private modifier stored");
        var scan = Scan(true);
        Check(scan.References.Single().Id == avatar, "Avatar reference outside the group, or unstructured text matched");
        var merged = StaffActivityReport.Merge(first.Visits, scan.Visits, start, until);
        Check(merged.Count == 2, "Repeat scan inflated visits");
        AuditLogEntry Audit(string type, int minute, string actor, string? target = null) => new()
        {
            EventType = "group.instance." + type, ActorId = actor, CreatedAt = start.AddMinutes(minute), TargetId = target ?? location
        };
        AuditLogEntry[] audits = [Audit("create", 0, alice), Audit("close", 20, bob), Audit("create", 120, bob),
            Audit("create", 0, bob, location.Replace(group, other)), Audit("warn", 3, bob)];
        var report = StaffActivityReport.Build(group, staff, merged, audits, start, until);
        var a = report.Rows.Single(r => r.Id == alice);
        var b = report.Rows.Single(r => r.Id == bob);
        Check(report.Coverage.TotalMinutes == 15 && report.TotalTime == "00:20:00", "Concurrent staff time inflated coverage");
        Check(a.Hosting.TotalMinutes == 10 && a.RoomLifetime.TotalMinutes == 20 && a.Timed == 1, "Host and room duration conflated");
        Check(a.Rooms.Single().Number == "#123" && a.Visits.Single().HostTime == "00:10:00" && b.Rooms.Single().ClosedUtc == null, "Room timeline incorrect");
        Check(b.Observed.TotalMinutes == 10 && b.Hosting == TimeSpan.Zero && b.Timed == 0 && b.Opened == 1, "Credited unobserved hosting");
        Check(report.Csv().Contains("\"'=Formula\""), "Unsafe CSV cell");
        var clipped = StaffActivityReport.Build(group, staff, merged, audits, start.AddMinutes(7), until);
        Check(clipped.Coverage.TotalMinutes == 9 && clipped.Rows.Single(r => r.Id == alice).Hosting.TotalMinutes == 4, "Period boundary wrong");
        var unknown = StaffActivityReport.Build(group, staff, merged, [Audit("create", 0, alice), Audit("create", 0, bob)], start, until);
        Check(unknown.Rows.All(r => r.HostingText == "Unknown"), "Conflicting authors assigned");
        File.AppendAllText(file, Event(34, "Joining " + location) + Event(34, "OnJoinedRoom")
            + Event(35, $"OnPlayerJoined Alice ({alice})") + Line(39, "Log still active")
            + Event(42, $"OnPlayerLeft Alice ({alice})").TrimEnd());
        var partial = Scan(false);
        Check(partial.Visits.Last().EndUtc == start.AddMinutes(39), "Partial line or time after EOF was counted");
        File.AppendAllText(file, "\r\n");
        var revised = StaffActivityReport.Merge(partial.Visits, Scan(false).Visits, start, until);
        Check(revised.Count == 3 && revised.Last().EndUtc == start.AddMinutes(42), "Growing log duplicated a visit");
        var reset = StaffActivityReport.Merge(revised, scan.Visits, start.AddMinutes(40), until);
        Check(reset.Single().StartUtc == start.AddMinutes(40), "Earlier visits restored after reset");

        var database = DispatchProxy.Create<IDatabaseService, RosterDatabase>();
        ((RosterDatabase)database).FileName = Path.Combine(root, "staff.sqlite");
        var cache = new CacheService(database);
        await cache.SaveAsync("group_members_" + group, new List<GroupMember> { new() { UserId = bob, DisplayName = "Bob", RoleIds = [role] } });
        var vm = new StaffActivityViewModel((IVRChatApiService)preview.GetService(typeof(IVRChatApiService))!,
            (ISettingsService)preview.GetService(typeof(ISettingsService))!, cache, directory);
        vm.ChangeGroup(group);
        await vm.OpenAsync();
        Check(vm.Report.Rows.Count == 0, "Team enabled without a selection");
        vm.Roles.Single().Selected = true;
        await vm.RefreshCommand.ExecuteAsync(null);
        Check(vm.Roles.Single().Selected, "Manual refresh dropped an unsaved role selection");
        vm.AddMeCommand.Execute(null);
        vm.Query = "Bob";
        vm.AddMemberCommand.Execute(null);
        await vm.SaveTeamCommand.ExecuteAsync(null);
        Check(vm.Report.Rows.Count == 2 && vm.Report.Rows.Single(r => r.Id == bob).Observed.TotalMinutes == 10,
            "Role and individual selection double counted a member");
        vm.RemoveMemberCommand.Execute(vm.Individuals.Single(m => m.Id == bob));
        await vm.SaveTeamCommand.ExecuteAsync(null);
        Check(vm.Report.Rows.Count == 2 && vm.Avatars.Count == 0, "Role selection lost or avatar scan ran implicitly");
        vm.AvatarId = avatar; vm.Note = "Test"; vm.WatchAvatarCommand.Execute(null);
        await vm.ScanAvatarsCommand.ExecuteAsync(null);
        Check(vm.Avatars.Single().References == 1 && vm.Avatars.Single().Note == "Test", "Watchlist match missing");
        var scanStatus = vm.AvatarStatus.Split("  |  ")[0];
        vm.AvatarId = avatar; vm.RemoveAvatarCommand.Execute(null);
        Check(vm.AvatarStatus.StartsWith(scanStatus) && vm.AvatarStatus.Contains("0 watchlist matches"), "Watchlist lost scan details");
        vm.WatchlistOnly = true;
        Check(vm.Avatars.Count == 0 && preview.Groups[0].AvatarWatchlist.Count == 0, "Removed watchlist entry retained");
        File.Delete(file);
        await vm.RefreshCommand.ExecuteAsync(null);
        Check(vm.Report.Rows.Sum(r => r.Visits.Count) == 3, "Rotated logs lost saved observations");
        vm.ChangeGroup(null);
        Check(vm.Report.Rows.Count == 0 && vm.Individuals.Count == 0 && vm.Avatars.Count == 0, "Group switch retained old data");
    }
}
