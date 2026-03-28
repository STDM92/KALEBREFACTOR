using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Rosendahl.Logging.Ui;

public class LevelToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var ret = value is IEnumerable<string> availableLevels && parameter is string level &&
                  availableLevels.Contains(level)
            ? Visibility.Visible
            : Visibility.Collapsed;
        return ret;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
