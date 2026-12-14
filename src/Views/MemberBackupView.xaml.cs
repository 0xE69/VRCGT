using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class MemberBackupView : UserControl
{
    public MemberBackupView()
    {
        InitializeComponent();
        Loaded += MemberBackupView_Loaded;
    }

    private async void MemberBackupView_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MemberBackupViewModel vm)
        {
            await vm.InitializeAsync();
        }
    }
}
