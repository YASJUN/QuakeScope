using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace QuakeScope.Converters;

public sealed class MagnitudeBrushConverter : IValueConverter
{
    private static readonly Brush Minor = Freeze("#4CC9B8");
    private static readonly Brush Light = Freeze("#E7C84B");
    private static readonly Brush Strong = Freeze("#FF974A");
    private static readonly Brush Severe = Freeze("#F25555");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var magnitude = value is double number ? number : 0;
        return magnitude switch
        {
            >= 6 => Severe,
            >= 5 => Strong,
            >= 3.5 => Light,
            _ => Minor
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

public sealed class SourceBrushConverter : IValueConverter
{
    private static readonly Brush Cenc = Freeze("#43D1C1");
    private static readonly Brush Jma = Freeze("#58A9FF");
    private static readonly Brush Sichuan = Freeze("#C18BFF");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var source = value?.ToString() ?? string.Empty;
        if (source.Contains("JMA", StringComparison.OrdinalIgnoreCase)) return Jma;
        if (source.Contains("四川", StringComparison.OrdinalIgnoreCase)) return Sichuan;
        return Cenc;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static Brush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
