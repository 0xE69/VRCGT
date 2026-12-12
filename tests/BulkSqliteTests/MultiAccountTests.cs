using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

static class MultiAccountTests
{
    public static Task OnUiContext(Func<Task> test)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            using var context = new SerialContext(); SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                var pending = test(); _ = pending.ContinueWith(_ => context.Work.CompleteAdding(), TaskScheduler.Default);
                foreach (var action in context.Work.GetConsumingEnumerable()) action();
                pending.GetAwaiter().GetResult(); result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
        }).Start();
        return result.Task;
    }
    private sealed class SerialContext : SynchronizationContext, IDisposable
    {
        public BlockingCollection<Action> Work = new();
        public override void Post(SendOrPostCallback callback, object? state) => Work.Add(() => callback(state));
        public void Dispose() => Work.Dispose();
    }
    const string Group = "grp_11111111-1111-1111-1111-111111111111";
    static string User(int n) => $"usr_44444444-4444-4444-4444-{n:000000000000}";
    static GroupInviteLedger Ledger() => new(Path.Combine(Path.GetTempPath(), "bulk-account-" + Guid.NewGuid() + ".db"));
    static (IVRChatApiService api, FakeApi fake) Api(GroupInviteLedger ledger, int n)
    {
        var api = DispatchProxy.Create<IVRChatApiService, FakeApi>(); var fake = (FakeApi)(object)api;
        fake.Ledger = ledger; fake.Actor = User(n); return (api, fake);
    }
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    static BulkInvitePacer Pacer(int seconds, List<double> waits)
    {
        var now = DateTimeOffset.UtcNow;
        return new((minimum, _) => minimum == 19 ? seconds : minimum, () => now, (wait, token) => { token.ThrowIfCancellationRequested(); waits.Add(wait.TotalSeconds); now += wait; return Task.CompletedTask; });
    }
    public static IEnumerable<(string, Func<Task>)> All()
    {
        yield return ("Fifty account workers share one queue without duplicate or overlapping per-account dispatch", async () =>
        {
            var ids = Enumerable.Range(1, 101).Select(User).ToList(); var seen = new ConcurrentDictionary<string, int>();
            var active = new int[50]; var peak = new int[50]; var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var count = 0;
            var workers = Enumerable.Range(0, 50).Select(index => (Func<string,CancellationToken,Task>)(async (id, token) =>
            {
                peak[index] = Math.Max(peak[index], Interlocked.Increment(ref active[index]));
                seen.AddOrUpdate(id, 1, (_, n) => n + 1);
                if (Interlocked.Increment(ref count) == 50) entered.TrySetResult();
                await release.Task.WaitAsync(token); Interlocked.Decrement(ref active[index]);
            })).ToArray();
            using var session = new SqliteBulkInviteSession(_ => Task.FromResult(ids.ToList()), () => true, workers, _ => { });
            await session.ScanAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(seen.Count == 50 && session.QueueCount == 51, "Not all 50 senders ran concurrently");
            release.SetResult(); await session.PendingSend.WaitAsync(TimeSpan.FromSeconds(5));
            await session.ScanAsync(); Check(seen.Count == 101 && seen.Values.All(n => n == 1) && peak.All(n => n == 1), "Duplicate or overlapping account dispatch");
        });
        yield return ("Idle accounts take newly scanned entries while another account is paused", async () =>
        {
            var ids = new List<string> {User(1), User(2)}; var second = new List<string>();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Func<string,CancellationToken,Task>[] workers = { (_, token) => release.Task.WaitAsync(token), (id, _) => { second.Add(id); return Task.CompletedTask; } };
            using var session = new SqliteBulkInviteSession(_ => Task.FromResult(ids.ToList()), () => true, workers, _ => { });
            await session.ScanAsync(); ids.Add(User(3)); await session.ScanAsync();
            Check(second.SequenceEqual(new[]{User(2),User(3)}), "Idle worker could not take a new entry during another account's pause");
            session.Stop(); await session.PendingSend;
        });
        yield return ("Text and SQLite accounts send concurrently with independent timers and shared durable outcomes", async () =>
        {
            foreach (var sqlite in new[] {false,true})
            {
                var ledger = Ledger(); var a = Api(ledger, 900); var b = Api(ledger, 901);
                var waitsA = new List<double>(); var waitsB = new List<double>(); var pacerA = Pacer(19, waitsA); var pacerB = Pacer(33, waitsB);
                var vm = new BulkInviterViewModel(a.api, () => Group, ledger, pacerA) {ConfirmAccounts = _ => true, ConfirmSqlite = _ => true};
                Check(await vm.AddAuthenticatedAccountAsync(b.api, false, pacerB), "Additional account not added");
                var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var entered = 0;
                async Task WaitForBoth() { if (Interlocked.Increment(ref entered) == 2) barrier.TrySetResult(); await barrier.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
                a.fake.BeforeSend = b.fake.BeforeSend = WaitForBoth;
                if (sqlite)
                {
                    var path = Path.Combine(Path.GetTempPath(), "multi-source-" + Guid.NewGuid() + ".db");
                    using (var db = new SqliteConnection("Data Source=" + path))
                    {
                        await db.OpenAsync(); using var command = db.CreateCommand(); command.CommandText = "CREATE TABLE users(user_id TEXT)"; await command.ExecuteNonQueryAsync();
                        foreach (var id in Enumerable.Range(1,6).Select(User)) { command.CommandText = "INSERT INTO users VALUES($id)"; command.Parameters.Clear(); command.Parameters.AddWithValue("$id",id); await command.ExecuteNonQueryAsync(); }
                    }
                    await vm.LoadDatabaseAsync(path);
                    a.fake.AfterSend = b.fake.AfterSend = () => { if(a.fake.Sends + b.fake.Sends == 6) vm.StopCommand.Execute(null); };
                    await vm.StartSqliteCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
                }
                else { vm.UserIdsText = string.Join("\n", Enumerable.Range(1,6).Select(User)); await vm.RunBulkCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10)); }
                Check(a.fake.Sends > 0 && b.fake.Sends > 0 && vm.InvitedCount == 6, "Both accounts did not send distinct recipients");
                Check(pacerA.Sent == a.fake.Sends && pacerB.Sent == b.fake.Sends && waitsA.Count == a.fake.Sends - 1 && waitsB.Count == b.fake.Sends - 1
                    && waitsA.All(n => n == 19) && waitsB.All(n => n == 33), "Accounts shared timing or counters");
                Check(vm.Results.Select(r => r.UserId).Distinct().Count() == 6 && vm.Results.Select(r => r.Sender).Distinct().Count() == 2, "Sender results missing or duplicated");
                foreach(var id in Enumerable.Range(1,6).Select(User)) Check(await ledger.GetStateAsync(Group,id) == GroupInviteState.Sent,"Shared send history missing");
                Check(a.fake.PermissionChecks == 1 && b.fake.PermissionChecks == 1, "Permissions not checked for every account");
            }
        });
        yield return ("Missing permission and rate limits stop the whole account batch", async () =>
        {
            foreach (var limit in new[] {false,true})
            {
                var ledger = Ledger(); var a = Api(ledger,900); var b = Api(ledger,901);
                var vm = new BulkInviterViewModel(a.api, () => Group, ledger, Pacer(19,new())) {ConfirmAccounts = _ => true, UserIdsText = User(1)+"\n"+User(2)};
                await vm.AddAuthenticatedAccountAsync(b.api,false,Pacer(33,new()));
                if(limit) a.fake.RateLimit = true; else b.fake.PermissionAllowed = false;
                await vm.RunBulkCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
                Check(!vm.IsRunning && vm.InvitedCount == 0 && a.fake.Sends + b.fake.Sends == (limit?1:0), "Batch continued after account failure");
            }
        });
        yield return ("A lookup rate limit stops every sender without switching accounts", async () =>
        {
            var ledger=Ledger();var a=Api(ledger,900);var b=Api(ledger,901);
            var vm=new BulkInviterViewModel(a.api,()=>Group,ledger,Pacer(19,new())) {ConfirmAccounts=_=>true,UserIdsText=User(1)+"\n"+User(2)};
            await vm.AddAuthenticatedAccountAsync(b.api,false,Pacer(33,new()));
            a.fake.OnLookup=()=>a.fake.Cooldown=DateTimeOffset.UtcNow.AddMinutes(1);
            await vm.RunBulkCommand.ExecuteAsync(null);
            Check(a.fake.Sends+b.fake.Sends==0&&!vm.IsRunning&&vm.StatusText.Contains("rate limit"),"Switched sender after lookup rate limit");
        });
        yield return ("Account changes invalidate both pending sender guards", async () =>
        {
            var ledger=Ledger();var a=Api(ledger,900);var b=Api(ledger,901);var entered=0;
            var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Pending() { if(++entered==2)ready.SetResult();await release.Task; }
            a.fake.BeforeSend=b.fake.BeforeSend=Pending;
            var vm=new BulkInviterViewModel(a.api,()=>Group,ledger,Pacer(19,new())) {ConfirmAccounts=_=>true,UserIdsText=User(1)+"\n"+User(2)};
            await vm.AddAuthenticatedAccountAsync(b.api,false,Pacer(33,new()));
            var running=vm.RunBulkCommand.ExecuteAsync(null);await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            b.fake.Session++;release.SetResult();await running.WaitAsync(TimeSpan.FromSeconds(5));
            Check(a.fake.Sends+b.fake.Sends==0&&!vm.IsRunning,"Stale account session reached a sender");
        });
        yield return ("Switching the main login preserves each account timer without duplicate senders", async () =>
        {
            var ledger=Ledger();var a=Api(ledger,900);var b=Api(ledger,901);var pa=Pacer(19,new());var pb=Pacer(33,new());
            var vm=new BulkInviterViewModel(a.api,()=>Group,ledger,pa);await vm.AddAuthenticatedAccountAsync(b.api,false,pb);
            pa.RecordAttempt(true);pb.RecordAttempt(true);pb.RecordAttempt(true);
            a.fake.Actor=User(901);a.fake.Session++;await vm.LoadAccountsCommand.ExecuteAsync(null);
            Check(vm.Accounts.Count==1&&ReferenceEquals(vm.Accounts[0].Pacer,pb)&&vm.Accounts[0].Pacer.Sent==2,"Main account duplicated an existing sender or reset its timer");
            a.fake.Actor=User(900);a.fake.Session++;await vm.LoadAccountsCommand.ExecuteAsync(null);
            Check(vm.Accounts.Count==1&&ReferenceEquals(vm.Accounts[0].Pacer,pa)&&pa.Sent==1,"Main logins shared a timer");
        });
        yield return ("Accounts remember only scoped secure sessions, reject duplicates, restore unchecked and remove saved sessions", async () =>
        {
            var ledger=Ledger();var a=Api(ledger,900);var b=Api(ledger,901);
            var cache=DispatchProxy.Create<ICacheService,AccountCache>();var memory=(AccountCache)(object)cache;
            var vm=new BulkInviterViewModel(a.api,()=>Group,ledger,cache:cache);
            Check(await vm.AddAuthenticatedAccountAsync(b.api,true),"Remembered add failed");
            Check(!await vm.AddAuthenticatedAccountAsync(b.api,true)&&vm.Accounts.Count==2,"Duplicate account accepted");
            Check(memory.Values.Keys.Single()==BulkInviteAccountStore.Key && !memory.Values.Values.Single().Contains("Password"),"Used main login key or stored password");
            var restored=Api(ledger,901);restored.fake.Restore=(auth,twoFactor)=>Task.FromResult(new LoginResult{Success=auth=="fixture-auth-"+User(901)&&twoFactor=="fixture-2fa-"+User(901),UserId=User(901)});
            var next=new BulkInviterViewModel(a.api,()=>Group,ledger,cache:cache,accountFactory:()=>restored.api);
            await next.LoadAccountsCommand.ExecuteAsync(null);
            var row=next.Accounts.Single(r=>!r.IsMain);
            Check(row.Api.IsLoggedIn&&!row.IsSelected&&!next.IsRunning&&a.fake.LoggedIn,"Restore selected sender, changed main login, or failed");
            await next.RemoveAccountCommand.ExecuteAsync(row);
            Check(next.Accounts.Count==1&&(await new BulkInviteAccountStore(cache).LoadAsync()).Count==0&&!restored.fake.LoggedIn,"Remove retained saved session");
        });
        yield return ("Stop cancels saved-account restoration without changing remembered sessions", async () =>
        {
            var ledger=Ledger();var main=Api(ledger,900);var other=Api(ledger,901);
            var cache=DispatchProxy.Create<ICacheService,AccountCache>();
            await new BulkInviteAccountStore(cache).SaveAsync(new[]{new SavedBulkInviteAccount(User(901),"Saved account","fixture",null)});
            var pending=new TaskCompletionSource<LoginResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            other.fake.Restore=(_,_)=>pending.Task;
            var vm=new BulkInviterViewModel(main.api,()=>Group,ledger,cache:cache,accountFactory:()=>other.api);
            var loading=vm.LoadAccountsCommand.ExecuteAsync(null);Check(vm.CanStop,"Loading cannot be stopped");vm.StopCommand.Execute(null);
            await loading.WaitAsync(TimeSpan.FromSeconds(5));pending.SetResult(new LoginResult());
            Check(!vm.IsManagingAccounts&&vm.Accounts.Count==1&&(await new BulkInviteAccountStore(cache).LoadAsync()).Count==1,"Cancelled restore changed remembered accounts");
        });
        yield return ("Restored identity mismatch cannot select or send from the saved account", async () =>
        {
            var ledger=Ledger();var main=Api(ledger,900);var other=Api(ledger,902);
            var cache=DispatchProxy.Create<ICacheService,AccountCache>();
            await new BulkInviteAccountStore(cache).SaveAsync(new[]{new SavedBulkInviteAccount(User(901),"Saved account","fixture",null)});
            other.fake.Restore=(_,_)=>Task.FromResult(new LoginResult{Success=true,UserId=User(902)});
            var vm=new BulkInviterViewModel(main.api,()=>Group,ledger,cache:cache,accountFactory:()=>other.api);
            await vm.LoadAccountsCommand.ExecuteAsync(null);var row=vm.Accounts.Single(a=>!a.IsMain);row.IsSelected=true;
            vm.UserIdsText=User(1);vm.ConfirmAccounts=_=>true;await vm.RunBulkCommand.ExecuteAsync(null);
            Check(!row.Api.IsLoggedIn&&other.fake.Sends==0&&main.fake.Sends==0,"Wrong restored identity was usable");
        });
        yield return ("Additional-account login supports 2FA and cancelled login cannot add a session", async () =>
        {
            var ledger=Ledger();var account=Api(ledger,901);account.fake.LoggedIn=false;var accepted=0;
            account.fake.Login=(_,_)=>Task.FromResult(new LoginResult{Requires2FA=true,TwoFactorTypes=new(){"totp","emailotp"}});
            account.fake.Verify=(code,type)=>{account.fake.LoggedIn=code=="123456"&&type=="emailotp";return Task.FromResult(new LoginResult{Success=account.fake.LoggedIn,UserId=User(901)});};
            var vm=new BulkAccountLoginViewModel(account.api);vm.SignedIn+=()=>accepted++;
            await vm.LoginAsync("fixture-user","fixture-password");Check(vm.NeedsTwoFactor&&accepted==0,"2FA bypassed");vm.SelectedAuthType="emailotp";
            await vm.VerifyAsync("123456");Check(accepted==1&&account.fake.LoggedIn,"2FA did not authenticate");
            var pending=new TaskCompletionSource<LoginResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            account.fake.Login=(_,_)=>pending.Task;var cancelled=new BulkAccountLoginViewModel(account.api);cancelled.SignedIn+=()=>accepted++;
            var login=cancelled.LoginAsync("fixture-user","fixture-password");cancelled.Cancel();account.fake.Actor=User(901);account.fake.LoggedIn=true;
            pending.SetResult(new LoginResult{Success=true,UserId=User(901)});await login;
            Check(accepted==1&&!account.fake.LoggedIn,"Cancelled auth retained or added session");
        });
    }
}

public class AccountCache : DispatchProxy
{
    public Dictionary<string,string> Values = new();
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var key=(string)args![0]!;
        if(method!.Name=="SaveSecureAsync") { Values[key]=(string)args[1]!;return Task.CompletedTask; }
        if(method.Name=="LoadSecureAsync") return Task.FromResult(Values.GetValueOrDefault(key));
        throw new Exception("Unexpected non-secure account storage: "+method.Name);
    }
}
