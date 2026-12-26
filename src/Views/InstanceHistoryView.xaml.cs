using System.Windows.Controls;

namespace VRCGroupTools.Views;

public partial class InstanceHistoryView : UserControl
{
    private async void Timeline_Click(object sender,System.Windows.RoutedEventArgs e)
    {
        if(DataContext is not ViewModels.InstanceHistoryViewModel vm) return;
        try
        {
            var lines=await vm.TimelineAsync();
            if(lines==null || !IsLoaded || vm!=DataContext) return;
            var dialog=new System.Windows.Window{Owner=System.Windows.Window.GetWindow(this),Title="Room timeline · Local time",
                Width=830,Height=490,WindowStartupLocation=System.Windows.WindowStartupLocation.CenterOwner,
                Content=new ListBox{ItemsSource=lines,Padding=new System.Windows.Thickness(12)}};
            dialog.SetResourceReference(BackgroundProperty,"VrcCanvas");
            dialog.SetResourceReference(ForegroundProperty,"VrcText");
            dialog.ShowDialog();
        }
        catch(Exception){System.Windows.MessageBox.Show("Local timeline unavailable. Refresh instance history and try again.");}
    }
    public InstanceHistoryView() => InitializeComponent();
}
