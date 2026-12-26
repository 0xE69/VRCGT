using System.Windows;
using System.Windows.Controls;

namespace VRCGroupTools.Views;

internal static class ActionReview
{
    internal static bool Confirm(string action, string group, string[] targets, string note)
    {
        var dialog = new Window
        {
            Owner = Application.Current.MainWindow, Title = "Review group action",
            Width = 630, Height = 480, MinWidth = 440, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "VrcSurface");
        dialog.SetResourceReference(Window.ForegroundProperty, "VrcText");
        var panel = new DockPanel { Margin = new Thickness(20) };
        dialog.Content = panel;
        var heading = new TextBlock
        {
            Text = $"{action} · {targets.Length:N0} selected\nGroup  {group}\n" +
                note,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14)
        };
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true, MinWidth = 92 };
        var confirm = new Button { Content = action, Margin = new Thickness(10, 0, 0, 0) };
        confirm.SetResourceReference(Button.StyleProperty, "VrcDangerButton");
        confirm.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        var list = new ListBox { ItemsSource = targets };
        list.SetResourceReference(ListBox.BackgroundProperty, "VrcInput");
        list.SetResourceReference(ListBox.ForegroundProperty, "VrcText");
        panel.Children.Add(list);
        return dialog.ShowDialog() == true;
    }

}
