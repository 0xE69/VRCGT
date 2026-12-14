using System.Windows;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public partial class UserProfileWindow : Window
{
    private void CloseProfile(object sender, RoutedEventArgs e) => Close();

    public UserProfileWindow(UserProfileViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        MaxHeight = Math.Min(610, SystemParameters.WorkArea.Height - 24);
        if (Application.Current?.MainWindow is Window owner && owner != this && owner.IsVisible)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }
}
