using System.Globalization;
using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The currency and the unit system the app uses, kept in %AppData%\CoinTrace\preferences.json (a new file).
/// No page uses them yet: the pages that show money or measures read them from here when they are built.
/// First start: the currency and the unit system of the Windows region.
/// </summary>
public static class Preferences
{
    public const string Metric = "metric", Imperial = "imperial";

    /// <summary>The currencies offered: ISO code and the region whose symbol is shown for it.</summary>
    public static readonly IReadOnlyList<(string Code, string Symbol)> Currencies = new (string Code, string Region)[]
    {
        ("USD", "en-US"), ("EUR", "es-ES"), ("MXN", "es-MX"), ("GBP", "en-GB"), ("CAD", "en-CA"),
        ("COP", "es-CO"), ("ARS", "es-AR"), ("CLP", "es-CL"), ("PEN", "es-PE"), ("BRL", "pt-BR"),
        ("JPY", "ja-JP"), ("CNY", "zh-CN"), ("INR", "en-IN"), ("CHF", "de-CH"), ("AUD", "en-AU"),
    }.Select(c => (c.Code, new RegionInfo(c.Region).CurrencySymbol)).ToArray();

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "preferences.json");

    private static string? _currency, _units;

    public static event EventHandler? Changed;

    /// <summary>ISO code, for example "USD".</summary>
    public static string Currency
    {
        get => _currency ??= Load();
        set
        {
            if (Currencies.All(c => c.Code != value) || value == Currency) return;
            _currency = value;
            Save();
        }
    }

    /// <summary>"metric" or "imperial".</summary>
    public static string Units
    {
        get { _ = Currency; return _units!; }
        set
        {
            if (value is not (Metric or Imperial) || value == Units) return;
            _units = value;
            Save();
        }
    }

    public static string CurrencySymbol => Currencies.First(c => c.Code == Currency).Symbol;

    private static string Load()
    {
        string? currency = null, units = null;
        try
        {
            if (File.Exists(SettingsFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
                currency = doc.RootElement.TryGetProperty("Currency", out var c) ? c.GetString() : null;
                units = doc.RootElement.TryGetProperty("Units", out var u) ? u.GetString() : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a bad file just means "no saved choice"
        }

        var region = RegionInfo.CurrentRegion;
        if (Currencies.All(c => c.Code != currency))
            currency = Currencies.Any(c => c.Code == region.ISOCurrencySymbol) ? region.ISOCurrencySymbol : "USD";
        _units = units is Metric or Imperial ? units : (region.IsMetric ? Metric : Imperial);
        return currency!;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { Currency = _currency, Units = _units }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
