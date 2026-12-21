using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CoinTrace.Core.Lending;

namespace CoinTrace.WPF.Services;

/// <summary>decimal -> "$1,234.50" with the symbol from Settings.</summary>
public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is decimal d ? Fmt.Money(d) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>DateOnly -> short date in the Windows region format.</summary>
public sealed class DateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is DateOnly d ? Fmt.Date(d) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Any enum -> its text: ConverterParameter is the key prefix, e.g. Str_LoanStatus_ + Overdue.</summary>
public sealed class EnumTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Enum e ? Loc.T((parameter as string ?? "Str_") + e) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Status enum -> badge tone (Success, Warning, Danger, Info, Neutral) for the Badge style.</summary>
public sealed class ToneConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        LoanStatus.Paid or BorrowerStatus.Settled or InstallmentState.Paid => "Success",
        LoanStatus.Overdue or BorrowerStatus.Overdue or InstallmentState.Overdue => "Danger",
        InstallmentState.DueToday => "Warning",
        LoanStatus.Active or BorrowerStatus.Active or InstallmentState.Partial => "Info",
        _ => "Neutral",
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Radio button on a string property: checked when the value equals ConverterParameter; checking it sets the value.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? parameter : Binding.DoNothing;
}

/// <summary>null / empty / 0 / false -> Collapsed; anything else -> Visible. ConverterParameter "invert" swaps.</summary>
public sealed class VisibleWhenConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool on = value switch
        {
            null => false,
            bool b => b,
            int i => i != 0,
            string s => s.Length > 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true,
        };
        if (parameter as string == "invert") on = !on;
        return on ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
