using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SynzPhantom.Dashboard.Converters;

/// <summary>
/// Converts an anomaly score (0.0–1.0) to a color gradient:
/// Green (normal) → Amber (suspicious) → Red (critical).
/// </summary>
public class ScoreToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not float and not double)
            return new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA5));

        double score = System.Convert.ToDouble(value);
        score = Math.Clamp(score, 0.0, 1.0);

        Color color;
        if (score < 0.3)
        {
            // Green zone: #00FF88
            double t = score / 0.3;
            color = InterpolateColor(
                Color.FromRgb(0x00, 0xFF, 0x88),
                Color.FromRgb(0xFF, 0xB8, 0x00),
                t);
        }
        else if (score < 0.7)
        {
            // Amber zone: blend to orange
            double t = (score - 0.3) / 0.4;
            color = InterpolateColor(
                Color.FromRgb(0xFF, 0xB8, 0x00),
                Color.FromRgb(0xFF, 0x8C, 0x42),
                t);
        }
        else
        {
            // Red zone: #FF3B5C
            double t = (score - 0.7) / 0.3;
            color = InterpolateColor(
                Color.FromRgb(0xFF, 0x8C, 0x42),
                Color.FromRgb(0xFF, 0x3B, 0x5C),
                t);
        }

        return new SolidColorBrush(color);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Color InterpolateColor(Color from, Color to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)(from.R + (to.R - from.R) * t),
            (byte)(from.G + (to.G - from.G) * t),
            (byte)(from.B + (to.B - from.B) * t));
    }
}

/// <summary>
/// Standard Bool to Visibility converter.
/// </summary>
public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b)
            return b ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        return System.Windows.Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a ThreatLevel enum to a display color brush.
/// </summary>
public class ThreatLevelToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SynzPhantom.Core.Models.ThreatLevel level)
            return new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA5));

        return level switch
        {
            Core.Models.ThreatLevel.Normal   => new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x88)),
            Core.Models.ThreatLevel.Low      => new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x88)),
            Core.Models.ThreatLevel.Medium   => new SolidColorBrush(Color.FromRgb(0xFF, 0xB8, 0x00)),
            Core.Models.ThreatLevel.High     => new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x42)),
            Core.Models.ThreatLevel.Critical => new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x5C)),
            _ => new SolidColorBrush(Color.FromRgb(0x8B, 0x95, 0xA5)),
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
