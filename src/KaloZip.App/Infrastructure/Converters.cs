using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace KaloZip.App.Infrastructure;

/// <summary>Converts bool to Visibility. Set Invert="True" or ConverterParameter="Invert" to flip the result.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (Invert ^ IsInverted(parameter))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static bool IsInverted(object? parameter) =>
        parameter is string text && string.Equals(text, "Invert", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Shows the element when the bound value is non-null/non-empty (or hides it when inverted).</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasValue = value is not null && (value is not string text || text.Length > 0);
        if (Invert ^ BoolToVisibilityConverter.IsInverted(parameter))
        {
            hasValue = !hasValue;
        }

        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
