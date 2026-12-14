using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using VRCGroupTools.Services;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views.Discovery;

public partial class WorldExplorer : UserControl
{
    public WorldExplorer() => InitializeComponent();

    private void PreviousThemes(object sender, RoutedEventArgs e) => Strip.PageLeft();
    private void NextThemes(object sender, RoutedEventArgs e) => Strip.PageRight();

    private void OnGalleryChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (DataContext is not WorldDiscoveryViewModel model || !model.IsOpen) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible) return;
            Page.ScrollToTop();
            if (SystemParameters.ClientAreaAnimation)
            {
                var panel = model.Gallery ? Gallery : Results;
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(190))
                    { FillBehavior = FillBehavior.Stop });
            }
            if (model.Category is { } category && Themes.ItemContainerGenerator.ContainerFromItem(category) is FrameworkElement selected)
                selected.BringIntoView();
        });
    }
}

public sealed class ThemeArt : IValueConverter
{
    private static readonly Lazy<BitmapSource[]> Scenes = new(() =>
    {
        var sheet = new BitmapImage(new Uri("pack://application:,,,/VRCGroupTools;component/Resources/Discovery/Themes.png"));
        sheet.Freeze();
        return Enumerable.Range(0, 24).Select(i =>
        {
            int x = i % 4, y = i / 4;
            var tile = new CroppedBitmap(sheet, new Int32Rect(x * sheet.PixelWidth / 4 + 3, y * sheet.PixelHeight / 6 + 3,
                sheet.PixelWidth / 4 - 6, sheet.PixelHeight / 6 - 6));
            tile.Freeze();
            return (BitmapSource)tile;
        }).ToArray();
    });

    public object? Convert(object value, Type type, object parameter, CultureInfo culture) =>
        value is int index and >= 0 and < 24 ? Scenes.Value[index] : null;
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ChosenTheme : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object parameter, CultureInfo culture) =>
        values[0] is WorldCategory category && category.Equals(values[1]);
    public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
