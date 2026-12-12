using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VRCGroupTools.Services;

namespace VRCGroupTools.Views;

public sealed class UpdateProgressWindow : Window
{
    private readonly TextBlock _status = new() { Text = "Preparing download…", TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) };
    private readonly ProgressBar _bar = new() { Height = 6, IsIndeterminate = true, Maximum = 100 };
    private readonly Button _cancel = new() { Content = "Cancel update", Margin = new(0, 20, 0, 0), Padding = new(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Right };
    private bool _finished;
    public UpdateProgressWindow(CancellationTokenSource cancellation)
    {
        Title = "Updating VRC Group Tools"; Width = 520; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "VrcCanvas"); SetResourceReference(ForegroundProperty, "VrcText");
        var panel = new StackPanel { Margin = new(24) };
        panel.Children.Add(DialogLayout.Header(MaterialDesignThemes.Wpf.PackIconKind.DownloadOutline,
            "Updating VRCGT", "Keep VRCGT open while the update downloads."));
        _bar.SetResourceReference(ForegroundProperty, "VrcAccentFill");
        _bar.SetResourceReference(BackgroundProperty, "VrcBorder");
        _bar.SetResourceReference(StyleProperty, "VrcProgress");
        panel.Children.Add(_status);
        panel.Children.Add(_bar);
        panel.Children.Add(_cancel); Content = panel;
        void Cancel() { cancellation.Cancel(); _cancel.IsEnabled = false; _status.Text = "Cancelling update…"; }
        _cancel.Click += (_, _) => Cancel();
        Closing += (_, e) => { if (!_finished) { e.Cancel = true; Cancel(); } };
    }
    public void Report(UpdateProgress value)
    {
        if (!_cancel.IsEnabled) return;
        _bar.IsIndeterminate = value.Stage != "Downloading update" || value.TotalBytes is not > 0;
        _status.Text = value.Stage;
        if (value.Stage == "Downloading update")
        {
            _status.Text += value.TotalBytes is > 0
                ? $" — {value.Bytes / 1048576d:F1} / {value.TotalBytes.Value / 1048576d:F1} MB ({100d * value.Bytes / value.TotalBytes.Value:F0}%)"
                : $" — {value.Bytes / 1048576d:F1} MB received";
            if (!_bar.IsIndeterminate) _bar.Value = 100d * value.Bytes / value.TotalBytes!.Value;
        }
    }
    public void Finish() { _finished = true; Close(); }
}
