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

    private void Hosts_Click(object sender, RoutedEventArgs args)
    {
        if (DataContext is not DashboardViewModel vm || vm.Main.SelectedGroup is not { } config) return;
        var store = new PeopleRecords(vm.OpenHistory,config.GroupId);
        var calendar = App.Services.GetRequiredService<ICalendarEventService>();
        var cache = App.Services.GetRequiredService<ICacheService>();
        var dialog = new Window { Title="Staff coverage", Owner=Window.GetWindow(this), Width=790, Height=455,
            MinHeight=360, MinWidth=570, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        dialog.SetResourceReference(BackgroundProperty,"VrcCanvas");
        dialog.SetResourceReference(ForegroundProperty,"VrcText");
        var panel = new DockPanel { Margin=new Thickness(20) };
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
        events.SelectionChanged += (_,_) =>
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
            save.IsEnabled=true;
        };
        async Task Load(Guid? selected = null)
        {
            var plan=await ShiftHandover.PlanningAsync(config,cache,calendar,store);
            if (!Current()) return;
            staff=plan.Staff;
            leave=plan.Leave;
            events.ItemsSource=plan.Slots;
            events.SelectedItem=plan.Slots.FirstOrDefault(s=>s.Id==selected) ?? plan.Slots.FirstOrDefault();
            if (plan.Slots.Count==0) message.Text="No upcoming events with valid local times. Add one in Calendar.";
            vm.NextEvents=plan.Slots.Count==0 ? "No upcoming events" : string.Join("\n",plan.Slots.Take(2).Select(s=>$"{s.Start:ddd HH:mm}  {s.Status} · {s.Name}"));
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
                var fresh=await ShiftHandover.PlanningAsync(config,cache,calendar,store);
                if (!Current() || !fresh.Slots.Contains(slot) || user!="" && (!fresh.Staff.ContainsKey(user) ||
                    fresh.Leave.TryGetValue(user,out var away) && away.Start.Date <= slot.End.AddTicks(-1).Date && away.End.Date >= slot.Start.Date))
                { message.Text="Schedule changed. Reopen the planner."; return; }
                var hosts=await store.GetAsync("event-hosts",new Dictionary<Guid,string>());
                if (!Current()) return;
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
