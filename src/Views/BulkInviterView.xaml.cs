using System.Windows.Controls;

namespace VRCGroupTools.Views;

/// <summary>
/// Interaction logic for BulkInviterView.xaml
/// </summary>
public partial class BulkInviterView : UserControl
{
    public BulkInviterView()
    {
        InitializeComponent();
    }
    private async void Accounts_Expanded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.BulkInviterViewModel vm && vm.LoadAccountsCommand.CanExecute(null))
            await vm.LoadAccountsCommand.ExecuteAsync(null);
    }
}
