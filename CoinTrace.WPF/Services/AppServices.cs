using System.Globalization;
using System.Windows;
using CoinTrace.Core.Data;

namespace CoinTrace.WPF.Services;

/// <summary>Text in the current language: Str_ keys from Language/en.xaml or es.xaml.</summary>
public static class Loc
{
    public static string T(string key)
        => Application.Current?.TryFindResource(key) as string ?? key;

    public static string F(string key, params object[] args)
        => string.Format(CultureInfo.CurrentCulture, T(key), args);
}

/// <summary>How money and dates are shown. Numbers follow the Windows region; the symbol comes from Settings.</summary>
public static class Fmt
{
    public static string CurrencySymbol { get; set; } = "$";

    public static string Money(decimal amount)
        => (amount < 0 ? "-" : "") + CurrencySymbol + Math.Abs(amount).ToString("N2", CultureInfo.CurrentCulture);

    public static string Date(DateOnly date) => date.ToString("d", CultureInfo.CurrentCulture);

    /// <summary>Reads an amount typed by the user: "1,234.50", "1234,5" (region), "$ 20".</summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Replace(CurrencySymbol, "").Replace("%", "").Trim();
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
            || decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    public static string Amount(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);
}

/// <summary>Swaps one merged dictionary of the application (theme or language) for another.</summary>
internal static class ResourceSlot
{
    public static void Replace(string folder, Uri next)
    {
        var dicts = Application.Current.Resources.MergedDictionaries;
        int index = -1;
        for (int i = 0; i < dicts.Count; i++)
            if (dicts[i].Source?.OriginalString.Contains("/" + folder + "/", StringComparison.OrdinalIgnoreCase) == true
                && !dicts[i].Source!.OriginalString.EndsWith("Styles.xaml", StringComparison.OrdinalIgnoreCase))
            { index = i; break; }

        var dict = new ResourceDictionary { Source = next };   // load first: a bad file leaves the old one in place
        if (index >= 0) dicts[index] = dict; else dicts.Add(dict);
    }
}

/// <summary>Theme, language and currency, kept in the database's settings table and applied to the app.</summary>
public sealed class AppSettings
{
    public const string ThemeLight = "Light", ThemeDark = "Dark", ThemeSystem = "System";
    public static readonly string[] Languages = { "en", "es" };

    private readonly SettingsStore _store;

    public AppSettings(SettingsStore store) => _store = store;

    public event EventHandler? LanguageChanged;

    public string Theme => _store.Get("Theme", ThemeSystem);
    public string Language => _store.Get("Language", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "es" : "en");
    public string CurrencySymbol => _store.Get("CurrencySymbol", "$");

    /// <summary>Called once at start, before the main window exists.</summary>
    public void ApplyAll()
    {
        ApplyTheme(Theme);
        ApplyLanguage(Language, raise: false);
        Fmt.CurrencySymbol = CurrencySymbol;
    }

    public void SetTheme(string theme)
    {
        _store.Set("Theme", theme);
        ApplyTheme(theme);
    }

    public void SetLanguage(string code)
    {
        _store.Set("Language", code);
        ApplyLanguage(code, raise: true);
    }

    public void SetCurrencySymbol(string symbol)
    {
        symbol = (symbol ?? "").Trim();
        if (symbol.Length > 5) symbol = symbol[..5];
        _store.Set("CurrencySymbol", symbol);
        Fmt.CurrencySymbol = symbol;
        LanguageChanged?.Invoke(this, EventArgs.Empty);   // pages redraw their amounts
    }

    private static void ApplyTheme(string theme)
    {
        string resolved = theme == ThemeSystem ? (WindowsUsesDarkApps() ? ThemeDark : ThemeLight) : theme == ThemeDark ? ThemeDark : ThemeLight;
        ResourceSlot.Replace("Themes", new Uri($"pack://application:,,,/CoinTrace.WPF;component/Themes/{resolved}.xaml"));
    }

    private void ApplyLanguage(string code, bool raise)
    {
        if (!Languages.Contains(code)) code = "en";
        ResourceSlot.Replace("Language", new Uri($"pack://application:,,,/CoinTrace.WPF;component/Language/{code}.xaml"));
        var culture = new CultureInfo(code);
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        if (raise) LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool WindowsUsesDarkApps()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }
}
