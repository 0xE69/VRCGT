using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class DiscordSettingsView : UserControl
{
    private async void Receipt_Click(object sender,System.Windows.RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: Services.DeliveryReceipt row } ||
            DataContext is not ViewModels.DiscordSettingsViewModel vm || vm.DeliveryGroup is not string group ||
            vm.DeliveryRows is not List<Services.DeliveryReceipt> rows || !rows.Contains(row)) return;
        string detail;
        try { detail=await new Services.DeliveryHistory(()=>new()).EventAsync(group,row.EventId); }
        catch { detail="Audit record unavailable."; }
        try
        {
            if (App.Services.GetService(typeof(Services.ICalendarEventService)) is Services.ICalendarEventService calendar &&
                await new Services.CalendarEvidence(()=>new()).ForAuditAsync(group,row.EventId,calendar) is string evidence)
                detail += "\n" + evidence;
        }
        catch { /* Keep the original audit detail when calendar data is unavailable. */ }
        if(IsLoaded && vm.DeliveryGroup==group && ReferenceEquals(rows,vm.DeliveryRows))
            System.Windows.MessageBox.Show(System.Windows.Window.GetWindow(this),
                $"{row.EventId} · {row.Outcome}\n{detail}", "Local audit record");
    }

    public DiscordSettingsView()
    {
        InitializeComponent();
    }
}
