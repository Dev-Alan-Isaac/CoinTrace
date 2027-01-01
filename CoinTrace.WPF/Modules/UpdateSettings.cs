using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>The update check's choices and memory, kept in %AppData%\CoinTrace\updates.json (a new file, not in backups).</summary>
public static class UpdateSettings
{
    private sealed class Data
    {
        public bool Enabled { get; set; } = true;
        public DateTime? LastCheckUtc { get; set; }
        public string? SkippedVersion { get; set; }
        public string? DeclinedInstall { get; set; }
    }

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "updates.json");

    private static Data? _data;
    private static Data D => _data ??= Read();

    /// <summary>Once a day at start, ask GitHub whether a newer version is out. On by default.</summary>
    public static bool Enabled
    {
        get => D.Enabled;
        set { D.Enabled = value; Save(); }
    }

    /// <summary>When the last check got an answer; null = never.</summary>
    public static DateTime? LastCheckUtc
    {
        get => D.LastCheckUtc;
        set { D.LastCheckUtc = value; Save(); }
    }

    /// <summary>The start-up question answered with "Just run this copy" ("install", or "installed>running" for an update), so it is not asked again.</summary>
    public static string? DeclinedInstall
    {
        get => D.DeclinedInstall;
        set { D.DeclinedInstall = value; Save(); }
    }

    /// <summary>A version the user chose to skip: its prompt is not shown again by itself (a newer one is).</summary>
    public static string? SkippedVersion
    {
        get => D.SkippedVersion;
        set { D.SkippedVersion = value; Save(); }
    }

    private static Data Read()
    {
        try
        {
            return File.Exists(SettingsFile) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(SettingsFile)) ?? new Data() : new Data();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Data();   // a bad file just means "no saved choice"
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(D));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
    }
}
