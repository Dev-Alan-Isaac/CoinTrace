using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The two numbers behind a borrower's score, chosen in Settings and kept in %AppData%\CoinTrace\scoring.json (see <see cref="LoanAnalysis"/>):
/// how much of the score is punctuality (the rest is the amount paid), and how far behind the schedule a loan may be before it counts as behind.
/// </summary>
public static class ScoreSettings
{
    public const int DefaultPunctuality = 60;
    public const int DefaultBehind = 10;

    /// <summary>The weights offered in Settings, in percent of the score that is punctuality.</summary>
    public static readonly int[] PunctualityChoices = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    /// <summary>The tolerances offered in Settings, in percent of a loan's total.</summary>
    public static readonly int[] BehindChoices = [0, 5, 10, 15, 20, 25, 30, 50];

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "scoring.json");

    private sealed class Data
    {
        public int Punctuality { get; set; } = DefaultPunctuality;
        public int Behind { get; set; } = DefaultBehind;
    }

    private static Data? _data;

    /// <summary>The score changed (the pages read it again when they open).</summary>
    public static event EventHandler? Changed;

    /// <summary>Percent of the score that is punctuality, 0 to 100. The amount paid is the rest.</summary>
    public static int Punctuality
    {
        get => Current.Punctuality;
        set { Current.Punctuality = Math.Clamp(value, 0, 100); Save(); }
    }

    /// <summary>A loan is behind when more than this percent of its total should already be paid but is not.</summary>
    public static int Behind
    {
        get => Current.Behind;
        set { Current.Behind = Math.Clamp(value, 0, 100); Save(); }
    }

    public static void Reset()
    {
        _data = new Data();
        Save();
    }

    private static Data Current => _data ??= Load();

    private static Data Load()
    {
        try
        {
            if (File.Exists(SettingsFile) && JsonSerializer.Deserialize<Data>(File.ReadAllText(SettingsFile)) is { } d)
            {
                d.Punctuality = Math.Clamp(d.Punctuality, 0, 100);
                d.Behind = Math.Clamp(d.Behind, 0, 100);
                return d;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return new Data();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Current));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
