using System.Windows.Controls;
using System.Windows;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Services;
using VRCGroupTools.Data;
using Microsoft.Extensions.DependencyInjection;

namespace VRCGroupTools.Views;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    private async void Health_Click(object sender,RoutedEventArgs e)
    {
        if(DataContext is not DashboardViewModel vm || vm.Main.SelectedGroup is not {} config || sender is not Button button) return;
        var group=config.GroupId;
        var api=App.Services.GetRequiredService<IVRChatApiService>();
        var session=GroupSession.Capture(api,group);
        button.IsEnabled=false;
        button.Content="Checking…";
        try
        {
            var sections=await Task.Run(()=>new DashboardHealth(vm.OpenHistory).ReadAsync(group,RecoveryService.Current));
            if(!IsLoaded || DataContext!=vm || vm.Main.SelectedGroup!=config || !session.Matches(api)) return;
            var panel=new DockPanel{Margin=new Thickness(18)};
            var hint=new TextBlock{Text="Read only · Latest roster conflict, current holds and pending actions, recent deliveries, and changes in cached roles and pending records since backup.",
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)};
            DockPanel.SetDock(hint,Dock.Top);
            panel.Children.Add(hint);
            var filters=new ListBox{ItemsSource=sections,DisplayMemberPath="Label",Width=265,Margin=new Thickness(0,0,12,0)};
            panel.Children.Add(filters);
            var rows=new ListBox();
            panel.Children.Add(rows);
            filters.SelectionChanged+=(_,_)=>{
                if(filters.SelectedItem is HealthSection s) rows.ItemsSource=s.Error!=null ? new[]{s.Error} :
                    s.Rows.Count==0 ? new[]{"No matching records"} : s.Rows;
            };
            filters.SelectedIndex=0;
            var dialog=new Window{Title="Group health · "+group,Width=980,Height=500,Owner=Window.GetWindow(this),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
            dialog.SetResourceReference(BackgroundProperty,"VrcCanvas");
            dialog.SetResourceReference(ForegroundProperty,"VrcText");
            dialog.ShowDialog();
        }
        catch(Exception){MessageBox.Show("Unable to read local group health.");}
        finally{button.IsEnabled=true;button.Content="Group health";}
    }

    private void Hosts_Click(object sender, RoutedEventArgs args)
        => ShowPlanner(Window.GetWindow(this), DataContext as DashboardViewModel);

    internal static void ShowPlanner(Window? owner,DashboardViewModel? vm)
    {
        if (vm == null || vm.Main.SelectedGroup is not { } config) return;
        var store = new PeopleRecords(vm.OpenHistory,config.GroupId);
        var calendar = App.Services.GetRequiredService<ICalendarEventService>();
        var cache = App.Services.GetRequiredService<ICacheService>();
        var dialog = new Window { Title="Staff coverage", Owner=owner, Width=790, Height=455,
            MinHeight=360, MinWidth=570, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        dialog.SetResourceReference(BackgroundProperty,"VrcCanvas");
        dialog.SetResourceReference(ForegroundProperty,"VrcText");
        var panel = new DockPanel { Margin=new Thickness(20) };
        var heading=new TextBlock{Text="Upcoming events and past 7 days · Local times",Margin=new Thickness(0,0,0,12),FontSize=17};
        DockPanel.SetDock(heading,Dock.Top);
        panel.Children.Add(heading);
        List<StaffVisit>? visits=null;
        var events = new ListBox { DisplayMemberPath="Label" };
        var choices = new ComboBox { DisplayMemberPath="Value", SelectedValuePath="Key", Width=325 };
        var save = new Button { Content="Save host",Margin=new Thickness(8,0,0,0) };
        var message = new TextBlock { Margin=new Thickness(0,12,0,12),TextWrapping=TextWrapping.Wrap };
        var actions = new WrapPanel();
        actions.Children.Add(choices);
        actions.Children.Add(save);
        DockPanel.SetDock(actions,Dock.Bottom);
        DockPanel.SetDock(message,Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(message);
        panel.Children.Add(events);
        dialog.Content=panel;
        bool Current() => dialog.IsVisible && vm.Main.SelectedGroup == config;
        Dictionary<string,string> staff = [];
        Dictionary<string,StaffLeave> leave = [];
        events.SelectionChanged += async (_,_) =>
        {
            save.IsEnabled=false;
            if (events.SelectedItem is not ShiftHandover.Slot slot) return;
            var available = staff.Where(x => !leave.TryGetValue(x.Key,out var away) ||
                away.End.Date < slot.Start.Date || away.Start.Date > slot.End.AddTicks(-1).Date).OrderBy(x=>x.Value)
                .Select(x => new KeyValuePair<string,string>(x.Key,$"{x.Value} · {x.Key}")).ToList();
            available.Insert(0,new("","Unassigned"));
            choices.ItemsSource=available;
            choices.SelectedValue=available.Any(x=>x.Key==slot.Host) ? slot.Host : "";
            message.Text=$"{slot.Start:g} – {slot.End:g} local · {slot.Status}\nStaff on recorded leave are excluded. Confirm availability directly. Assignments stay local.";
            message.Text += "\n" + ShiftHandover.Observation(slot,visits,DateTime.UtcNow,config.StaffHistoryFromUtc);
            save.IsEnabled=slot.Start.ToUniversalTime() > DateTime.UtcNow;
            choices.IsEnabled=save.IsEnabled;
            try
            {
                var detail = await new CalendarEvidence(vm.OpenHistory).DescribeAsync(config.GroupId,slot.Id,calendar);
                if (Current() && ReferenceEquals(events.SelectedItem,slot)) message.Text += "\n"+detail;
            }
            catch { if(Current() && ReferenceEquals(events.SelectedItem,slot)) message.Text += "\nEvent history unavailable."; }
        };
        async Task Load(Guid? selected = null)
        {
            var plan=await ShiftHandover.PlanningAsync(config,cache,calendar,store,true);
            visits=await cache.LoadAsync<List<StaffVisit>>("staff_visits_v1_"+config.GroupId);
            if (!Current()) return;
            staff=plan.Staff;
            leave=plan.Leave;
            events.ItemsSource=plan.Slots;
            var upcoming=plan.Slots.Where(s=>s.Start.ToUniversalTime()>=DateTime.UtcNow).ToList();
            events.SelectedItem=plan.Slots.FirstOrDefault(s=>s.Id==selected) ?? upcoming.FirstOrDefault() ?? plan.Slots.LastOrDefault();
            if (events.SelectedItem != null) events.ScrollIntoView(events.SelectedItem);
            if (plan.Slots.Count==0) message.Text="No upcoming events with valid local times. Add one in Calendar.";
            vm.NextEvents=upcoming.Count==0 ? "No upcoming events" : string.Join("\n",upcoming.Take(2).Select(s=>$"{s.Start:ddd HH:mm}  {s.Status} · {s.Name}"));
        }
        dialog.Loaded += async (_,_) =>
        {
            save.IsEnabled=false;
            try { await Load(); } catch { message.Text="Could not load the calendar or staff roster. Refresh Members and try again."; }
        };
        save.Click += async (_,_) =>
        {
            if (!Current() || events.SelectedItem is not ShiftHandover.Slot slot || choices.SelectedValue is not string user) return;
            panel.IsEnabled=false;
            try
            {
                var fresh=await ShiftHandover.PlanningAsync(config,cache,calendar,store,true);
                if (!Current() || !fresh.Slots.Contains(slot) || user!="" && (!fresh.Staff.ContainsKey(user) ||
                    fresh.Leave.TryGetValue(user,out var away) && away.Start.Date <= slot.End.AddTicks(-1).Date && away.End.Date >= slot.Start.Date))
                { message.Text="Schedule changed. Reopen the planner."; return; }
                var conflict=fresh.Slots.FirstOrDefault(s=>user!="" && s.Host==user && ShiftHandover.Overlaps(slot,s));
                if(conflict!=null)
                {
                    message.Text=$"Already hosting {conflict.Name} at {conflict.Start:g}. Choose another host or clear that assignment.";
                    return;
                }
                var hosts=await store.GetAsync("event-hosts",new Dictionary<Guid,string>());
                if (!Current() || slot.Start.ToUniversalTime()<=DateTime.UtcNow) return;
                if (user=="") hosts.Remove(slot.Id); else hosts[slot.Id]=user;
                await store.PutAsync("event-hosts",hosts);
                await Load(slot.Id);
                message.Text="Saved locally. No notification was sent.";
            }
            catch { message.Text="Unable to save or reload this assignment."; }
            finally { panel.IsEnabled=true; }
        };
        dialog.ShowDialog();
    }
}
