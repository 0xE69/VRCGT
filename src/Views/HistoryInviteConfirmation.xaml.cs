using System.Windows;

namespace VRCGroupTools.Views;

public partial class HistoryInviteConfirmation : Window
{
    public HistoryInviteConfirmation() => InitializeComponent();

    public static bool Ask(string title, string message, string acceptLabel)
    {
        var dialog = new HistoryInviteConfirmation { Title = title };
        // LoginWindow can be the original WPF main window even after it closes.
        // Own this modal from the visible app so it cannot fall behind a disabled window.
        var windows = Application.Current?.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
        var owner = windows?.FirstOrDefault(w => w.IsActive) ?? windows?.FirstOrDefault(w => w is MainWindow);
        if (owner != null) dialog.Owner = owner;
        else dialog.ShowInTaskbar = true;
        dialog.MaxHeight = SystemParameters.WorkArea.Height;
        dialog.MaxWidth = SystemParameters.WorkArea.Width;
        dialog.ReviewText.Text = message;
        dialog.ConfirmButton.Content = acceptLabel;
        return dialog.ShowDialog() == true;
    }

    private void Confirm_Click(object sender, RoutedEventArgs args) => DialogResult = true;
}
