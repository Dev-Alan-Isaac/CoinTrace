using System;
using System.Globalization;
using System.Windows.Data;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.Controllers
{
    /// <summary>
    /// Shows an amount with the currency symbol from Settings: {Binding Amount, Converter={StaticResource Money}}.
    /// ConverterParameter: "signed" for +/- ("+₱5,000.00"), "left" to add " left" ("₱14,950.00 left").
    /// Used instead of StringFormat=N2 because WPF's StringFormat can't pick up the app's setting.
    /// </summary>
    public class MoneyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            decimal? amount = ToDecimal(value);
            if (amount == null) return string.Empty;

            string mode = parameter as string ?? string.Empty;
            string text = mode.Equals("signed", StringComparison.OrdinalIgnoreCase)
                ? Fmt.SignedMoney(amount.Value)
                : Fmt.Money(amount.Value);

            return mode.Equals("left", StringComparison.OrdinalIgnoreCase) ? text + " left" : text;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;

        private static decimal? ToDecimal(object value)
        {
            switch (value)
            {
                case decimal d: return d;
                case double db: return (decimal)db;
                case float f: return (decimal)f;
                case int i: return i;
                case long l: return l;
                default: return null;
            }
        }
    }

    /// <summary>
    /// Shows a date in the format from Settings: {Binding DueDate, Converter={StaticResource Date}}.
    /// A null date shows as "-" (or the ConverterParameter, if given).
    /// </summary>
    public class DateConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is DateTime date) return Fmt.Date(date);
            return parameter as string ?? "-";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    /// <summary>
    /// Shows an account's name from its ID: {Binding AccountId, Converter={StaticResource AccountName}}.
    /// No account = "-" (or the ConverterParameter).
    /// </summary>
    public class AccountNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is int id && AccountManager.Instance.Find(id) is Models.Account account)
                return account.Name;
            return parameter as string ?? "-";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
