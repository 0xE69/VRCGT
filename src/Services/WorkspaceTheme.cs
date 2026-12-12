using System.Windows;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;

namespace VRCGroupTools.Services;

public static class WorkspaceTheme
{
    public static void Apply(string themeName, string primary = "DeepPurple", string secondary = "Teal")
    {
        if (Application.Current == null) return;
        var light = themeName.Equals("Light", StringComparison.OrdinalIgnoreCase);
        string[] keys = ["Canvas", "Sidebar", "Surface", "SurfaceRaised", "Input", "Border", "Text", "Muted", "Subtle", "AccentSurface", "Success", "Warning", "Danger", "DangerSurface"];
        string[] dark = ["#10141E", "#141925", "#1B2230", "#232D3E", "#151C28", "#344157", "#F1F5FC", "#B5C1D5", "#9BAAC0", "#2C2948", "#6ED9BB", "#F5CA7A", "#FF969F", "#38232D"];
        string[] bright = ["#F2F4FA", "#E8ECF5", "#FFFFFF", "#F0F3F9", "#F8FAFD", "#C6D0E0", "#172339", "#445570", "#536580", "#EAE7FF", "#12735C", "#86600B", "#B02B42", "#FCE9ED"];
        for (var i = 0; i < keys.Length; i++) Set("Vrc" + keys[i], (light ? bright : dark)[i]);
        var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DeepPurple"] = "#6658D9", ["Indigo"] = "#4B5CC4", ["Blue"] = "#2465B7", ["Teal"] = "#187A75",
            ["Green"] = "#327947", ["Amber"] = "#886400", ["Orange"] = "#AA570F", ["DeepOrange"] = "#B74B2C",
            ["Red"] = "#B53E4B", ["Pink"] = "#B63F7C", ["Purple"] = "#8547BC", ["BlueGrey"] = "#4A657B", ["Grey"] = "#5C6570"
        };
        var primaryColor = (Color)ColorConverter.ConvertFromString(colors.GetValueOrDefault(primary, "#6658D9"));
        Set("VrcAccentFill", primaryColor.ToString());
        var accent = light ? primaryColor : Color.FromRgb((byte)((primaryColor.R + 255) / 2), (byte)((primaryColor.G + 255) / 2), (byte)((primaryColor.B + 255) / 2));
        Set("VrcAccent", accent.ToString());
        var palette = new PaletteHelper();
        var theme = palette.GetTheme();
        theme.SetBaseTheme(light ? BaseTheme.Light : BaseTheme.Dark);
        theme.SetPrimaryColor(primaryColor);
        theme.SetSecondaryColor((Color)ColorConverter.ConvertFromString(colors.GetValueOrDefault(secondary, "#187A75")));
        palette.SetTheme(theme);
    }
    private static void Set(string key, string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze(); Application.Current.Resources[key] = brush;
    }
}
