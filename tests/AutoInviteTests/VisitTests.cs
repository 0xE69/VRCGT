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
