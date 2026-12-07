using System.IO;
using VRCGroupTools.Services;
using static PresenceTests;

static class VisitTests
{
    private const string Other = "usr_77777777-7777-7777-7777-777777777777";
    private const string Group = "grp_11111111-1111-1111-1111-111111111111";

    private static async Task Enable(Harness f)
    {
        f.Vm.StopAutoInvite();
        f.Vm.CurrentInstanceOnly = true;
        for (int i = 0; i < 500 && f.Vm.IsLoading; i++) await Task.Delay(10);
        PresenceTests.Check(!f.Vm.IsLoading && f.Settings.InstanceInviterCurrentInstanceOnly, "Scope did not load or persist");
    }

    public static IEnumerable<(string, Func<Task>)> All()
    {
        yield return ("Visit scope browsing follows fresh rooms without checking profiles or sending", async () =>
        {
            using var f = new Harness("null");
            await Enable(f);
            f.Vm.BrowseInstances = true;
            f.Vm.SelectInstanceCommand.Execute(f.Vm.InstanceGroups.Single());
            File.AppendAllText(f.Temp.Log, $"[Behaviour] Joining {Location}6\n[Behaviour] OnJoinedRoom\n[Behaviour] OnPlayerJoined Next ({Other})\n");
            await f.Vm.RefreshInstanceListAsync();
            PresenceTests.Check(f.Vm.InstanceGroups.Single().InstanceId == "1236" && !f.Vm.HasSelectedInstanceUsers &&
                f.Handler.Reads == 0 && f.Handler.Writes == 0, "Browsing mixed rooms, carried selections or touched the network");
        });
        yield return ("Visit scope opens on instances and drops old all-people selections on return", async () =>
        {
            using var f = new Harness("null");
            f.Vm.StopAutoInvite();
            await f.Vm.LoadCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.BrowseInstances && f.Vm.InstanceGroups.Single().InstanceId == "123", "Missing default instance ID");
            f.Vm.BrowseInstances = false;
            f.Vm.SelectAllInstanceUsersCommand.Execute(null);
            PresenceTests.Check(f.Vm.HasSelectedInstanceUsers, "Expected selected people");
            await f.Vm.LoadCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.BrowseInstances && !f.Vm.HasSelectedInstanceUsers && f.Handler.Writes == 0, "Hidden selection crossed views");
        });
        yield return ("Visit scope groups repeated encounters, isolates Invite all and honors filters", async () =>
        {
            using var f = new Harness("null");
            f.Vm.StopAutoInvite();
            const string third = "usr_66666666-6666-6666-6666-666666666666";
            File.AppendAllText(f.Temp.Log, $"[Behaviour] OnPlayerJoined First ({third})\n[Behaviour] OnLeftRoom\n" +
                $"[Behaviour] Joining {Location}4~private(secret)\n[Behaviour] Joining or Creating Room: Room\n[Behaviour] OnJoinedRoom\n" +
                $"[Behaviour] OnPlayerJoined Exact ({User})\n[Behaviour] OnPlayerJoined Other ({Other})\n" +
                $"[Behaviour] OnPlayerJoined Other ({Other})\n[Behaviour] OnLeftRoom\n[Behaviour] OnPlayerJoined Outside (usr_55555555-5555-5555-5555-555555555555)\n");
            await f.Vm.LoadCommand.ExecuteAsync(null);
            var rooms = f.Vm.InstanceGroups;
            var a = rooms.Single(g => g.InstanceId == "123");
            var b = rooms.Single(g => g.InstanceId == "1234");
            PresenceTests.Check(rooms.Count == 2 && a.Members.Count == 2 && b.Members.Count == 2, "Wrong per-room membership");
            var ledger = new GroupInviteLedger(f.Temp.Db);
            var saved = await ledger.ReadEncountersAsync();
            PresenceTests.Check(saved.Single(r => r.UserId == User).SeenInInstances.Count == 2 &&
                !System.Text.Json.JsonSerializer.Serialize(saved).Contains("secret"), "Lost room or exposed private location");
            f.Vm.SelectInstanceCommand.Execute(a);
            f.Vm.SelectInstanceCommand.Execute(b);
            PresenceTests.Check(f.Vm.InstanceUserSelectedCount == 3, "Shared person counted twice");
            var reviews = 0;
            f.Vm.ConfirmHistoryInvites = (_, ids) =>
            {
                reviews++;
                PresenceTests.Check(ids.Count == 2 && ids.All(x => x.Contains("#1234") && !x.Contains(third)), "Invite all included unrelated selection");
                return false;
            };
            await f.Vm.InviteInstanceGroupCommand.ExecuteAsync(b);
            PresenceTests.Check(reviews == 1 && f.Handler.Writes == 0, "Cancel sent an invitation or missed review");
            f.Vm.SearchQuery = "Other";
            await f.Vm.InviteInstanceGroupCommand.ExecuteAsync(b);
            PresenceTests.Check(reviews == 1, "Stale instance command still active");
            f.Vm.ConfirmHistoryInvites = (_, ids) => ids.Single().Contains(Other);
            await f.Vm.InviteInstanceGroupCommand.ExecuteAsync(f.Vm.InstanceGroups.Single());
            PresenceTests.Check(f.Handler.Writes == 1 && await ledger.GetStateAsync(Group, Other) == GroupInviteState.Sent, "Filtered instance invite wrong");
            f.Vm.ConfirmClearHistory = () => true;
            await f.Vm.ClearHistoryCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.InstanceGroups.Count == 0, "Instance list survived clear");
        });
        yield return ("Visit scope remembers all rooms across scans and preserves context after clear", async () =>
        {
            using var f = new Harness("null");
            var ledger = new GroupInviteLedger(f.Temp.Db);
            await f.Instance.SyncLocalEncounterHistoryAsync(ledger);
            File.AppendAllText(f.Temp.Log, $"[Behaviour] Joining {Location}5\n[Behaviour] OnJoinedRoom\n[Behaviour] OnPlayerJoined Again ({User})\n");
            await f.Instance.SyncLocalEncounterHistoryAsync(ledger);
            PresenceTests.Check((await ledger.ReadEncountersAsync()).Single().SeenInInstances.Count == 2, "Incremental scan replaced previous room");
            await f.Instance.ClearLocalHistoryAsync(ledger);
            File.AppendAllText(f.Temp.Log, $"[Behaviour] OnPlayerJoined Fresh ({Other})\n");
            await new LocalEncounterHistoryReader().ScanAsync(f.Temp.Dir, ledger);
            var fresh = (await ledger.ReadEncountersAsync()).Single();
            PresenceTests.Check(fresh.UserId == Other && fresh.SeenInInstances.Keys.Single().Contains(":1235:"), "Lost current room after clear");
        });
        yield return ("Visit scope excludes earlier visits and includes departures from this visit", async () =>
        {
            using var f = new Harness("null");
            File.AppendAllText(f.Temp.Log, $"[Behaviour] OnLeftRoom\n[Behaviour] Joining {Location}\n[Behaviour] OnJoinedRoom\n" +
                $"[Behaviour] OnPlayerJoined New ({Other})\n[Behaviour] OnPlayerLeft New ({Other})\n[Behaviour] OnPlayerJoined NameOnly\n");
            await Enable(f);
            PresenceTests.Check(f.Vm.InstanceUsers.Single().User.UserId == Other, "Mixed visits or lost a person seen on this visit");
            f.Vm.SelectAllInstanceUsersCommand.Execute(null);
            f.Vm.ConfirmHistoryInvites = (_, recipients) => recipients.Single().Contains(Other);
            await f.Vm.InviteInstanceUsersCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Handler.Writes == 1 && await new GroupInviteLedger(f.Temp.Db).GetStateAsync(Group, Other) == GroupInviteState.Sent,
                "Manual selection did not use visit scope");
            f.Running = false;
            await f.Vm.RefreshCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.InstanceUsers.Count == 0 && !f.Vm.HasSelectedInstanceUsers, "Closed game fell back to retained history");
            f.Vm.CurrentInstanceOnly = false;
            for (int i = 0; i < 500 && f.Vm.IsLoading; i++) await Task.Delay(10);
            PresenceTests.Check(f.Vm.InstanceUsers.Any(r => r.User.UserId == User), "Switching scope deleted the archive");
        });
        yield return ("Visit scope blocks stale manual confirmation on same-address rejoin", async () =>
        {
            using var f = new Harness("null");
            await Enable(f);
            f.Vm.SelectAllInstanceUsersCommand.Execute(null);
            bool reviewed = false;
            f.Vm.ConfirmHistoryInvites = (_,_) =>
            {
                reviewed = true;
                File.AppendAllText(f.Temp.Log, $"[Behaviour] Joining {Location}\n[Behaviour] OnJoinedRoom\n");
                return true;
            };
            await f.Vm.InviteInstanceUsersCommand.ExecuteAsync(null);
            PresenceTests.Check(reviewed && f.Handler.Writes == 0, "Manual batch crossed a rejoin");
        });
        yield return ("Visit scope stops Auto Invite on room change and never adds an archived player", async () =>
        {
            using var f = new Harness(Json(User,"private"));
            File.WriteAllText(Path.Combine(f.Temp.Dir,"output_log_old.txt"), $"[Behaviour] OnPlayerJoined Old ({Other})\n");
            File.SetLastWriteTimeUtc(Path.Combine(f.Temp.Dir,"output_log_old.txt"), DateTime.UtcNow.AddHours(-2));
            await Enable(f);
            f.Vm.ConfirmAutoInvite = (_, message) => message.Contains("this visit only") && message.Contains(User) && !message.Contains(Other);
            f.Vm.AutoInviteEnabled = true;
            var session = await WaitForSessionAsync(f.Vm);
            await session.TickAsync(); await session.PendingSend;
            PresenceTests.Check(f.Handler.Writes == 1 && !f.Vm.CanClearHistory, "Expected only the visitor to be eligible");
            File.AppendAllText(f.Temp.Log, $"[Behaviour] Joining {Location}4\n[Behaviour] OnJoinedRoom\n[Behaviour] OnPlayerJoined Next ({Other})\n");
            await session.TickAsync(); await session.PendingSend;
            PresenceTests.Check(!session.IsRunning && !f.Vm.AutoInviteEnabled && f.Handler.Writes == 1, "Auto Invite followed to another room");
        });
        yield return ("Visit scope clear survives restart, preserves sends and admits fresh joins", async () =>
        {
            using var f = new Harness("null");
            var ledger = new GroupInviteLedger(f.Temp.Db);
            PresenceTests.Check(await ledger.TryClaimAsync(Group, User), "Fixture claim");
            await ledger.CompleteAsync(Group, User, GroupInviteState.Sent);
            await Enable(f);
            PresenceTests.Check(f.Vm.InstanceUsers.Count == 1, "Missing initial encounter");
            f.Vm.ConfirmClearHistory = () => false;
            await f.Vm.ClearHistoryCommand.ExecuteAsync(null);
            PresenceTests.Check((await ledger.ReadEncountersAsync()).Count == 1, "Cancel removed history");
            var secondary = new LocalEncounterHistoryReader();
            await secondary.ScanAsync(f.Temp.Dir, ledger);
            File.AppendAllText(f.Temp.Log, "[Behaviour] OnPlayerJoined Partial");
            f.Vm.ConfirmClearHistory = () => true;
            await f.Vm.ClearHistoryCommand.ExecuteAsync(null);
            await f.Vm.RefreshCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.InstanceUsers.Count == 0 && (await ledger.ReadEncountersAsync()).Count == 0, "Cleared users immediately reappeared");
            File.AppendAllText(f.Temp.Log, $" ({User})\n[Behaviour] OnPlayerJoined Fresh ({Other})\n");
            await secondary.ScanAsync(f.Temp.Dir, ledger);
            var restart = new GroupInviteLedger(f.Temp.Db);
            await new LocalEncounterHistoryReader().ScanAsync(f.Temp.Dir, restart);
            PresenceTests.Check((await restart.ReadEncountersAsync()).Single().UserId == Other, "Replayed cleared log after restart");
            PresenceTests.Check(await restart.GetStateAsync(Group,User) == GroupInviteState.Sent && !await restart.TryClaimAsync(Group,User), "Lost duplicate protection");
            await f.Vm.RefreshCommand.ExecuteAsync(null);
            PresenceTests.Check(f.Vm.InstanceUsers.Single().User.UserId == Other && f.Handler.Writes == 0, "Wrong post-clear visit");
            File.AppendAllText(f.Temp.Log, $"[Behaviour] OnPlayerJoined Again ({User})\n");
            await f.Vm.RefreshCommand.ExecuteAsync(null);
            PresenceTests.Check(!f.Vm.InstanceUsers.Single(r => r.User.UserId == User).CanInvite, "Clearing enabled a repeat invite");
        });
    }
}
