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
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VRCGroupTools;component/Themes/ApplicationResources.xaml") });
                var vm = create();
                vm.SourceTabIndex = 1;
                vm.DatabasePath = @"C:\Invites\members.sqlite";
                var view = new BulkInviterView { DataContext = vm, Width = 1000, Height = 760, Background = new SolidColorBrush(Color.FromRgb(18, 18, 18)) };
                var tabs = Descendants(view).OfType<TabControl>().Single();
                Descendants(view).OfType<Expander>().Single().IsExpanded = true;
                for (var i = 1; i <= 50; i++)
                {
                    var api = System.Reflection.DispatchProxy.Create<VRCGroupTools.Services.IVRChatApiService, FakeApi>();
                    var fake = (FakeApi)(object)api; fake.Actor = $"usr_55555555-5555-5555-5555-{i:000000000000}"; fake.DisplayName = i switch { 1 => "Skylar", 2 => "Juniper", 3 => "Rin", _ => $"Invite account {i}" };
                    vm.AddAuthenticatedAccountAsync(api, false).GetAwaiter().GetResult();
                }
                var expired = vm.Accounts[1];
                expired.Api.Logout();
                expired.IsSelected = false;
                expired.Status = "Sign-in required";
                vm.AccountStatus = "Choose Sign in again beside any account that needs verification.";
                view.Measure(new Size(1000, 760)); view.Arrange(new Rect(0, 0, 1000, 760)); view.UpdateLayout();
                if (tabs.SelectedIndex != 1) throw new Exception("SQLite source tab was not restored.");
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
                var signIn = VisualChildren(view).OfType<Button>().Single(b =>
                    b.Command == vm.SignInAgainCommand && b.CommandParameter == expired);
                var checkBox = VisualChildren(view).OfType<CheckBox>().Single(c => c.DataContext == expired);
                if (!signIn.IsEnabled || signIn.ActualWidth < 80 || checkBox.IsEnabled)
                    throw new Exception($"Sign-in enabled {signIn.IsEnabled}, width {signIn.ActualWidth}, Use enabled {checkBox.IsEnabled}");
                if (VisualChildren(view).OfType<Button>().Any(b => b.Command == vm.SignInAgainCommand &&
                    b.CommandParameter == vm.Accounts[0] && (b.IsEnabled || b.Parent is not StackPanel { Visibility: Visibility.Collapsed })))
                    throw new Exception("Main account must not offer additional-account sign-in");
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

                var renew = new BulkAccountLoginWindow(accountApi, expired);
                var renewalPanel = (FrameworkElement)renew.Content;
                if (!Descendants(renewalPanel).OfType<TextBlock>().Any(t => t.Text == expired.AccountId) ||
                    !Descendants(renewalPanel).OfType<TextBlock>().Any(t => t.Text == expired.DisplayName) ||
                    Descendants(renewalPanel).OfType<CheckBox>().Any())
                    throw new Exception("Sign-in prompt must identify the selected account and keep its remember preference");
                renew.Content = null;
                var surface = new Border { Background = (Brush)app.FindResource("VrcCanvas"), Child = renewalPanel };
                void RenderPrompt(string file)
                {
                    surface.Measure(new Size(480, double.PositiveInfinity));
                    var height = (int)Math.Ceiling(surface.DesiredSize.Height);
                    surface.Arrange(new Rect(0, 0, 480, height));
                    surface.UpdateLayout();
                    if (Descendants(renewalPanel).OfType<TextBlock>().Any(t =>
                        t.Foreground is SolidColorBrush brush && brush.Color == Colors.Black && t.ActualHeight > 0))
                        throw new Exception("Sign-in labels must be readable on the dark background");
                    var image = new RenderTargetBitmap(720, height * 3 / 2, 144, 144, PixelFormats.Pbgra32);
                    image.Render(surface);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var stream = File.Create(Path.Combine(Path.GetDirectoryName(imagePath)!, file));
                    png.Save(stream);
                }
                RenderPrompt("bulk-sign-in-again.png");
                Descendants(renewalPanel).OfType<TextBox>().First().Text = "fixture-user";
                Descendants(renewalPanel).OfType<PasswordBox>().Single().Password = "fixture-password";
                Descendants(renewalPanel).OfType<Button>().Single(b => (string?)b.Content == "Sign in")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if ((string?)Descendants(renewalPanel).OfType<ComboBox>().Single().SelectedValue != "emailotp" ||
                    Descendants(renewalPanel).OfType<PasswordBox>().Single().Password.Length != 0)
                    throw new Exception("Sign in again did not clear the password or display email verification");
                RenderPrompt("bulk-verify-again.png");
                renew.Close();

                var checks = 0;
                var remembered = new BulkAccountLoginWindow(accountApi, expired, () =>
                {
                    checks++;
                    return Task.FromResult(new VRCGroupTools.Services.LoginResult { Requires2FA = true, TwoFactorTypes = ["emailOtp"] });
                });
                remembered.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                remembered.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                var fields = Descendants((FrameworkElement)remembered.Content).OfType<FrameworkElement>().ToList();
                var passwordPanel = (StackPanel)fields.OfType<PasswordBox>().Single().Parent;
                var methods = fields.OfType<ComboBox>().Single();
                if (checks != 1 || passwordPanel.Visibility != Visibility.Collapsed ||
                    (string?)methods.SelectedValue != "emailotp" || ((StackPanel)methods.Parent).Visibility != Visibility.Visible)
                    throw new Exception($"Remembered account did not show only verification: {checks}, {passwordPanel.Visibility}, {methods.SelectedValue}, {((StackPanel)methods.Parent).Visibility}");
                fields.OfType<Button>().Single(b => (string?)b.Content == "Use username and password instead")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (passwordPanel.Visibility != Visibility.Visible || ((StackPanel)methods.Parent).Visibility != Visibility.Collapsed)
                    throw new Exception("Password fallback did not reset verification");
                remembered.Close();
                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                view.DataContext = null;
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                Application.Current?.Shutdown();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (error != null) throw error;
    }
    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in VisualChildren(child)) yield return nested;
        }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
}
