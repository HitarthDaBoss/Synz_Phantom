using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace SynzPhantom.Dashboard.Views;

public partial class LiveMonitorView : UserControl
{
    public LiveMonitorView()
    {
        Resources["ScoreToHeight"] = new ScoreToHeightConverter();
        InitializeComponent();
    }
}

/// <summary>
/// Converts a score (0.0–1.0) to a height value for the bar chart visualization.
/// </summary>
public class ScoreToHeightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is float f)
            return (double)(f * 100);
        return 2.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
