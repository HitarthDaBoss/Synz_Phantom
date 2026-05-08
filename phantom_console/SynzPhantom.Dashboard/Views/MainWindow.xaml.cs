using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SynzPhantom.Dashboard.ViewModels;

namespace SynzPhantom.Dashboard.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        // Register converters before InitializeComponent
        Resources["NavConverter"] = new NavEqualsConverter();
        Resources["ViewVisConverter"] = new ViewVisibilityConverter();

        InitializeComponent();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.Cleanup();
    }
}

/// <summary>
/// Returns true when the bound string value equals the ConverterParameter.
/// Used for RadioButton IsChecked binding to the CurrentView property.
/// </summary>
public class NavEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && parameter is string p && s == p;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true && parameter is string p ? p : Binding.DoNothing;
}

/// <summary>
/// Returns Visible when the bound string equals the ConverterParameter, else Collapsed.
/// Used for switching between views in the content area.
/// </summary>
public class ViewVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string s && parameter is string p && s == p
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
