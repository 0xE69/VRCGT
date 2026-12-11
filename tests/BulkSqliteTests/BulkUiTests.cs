using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VRCGroupTools.ViewModels;
using VRCGroupTools.Views;

static class BulkUiTests
{
    public static void Run(Func<BulkInviterViewModel> create, string imagePath)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new MaterialDesignThemes.Wpf.BundledTheme { BaseTheme = MaterialDesignThemes.Wpf.BaseTheme.Dark,
                    PrimaryColor = MaterialDesignColors.PrimaryColor.DeepPurple, SecondaryColor = MaterialDesignColors.SecondaryColor.Teal });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign3.Defaults.xaml") });
                var vm = create();
                var view = new BulkInviterView { DataContext = vm, Width = 1000, Height = 760, Background = new SolidColorBrush(Color.FromRgb(18, 18, 18)) };
                var tabs = Descendants(view).OfType<TabControl>().Single(); tabs.SelectedIndex = 1;
                view.Measure(new Size(1000, 760)); view.Arrange(new Rect(0, 0, 1000, 760)); view.UpdateLayout();
                var frame = new System.Windows.Threading.DispatcherFrame();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                var buttons = Descendants(view).OfType<Button>().ToList();
                if (!buttons.Any(b => b.Command == vm.SelectDatabaseCommand) || !buttons.Any(b => b.Command == vm.StartSqliteCommand)
                    || !buttons.Any(b => b.Command == vm.StopCommand)) throw new Exception("SQLite/stop button binding missing");
                var start = buttons.Single(b => b.Command == vm.StartSqliteCommand);
                var bounds = start.TransformToAncestor(view).TransformBounds(new Rect(start.RenderSize));
                if (!start.IsEnabled || bounds.Bottom > view.Height || bounds.Width < 100) throw new Exception("Start is disabled or clipped");
                var bitmap = new RenderTargetBitmap(1000, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(imagePath)) encoder.Save(stream);
                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                view.DataContext = null;
                app.Shutdown();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error != null) throw error;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
}
