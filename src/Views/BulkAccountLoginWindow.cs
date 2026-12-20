using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views;

public sealed class BulkAccountLoginWindow : Window
{
    public bool RememberSession => _remember.IsChecked == true;
    private readonly CheckBox _remember = new() { Content = "Remember this account on this Windows login", IsChecked = true, Margin = new(0, 14, 0, 10) };
    internal static (bool Accepted, bool Remember) Prompt(IVRChatApiService api, BulkInviteAccount? target, Func<Task<LoginResult>>? resume)
    {
        var dialog = new BulkAccountLoginWindow(api, target, resume);
        var visible = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
        var owner = visible.FirstOrDefault(w => w.IsActive) ?? visible.FirstOrDefault(w => w is MainWindow);
        if (owner != null) dialog.Owner = owner;
        dialog.MaxHeight = SystemParameters.WorkArea.Height;
        return (dialog.ShowDialog() == true, dialog.RememberSession);
    }

    public BulkAccountLoginWindow(IVRChatApiService api, BulkInviteAccount? target = null, Func<Task<LoginResult>>? resume = null)
    {
        var vm = new BulkAccountLoginViewModel(api);
        Title = target == null ? "Add Bulk Inviter account" : "Sign in again";
        Width = 480; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ResizeMode = ResizeMode.NoResize;
        SetResourceReference(BackgroundProperty, "VrcCanvas"); SetResourceReference(ForegroundProperty, "VrcText");
        var panel = new StackPanel { Margin = new(24) };
        panel.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "VrcText");
        Content = panel;
        if (target == null)
        {
            panel.Children.Add(DialogLayout.Header(MaterialDesignThemes.Wpf.PackIconKind.AccountPlusOutline,
                "Add VRChat account", "Bulk Inviter uses this account alongside your main login."));
        }
        else
        {
            panel.Children.Add(DialogLayout.Header(MaterialDesignThemes.Wpf.PackIconKind.AccountOutline,
                "Sign in again", "Use the VRChat login for the account shown below."));
            var name = new TextBlock { Text = target.DisplayName, FontWeight = FontWeights.SemiBold, FontSize = 15,
                TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = target.DisplayName };
            var id = new TextBlock { Text = target.AccountId, FontFamily = new FontFamily("Consolas"),
                FontSize = 12, Margin = new(0, 3, 0, 14) };
            id.SetResourceReference(TextBlock.ForegroundProperty, "VrcMuted");
            panel.Children.Add(name);
            panel.Children.Add(id);
            vm.Status = "Your account selection and sign-in preferences will stay the same.";
        }
        var form = new StackPanel(); panel.Children.Add(DialogLayout.Card(form));
        var login = new StackPanel(); form.Children.Add(login);
        login.Children.Add(new TextBlock { Text = "Username" }); var username = new TextBox { Margin = new(0,4,0,10) }; login.Children.Add(username);
        login.Children.Add(new TextBlock { Text = "Password" }); var password = new PasswordBox { Margin = new(0,4,0,12) }; login.Children.Add(password);
        var signIn = new Button { Content = "Sign in" }; signIn.SetResourceReference(StyleProperty, "VrcPrimaryButton"); login.Children.Add(signIn);
        var verification = new StackPanel { Visibility = Visibility.Collapsed }; form.Children.Add(verification);
        verification.Children.Add(new TextBlock { Text = "Verification method" }); var types = new ComboBox { Margin = new(0,4,0,10) }; verification.Children.Add(types);
        verification.Children.Add(new TextBlock { Text = "Verification code" }); var code = new TextBox { Margin = new(0,4,0,12) }; verification.Children.Add(code);
        var verify = new Button { Content = "Verify account" }; verify.SetResourceReference(StyleProperty, "VrcPrimaryButton"); verification.Children.Add(verify);
        var manual = new Button { Content = "Use username and password instead", Margin = new(0, 8, 0, 0) };
        verification.Children.Add(manual);
        manual.Click += (_, _) => { code.Clear(); vm.UsePassword(); username.Focus(); };
        if (target == null) panel.Children.Add(_remember);
        var status = new TextBlock { Text = vm.Status, TextWrapping = TextWrapping.Wrap, Margin = new(0, 12, 0, 12) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "VrcMuted");
        panel.Children.Add(status);
        var cancel = new Button { Content = "Cancel", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right }; panel.Children.Add(cancel);
        signIn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(username.Text) || string.IsNullOrEmpty(password.Password)) { status.Text = "Enter a username and password."; return; }
            var task = vm.LoginAsync(username.Text, password.Password); password.Clear(); await task;
        };
        verify.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(code.Text)) { status.Text = "Enter the verification code."; return; }
            var task = vm.VerifyAsync(code.Text.Trim()); code.Clear(); await task;
        };
        types.DisplayMemberPath = "Value"; types.SelectedValuePath = "Key";
        List<string>? displayedAuthTypes = null;
        types.SelectionChanged += (_, _) => { if (types.SelectedValue is string type) vm.SelectedAuthType = type; };
        vm.PropertyChanged += (_, _) =>
        {
            status.Text = vm.Status; signIn.IsEnabled = verify.IsEnabled = manual.IsEnabled = types.IsEnabled = !vm.IsBusy;
            login.Visibility = vm.NeedsTwoFactor ? Visibility.Collapsed : Visibility.Visible;
            verification.Visibility = vm.NeedsTwoFactor ? Visibility.Visible : Visibility.Collapsed;
            if (!ReferenceEquals(displayedAuthTypes, vm.AuthTypes))
            {
                displayedAuthTypes = vm.AuthTypes;
                types.ItemsSource = vm.AuthTypes.Select(type => new KeyValuePair<string,string>(type, TwoFactorMethods.Label(type))).ToArray();
            }
            if (types.SelectedValue as string != vm.SelectedAuthType) types.SelectedValue = vm.SelectedAuthType;
        };
        if (resume != null)
        {
            form.Visibility = Visibility.Collapsed;
            status.Text = "Checking saved sign-in…";
            Loaded += CheckSavedLogin;
            async void CheckSavedLogin(object sender, RoutedEventArgs args)
            {
                Loaded -= CheckSavedLogin;
                await vm.ResumeAsync(resume);
                if (DialogResult != null) return;
                form.Visibility = Visibility.Visible;
                if (vm.NeedsTwoFactor) code.Focus(); else username.Focus();
            }
        }
        void SignedIn() { DialogResult = true; }
        vm.SignedIn += SignedIn;
        cancel.Click += (_, _) => Close();
        Closed += (_, _) => { password.Clear(); code.Clear(); vm.SignedIn -= SignedIn; if (DialogResult != true) vm.Cancel(); };
    }
}
