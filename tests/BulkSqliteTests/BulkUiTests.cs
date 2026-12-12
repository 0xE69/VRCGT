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
                Descendants(view).OfType<Expander>().Single().IsExpanded = true;
                for (var i = 1; i <= 50; i++)
                {
                    var api = System.Reflection.DispatchProxy.Create<VRCGroupTools.Services.IVRChatApiService, FakeApi>();
                    var fake = (FakeApi)(object)api; fake.Actor = $"usr_55555555-5555-5555-5555-{i:000000000000}"; fake.DisplayName = $"Invite account {i}";
                    vm.AddAuthenticatedAccountAsync(api, false).GetAwaiter().GetResult();
                }
                view.Measure(new Size(1000, 760)); view.Arrange(new Rect(0, 0, 1000, 760)); view.UpdateLayout();
                var frame = new System.Windows.Threading.DispatcherFrame();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                var buttons = Descendants(view).OfType<Button>().ToList();
                if (!buttons.Any(b => b.Command == vm.SelectDatabaseCommand) || !buttons.Any(b => b.Command == vm.StartSqliteCommand)
                    || !buttons.Any(b => b.Command == vm.StopCommand) || !buttons.Any(b => b.Command == vm.AddAccountCommand)
                    || !buttons.Any(b => b.Command == vm.SelectReadyAccountsCommand)) throw new Exception("SQLite/account/stop button binding missing");
                var start = buttons.Single(b => b.Command == vm.StartSqliteCommand);
                var bounds = start.TransformToAncestor(view).TransformBounds(new Rect(start.RenderSize));
                if (!start.IsEnabled || bounds.Bottom > view.Height || bounds.Width < 100) throw new Exception("Start is disabled or clipped");
                var bitmap = new RenderTargetBitmap(1000, 760, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(imagePath)) encoder.Save(stream);
                var accountApi = System.Reflection.DispatchProxy.Create<VRCGroupTools.Services.IVRChatApiService, FakeApi>();
                var login = new BulkAccountLoginWindow(accountApi);
                var panel = (FrameworkElement)login.Content; panel.Measure(new Size(462, double.PositiveInfinity));
                var panelHeight = panel.DesiredSize.Height;
                panel.Arrange(new Rect(0,0,462,panelHeight)); panel.UpdateLayout();
                var loginImage = new RenderTargetBitmap(462,(int)Math.Ceiling(panelHeight),96,96,PixelFormats.Pbgra32); loginImage.Render(panel);
                var loginEncoder = new PngBitmapEncoder(); loginEncoder.Frames.Add(BitmapFrame.Create(loginImage));
                using (var stream = File.Create(Path.Combine(Path.GetDirectoryName(imagePath)!,"bulk-account-login-preview.png"))) loginEncoder.Save(stream);
                ((FakeApi)(object)accountApi).Login = (_,_) => Task.FromResult(new VRCGroupTools.Services.LoginResult { Requires2FA = true, TwoFactorTypes = new() { "emailOtp" } });
                Descendants(panel).OfType<TextBox>().First().Text = "fixture-user";
                Descendants(panel).OfType<PasswordBox>().Single().Password = "fixture-password";
                Descendants(panel).OfType<Button>().Single(b => (string?)b.Content == "Sign in").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var emailMethods = Descendants(panel).OfType<ComboBox>().Single();
                if ((string?)emailMethods.SelectedValue != "emailotp" || !Descendants(panel).OfType<TextBlock>().Any(t => t.Text.Contains("emailed")))
                    throw new Exception("Email verification controls did not select and explain email 2FA");
                panel.Measure(new Size(462,double.PositiveInfinity)); panelHeight = panel.DesiredSize.Height;
                panel.Arrange(new Rect(0,0,462,panelHeight)); panel.UpdateLayout();
                var emailImage = new RenderTargetBitmap(462,(int)Math.Ceiling(panelHeight),96,96,PixelFormats.Pbgra32); emailImage.Render(panel);
                var emailEncoder = new PngBitmapEncoder(); emailEncoder.Frames.Add(BitmapFrame.Create(emailImage));
                using (var stream = File.Create(Path.Combine(Path.GetDirectoryName(imagePath)!,"bulk-email-2fa-preview.png"))) emailEncoder.Save(stream);
                login.Close();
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
