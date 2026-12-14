using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class AppSettingsView : UserControl
{
    private void ReportBug_Click(object sender, System.Windows.RoutedEventArgs e) =>
        BugReportWindow.ShowFor(System.Windows.Window.GetWindow(this));

    private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    public AppSettingsView()
    {
        InitializeComponent();
    }
}
