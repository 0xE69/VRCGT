using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VRCGroupTools.Services;
using VRCGroupTools.Views;

static class ProgressWindowTests
{
    public static Task Run()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VRCGroupTools;component/Themes/ApplicationResources.xaml") });
                using var cancellation = new CancellationTokenSource();
                var window = new UpdateProgressWindow(cancellation);
                window.Report(new("Downloading update", 40 * 1048576L, 70 * 1048576L));
                var panel = (StackPanel)window.Content;
                panel.Measure(new Size(472, 240)); panel.Arrange(new Rect(0, 0, 472, 240)); panel.UpdateLayout();
                var status = panel.Children.OfType<TextBlock>().Last();
                var bar = panel.Children.OfType<ProgressBar>().Single();
                if (!status.Text.Contains("57%") || bar.IsIndeterminate || Math.Abs(bar.Value - 4000d/70) > 0.01) throw new Exception("Visible progress missing");
                var imagePath = Environment.GetEnvironmentVariable("VRCGT_UPDATE_PREVIEW");
                if (!string.IsNullOrEmpty(imagePath))
                {
                    var image = new RenderTargetBitmap(472, 240, 96, 96, PixelFormats.Pbgra32); image.Render(panel);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                    using var file = File.Create(imagePath); encoder.Save(file);
                }
                window.Report(new("Verifying and extracting update"));
                if (!bar.IsIndeterminate || !status.Text.Contains("Verifying")) throw new Exception("Verification status missing");
                panel.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!cancellation.IsCancellationRequested || !status.Text.Contains("Cancelling")) throw new Exception("Cancel button did not cancel");
                window.Finish(); app.Shutdown();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error != null) throw error;
        return Task.CompletedTask;
    }
}
