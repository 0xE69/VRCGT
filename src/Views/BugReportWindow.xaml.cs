using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VRCGroupTools.Services;

namespace VRCGroupTools.Views;

public partial class BugReportWindow : Window
{
    private const string Filter = "Encrypted VRCGT report (*.vrcgt-report)|*.vrcgt-report";
    private readonly CancellationTokenSource _lifetime = new();
    private readonly bool _owner;
    private string? _reviewed;

    public BugReportWindow()
    {
        InitializeComponent();
        _owner = BugReportFile.CanOpen;
        OpenButton.Visibility = _owner ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => { _lifetime.Cancel(); _lifetime.Dispose(); _reviewed = null; };
    }

    public static void ShowFor(Window? owner)
    {
        var window = new BugReportWindow { Owner = owner };
        window.ShowDialog();
    }

    private async void Health_Click(object sender, RoutedEventArgs e)
    {
        var token = _lifetime.Token;
        Editor.IsEnabled = ReviewButton.IsEnabled = OpenButton.IsEnabled = false;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRCGroupTools");
            var report = await Task.Run(() => BugReportDiagnostics.Collect("Local health check", null, true, folder, token), token);
            if (token.IsCancellationRequested) return;
            ShowDocument(report, true);
            Heading.Text = "Local health report";
            Intro.Text = "Review diagnostic summaries. Account settings and raw log messages are excluded.";
            Status.Text = "Local preview only. Nothing sent or saved.";
        }
        catch { if (!token.IsCancellationRequested) Status.Text = "Local health check unavailable."; }
        finally { Editor.IsEnabled = ReviewButton.IsEnabled = OpenButton.IsEnabled = true; }
    }

    private async void Review_Click(object sender, RoutedEventArgs e)
    {
        var description = Description.Text;
        if (string.IsNullOrWhiteSpace(description))
        {
            Status.Text = "Describe what went wrong first.";
            Description.Focus();
            return;
        }
        var token = _lifetime.Token;
        Editor.IsEnabled = ReviewButton.IsEnabled = OpenButton.IsEnabled = false;
        Status.Text = "Preparing a local preview…";
        string? report = null;
        try
        {
            var config = IncludeSettings.IsChecked == true
                ? BugReportDiagnostics.Configuration(App.Services.GetRequiredService<ISettingsService>()) : null;
            var logs = IncludeLogs.IsChecked == true;
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRCGroupTools");
            report = await Task.Run(() => BugReportDiagnostics.Collect(description, config, logs, root, token), token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception) { /* Avoid logging sensitive configuration or user text. */ }

        if (token.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token.IsCancellationRequested) return;
            Editor.IsEnabled = ReviewButton.IsEnabled = OpenButton.IsEnabled = true;
            if (report != null) ShowDocument(report, false);
            else Status.Text = "Could not prepare the report. Try again with fewer diagnostics selected.";
        }));
    }

    private void ShowDocument(string report, bool incoming)
    {
        Heading.Text = incoming ? "Received bug report" : "Review private report";
        Intro.Text = incoming ? "Decrypted locally. Treat the contents as unverified text." :
            "Check the exact contents below. Use Edit report to remove details.";
        Editor.Visibility = ReviewButton.Visibility = OpenButton.Visibility = Visibility.Collapsed;
        Review.Visibility = EditButton.Visibility = Visibility.Visible;
        Consent.Visibility = SaveButton.Visibility = incoming ? Visibility.Collapsed : Visibility.Visible;
        Consent.IsChecked = false;
        EditButton.Content = incoming ? "Back" : "Edit report";
        Preview.Text = report;
        Preview.ScrollToHome();
        _reviewed = incoming ? null : report;
        Status.Text = incoming ? "No attachments or links are opened." :
            "Only the owner key can open the saved file. Send it privately to Pɪxᴇʟ.";
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        Heading.Text = "Report a bug";
        Intro.Text = "Create a private file for Pɪxᴇʟ. Nothing is uploaded or posted.";
        Review.Visibility = EditButton.Visibility = SaveButton.Visibility = Visibility.Collapsed;
        Editor.Visibility = ReviewButton.Visibility = Visibility.Visible;
        OpenButton.Visibility = _owner ? Visibility.Visible : Visibility.Collapsed;
        _reviewed = null;
        Preview.Clear();
        Consent.IsChecked = false;
        Status.Text = "";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Consent.IsChecked != true || _reviewed == null) return;
        var save = new SaveFileDialog
        {
            Filter = Filter, Title = "Save a new encrypted report", DefaultExt = ".vrcgt-report",
            FileName = $"VRCGT-{DateTime.Now:yyyyMMdd-HHmmss}.vrcgt-report", OverwritePrompt = false
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            BugReportFile.Save(save.FileName, _reviewed);
            Status.Text = $"Saved {Path.GetFileName(save.FileName)}. Send this file privately to Pɪxᴇʟ. Nothing was sent automatically.";
        }
        catch (IOException) { Status.Text = "Choose a writable folder and a new file name. Existing reports are preserved."; }
        catch (Exception) { Status.Text = "Could not save an encrypted report. No unencrypted file was written."; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!_owner) return;
        var open = new OpenFileDialog { Filter = Filter, Title = "Open private VRCGT report" };
        if (open.ShowDialog(this) != true) return;
        try { ShowDocument(BugReportFile.Read(open.FileName), true); }
        catch (Exception) { Status.Text = "Could not verify this report. It may be damaged or encrypted to another key."; }
    }
}
