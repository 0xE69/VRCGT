using System.Globalization;
using System.Windows.Data;

namespace VRCGroupTools.Converters;

public sealed class OptionalImageUrlConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is string text && !string.IsNullOrWhiteSpace(text) ? text : null;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
