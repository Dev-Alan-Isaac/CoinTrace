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
    private static readonly (string Code, string Symbol)[] BuiltIn = new (string Code, string Region)[]
    {
        ("USD", "en-US"), ("EUR", "es-ES"), ("MXN", "es-MX"), ("GBP", "en-GB"), ("CAD", "en-CA"),
        ("COP", "es-CO"), ("ARS", "es-AR"), ("CLP", "es-CL"), ("PEN", "es-PE"), ("BRL", "pt-BR"),
        ("JPY", "ja-JP"), ("CNY", "zh-CN"), ("INR", "en-IN"), ("CHF", "de-CH"), ("AUD", "en-AU"),
    }.Select(c => (c.Code, new RegionInfo(c.Region).CurrencySymbol)).ToArray();

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "preferences.json");

    private static string? _currency, _units;
    private static List<(string Code, string Symbol)> _custom = [];

    /// <summary>Every currency offered: the built-in ones, then the ones you added.</summary>
    public static IReadOnlyList<(string Code, string Symbol)> Currencies
    {
        get { _ = Currency; return [.. BuiltIn, .. _custom]; }
    }

    public static bool IsCustom(string code) => _custom.Any(c => c.Code == code);

    /// <summary>
    /// Adds a currency the list does not have. Returns null when it was added (and chosen), or the key of the text that says what is wrong.
    /// </summary>
    public static string? AddCurrency(string code, string symbol)
    {
        code = code.Trim().ToUpperInvariant();
        symbol = symbol.Trim();
        if (code.Length is < 3 or > 5 || !code.All(c => c is >= 'A' and <= 'Z')) return "Str_Currency_BadCode";
        if (symbol.Length is < 1 or > 5) return "Str_Currency_BadSymbol";
        if (Currencies.Any(c => c.Code == code)) return "Str_Currency_Exists";
        _custom.Add((code, symbol));
        _currency = code;
        Save();
        return null;
    }

    /// <summary>
    /// Removes a currency you added. The one that is in use (the chosen one) cannot be removed: choose another first.
    /// Returns null when it was removed, or the key of the text that says why not.
    /// </summary>
    public static string? RemoveCurrency(string code)
    {
        if (code == Currency) return "Str_Currency_InUse";
        if (AccountStore.Instance.All.Any(a => a.Currency == code)) return "Str_Currency_UsedByAccount";
        if (_custom.RemoveAll(c => c.Code == code) == 0) return "Str_Currency_NotFound";
        Save();
        return null;
    }

    private static string RegionCurrency()
        => Currencies.Any(c => c.Code == RegionInfo.CurrentRegion.ISOCurrencySymbol) ? RegionInfo.CurrentRegion.ISOCurrencySymbol : "USD";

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

    public static string CurrencySymbol => SymbolOf(Currency);

    /// <summary>The symbol of a currency, or its code when the list no longer has it.</summary>
    public static string SymbolOf(string code) => Currencies.FirstOrDefault(c => c.Code == code).Symbol ?? code;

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
                if (doc.RootElement.TryGetProperty("Custom", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in list.EnumerateArray())
                    {
                        string? code = item.TryGetProperty("Code", out var cc) ? cc.GetString() : null;
                        string? symbol = item.TryGetProperty("Symbol", out var ss) ? ss.GetString() : null;
                        if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(symbol) && BuiltIn.All(b => b.Code != code)) _custom.Add((code, symbol));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a bad file just means "no saved choice"
        }

        var region = RegionInfo.CurrentRegion;
        if (BuiltIn.All(c => c.Code != currency) && _custom.All(c => c.Code != currency))
            currency = BuiltIn.Any(c => c.Code == region.ISOCurrencySymbol) ? region.ISOCurrencySymbol : "USD";
        _units = units is Metric or Imperial ? units : (region.IsMetric ? Metric : Imperial);
        return currency!;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { Currency = _currency, Units = _units, Custom = _custom.Select(c => new { c.Code, c.Symbol }) }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
