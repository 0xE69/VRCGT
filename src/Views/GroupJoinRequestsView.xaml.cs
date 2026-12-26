using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class GroupJoinRequestsView : UserControl
{
    private void History_Click(object sender,System.Windows.RoutedEventArgs args) => ActivityCentreView.ShowPending(this);

    public GroupJoinRequestsView()
    {
        InitializeComponent();
    }
}
