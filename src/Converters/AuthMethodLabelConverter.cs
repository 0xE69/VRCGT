using System.Globalization;
using System.Windows.Data;
using VRCGroupTools.Services;

namespace VRCGroupTools.Converters;

public sealed class AuthMethodLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => TwoFactorMethods.Label(value?.ToString() ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
