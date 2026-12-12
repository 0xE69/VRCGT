using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace VRCGroupTools.Views;

internal static class DialogLayout
{
    public static Border Card(UIElement content)
    {
        var card = new Border { Child = content };
        card.SetResourceReference(FrameworkElement.StyleProperty, "VrcCompactCard");
        return card;
    }

    public static DockPanel Header(PackIconKind kind, string title, string summary)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var glyph = new PackIcon { Kind = kind };
        glyph.SetResourceReference(FrameworkElement.StyleProperty, "VrcHeaderGlyph");
        var icon = new Border { Child = glyph };
        icon.SetResourceReference(FrameworkElement.StyleProperty, "VrcHeaderIcon");
        header.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var heading = new TextBlock { Text = title, FontSize = 22 };
        heading.SetResourceReference(FrameworkElement.StyleProperty, "VrcPageTitle");
        labels.Children.Add(heading);
        var description = new TextBlock { Text = summary };
        description.SetResourceReference(FrameworkElement.StyleProperty, "VrcDescription");
        labels.Children.Add(description);
        header.Children.Add(labels);
        return header;
    }
}
