using System.Globalization;
using System.Windows.Data;

namespace VRCGroupTools.Converters;

/// <summary>Keep dense workspaces finite for virtualization, but scrollable in a smaller window.</summary>
public sealed class ViewportSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var minimum = double.Parse(parameter?.ToString() ?? "680", CultureInfo.InvariantCulture);
        return value is double size && double.IsFinite(size) ? Math.Max(minimum, size) : minimum;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
