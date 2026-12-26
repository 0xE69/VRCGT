using System.Windows.Controls;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using VRCGroupTools.Services;

namespace VRCGroupTools.Views;

public partial class ActivityCentreView : UserControl
{
    public ActivityCentreView() => InitializeComponent();

    private void Pending_Click(object sender, RoutedEventArgs e) => ShowPending(this);

    internal static void ShowPending(FrameworkElement source)
    {
        var api = App.Services.GetRequiredService<IVRChatApiService>();
        if (Window.GetWindow(source) is not MainWindow owner || api.CurrentGroupId is not string group) return;
        var session = api.InvitationSession;
        var store = new PendingActions(() => new(), group);
        var dialog = new Window { Owner = owner, Title = "Pending actions", Width = 860, Height = 475,
            MinWidth = 600, MinHeight = 370, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        dialog.SetResourceReference(BackgroundProperty, "VrcCanvas");
        dialog.SetResourceReference(ForegroundProperty, "VrcText");
        bool Current() => dialog.IsVisible && api.CurrentGroupId == group && api.InvitationSession == session && api.IsLoggedIn;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,12) };
        var buttons = new WrapPanel();
        var table = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
        foreach (var field in new[] { "When","Action","User","Role","Incident" })
            table.Columns.Add(new DataGridTextColumn { Header = field, Binding = new System.Windows.Data.Binding(field) });
        void DockAt(UIElement element,Dock dock) { DockPanel.SetDock(element,dock); panel.Children.Add(element); }
        DockAt(new TextBlock { Text = "Pending actions",FontSize = 21,FontWeight = FontWeights.SemiBold,Margin = new Thickness(0,0,0,14) },Dock.Top);
        DockAt(buttons,Dock.Bottom);
        var note = new TextBox { MaxLength=500, ToolTip="Record what you checked in VRChat. This cannot confirm an outcome.", Margin=new Thickness(0,4,0,6) };
        DockAt(note,Dock.Bottom);
        DockAt(new ScrollViewer {Content=info,MaxHeight=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Dock.Bottom);
        panel.Children.Add(table);
        dialog.Content = panel;
        bool archive = false;
        PendingItem? verified = null;
        async Task Run(Func<Task> work)
        {
            if (!Current()) { dialog.Close(); return; }
            panel.IsEnabled = false;
            try { await work(); }
            catch { info.Text = "Could not complete the check. Reload the list."; }
            finally { panel.IsEnabled = true; if (dialog.IsVisible && !Current()) dialog.Close(); }
        }
        async Task Load()
        {
            verified = null;
            dialog.Title = archive ? "Reviewed actions" : "Pending actions";
            var rows = await store.ReadAsync(archive);
            table.ItemsSource = rows;
            info.Text = archive ? $"{rows.Count} reviewed reminders · Reopen restores the reminder only." : rows.Count == 0 ? "No pending actions in this group." : "Select an action. Verify reads VRChat without sending another change.";
        }
        void ButtonFor(string text, Func<Task> action)
        {
            var button = new Button { Content = text, Margin = new Thickness(0,4,8,0) };
            button.Click += async (_,_) => await Run(action);
            buttons.Children.Add(button);
        }
        ButtonFor("Pending",async ()=>{archive=false;await Load();});
        ButtonFor("Join history",async ()=>
        {
            var rows = await new JoinDecisionJournal(()=>new()).HistoryAsync(group);
            if (!Current()) return;
            var list = new DataGrid { IsReadOnly=true,AutoGenerateColumns=false,ItemsSource=rows,Margin=new Thickness(14) };
            foreach (var field in new[]{"When","Action","State","User","Actor"})
                list.Columns.Add(new DataGridTextColumn { Header=field,Binding=new System.Windows.Data.Binding(field) });
            var history = new Window {Owner=dialog,Title="Join history · Latest 200 attempts",Content=list,
                Width=960,Height=470,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            history.SetResourceReference(BackgroundProperty,"VrcCanvas");
            history.SetResourceReference(ForegroundProperty,"VrcText");
            history.ShowDialog();
        });
        ButtonFor("Reviewed",async ()=>{archive=true;await Load();});
        ButtonFor("Reopen",async ()=>
        {
            if(!archive || table.SelectedItem is not PendingItem item) {info.Text="Select a reviewed reminder.";return;}
            if(await store.ReopenAsync(item)) { archive=false; await Load(); info.Text="Reminder reopened locally. No action sent."; }
        });
        ButtonFor("Verify", async () =>
        {
            if (table.SelectedItem is not PendingItem row) return;
            if(archive) { info.Text="Reopen this reminder before checking it."; return; }
            verified=null;
            info.Text = await store.VerifyAsync(row,api,Current);
            verified = store.Verified(row) ? row : null;
        });
        ButtonFor("Member history", () =>
        {
            if (table.SelectedItem is PendingItem row) { dialog.Close(); owner.ShowOperations(0,row.User); }
            return Task.CompletedTask;
        });
        ButtonFor("Review with note", async () =>
        {
            if (archive || table.SelectedItem is not PendingItem row || string.IsNullOrWhiteSpace(note.Text))
            { info.Text="Select a pending request and enter your review note below."; return; }
            if (MessageBox.Show(dialog, "Archive this reminder as unconfirmed? No action will be sent.", "Manual review",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes || !Current()) return;
            if (await store.ReviewAsync(row, api.CurrentUserId ?? "", note.Text)) await Load();
            else info.Text="This entry requires verification or has changed. Reload and check again.";
        });
        ButtonFor("Mark reviewed", async () =>
        {
            if (table.SelectedItem is not PendingItem row || verified != row) { info.Text = "Verify the selected entry first."; return; }
            if (row.Key.StartsWith("pending.role.")) { info.Text = "Use Members → Verify roles to reconcile this member."; return; }
            if (MessageBox.Show(dialog, $"Archive this local reminder?\n{row.Details}\nNo permissions or retry protections will change.",
                "Review action", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes && Current())
            {
                await store.AcknowledgeAsync(row);
                await Load();
            }
        });
        table.SelectionChanged += (_,_) => { note.Clear(); verified = null; info.Text = table.SelectedItem is PendingItem row ? row.Details + "\n" + row.LastCheck : ""; };
        dialog.Loaded += async (_,_) => await Run(Load);
        dialog.ShowDialog();
    }
}
