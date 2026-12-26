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

    // WPF can clear a selector while detaching its ItemsSource. Only commit a
    // valid, editable selection. A real change still invalidates the old run.
    private async void PreviewSqlite_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.BulkInviterViewModel vm) await vm.PreviewSqliteAsync();
    }

    private async void Preview_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.BulkInviterViewModel vm) await vm.PreviewListAsync();
    }

    private void SourceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: not null, DataContext: ViewModels.BulkInviterViewModel { CanEditSource: true } } box)
            box.GetBindingExpression(ComboBox.SelectedItemProperty)?.UpdateSource();
    }
    private async void Accounts_Expanded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.BulkInviterViewModel vm && vm.LoadAccountsCommand.CanExecute(null))
            await vm.LoadAccountsCommand.ExecuteAsync(null);
    }
}
