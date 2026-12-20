using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class MembersListView : UserControl
{
    private void History_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MembersListViewModel { SelectedMember: { } member } &&
            System.Windows.Window.GetWindow(this) is MainWindow shell) shell.ShowOperations(0, member.UserId);
    }

    public MembersListView()
    {
        InitializeComponent();
    }
}
