using System;
using System.Diagnostics;
using System.IO;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// App-wide user preferences, saved to %AppData%\CoinTrace\settings.json
    /// (next to borrowers.json and loans.json).
    ///
    /// Static on purpose: settings are global, read from many places, and
    /// there is only ever one set. The file is read automatically the first
    /// time any property is touched, so callers never need to call Load().
    ///
    /// Settings must never crash the app: a missing, empty or corrupt file
    /// just means "use the defaults", and a failed save is logged and
    /// ignored - the worst case is a preference not being remembered.
    ///
    /// Usage:
    ///     AppSettingsStore.Theme = "Dark";
    ///     AppSettingsStore.Save();
    /// </summary>
    public static class AppSettingsStore
    {
        public const string ThemeLight = "Light";
        public const string ThemeDark = "Dark";
        public const string ThemeSystem = "System";

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            // Unknown keys (from a newer/older version) are skipped, not an error.
            MissingMemberHandling = MissingMemberHandling.Ignore
        };

        private static SettingsData _data;

        public static string FilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CoinTrace",
            "settings.json");

        static AppSettingsStore()
        {
            _data = LoadFromDisk();
        }

        // ---------------------------------------------------------------- settings

        /// <summary>
        /// "Light", "Dark" or "System" (follow Windows). Anything else read
        /// from the file is treated as "System".
        /// </summary>
        public static string Theme
        {
            get => _data.Theme;
            set => _data.Theme = NormalizeTheme(value);
        }

        /// <summary>
        /// x:Name of the sidebar entry that was open when the app closed
        /// (e.g. "BtnLoans"), so the next launch reopens the same page.
        /// Empty = start on the default page.
        /// </summary>
        public static string LastPage
        {
            get => _data.LastPage;
            set => _data.LastPage = value ?? string.Empty;
        }

        /// <summary>
        /// Optional currency symbol for amounts (e.g. "$", "₱", "€").
        /// Empty = plain numbers, which is what the Loans page shows today.
        /// </summary>
        public static string CurrencySymbol
        {
            get => _data.CurrencySymbol;
            set => _data.CurrencySymbol = (value ?? string.Empty).Trim();
        }

        // ---------------------------------------------------------------- load / save

        /// <summary>Re-reads the file, discarding unsaved changes.</summary>
        public static void Reload() => _data = LoadFromDisk();

        /// <summary>Writes the current settings to disk. Returns false (and logs) on failure.</summary>
        public static bool Save()
        {
            try
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                // Temp file + swap, so a crash mid-write can't corrupt settings.json.
                var tempPath = FilePath + ".tmp";
                File.WriteAllText(tempPath, JsonConvert.SerializeObject(_data, JsonSettings));
                File.Move(tempPath, FilePath, true);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsStore] Save failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>Puts every setting back to its default and saves.</summary>
        public static void ResetToDefaults()
        {
            _data = new SettingsData();
            Save();
        }

        private static SettingsData LoadFromDisk()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new SettingsData();

                var json = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(json))
                    return new SettingsData();

                var data = JsonConvert.DeserializeObject<SettingsData>(json, JsonSettings) ?? new SettingsData();

                // Clean up anything hand-edited or left by an older version.
                data.Theme = NormalizeTheme(data.Theme);
                data.LastPage ??= string.Empty;
                data.CurrencySymbol = (data.CurrencySymbol ?? string.Empty).Trim();
                return data;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsStore] Load failed, using defaults: {ex.Message}");
                return new SettingsData();
            }
        }

        private static string NormalizeTheme(string? theme)
        {
            if (string.Equals(theme, ThemeLight, StringComparison.OrdinalIgnoreCase)) return ThemeLight;
            if (string.Equals(theme, ThemeDark, StringComparison.OrdinalIgnoreCase)) return ThemeDark;
            return ThemeSystem;
        }

        /// <summary>On-disk shape of settings.json. Add new settings here with a default value.</summary>
        private class SettingsData
        {
            public string Theme { get; set; } = ThemeSystem;
            public string LastPage { get; set; } = string.Empty;
            public string CurrencySymbol { get; set; } = string.Empty;
        }
    }
}
