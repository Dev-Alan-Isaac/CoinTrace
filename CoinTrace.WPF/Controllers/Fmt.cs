using System;
using System.Globalization;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// The one place amounts and dates are turned into text, so the Settings
    /// page's currency symbol and date format apply everywhere at once:
    /// grids (through MoneyConverter / DateConverter), summaries, dialogs,
    /// reports and PDF exports.
    ///
    ///     Fmt.Money(15000m)        -> "₱15,000.00"   (symbol from Settings)
    ///     Fmt.SignedMoney(-699m)   -> "-₱699.00"
    ///     Fmt.Date(someDate)       -> "24/09/2026"   (format from Settings)
    ///
    /// Extension forms read naturally in code: amount.ToMoney(), date.ToDateText().
    /// Numbers use the Windows number format (thousands separator, decimal point).
    /// </summary>
    public static class Fmt
    {
        private static CultureInfo Culture => CultureInfo.CurrentCulture;

        /// <summary>
        /// Raised by the Settings page after the currency symbol or date format
        /// changes, so pages already on screen can redraw their amounts and dates.
        /// </summary>
        public static event EventHandler FormatChanged;

        public static void NotifyFormatChanged() => FormatChanged?.Invoke(null, EventArgs.Empty);

        /// <summary>The symbol from Settings (may be empty).</summary>
        public static string Symbol => AppSettingsStore.CurrencySymbol ?? string.Empty;

        /// <summary>"₱15,000.00" - negative as "-₱699.00".</summary>
        public static string Money(decimal value)
        {
            string number = Math.Abs(value).ToString("N2", Culture);
            return (value < 0m ? "-" : string.Empty) + Symbol + number;
        }

        public static string Money(decimal? value, string empty = "-") => value.HasValue ? Money(value.Value) : empty;

        /// <summary>Always shows the sign: "+₱5,000.00", "-₱699.00", "₱0.00".</summary>
        public static string SignedMoney(decimal value)
        {
            string number = Symbol + Math.Abs(value).ToString("N2", Culture);
            return value > 0m ? "+" + number : value < 0m ? "-" + number : number;
        }

        /// <summary>The date pattern in use: the Settings pattern, or Windows' short date for "System".</summary>
        public static string DatePattern
        {
            get
            {
                var setting = AppSettingsStore.DateFormat;
                return string.IsNullOrEmpty(setting) || setting == AppSettingsStore.DateFormatSystem
                    ? Culture.DateTimeFormat.ShortDatePattern
                    : setting;
            }
        }

        public static string Date(DateTime value)
        {
            try
            {
                return value.ToString(DatePattern, Culture);
            }
            catch (FormatException)
            {
                return value.ToString("d", Culture);
            }
        }

        public static string Date(DateTime? value, string empty = "-") => value.HasValue ? Date(value.Value) : empty;

        // ---------------------------------------------------------------- extensions

        public static string ToMoney(this decimal value) => Money(value);
        public static string ToMoney(this decimal? value) => Money(value);
        public static string ToSignedMoney(this decimal value) => SignedMoney(value);
        public static string ToDateText(this DateTime value) => Date(value);
        public static string ToDateText(this DateTime? value) => Date(value);
    }
}
