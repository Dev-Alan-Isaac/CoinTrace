using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Light / Dark theme and English / Spanish text: each is one merged dictionary of the application that is replaced as a whole.
/// The chosen theme is kept in %AppData%\CoinTrace\shell.json (a new file: the data files of older versions are never touched).
/// </summary>
public static class ThemeManager
{
    public const string Light = "Light", Dark = "Dark";

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "shell.json");

    /// <summary>"Light" or "Dark": what is on screen now.</summary>
    public static string Current { get; private set; } = Light;

    public static event EventHandler? ThemeChanged;

    /// <summary>Called once at start, before the window is built: saved theme (or the Windows one) and the Windows language.</summary>
    public static void ApplyAtStart()
    {
        ApplyLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "es" : "en");
        Apply(ReadSaved() ?? (WindowsUsesDarkApps() ? Dark : Light), save: false);
    }

    public static void Toggle() => Apply(Current == Light ? Dark : Light, save: true);

    private static void Apply(string theme, bool save)
    {
        theme = theme == Dark ? Dark : Light;
        Replace(["Light.xaml", "Dark.xaml"], $"Themes/{theme}.xaml");
        Current = theme;
        if (save) Save(theme);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void ApplyLanguage(string code)
    {
        Replace(["en.xaml", "es.xaml"], $"Language/{code}.xaml");
        var culture = new CultureInfo(code);
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>Loads the new dictionary first, then swaps it in, so a missing file leaves the old one in place.</summary>
    private static void Replace(string[] fileNames, string path)
    {
        var dicts = Application.Current.Resources.MergedDictionaries;
        var next = new ResourceDictionary { Source = new Uri($"pack://application:,,,/CoinTrace.WPF;component/{path}", UriKind.Absolute) };
        for (int i = 0; i < dicts.Count; i++)
        {
            if (dicts[i].Source != null && fileNames.Any(n => dicts[i].Source.OriginalString.EndsWith("/" + n, StringComparison.OrdinalIgnoreCase)))
            {
                dicts[i] = next;
                return;
            }
        }
        dicts.Add(next);
    }

    private static string? ReadSaved()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            return doc.RootElement.TryGetProperty("Theme", out var t) ? t.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;   // a bad file just means "no saved choice"
        }
    }

    private static void Save(string theme)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { Theme = theme }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the theme is not worth an error window
        }
    }

    private static bool WindowsUsesDarkApps()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
