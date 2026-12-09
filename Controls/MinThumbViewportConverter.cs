using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace NetFix.Controls;

public sealed class MinThumbViewportConverter : IMultiValueConverter
{
    private const double DefaultMinThumbLength = 28;

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 4
            || values[0] is not double viewport
            || values[1] is not double minimum
            || values[2] is not double maximum
            || values[3] is not double trackLength)
            return DependencyProperty.UnsetValue;

        double minThumb = parameter is string text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            ? parsed
            : DefaultMinThumbLength;
        double range = maximum - minimum;
        if (double.IsNaN(viewport) || range <= 0 || trackLength <= minThumb * 2) return viewport;

        double viewportForMinThumb = minThumb * range / (trackLength - minThumb);
        return Math.Max(viewport, viewportForMinThumb);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
