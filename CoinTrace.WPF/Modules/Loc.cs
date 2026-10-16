using System.Windows;
using Application = System.Windows.Application;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Looks up a translated string (<c>Str_...</c>) from the active language
    /// dictionary, for code-behind text that can't use {DynamicResource}.
    /// Falls back to the key itself so a missing string is visible, not a crash.
    /// </summary>
    public static class Loc
    {
        public static string Get(string key)
            => Application.Current?.TryFindResource(key) as string ?? key;

        public static string Format(string key, params object[] args)
            => string.Format(System.Globalization.CultureInfo.CurrentCulture, Get(key), args);
    }
}
