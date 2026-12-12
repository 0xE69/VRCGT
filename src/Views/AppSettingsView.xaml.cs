using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class AppSettingsView : UserControl
{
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
