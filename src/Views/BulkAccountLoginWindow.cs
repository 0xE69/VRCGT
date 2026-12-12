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
    public BulkAccountLoginWindow(IVRChatApiService api)
    {
        var vm = new BulkAccountLoginViewModel(api);
        Title = "Add Bulk Inviter account"; Width = 480; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ResizeMode = ResizeMode.NoResize;
        SetResourceReference(BackgroundProperty, "VrcCanvas"); SetResourceReference(ForegroundProperty, "VrcText");
        var panel = new StackPanel { Margin = new(24) }; Content = panel;
        panel.Children.Add(DialogLayout.Header(MaterialDesignThemes.Wpf.PackIconKind.AccountPlusOutline,
            "Add VRChat account", "Bulk Inviter uses this account alongside your main login."));
        var form = new StackPanel(); panel.Children.Add(DialogLayout.Card(form));
        var login = new StackPanel(); form.Children.Add(login);
        login.Children.Add(new TextBlock { Text = "Username" }); var username = new TextBox { Margin = new(0,4,0,10) }; login.Children.Add(username);
        login.Children.Add(new TextBlock { Text = "Password" }); var password = new PasswordBox { Margin = new(0,4,0,12) }; login.Children.Add(password);
        var signIn = new Button { Content = "Sign in" }; signIn.SetResourceReference(StyleProperty, "VrcPrimaryButton"); login.Children.Add(signIn);
        var verification = new StackPanel { Visibility = Visibility.Collapsed }; form.Children.Add(verification);
        verification.Children.Add(new TextBlock { Text = "Verification method" }); var types = new ComboBox { Margin = new(0,4,0,10) }; verification.Children.Add(types);
        verification.Children.Add(new TextBlock { Text = "Verification code" }); var code = new TextBox { Margin = new(0,4,0,12) }; verification.Children.Add(code);
        var verify = new Button { Content = "Verify account" }; verify.SetResourceReference(StyleProperty, "VrcPrimaryButton"); verification.Children.Add(verify);
        panel.Children.Add(_remember);
        var status = new TextBlock { Text = vm.Status, TextWrapping = TextWrapping.Wrap, Margin = new(0,8,0,10) }; panel.Children.Add(status);
        var cancel = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Right }; panel.Children.Add(cancel);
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
            status.Text = vm.Status; signIn.IsEnabled = verify.IsEnabled = !vm.IsBusy;
            login.Visibility = vm.NeedsTwoFactor ? Visibility.Collapsed : Visibility.Visible;
            verification.Visibility = vm.NeedsTwoFactor ? Visibility.Visible : Visibility.Collapsed;
            if (!ReferenceEquals(displayedAuthTypes, vm.AuthTypes))
            {
                displayedAuthTypes = vm.AuthTypes;
                types.ItemsSource = vm.AuthTypes.Select(type => new KeyValuePair<string,string>(type, TwoFactorMethods.Label(type))).ToArray();
            }
            if (types.SelectedValue as string != vm.SelectedAuthType) types.SelectedValue = vm.SelectedAuthType;
        };
        void SignedIn() { DialogResult = true; }
        vm.SignedIn += SignedIn;
        cancel.Click += (_, _) => Close();
        Closed += (_, _) => { password.Clear(); code.Clear(); vm.SignedIn -= SignedIn; if (DialogResult != true) vm.Cancel(); };
    }
}
