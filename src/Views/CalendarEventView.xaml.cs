using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class CalendarEventView : UserControl
{
    private void Hosts_Click(object sender,System.Windows.RoutedEventArgs args)
    {
        var main=App.Services.GetService(typeof(ViewModels.MainViewModel)) as ViewModels.MainViewModel;
        DashboardView.ShowPlanner(System.Windows.Window.GetWindow(this),main?.DashboardVM);
    }

    public CalendarEventView()
    {
        InitializeComponent();
    }
}
