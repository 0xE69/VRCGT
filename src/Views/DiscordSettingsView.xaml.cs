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
        if(IsLoaded && vm.DeliveryGroup==group && ReferenceEquals(rows,vm.DeliveryRows))
            System.Windows.MessageBox.Show(System.Windows.Window.GetWindow(this),
                $"{row.EventId} · {row.Outcome}\n{detail}", "Local audit record");
    }

    public DiscordSettingsView()
    {
        InitializeComponent();
    }
}
