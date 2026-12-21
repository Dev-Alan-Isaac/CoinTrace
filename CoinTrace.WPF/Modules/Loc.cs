using System.Globalization;
using System.Windows;

namespace CoinTrace.WPF.Modules;

/// <summary>Text in the current language for code-behind (XAML uses {DynamicResource Str_...}).</summary>
public static class Loc
{
    public static string T(string key) => Application.Current?.TryFindResource(key) as string ?? key;

    public static string F(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
}
