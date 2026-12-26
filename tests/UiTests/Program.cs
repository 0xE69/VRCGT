using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using VRCGroupTools;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

internal static class Program
{
    private static readonly List<string> RenderedPaths = new();
    private static void WaitFor(Func<bool> condition)
    {
        var timeout = Stopwatch.StartNew();
        while (!condition() && timeout.Elapsed.TotalSeconds < 10) { Pump(); Thread.Sleep(5); }
        if (!condition()) throw new TimeoutException("Workspace update timed out.");
    }

    private static void VerifyCompanion(MainViewModel main,VRCGroupTools.Data.WorkspaceDatabase store,string output)
    {
        var data=new CompanionLibrary();
        var person="usr_33333333-3333-3333-3333-333333333333";
        var world="wrld_77777777-7777-7777-7777-777777777777";
        var key="companion-v1-usr_11111111-1111-1111-1111-111111111111";
        if(CompanionLibrary.Id("https://vrchat.com/home/world/"+world+"?a=1")!=world ||
            CompanionLibrary.PublicAddress(world+":123~private(usr_x)") || !CompanionLibrary.PublicAddress(world+":123~region(eu)")) throw new Exception("Address handling");
        var initial=DateTimeOffset.Now.AddDays(-7);
        for(int i=0;i<96;i++)data.Observe(new(){Id=person,Name=i==0?"Mira":"Mira Blue",Status="Active",Location="Public world"},initial.AddMinutes(i*68),true);
        var friend=data.Find("mrbl").Single();
        if(friend.Activity?.Sum()!=96||friend.Names.Single()!="Mira")throw new Exception("Sample counts or names");
        friend.Note="Met at the Saturday music event.";friend.Star=true;friend.Together=3780;
        data.Put(world,"Sunrise Terrace");data.Put("grp_77777777-7777-7777-7777-777777777777","Aurora Collective");
        var imported=new CompanionLibrary();
        if(imported.Import(data.Export())!=3 || imported.Entries[person].Friend || imported.Entries[person].Note!=friend.Note)throw new Exception("Import authority or notes");
        store.Write((key,JsonSerializer.Serialize(data)));
        if(store.Read(key.Replace("11111111-","22222222-"))!=null)throw new Exception("Cross-account leak");
        var image=Path.Combine(output,"original.png");var copy=Path.Combine(output,"tagged.png");
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{1,2,3,255},4)));
        using(var stream=File.Create(image))encoder.Save(stream);
        var tagged=Path.Combine(Path.GetDirectoryName(store.DatabasePath)!,Guid.NewGuid()+".png");
        CompanionLocal.Photo(image,tagged,world,"Sunrise · 東京");
        using(var stream=File.OpenRead(tagged))
        {
            var frame=new PngBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            byte[] px=new byte[4];frame.CopyPixels(px,4,0);
            if(px[0]!=1 || !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(tagged)).Contains(world))throw new Exception("Photo metadata");
        }
        if(CompanionLocal.Videos("Video https://example.org/watch?id=22\nVideo http://localhost/test\nChat https://test.com").Count()!=1)throw new Exception("Media URLs");
        if(CompanionOverlay.Draw(data.Events).Length!=900*376*4)throw new Exception("Overlay frame");
        var win=new CompanionWindow(main,store);
        var panel=(DockPanel)win.Content;panel.SetResourceReference(Panel.BackgroundProperty,"VrcCanvas");
        var tabs=panel.Children.OfType<TabControl>().Single();
        for(int i=0;i<tabs.Items.Count;i++)
        {
            tabs.SelectedIndex=i;Pump();
            if(i==0)
            {
                var grid=((DockPanel)((TabItem)tabs.Items[i]).Content).Children.OfType<Grid>().Single().Children.OfType<DataGrid>().Single();
                grid.SelectedIndex=0;if(grid.Items.Count!=3)throw new Exception("Library persistence");
            }
            Render(panel,1100,740,Path.Combine(output,"Companion-"+i+".png"));
        }
        win.Close();
        Console.WriteLine("PASS companion library, observation, metadata, search, transfer, isolation, six pages");
    }

    private static void VerifyDashboard(MainViewModel main, PreviewServices services)
    {
        var day = DateTime.Today.AddDays(-1);
        var noon = new DateTimeOffset(day.AddHours(12));
        var readings = DashboardHistory.Merge([new(noon.AddDays(-32), 1, 1), new(noon, 150, 12)],
            new(noon.AddMinutes(1), 153, 16), noon.AddDays(1));
        var history = DashboardHistory.Members(readings, null, noon.AddDays(1));
        var partial = DashboardHistory.Merge(readings, new(noon.AddMinutes(2), 154, null), noon.AddDays(1));
        if (partial.Single(s => s.Online != null).At != noon.AddMinutes(1) || partial.Single(s => s.Members != null).Members != 154)
            throw new Exception("Partial readings overwrote the other metric or moved its timestamp.");
        if (readings.Count != 1 || readings.Single().Online != 16 || !DashboardHistory.Change(history, 158, day.AddDays(1)).StartsWith("+5 "))
            throw new Exception("Dashboard hour or yesterday comparison incorrect.");
        var join = new AuditLogEntry { Id = "a", EventType = "group.user.join", CreatedAt = noon.UtcDateTime };
        var leave = new AuditLogEntry { Id = "b", EventType = "group.user.leave", CreatedAt = noon.UtcDateTime };
        var series = DashboardHistory.Events([join, join, leave], "group.user.join", day.AddDays(-6), day.AddHours(13));
        if (series.Points?.Count != 7 || series.Points.Sum(p => p.Members) != 1) throw new Exception("Incorrect audit counts.");
        var vm = main.DashboardVM!;
        WaitFor(() => !vm.Busy);
        if (vm.Rooms != "2" || vm.Occupancy != "60 in instances" || vm.Requests != "0" || vm.Connection != "Connected")
            throw new Exception($"Dashboard missed successful checks {vm.Connection}/{vm.Rooms}/{vm.Requests}");
        vm.Metric = 3;
        if (vm.History.Points?.LastOrDefault()?.Members != 248) throw new Exception("Online graph missing.");
        vm.Metric = 0;
        services.DenyRequests = true;
        var refresh = vm.RefreshCommand.ExecuteAsync(null);
        WaitFor(() => refresh.IsCompleted);
        if (vm.Requests != "—" || vm.Connection != "2/3 checks passed" || services.ModerationCalls != 0)
            throw new Exception("Request failure shown as zero or triggered moderation.");
        if (!vm.RefreshProblem.Contains("Join requests") || !vm.RefreshProblem.Contains("HTTP 403"))
            throw new Exception("Missing scoped dashboard advice");
        services.DenyRequests = false;
        foreach (var (code, advice) in new[] { (401, "Sign in"), (403, "permissions"), (404, "group ID"), (429, "limiting"), (503, "later") })
        {
            services.GroupFailure = (System.Net.HttpStatusCode)code;
            refresh = vm.RefreshCommand.ExecuteAsync(null);
            WaitFor(() => refresh.IsCompleted);
            if (vm.Connection != "Unavailable" || vm.RefreshProblem.Contains("PRIVATE") ||
                !vm.RefreshProblem.Contains($"HTTP {code}") || !vm.RefreshProblem.Contains(advice) ||
                !vm.RefreshProblem.Contains("Group info, Instances, Join requests") || vm.Rooms != "—" || vm.Requests != "—")
                throw new Exception("Missing dashboard error detail " + vm.RefreshProblem);
        }
        services.GroupFailure = null;
        refresh = vm.RefreshCommand.ExecuteAsync(null);
        WaitFor(() => refresh.IsCompleted);
        if (vm.RefreshProblem.Length != 0 || vm.Connection != "Connected")
            throw new Exception("Stale dashboard failure after recovery");
        var id = main.GroupId;
        if (GroupAccess.ParseId($" https://vrchat.com/home/group/{id}/?tab=about ") != id ||
            GroupAccess.ParseId($" {id} ") != id || GroupAccess.ParseId("gmem_invalid") != null ||
            GroupAccess.ParseId($"https://unrelated.invalid/home/group/{id}") != null)
            throw new Exception("Group ID normalization or validation failed");
        Console.WriteLine("PASS dashboard failure details, recovery, group links and invalid group input");
        services.PendingInstances = new();
        refresh = vm.RefreshCommand.ExecuteAsync(null);
        WaitFor(() => vm.Busy && !main.GroupInfoVM!.IsBusy);
        vm.ChangeGroup(null);
        services.PendingInstances.SetResult([new() { UserCount = 400 }]);
        WaitFor(() => refresh.IsCompleted);
        if (vm.Rooms != "—" || vm.Members != "—" || vm.History.Points!.Count != 0) throw new Exception("Group data escaped scope.");
        services.PendingInstances = null;
        vm.ChangeGroup(main.GroupId);
        WaitFor(() => !vm.Busy);
    }
    [STAThread]
    static int Main(string[] args)
    {
        var output = Path.GetFullPath(args.FirstOrDefault() ?? "installer/Output/ui-review"); Directory.CreateDirectory(output);
        if (args.Contains("--owner-report-test")) { BugReportTests.OwnerRoundTrip(output); return 0; }
        if (args.Contains("--report-only"))
        {
            BugReportTests.Run(Directory.CreateDirectory(Path.Combine(output, Guid.NewGuid().ToString("N"))).FullName);
            Console.WriteLine("PASS private report diagnostics and encryption");
            return 0;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VRCGroupTools;component/Themes/ApplicationResources.xaml") });
        using var services = new PreviewServices(); typeof(App).GetProperty("Services")!.SetValue(null, services);
        if (args.Contains("--restore-only"))
        {
            var model = (MainViewModel)services.GetService(typeof(MainViewModel))!;
            model.Initialize();
            try { SnapshotRestoreTests.Run(model, services, output); }
            finally { app.Shutdown(); Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            return 0;
        }
        Task.Run(() => Release147Tests.Run(services.Root)).GetAwaiter().GetResult();
        Task.Run(() => Release146Tests.Run(services.Root)).GetAwaiter().GetResult();
        Task.Run(() => PatchTests.Run(services.Root)).GetAwaiter().GetResult();
        if (args.Contains("--patch-only")) return 0;
        Task.Run(() => IntegrationTests.Run(services.Root)).GetAwaiter().GetResult();
        if (args.Contains("--integrations-only")) return 0;
        if (args.Contains("--storage-only"))
        {
            Task.Run(() => WorkspaceTests.Storage(services)).GetAwaiter().GetResult();
            return 0;
        }
        if (args.Contains("--review-only"))
        {
            var model = (MainViewModel)services.GetService(typeof(MainViewModel))!;
            model.Initialize();
            ReviewSafetyTests.Run(model, services);
            return 0;
        }
        if (args.Contains("--members-only"))
        {
            var model = (MainViewModel)services.GetService(typeof(MainViewModel))!;
            model.Initialize();
            MemberReviewTests.Run(model, services, output);
            return 0;
        }
        if (args.Contains("--discovery-only"))
        {
            var model = (MainViewModel)services.GetService(typeof(MainViewModel))!;
            model.Initialize();
            DiscoveryTests.Run(model.InstanceCreatorVM!, services, output);
            return 0;
        }
        var errors = new BindingErrors(); PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var results = new List<object>(); var failed = 0;
        try { BugReportTests.Run(Directory.CreateDirectory(Path.Combine(services.Root, "report")).FullName); Console.WriteLine("PASS private report diagnostics and encryption"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL reporting " + ex); }
        try { VerifyContracts(); Console.WriteLine("PASS retained command, event and named-control contracts"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + ex.Message); }
        try { RosterTests.Run(services).GetAwaiter().GetResult(); Console.WriteLine("PASS SQLite roster edits persist across reloads"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL SQLite roster: " + ex); }
        try { Task.Run(() => StaffActivityTests.Run(services.Root)).GetAwaiter().GetResult(); Console.WriteLine("PASS staff intervals, host attribution, coverage, roster and avatar review"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL staff and safety: " + ex); }
        var assembly = typeof(App).Assembly;
        var main = (MainViewModel)services.GetService(typeof(MainViewModel))!; main.Initialize();
        if (main.CurrentModule != "Dashboard") throw new Exception("Dashboard was not selected at startup.");
        VerifyDashboard(main, services);
        try { Task.Run(() => WorkspaceTests.Storage(services)).GetAwaiter().GetResult(); Console.WriteLine("PASS storage migration, rollback, WAL backup, export and switching"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL storage " + ex); }
        try { WorkspaceTests.History(main, services.Root); Console.WriteLine("PASS instance history, log isolation, reopen draft, room reuse and status"); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL history " + ex); }
        var previousDispatcher = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var store = new VRCGroupTools.Data.WorkspaceDatabase(Path.Combine(services.Root,"storage","clean"));
            Task.Run(CompanionChecks.Run).GetAwaiter().GetResult();
            VerifyCompanion(main,store,output);
            var operations = new OperationsWindow(main, store);
            operations.OpenPage(3);
            Pump();
            var operationsRoot = (FrameworkElement)operations.Content;
            operationsRoot.SetResourceReference(Panel.BackgroundProperty, "VrcCanvas");
            var testTable = (DataGrid)operations.FindName("Accounts");
            WorkspaceTables.Apply(testTable, [160, 220, 115, 48, 244]);
            if (testTable.Columns[0].Width.Value != 160) throw new Exception("Saved width not applied");
            WorkspaceTables.Apply(testTable, [double.NaN, -1, 0, 350000, 0]);
            if (testTable.Columns[0].Width.Value != 160 || testTable.Columns[3].Width.Value != 64)
                throw new Exception("Invalid column width accepted");
            Render(operationsRoot, 970, 650, Path.Combine(output,"AccountCentre.png"));
            operations.OpenPage(4);
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!((ListBox)operations.FindName("Copies")).IsEnabled && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(5); }
            if (((ListBox)operations.FindName("Copies")).Items.Count == 0) throw new Exception("No recovery list");
            Render(operationsRoot, 970, 650, Path.Combine(output,"RecoveryCentre.png"));
            operations.Close();
            Console.WriteLine("PASS operations window, accounts and recovery list");
        }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL operations " + ex); }
        try { PeopleDeskTests.Run(main, services, output); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL people " + ex); }
        try { InsightsDeskTests.Run(main, services, output); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL insights " + ex); }
        try { RulesDeskTests.Run(main, services, output); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL rules " + ex); }
        SynchronizationContext.SetSynchronizationContext(previousDispatcher);
        try
        {
            SnapshotRestoreTests.Run(main, services, output);
            KillSafetyTests.Run(main, services);
            BadgeSafetyTests.Run();
            ReviewSafetyTests.Run(main, services);
        }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL snapshot restore " + ex); }
        try { MemberReviewTests.Run(main, services, output); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL member review " + ex); }
        if (args.Contains("--workspace-only")) return failed;
        try { DiscoveryTests.Run(main.InstanceCreatorVM!, services, output); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL discovery " + ex); }
        Console.WriteLine("PASS dashboard history, unavailable responses, group switch and read-only checks");
        if (args.Length == 2)
        {
            var snapshot = JsonSerializer.Deserialize<VrcGroupStats>(File.ReadAllText(args[1]), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (snapshot?.History?.Points is not { Count: > 0 }) throw new InvalidDataException("Snapshot has no member history.");
            var page = new GroupInfoView();
            var card = (Border)page.FindName("StatisticsCard");
            ((Panel)card.Parent).Children.Remove(card);
            var model = new GroupInfoViewModel
            {
                Statistics = snapshot,
                StatisticsUrl = $"https://search.vrcwwt.com/groups/{snapshot.GroupId}/",
                StatisticsStatus = "Saved public snapshot."
            };
            card.DataContext = model;
            var frame = new Border { Background = (Brush)app.FindResource("VrcCanvas"), Child = card, Padding = new Thickness(16) };
            TextElement.SetForeground(frame, (Brush)app.FindResource("VrcText"));
            frame.Measure(new Size(850, double.PositiveInfinity));
            Render(frame, 850, (int)Math.Ceiling(frame.DesiredSize.Height), Path.Combine(output, "Public-member-history.png"));
        }
        foreach (var type in assembly.GetTypes().Where(t => t.Namespace == "VRCGroupTools.Views" && typeof(UserControl).IsAssignableFrom(t)).OrderBy(t => t.Name))
        {
            try
            {
                // The three operations panels have their own injected fixture scenarios above.
                if (type == typeof(PeopleDesk) || type == typeof(InsightsDesk) || type == typeof(RulesDesk)) continue;
                var view = (UserControl)Activator.CreateInstance(type)!;
                var modelName = type.Name switch { "MembersListView" => "MembersListViewModel", "ModerationDialogView" => "ModerationDialogViewModel", _ => type.Name + "Model" };
                var modelType = assembly.GetType("VRCGroupTools.ViewModels." + modelName);
                if (modelType != null) view.DataContext = services.GetService(modelType);
                // Keep the live session timer from rewriting the fictional gallery while rendering.
                if (view.DataContext is ActivityCentreViewModel source)
                {
                    T Service<T>() => (T)services.GetService(typeof(T))!;
                    var snapshot = new ActivityCentreViewModel(main, Service<ISettingsService>(), Service<IAuditLogService>(),
                        Service<IAutoCloserService>(), Service<ICalendarEventService>(), Service<OpenInstanceAnnouncementService>());
                    snapshot.HasGroup = true;
                    snapshot.Services = source.Services.Select(s => new ServiceActivity(s.Key, s.Name, s.Module)).ToList();
                    foreach (var row in snapshot.Services) row.Update("Stopped", "Start on its own page.", "—");
                    view.DataContext = snapshot;
                }
                if (view is BadgeScannerView)
                {
                    var empty = new Border { Padding = new Thickness(22), Background = (Brush)app.FindResource("VrcCanvas"), Child = view };
                    Render(empty, 850, 660, Path.Combine(output, "BadgeScanner-empty.png"));
                    empty.Child = null;
                }
                FixtureData.Populate(view.DataContext);
                foreach (var (width, height, label) in new[] { (1160, 810, "wide"), (850, 660, "compact"), (1160, 810, "light") })
                {
                    errors.Messages.Clear(); WorkspaceTheme.Apply(label == "light" ? "Light" : "Dark");
                    var host = new UserControl { DataContext = main.InviterHubVM, Content = view };
                    var frame = new Border { Padding = new Thickness(22), Background = (Brush)app.FindResource("VrcCanvas"), Child = host };
                    Render(frame, width, height, Path.Combine(output, type.Name + "-" + label + ".png"));
                    if (view.DataContext is StaffActivityViewModel activity)
                    {
                        if (label == "compact")
                        {
                            var rooms = (CheckBox)view.FindName("ShowRooms");
                            rooms.IsChecked = true; Pump();
                            Render(frame, width, height, Path.Combine(output, "StaffRooms-compact.png"));
                            if (!Descendants(view).OfType<DataGrid>().Any(g => g.Visibility == Visibility.Visible && ReferenceEquals(g.ItemsSource, activity.SelectedStaff?.Rooms)))
                                throw new Exception("Staff timeline did not switch to the selected opener's rooms.");
                            rooms.IsChecked = false; Pump();
                        }
                        foreach (var tab in new[] { 1, 2 })
                        {
                            activity.Tab = tab; Pump();
                            Render(frame, width, height, Path.Combine(output, (tab == 1 ? "StaffSetup-" : "AvatarReview-") + label + ".png"));
                            var action = Descendants(view).OfType<Button>().Single(b => b.Command == (tab == 1 ? activity.SaveTeamCommand : activity.ScanAvatarsCommand));
                            var bounds = action.TransformToAncestor(frame).TransformBounds(new Rect(action.RenderSize));
                            if (bounds.Right > width || bounds.Bottom > height || bounds.Width < 50)
                                throw new Exception("Staff action clipped on tab " + tab);
                        }
                        activity.Tab = 0; Pump();
                    }
                    if (label == "compact" && view.DataContext is AutoCloserViewModel closer)
                    {
                        closer.MemberQuery = "Luna";
                        closer.FindMembersCommand.Execute(null);
                        Render(frame, width, height, Path.Combine(output, "AutoCloser-search.png"));
                        var add = Descendants(view).OfType<Button>().Single(b => b.Command == closer.AddMemberCommand);
                        if (!add.IsEnabled || add.CommandParameter is not OpenerMember { Name: "LunaRiver" } ||
                            Descendants(view).OfType<Button>().Count(b => b.Command == closer.RemoveMemberCommand) != 2)
                            throw new Exception("Unexpected Auto closer whitelist results or remove actions.");
                        closer.MemberQuery = "";
                    }
                    if (label == "compact" && view.DataContext is GroupInfoViewModel group)
                    {
                        var previous = group.Description;
                        group.Description = string.Join("\n", Enumerable.Repeat("Long profile with multiple paragraphs.", 40));
                        frame.UpdateLayout(); Pump();
                        var chart = Descendants(view).OfType<MemberHistoryChart>().Single();
                        var bounds = chart.TransformToAncestor(view).TransformBounds(new Rect(chart.RenderSize));
                        if (chart.History?.Points is not { Count: > 1 } || bounds.Top < 0 ||
                            bounds.Bottom > view.ActualHeight || bounds.Height < 100 || bounds.Width < 300)
                            throw new Exception("Group history is missing or hidden below a long profile.");
                        group.Description = previous;
                        Console.WriteLine("PASS member history visible in the compact view above a long description");
                    }
                    if (view is BadgeScannerView scanner && label == "compact") VerifyScanner(scanner, frame, output);
                    if (label == "compact" && view.DataContext is SecuritySettingsViewModel security)
                    {
                        security.RecentIncidents.Clear();
                        foreach (bool removed in new[] { true, false })
                        {
                            var sample = new VRCGroupTools.Data.Models.SecurityIncidentEntity
                            {
                                ActorDisplayName = removed ? "Morgan" : "Skyler", ActorUserId = $"usr_22222222-2222-2222-2222-{(removed ? 1 : 2):000000000000}",
                                IncidentType = removed ? "excessive_group_bans" : "excessive_role_removals",
                                RolesRemoved = removed, RemovedRoleIds = removed ? "grol_11111111-1111-1111-1111-111111111111" : null,
                                DiscordNotified = true, ActionCount = removed ? 3 : 5, Threshold = removed ? 3 : 5, TimeframeMinutes = 10,
                                Details = removed ? "Automatically removed one role from this member." : "Alert only. No roles were removed."
                            };
                            security.RecentIncidents.Add(new(sample, (ISecurityMonitorService)services.GetService(typeof(ISecurityMonitorService))!));
                        }
                        Pump();
                        var scroll = Descendants(view).OfType<ScrollViewer>().First();
                        scroll.ScrollToBottom(); Pump();
                        Render(frame, width, height, Path.Combine(output, "Security-restore-compact.png"));
                        var restore = Descendants(view).OfType<Button>().Single(b => Equals(b.Content, "Restore permissions") && b.Visibility == Visibility.Visible);
                        if (restore.Command != security.RecentIncidents[0].RestorePermissionsCommand || !restore.IsEnabled)
                            throw new Exception("Restore button is missing or targets the wrong incident.");
                        scroll.ScrollToTop(); Pump();
                    }
                    if (label == "compact" && view.DataContext is GroupPostsViewModel posts)
                    {
                        var sample = new GroupPostItem { Id = "sample", Title = "Community update" };
                        posts.Posts.Add(sample);
                        view.UpdateLayout();
                        Pump();
                        if (!Descendants(view).OfType<Button>().Any(button =>
                            button.Command == posts.DeletePostCommand && button.CommandParameter == sample))
                            throw new Exception("Delete binding does not target the displayed post.");
                        posts.Posts.Remove(sample);
                        posts.ShowCreatePanel = true;
                        Render(frame, width, height, Path.Combine(output, "GroupPosts-editor-compact.png"));
                        posts.ShowCreatePanel = false;
                    }
                    if (label == "compact" && view is BansListView)
                    {
                        var tabs = Descendants(view).OfType<TabControl>().First();
                        var previous = tabs.SelectedIndex;
                        tabs.SelectedIndex = 1;
                        Render(frame, width, height, Path.Combine(output, "BansList-search-compact.png"));
                        tabs.SelectedIndex = previous;
                    }
                    results.Add(new { view = type.Name, size = label, bindingErrors = errors.Messages.Distinct().ToArray() });
                    if (errors.Messages.Count > 0) { failed++; Console.WriteLine("FAIL bindings " + type.Name + ": " + string.Join("\n", errors.Messages)); }
                    frame.Child = null; host.Content = null;
                }
                VerifyInteractiveStates(view);
                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                Console.WriteLine("RENDER " + type.Name);
            }
            catch (Exception ex) { failed++; Console.WriteLine("FAIL " + type.Name + ": " + ex); }
        }
        try
        {
            var shell = new MainWindow(); var panel = (FrameworkElement)shell.Content;
            Pump(); FixtureData.Populate(main.GroupInfoVM);
            foreach (var theme in new[] { "Dark", "Light" })
            {
                WorkspaceTheme.Apply(theme); main.CurrentModule = "GroupInfo";
                Render(panel, 1480, 920, Path.Combine(output, "MainWindow-" + theme + ".png"));
            }
            WorkspaceTheme.Apply("Dark");
            var settings = main.AppSettingsVM ?? throw new InvalidOperationException("Settings are missing from the shell.");
            settings.UiZoom = 1.25;
            Render(panel, 1100, 740, Path.Combine(output, "MainWindow-compact-125.png"));
            var history = Descendants(panel).OfType<MemberHistoryChart>().Single();
            var chartBounds = history.TransformToAncestor(panel).TransformBounds(new Rect(history.RenderSize));
            if (chartBounds.Top < 0 || chartBounds.Bottom > 740 || chartBounds.Right > 1100 || chartBounds.Width < 350)
                throw new Exception("Member history is clipped in the compact workspace at 125% zoom.");
            foreach (var module in new[] { "Dashboard", "ActivityCentre" })
            {
                main.SelectModuleCommand.Execute(module); Pump();
                Render(panel, 1100, 740, Path.Combine(output, "Zoom-" + module + ".png"));
                var action = Descendants(panel).OfType<Button>().Single(b => b.Command ==
                    (module == "Dashboard" ? (System.Windows.Input.ICommand)main.DashboardVM!.RefreshCommand : main.ActivityCentreVM!.StopAllCommand));
                var bounds = action.TransformToAncestor(panel).TransformBounds(new Rect(action.RenderSize));
                if (bounds.Right > 1100 || bounds.Top < 0 || bounds.Bottom > 740 || bounds.Width < 60)
                    throw new Exception("Clipped action on " + module);
            }
            main.AppSettingsVM.UiZoom = 1;
            foreach (var module in new[] { "Dashboard", "ActivityCentre", "GroupInfo", "GroupPosts", "GroupJoinRequests", "Members", "UserSearch", "Bans", "MemberBackup", "InviterHub", "BadgeScanner", "CalendarEvents", "InstanceHistory", "InstanceCreator", "StaffActivity", "AuditLogs", "Discord", "Security", "AutoCloser", "KillSwitch", "AppSettings" })
            {
                errors.Messages.Clear(); main.SelectModuleCommand.Execute(module); Pump();
                if (module == "InstanceHistory")
                {
                    WaitFor(() => !main.InstanceHistoryVM!.Busy);
                    FixtureData.Populate(main.InstanceHistoryVM);
                }
                Render(panel, 1480, 920, Path.Combine(output, "Workspace-" + module + ".png"));
                Render(panel, 1100, 740, Path.Combine(output, "Compact-" + module + ".png"));
                if (main.CurrentModule != module || errors.Messages.Count > 0) throw new Exception("Navigation/binding failure: " + module + " " + string.Join("\n", errors.Messages));
            }
            main.CurrentModule = "InviterHub";
            foreach (var mode in new[] { "GroupInviter", "InstanceInviter", "FriendInviter", "GameLog", "BulkInviter" })
            {
                main.InviterHubVM!.SelectModeCommand.Execute(mode); Pump();
                Render(panel, 1480, 920, Path.Combine(output, "Hub-" + mode + ".png"));
            }
            Console.WriteLine("PASS five Inviter Hub modes");
            var bulkView = Descendants(panel).OfType<BulkInviterView>().Single();
            Descendants(bulkView).OfType<Expander>().Single().IsExpanded = true;
            Descendants(bulkView).OfType<TabControl>().Single().SetCurrentValue(TabControl.SelectedIndexProperty, 1);
            // Let the expander animate to its full height before measuring or bringing items into view.
            var expansion = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) => { timer.Stop(); expansion.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(expansion);
            Render(panel, 1100, 740, Path.Combine(output, "Hub-SQLite-expanded-compact.png"));
            var start = Descendants(bulkView).OfType<Button>().Single(b => b.Command == main.InviterHubVM!.BulkInviterVM!.StartSqliteCommand);
            start.BringIntoView(); Pump();
            Render(panel, 1100, 740, Path.Combine(output, "Hub-SQLite-start-visible.png"));
            var startBounds = start.TransformToAncestor(panel).TransformBounds(new Rect(start.RenderSize));
            if (startBounds.Bottom > 740 || startBounds.Top < 0 || startBounds.Right > 1100 || startBounds.Width < 100)
                throw new Exception("Expanded SQLite start control is not reachable in the compact workspace");
            Console.WriteLine("PASS expanded SQLite start remains reachable in compact workspace");
            Dispatcher.CurrentDispatcher.Invoke(() => VerifyBulkNavigation(main, panel, services, output), DispatcherPriority.Normal);
            Console.WriteLine("PASS 21 workspace navigation routes and compact 125% zoom render");
            shell.Close(); Console.WriteLine("RENDER MainWindow");
        }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL MainWindow: " + ex); }
        WorkspaceTheme.Apply("Dark");
        var dialogs = new (string, Func<Window>)[]
        {
            ("BugReportWindow", () => new BugReportWindow()),
            ("LoginWindow", () => new LoginWindow(false)),
            ("LoginWindow-email", () => { var window = new LoginWindow(false); var vm = (LoginViewModel)window.DataContext; vm.AvailableAuthTypes = ["emailotp", "totp", "otp"]; vm.SelectedAuthType = "emailotp"; vm.ShowTwoFactor = true; return window; }),
            ("BulkAccountLoginWindow", () => new BulkAccountLoginWindow((IVRChatApiService)services.GetService(typeof(IVRChatApiService))!)),
            ("UpdatePromptWindow", () => new UpdatePromptWindow { CurrentVersion = "1.2.0", LatestVersion = App.Version }),
            ("UpdateProgressWindow", () => { var window = new UpdateProgressWindow(new CancellationTokenSource()); window.Report(new UpdateProgress("Downloading update", 40 * 1048576L, 70 * 1048576L)); return window; }),
            ("UserProfileWindow", () => new UserProfileWindow(new UserProfileViewModel(new UserDetails { UserId = "usr_22222222-2222-2222-2222-000000000001", DisplayName = "Morgan", Bio = "World explorer. Community host. Always up for an adventure.", IsAgeVerified = true }))),
            ("PublicationComparison", () =>
            {
                var window = new PublicationApprovalWindow("Aurora Collective · Review the proposed changes");
                var proposed = new PublicationDraft("sample", "author", "group", "news-update", "Saturday meetup", "Meet at 7 pm.", "public", false);
                window.Compare("Friday meetup\nAudience · group\n\nMeet at 6 pm.", proposed);
                if (!window.AfterEdit.Text.Contains("Saturday") || !window.BeforeEdit.Text.Contains("Friday"))
                    throw new Exception("Publication comparison missing");
                return window;
            }),
            ("PublicationApprovalWindow", () => new PublicationApprovalWindow("Account: Alex\nGroup: Aurora Collective\nAction: Publish one group post\nAudience: Group members\nNotification: Off\n\nFriday world discovery\nJoin us for a community meetup and discover a new favorite world together.")),
            ("HistoryInviteConfirmation", () => { var window = new HistoryInviteConfirmation(); ((TextBox)window.FindName("ReviewText")).Text = "Send 4 group invitations?\n\nGroup: Aurora Collective\nActing account: Alex\n\nMorgan\nSkyler\nNova\nRowan\n\nPreviously invited users will be skipped."; ((Button)window.FindName("ConfirmButton")).Content = "Send 4 invitations"; return window; }),
            ("ModerationDialogView", () => new ModerationDialogView { DataContext = new ModerationDialogViewModel((IModerationService)services.GetService(typeof(IModerationService))!, services.Groups[0].GroupId, "warning", "usr_22222222-2222-2222-2222-000000000001", "Morgan", "preview-actor", "Alex") })
        };
        foreach (var (name, create) in dialogs)
        {
            try
            {
                errors.Messages.Clear(); var window = create(); Pump(); var content = (FrameworkElement)window.Content;
                // Detaching a Window's content removes inherited DataContext. Preserve it
                // so the preview exercises the same bindings as the displayed dialog.
                content.DataContext = window.DataContext;
                window.Content = null;
                var frame = new Border { Background = (Brush)app.FindResource("VrcCanvas"), Child = content };
                TextElement.SetForeground(frame, (Brush)app.FindResource("VrcText"));
                var width = (int)(double.IsNaN(window.Width) ? 600 : window.Width);
                frame.Measure(new Size(width, double.PositiveInfinity));
                var height = (int)(double.IsNaN(window.Height) ? Math.Ceiling(frame.DesiredSize.Height) : window.Height);
                Render(frame, width, height, Path.Combine(output, name + ".png"));
                if (window is BugReportWindow)
                {
                    T Find<T>(string key) where T : FrameworkElement => Descendants(content).OfType<T>().Single(c => c.Name == key);
                    void Click(string key) => Find<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Find<TextBox>("Description").Text = "The history page did not refresh after changing groups.";
                    Find<CheckBox>("IncludeLogs").IsChecked = false; // Never read local user logs in the gallery.
                    Click("ReviewButton");
                    WaitFor(() => Find<DockPanel>("Review").Visibility == Visibility.Visible);
                    Pump();
                    if (Find<Button>("SaveButton").IsEnabled || !Find<TextBox>("Preview").Text.Contains("CONFIGURATION"))
                        throw new Exception("Report preview or consent missing.");
                    Render(frame, width, height, Path.Combine(output, "BugReportWindow-review.png"));
                    Find<CheckBox>("Consent").IsChecked = true;
                    Pump();
                    if (!Find<Button>("SaveButton").IsEnabled) throw new Exception("Cannot save a reviewed report.");
                    Click("EditButton");
                    if (Find<CheckBox>("Consent").IsChecked == true || Find<TextBox>("Preview").Text.Length != 0)
                        throw new Exception("Editing retained an outdated report or consent.");
                    Console.WriteLine("PASS bug report preview, consent and edit reset");
                }
                results.Add(new { view = name, size = "dialog", bindingErrors = errors.Messages.Distinct().ToArray() });
                if (errors.Messages.Count > 0) { failed++; Console.WriteLine("FAIL bindings " + name + ": " + string.Join("\n", errors.Messages)); }
                frame.Child = null; window.Close(); Console.WriteLine("RENDER " + name);
            }
            catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
        }
        File.WriteAllText(Path.Combine(output, "review.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        var files = RenderedPaths.Select(Path.GetFileName).Order().ToArray();
        WriteGallery(output, files);
        Console.WriteLine($"Render pass: {files.Length} images; {failed} construction/render failures. Output: {output}");
        app.Shutdown(); Dispatcher.CurrentDispatcher.InvokeShutdown(); return failed == 0 ? 0 : 1;
    }
    private static void WriteGallery(string output, string?[] files)
    {
        var html = new System.Text.StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8"><title>VRCGT · Interface review</title>
            <style>
            *{box-sizing:border-box}body{background:#10141e;color:#f1f5fc;font:14px 'Segoe UI',sans-serif;margin:0}
            header{padding:22px 4vw}h1{font-size:26px;margin:0 0 6px}p{color:#b5c1d5;margin:0}
            nav{background:#141925;padding:14px 4vw;position:sticky;top:0;display:flex;flex-wrap:wrap;gap:8px;border-block:1px solid #344157}
            input,button{font:inherit;color:inherit;background:#232d3e;border:1px solid #344157;border-radius:7px;padding:7px 13px}
            button{cursor:pointer}button[aria-pressed=true]{background:#6658d9;color:white}
            main{padding:20px 4vw;display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,580px),1fr));gap:26px}
            section{min-width:0}img{display:block;max-width:100%;border:1px solid #344157;border-radius:10px}
            img:hover{border-color:#b4adff}h2{font-size:14px;font-weight:500;color:#b5c1d5;margin:0 0 10px}
            </style>
            <header><h1>VRCGT · Interface review</h1><p>Native WPF renders with synthetic data. Open any screen at full resolution.</p></header>
            <nav><input type="search" placeholder="Find a page" aria-label="Find a page"><button aria-pressed="true">All</button>
            <button>Workspace</button><button>Compact</button><button>Light</button><button>Inviter hub</button><button>Dialogs</button></nav>
            <main>
            """);
        foreach (var file in files.OfType<string>())
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string category = name.StartsWith("Hub-") ? "Inviter hub" : name.EndsWith("-light") ? "Light" :
                name.StartsWith("Compact-") || name.EndsWith("-compact") ? "Compact" :
                name.Contains("Window") && !name.StartsWith("MainWindow") || name is "HistoryInviteConfirmation" or "ModerationDialogView" ? "Dialogs" : "Workspace";
            html.Append($"<section data-kind='{category}'><h2>{name.Replace("-", " · ")}</h2><a href='{file}'><img loading='lazy' alt='{name}' src='thumb/{file}'></a></section>");
        }
        html.Append("""
            </main><script>
            const search=document.querySelector('input'), buttons=[...document.querySelectorAll('button')];
            function show(){const filter=buttons.find(b=>b.getAttribute('aria-pressed')==='true').textContent;
              for(const page of document.querySelectorAll('section'))
                page.hidden=(filter!=='All'&&page.dataset.kind!==filter)||!page.textContent.toLowerCase().includes(search.value.toLowerCase());
              window.scrollTo(0,0)}
            for(const b of buttons)b.onclick=()=>{for(const el of buttons)el.setAttribute('aria-pressed',el===b);show()};
            search.oninput=show;
            </script></html>
            """);
        File.WriteAllText(Path.Combine(output, "index.html"), html.ToString());
    }

    public static void Pump()
    {
        var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame);
    }

    private static void VerifyBulkNavigation(MainViewModel main, FrameworkElement panel, PreviewServices services, string output)
    {
        var root = services.Root;
        var bulk = main.InviterHubVM!.BulkInviterVM!;
        var path = Path.Combine(root, "empty.db");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "CREATE TABLE members (user_id TEXT)";
            sql.ExecuteNonQuery();
        }
        void Wait(Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!task.IsCompleted && DateTime.UtcNow < until) { Pump(); Thread.Sleep(5); }
            if (!task.IsCompleted) throw new TimeoutException("SQLite navigation test timed out.");
            task.GetAwaiter().GetResult();
        }
        void Navigate(string module)
        {
            main.SelectModuleCommand.Execute(module);
            panel.UpdateLayout(); Pump();
        }
        Wait(bulk.LoadDatabaseAsync(path));
        bulk.ConfirmSqlite = _ => true;
        var run = bulk.StartSqliteCommand.ExecuteAsync(null);
        try
        {
            // Reproduce the transient clearing of WPF selectors on view teardown.
            foreach (var selector in Descendants(panel).OfType<BulkInviterView>().SelectMany(Descendants).OfType<ComboBox>())
                selector.SetCurrentValue(ComboBox.ItemsSourceProperty, null);
            foreach (var module in new[] { "GroupInfo", "GroupPosts", "AutoCloser", "InviterHub" })
            {
                Navigate(module);
                if (module == "GroupInfo")
                    Render(panel, 1100, 740, Path.Combine(output, "Bulk-running-background.png"));
                if (module == "GroupInfo" && Environment.GetEnvironmentVariable("VRCGT_TEST_BACKGROUND_SCAN") == "1")
                {
                    var timeout = Stopwatch.StartNew();
                    string? first = null;
                    while (bulk.IsRunning && timeout.Elapsed < TimeSpan.FromSeconds(80))
                    {
                        Pump();
                        if (bulk.ScanStatus.StartsWith("Last scan "))
                        {
                            first ??= bulk.ScanStatus;
                            if (first != bulk.ScanStatus) break;
                        }
                        Thread.Sleep(40);
                    }
                    if (first == null || first == bulk.ScanStatus || !bulk.ScanStatus.StartsWith("Last scan "))
                        throw new Exception("SQLite did not scan again while Group info was displayed.");
                    Console.WriteLine($"PASS SQLite background scan while on Group info after {timeout.Elapsed.TotalSeconds:N1}s");
                }
                if (!Descendants(panel).OfType<TextBlock>().Any(t => t.Text == "Running" && t.Visibility == Visibility.Visible))
                    throw new Exception("Missing background status on " + module);
                if (!bulk.IsRunning || run.IsCompleted || bulk.SelectedColumn != "user_id" || bulk.SelectedTable?.Name != "members")
                    throw new Exception($"SQLite source changed or stopped on {module}: {bulk.StatusText} [{bulk.SelectedTable?.Name}, {bulk.SelectedColumn}]");
            }
            var view = Descendants(panel).OfType<BulkInviterView>().Single();
            if (!ReferenceEquals(view.DataContext, bulk) || Descendants(view).OfType<TabControl>().Single().SelectedIndex != 1 ||
                !Descendants(view).OfType<Button>().Any(b => b.Command == bulk.StopCommand && b.Visibility == Visibility.Visible && b.IsEnabled))
                throw new Exception("Returning to Bulk Inviter lost the running SQLite tab or Stop action.");
            Navigate("ActivityCentre");
            var centre = main.ActivityCentreVM!;
            var joins = main.GroupJoinRequestsVM!;
            services.PendingRequests = new(TaskCreationOptions.RunContinuationsAsynchronously);
            joins.AutoAcceptEnabled = true;
            joins.IsMonitoring = true;
            centre.Refresh();
            var row = centre.Services.Single(r => r.Key == "bulk");
            if (!row.Active || !row.CanControl || !services.Polling || !joins.IsLoading)
                throw new Exception("Live automation did not appear in Activity centre.");
            centre.CompanionOpen = true;
            centre.Refresh();
            var companion = centre.Services.Single(r => r.Key == "companion");
            if (!companion.Active || !companion.CanControl || centre.Services.Select(r => r.Key).Distinct().Count() != centre.Services.Count)
                throw new Exception("Incomplete activity registry.");
            int companionStops = 0;
            void ClosedCompanion() => companionStops++;
            centre.StopCompanion += ClosedCompanion;
            centre.ConfirmStop(() => false);
            if (companionStops != 0) throw new Exception("Cancelled stop closed Companion.");
            if (!bulk.IsRunning || !joins.IsMonitoring || !services.Polling) throw new Exception("Declining stop changed a job.");
            centre.ConfirmStop(() => true);
            centre.CompanionOpen = false;
            centre.Refresh();
            if (companion.Active) throw new Exception("Closed Companion still active.");
            centre.StopCompanion -= ClosedCompanion;
            if (companionStops != 1) throw new Exception("Stop all skipped Companion.");
            services.PendingRequests.SetResult([new GroupJoinRequest { UserId = "sample", DisplayName = "Sample" }]);
            Wait(run);
            WaitFor(() => !joins.IsLoading);
            services.PendingRequests = null;
            Navigate("AuditLogs");
            Navigate("Dashboard");
            Navigate("ActivityCentre");
            centre.Refresh();
            if (!centre.LocalChecksPaused || row.Active || services.Polling || joins.IsMonitoring || main.DashboardVM!.Automatic ||
                !main.StaffActivityVM!.Paused || services.ModerationCalls != 0 || row.History.Count < 2)
                throw new Exception("Stop did not persist, lost history or allowed an approval.");
            centre.ControlCommand.Execute(centre.Services.Single(r => r.Key == "operations"));
            if (centre.LocalChecksPaused || services.Polling || joins.IsMonitoring) throw new Exception("Local checks resume leaked to other jobs");
            centre.OpenCommand.Execute(row); Pump();
            if (main.CurrentModule != "InviterHub" || main.InviterHubVM!.SelectedMode != "BulkInviter")
                throw new Exception("Activity centre opened the wrong invitation mode.");
            centre.ControlCommand.Execute(centre.Services.Single(r => r.Key == "dashboard"));
            if (!main.DashboardVM.Automatic || services.Polling) throw new Exception("Individual resume affected other services.");
            Console.WriteLine("PASS activity centre live state, stop confirmation, late join response, navigation and isolated resume");
        }
        finally
        {
            bulk.StopCommand.Execute(null);
            Wait(run);
        }
        if (bulk.IsRunning) throw new Exception("Stop left the background run active.");
        var restarted = bulk.StartSqliteCommand.ExecuteAsync(null);
        if (!bulk.IsRunning) throw new Exception("Could not restart after a manual stop.");
        main.GroupId = "grp_99999999-9999-9999-9999-999999999999";
        Wait(restarted);
        if (main.GroupInfoVM!.LatestProfile != null || main.GroupInfoVM.Name != "" || main.GroupInfoVM.MemberCount != 0)
            throw new Exception("A previous group profile remained visible after a scope change.");
        if (bulk.IsRunning) throw new Exception("A group switch left an obsolete run active.");
        Console.WriteLine("PASS SQLite run and source survive workspace navigation until Stop");
    }
    private static void VerifyContracts()
    {
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "src", "Views"))) root = root.Parent;
        if (root == null) throw new Exception("Run UI checks from the repository root.");
        var baseline = JsonSerializer.Deserialize<Dictionary<string, string[][]>>(File.ReadAllText(Path.Combine(root.FullName, "tests", "UiTests", "view-contracts.json")))!;
        foreach (var (file, contracts) in baseline)
        {
            var document = XDocument.Load(Path.Combine(root.FullName, "src", "Views", file));
            var actual = document.Descendants().SelectMany(e => e.Attributes().Select(a => new[] { e.Name.LocalName, a.Name.LocalName, a.Value })).ToList();
            foreach (var contract in contracts)
            {
                var index = actual.FindIndex(a => a.SequenceEqual(contract));
                if (index < 0) throw new Exception($"Missing UI contract in {file}: {string.Join(" / ", contract)}");
                actual.RemoveAt(index);
            }
        }
    }
    public static void Render(FrameworkElement view, int width, int height, string path)
    {
        view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); Pump();
        // 144 DPI verifies vector output and produces reviewable high-resolution images.
        var bindingFailures = new List<string>(); VerifyBindings(view, bindingFailures);
        if (bindingFailures.Count > 0) throw new Exception(string.Join("; ", bindingFailures.Distinct()));
        if (Application.Current.FindResource("VrcCanvas") is SolidColorBrush canvas && canvas.Color.R < 100)
        {
            var darkText = Descendants(view).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible &&
                t.ActualWidth > 0 && t.ActualHeight > 0 && !string.IsNullOrWhiteSpace(t.Text) &&
                t.Foreground is SolidColorBrush brush && brush.Color == Colors.Black).Select(t => t.Text).Distinct().Take(4).ToArray();
            if (darkText.Length > 0) Console.WriteLine($"REVIEW foreground {Path.GetFileName(path)} {string.Join(", ", darkText)}");
        }
        var bitmap = new RenderTargetBitmap(width * 3 / 2, height * 3 / 2, 144, 144, PixelFormats.Pbgra32); bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
        RenderedPaths.Add(path);
        var thumbnails = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "thumb"));
        var preview = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        preview.Render(view);
        var small = new PngBitmapEncoder();
        small.Frames.Add(BitmapFrame.Create(preview));
        using var file = File.Create(Path.Combine(thumbnails.FullName, Path.GetFileName(path)));
        small.Save(file);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
    private static void VerifyScanner(BadgeScannerView scanner, FrameworkElement frame, string output)
    {
        var model = (BadgeScannerViewModel)scanner.DataContext;
        var grid = Descendants(scanner).OfType<DataGrid>().Single();
        var rows = (int)((grid.ActualHeight - grid.ColumnHeaderHeight) / grid.RowHeight);
        if (rows < 8 || grid.Columns.Sum(c => c.ActualWidth) > grid.ActualWidth ||
            Descendants(grid).OfType<DataGridRow>().Count() > 50)
            throw new Exception($"Scanner compact layout or virtualization failed ({rows} rows)");
        if (model.SelectedCount != 0 || model.ScannedMembers != 9805 ||
            model.UnknownCount != 891 || model.KickedCount != 1)
            throw new Exception("Scanner cache restored stale selections or inconsistent counts");
        void Filter(string name)
        {
            var tab = Descendants(scanner).OfType<RadioButton>().Single(b => Equals(b.Content, name));
            tab.SetCurrentValue(RadioButton.IsCheckedProperty, true);
            Pump();
        }
        var status = model.StatusMessage;
        Filter("Not verified");
        if (model.FilteredResults.Count != model.UnverifiedCount || model.UnverifiedCount == 0 ||
            model.FilteredResults.Any(r => r.IsAgeVerified != false || r.WasKicked))
            throw new Exception("Incorrect unverified filter");
        var checkbox = Descendants(grid).OfType<CheckBox>().First(c => c.DataContext == model.FilteredResults[0]);
        checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Pump();
        if (model.SelectedCount != 1) throw new Exception("Checkbox did not update selection");
        Render(frame, 850, 660, Path.Combine(output, "BadgeScanner-selected.png"));
        Filter("Verified");
        if (model.SelectedCount != 1 || model.FilteredResults.Count != model.VerifiedCount)
            throw new Exception("Changing tabs lost scanner selection or filtered incorrectly");
        model.UnselectAllCommand.Execute(null);
        model.SelectAllUnverifiedCommand.Execute(null);
        if (model.SelectedCount != model.UnverifiedCount) throw new Exception("Bulk selection count");
        model.UnselectAllCommand.Execute(null);
        Filter("Unknown");
        if (model.FilteredResults.Count != model.UnknownCount || model.SelectedCount != 0)
            throw new Exception("Incorrect unknown filter or stale selection");
        Filter("All");
        model.IsScanning = true;
        model.TotalMembers = 18157;
        model.ProgressPercent = model.ScannedMembers * 100d / model.TotalMembers;
        model.StatusMessage = "Scanning group members…";
        Render(frame, 850, 660, Path.Combine(output, "BadgeScanner-running.png"));
        var buttons = Descendants(scanner).OfType<Button>();
        if (buttons.Single(b => b.Command == model.StartScanCommand).Visibility != Visibility.Collapsed ||
            buttons.Single(b => b.Command == model.StopScanCommand).Visibility != Visibility.Visible ||
            buttons.Single(b => b.Command == model.LoadFromCacheCommand).IsEnabled)
            throw new Exception("Scanner controls did not switch to the running state");
        model.IsScanning = false;
        model.StatusMessage = status;
        model.TotalMembers = model.ScannedMembers;
        model.ProgressPercent = 100;
        Console.WriteLine($"PASS scanner filters, selection, busy controls, cache, {rows} full compact rows");
    }

    private static void VerifyInteractiveStates(UserControl view)
    {
        var buttons = Descendants(view).OfType<Button>().ToArray();
        if (view.DataContext is GroupJoinRequestsViewModel requests)
        {
            var approve = buttons.Single(b => b.Command == requests.ApproveSelectedCommand);
            var reject = buttons.Single(b => b.Command == requests.RejectSelectedCommand);
            requests.SelectedCount = 0; Pump();
            if (approve.IsEnabled || reject.IsEnabled) throw new Exception("Join-request actions enabled with no selection");
            requests.SelectedCount = 1; Pump();
            if (!approve.IsEnabled || !reject.IsEnabled) throw new Exception("Selected join-request actions disabled");
            requests.SelectedCount = 0;
            Console.WriteLine("PASS join-request actions follow selection");
        }
        if (view.DataContext is MemberBackupViewModel backup)
        {
            var create = buttons.Single(b => b.Command == backup.CreateBackupCommand);
            backup.IsCreatingBackup = true; Pump();
            if (create.IsEnabled) throw new Exception("Backup action enabled while creating a backup");
            backup.IsCreatingBackup = false; Pump();
            if (!create.IsEnabled) throw new Exception("Backup action disabled after completion");
            Console.WriteLine("PASS backup action follows busy state");
        }
        if (view.DataContext is AutoCloserViewModel closer)
        {
            var list = Descendants(view).OfType<ItemsControl>().Single(c => BindingOperations.GetBindingExpression(c, ItemsControl.ItemsSourceProperty)?.ParentBinding.Path.Path == "ActiveInstances");
            closer.IsLoadingInstances = true; Pump();
            if (list.Visibility != Visibility.Collapsed) throw new Exception("Instances list visible during loading");
            closer.IsLoadingInstances = false; Pump();
            if (list.Visibility != Visibility.Visible) throw new Exception("Instances list hidden after loading");
            Console.WriteLine("PASS Auto Closer loading visibility");
        }
    }
    private static void VerifyBindings(DependencyObject element, List<string> failures)
    {
        var local = element.GetLocalValueEnumerator();
        while (local.MoveNext())
        {
            var expression = BindingOperations.GetBindingExpressionBase(element, local.Current.Property);
            if (expression?.Status is BindingStatus.PathError or BindingStatus.UpdateSourceError or BindingStatus.UpdateTargetError && !HasNullIntermediate(expression, element))
                failures.Add($"{element.GetType().Name}.{local.Current.Property.Name} ({(expression as BindingExpression)?.ParentBinding.Path?.Path}) on {(element as FrameworkElement)?.DataContext?.GetType().Name}: {expression.Status}");
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) VerifyBindings(VisualTreeHelper.GetChild(element, i), failures);
    }
    // Hidden detail panels legitimately have no selection. Ignore only a verified
    // null intermediate; missing properties and converter failures still fail.
    private static bool HasNullIntermediate(BindingExpressionBase expression, DependencyObject element)
    {
        if (expression.Status != BindingStatus.PathError || expression is not BindingExpression binding || binding.ParentBinding.RelativeSource != null) return false;
        object? value = (element as FrameworkElement)?.DataContext;
        var parts = binding.ParentBinding.Path?.Path?.Split('.') ?? Array.Empty<string>();
        for (var i = 0; i < parts.Length; i++)
        {
            if (value == null) return i > 0;
            var property = value.GetType().GetProperty(parts[i]);
            if (property == null) return false;
            value = property.GetValue(value);
        }
        return false;
    }
    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages = new();
        public override void Write(string? message) { if (!string.IsNullOrEmpty(message)) Messages.Add(message); }
        public override void WriteLine(string? message) => Write(message);
    }
}
