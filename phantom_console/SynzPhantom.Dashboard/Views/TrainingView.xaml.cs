using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using SynzPhantom.Dashboard.ViewModels;

namespace SynzPhantom.Dashboard.Views;

public partial class TrainingView : UserControl
{
    public TrainingView()
    {
        Resources["ChartBarHeight"] = new ChartBarHeightConverter();
        InitializeComponent();
    }
}

/// <summary>
/// Converts a chart Y-value to a proportional height based on the max value in the series.
/// Uses MultiBinding: [0]=Y value, [1]=Series collection to find max.
/// </summary>
public class ChartBarHeightConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2) return 2.0;

        double y = 0;
        if (values[0] is double d) y = d;
        else return 2.0;

        double maxVal = 1.0;
        if (values[1] is ObservableCollection<ChartPoint> series && series.Count > 0)
        {
            maxVal = series.Max(p => Math.Abs(p.Y));
            if (maxVal < 0.001) maxVal = 1.0;
        }

        double normalized = Math.Abs(y) / maxVal;
        return Math.Max(2.0, normalized * 180); // max 180px height
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
