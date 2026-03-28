using System.Globalization;
using System.Windows.Data;

namespace KALEB.UI.Wpf;

public class SubstractConverter : IMultiValueConverter
{
    public object Convert(object[]? values, Type? targetType, object? parameter, CultureInfo? culture)
    {
        if (values == null || values.Length == 0)
            return 0.0;

        double result = ToDouble(values[0]);

        for (int i = 1; i < values.Length; i++)
            result -= ToDouble(values[i]);

        return Math.Max(0.0, result);
    }

    private static double ToDouble(object? value)
    {
        if (value == null)
            return 0.0;

        if (value is double d)
            return double.IsNaN(d) ? 0.0 : d;

        if (value is float f)
            return f;

        if (value is int i)
            return i;

        return 0.0;
    }

    public object[] ConvertBack(object? value, Type?[] targetTypes, object? parameter, CultureInfo? culture)
        => throw new NotSupportedException();
}
