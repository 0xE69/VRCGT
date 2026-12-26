using System.Windows;

namespace VRCGroupTools.Views;

public partial class UpdatePromptWindow : Window
{
    public string CurrentVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public bool ShouldUpdate { get; private set; } = false;

    public UpdatePromptWindow()
    {
        InitializeComponent();
        DataContext = this;
    }

    private async void Review_Click(object sender,RoutedEventArgs e)
    {
        IsEnabled = false;
        ReviewText.Text = "Verifying the active database and latest recovery copy…";
        try { ReviewText.Text = await Task.Run(VRCGroupTools.Services.RecoveryService.Current.UpgradeReview); }
        catch { ReviewText.Text = "Could not verify readiness. Check the database and backup in Operations → Recovery."; }
        finally { IsEnabled = true; }
    }

    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        ShouldUpdate = true;
        DialogResult = true;
        Close();
    }

    private void LaterButton_Click(object sender, RoutedEventArgs e)
    {
        ShouldUpdate = false;
        DialogResult = false;
        Close();
    }
}
