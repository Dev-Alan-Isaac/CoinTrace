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
        public const string ThemeGlass = "Glass";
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

        /// <summary>"en" or "es". First run: Spanish when Windows is in Spanish, otherwise English.</summary>
        public static string Language
        {
            get => _data.Language;
            set => _data.Language = NormalizeLanguage(value);
        }

        public static string NormalizeLanguage(string? language)
        {
            if (string.Equals(language, "es", StringComparison.OrdinalIgnoreCase)) return "es";
            if (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)) return "en";
            return string.Equals(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "es", StringComparison.OrdinalIgnoreCase)
                ? "es" : "en";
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
        /// Currency symbol shown in front of every amount (e.g. "₱", "$", "€").
        /// Empty = plain numbers. Used by <see cref="Fmt.Money(decimal)"/>.
        /// </summary>
        public static string CurrencySymbol
        {
            get => _data.CurrencySymbol;
            set => _data.CurrencySymbol = (value ?? string.Empty).Trim();
        }

        public const string DateFormatSystem = "System";

        /// <summary>
        /// How dates are shown across the app: "System" (Windows' short date) or a
        /// .NET pattern such as "dd/MM/yyyy". Used by <see cref="Fmt.Date(System.DateTime)"/>.
        /// </summary>
        public static string DateFormat
        {
            get => _data.DateFormat;
            set => _data.DateFormat = NormalizeDateFormat(value);
        }

        // ---------------------------------------------------------------- units

        public const string UnitsMetric = "Metric";
        public const string UnitsImperial = "Imperial";

        /// <summary>"Metric" (m, m², L, km, kg) or "Imperial" (ft, ft², gal, mi, lb) - used by the calculators.</summary>
        public static string UnitSystem
        {
            get => _data.UnitSystem == UnitsImperial ? UnitsImperial : UnitsMetric;
            set => _data.UnitSystem = string.Equals(value, UnitsImperial, StringComparison.OrdinalIgnoreCase) ? UnitsImperial : UnitsMetric;
        }

        public static bool IsImperial => UnitSystem == UnitsImperial;

        // ---------------------------------------------------------------- backups

        /// <summary>Make one automatic backup per day when the app starts.</summary>
        public static bool AutoBackup
        {
            get => _data.AutoBackup;
            set => _data.AutoBackup = value;
        }

        /// <summary>How many automatic backups to keep (older ones are deleted). Manual backups are never deleted.</summary>
        public static int BackupKeepCount
        {
            get => _data.BackupKeepCount;
            set => _data.BackupKeepCount = Math.Max(1, Math.Min(365, value));
        }

        /// <summary>Where backups go. Empty = %AppData%\CoinTrace\Backups.</summary>
        public static string BackupFolder
        {
            get => _data.BackupFolder;
            set => _data.BackupFolder = (value ?? string.Empty).Trim();
        }

        /// <summary>Day of the last automatic backup (so it runs at most once a day).</summary>
        public static DateTime? LastAutoBackup
        {
            get => _data.LastAutoBackup;
            set => _data.LastAutoBackup = value?.Date;
        }

        // ---------------------------------------------------------------- reminders and remembered layout

        /// <summary>Show one desktop notification a day when payments are due or overdue (counts only, no names or amounts).</summary>
        public static bool RemindersEnabled
        {
            get => _data.RemindersEnabled;
            set => _data.RemindersEnabled = value;
        }

        /// <summary>Day the last reminder was shown (so there is at most one a day).</summary>
        public static DateTime? LastReminderDate
        {
            get => _data.LastReminderDate;
            set => _data.LastReminderDate = value?.Date;
        }

        /// <summary>Is the Find sidebar of this page (its sidebar id, e.g. "BtnLoans") hidden? Remembered between runs.</summary>
        public static bool IsFindSidebarHidden(string pageId) => _data.HiddenFindSidebars.Contains(pageId);

        public static void SetFindSidebarHidden(string pageId, bool hidden)
        {
            if (hidden && !_data.HiddenFindSidebars.Contains(pageId)) _data.HiddenFindSidebars.Add(pageId);
            else if (!hidden) _data.HiddenFindSidebars.Remove(pageId);
        }

        /// <summary>Is this sidebar section (PageCatalog id, e.g. "Tools") folded? Remembered between runs.</summary>
        public static bool IsSectionCollapsed(string section) => _data.CollapsedSections.Contains(section);

        public static void SetSectionCollapsed(string section, bool collapsed)
        {
            if (collapsed && !_data.CollapsedSections.Contains(section)) _data.CollapsedSections.Add(section);
            else if (!collapsed) _data.CollapsedSections.Remove(section);
        }

        /// <summary>The sizes offered for the whole window (percent). 100 = normal.</summary>
        public static readonly int[] UiScaleSteps = { 85, 100, 115, 130, 150 };

        /// <summary>Raised after <see cref="UiScalePercent"/> changes, so the window can resize at once.</summary>
        public static event EventHandler UiScaleChanged;

        /// <summary>Text and controls size of the whole window, in percent (one of <see cref="UiScaleSteps"/>).</summary>
        public static int UiScalePercent
        {
            get => _data.UiScalePercent;
            set
            {
                int v = UiScaleSteps.OrderBy(s => Math.Abs(s - value)).First();   // nearest allowed step
                if (v == _data.UiScalePercent) return;
                _data.UiScalePercent = v;
                UiScaleChanged?.Invoke(null, EventArgs.Empty);
            }
        }

        /// <summary>The tab the Loans page was left on: "Active" or "Completed".</summary>
        public static string LoansTab
        {
            get => _data.LoansTab;
            set => _data.LoansTab = value == "Completed" ? "Completed" : "Active";
        }

        // ---------------------------------------------------------------- remembered sort order, favourite and recent pages

        /// <summary>The sort a grid was left on, as "Member|Asc" or "Member|Desc" (null = never changed). Key = page + grid name.</summary>
        public static string GetGridSort(string key) => _data.GridSorts.TryGetValue(key, out var value) ? value : null;

        public static void SetGridSort(string key, string value)
        {
            if (string.IsNullOrEmpty(value)) _data.GridSorts.Remove(key);
            else _data.GridSorts[key] = value;
        }

        /// <summary>Pages pinned on Home (page ids, in the order pinned).</summary>
        public static IReadOnlyList<string> FavoritePages => _data.FavoritePages;

        public static bool IsFavoritePage(string pageId) => _data.FavoritePages.Contains(pageId);

        public static void ToggleFavoritePage(string pageId)
        {
            if (!_data.FavoritePages.Remove(pageId)) _data.FavoritePages.Add(pageId);
        }

        /// <summary>Pages opened most recently, newest first (at most 6).</summary>
        public static IReadOnlyList<string> RecentPages => _data.RecentPages;

        public static void PushRecentPage(string pageId)
        {
            _data.RecentPages.Remove(pageId);
            _data.RecentPages.Insert(0, pageId);
            while (_data.RecentPages.Count > 6) _data.RecentPages.RemoveAt(_data.RecentPages.Count - 1);
        }

        // ---------------------------------------------------------------- PIN lock

        /// <summary>PBKDF2 hash of the PIN (Base64). Empty = no PIN. Never the PIN itself.</summary>
        public static string PinHash
        {
            get => _data.PinHash;
            set => _data.PinHash = value ?? string.Empty;
        }

        public static string PinSalt
        {
            get => _data.PinSalt;
            set => _data.PinSalt = value ?? string.Empty;
        }

        public static int PinIterations
        {
            get => _data.PinIterations;
            set => _data.PinIterations = value;
        }

        /// <summary>Lock after this many minutes without mouse/keyboard input. 0 = never.</summary>
        public static int AutoLockMinutes
        {
            get => _data.AutoLockMinutes;
            set => _data.AutoLockMinutes = Math.Max(0, Math.Min(240, value));
        }

        public static bool HasPin => !string.IsNullOrEmpty(_data.PinHash) && !string.IsNullOrEmpty(_data.PinSalt);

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
                data.Language = NormalizeLanguage(data.Language);
                data.LastPage ??= string.Empty;
                data.CurrencySymbol = (data.CurrencySymbol ?? string.Empty).Trim();
                data.DateFormat = NormalizeDateFormat(data.DateFormat);
                data.BackupKeepCount = data.BackupKeepCount <= 0 ? 14 : Math.Min(365, data.BackupKeepCount);
                data.BackupFolder = (data.BackupFolder ?? string.Empty).Trim();
                data.PinHash ??= string.Empty;
                data.PinSalt ??= string.Empty;
                data.HiddenFindSidebars ??= new List<string>();
                data.CollapsedSections ??= new List<string>();
                data.GridSorts ??= new Dictionary<string, string>();
                data.FavoritePages ??= new List<string>();
                data.RecentPages ??= new List<string>();
                data.LoansTab = data.LoansTab == "Completed" ? "Completed" : "Active";
                data.UiScalePercent = UiScaleSteps.OrderBy(s2 => Math.Abs(s2 - data.UiScalePercent)).First();
                data.AutoLockMinutes = Math.Max(0, Math.Min(240, data.AutoLockMinutes));
                return data;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppSettingsStore] Load failed, using defaults: {ex.Message}");
                return new SettingsData();
            }
        }

        /// <summary>"System" for empty/unknown; otherwise the pattern if it formats a date without throwing.</summary>
        private static string NormalizeDateFormat(string? format)
        {
            if (string.IsNullOrWhiteSpace(format) || string.Equals(format, DateFormatSystem, StringComparison.OrdinalIgnoreCase))
                return DateFormatSystem;
            try
            {
                DateTime.Today.ToString(format.Trim(), System.Globalization.CultureInfo.CurrentCulture);
                return format.Trim();
            }
            catch (FormatException)
            {
                return DateFormatSystem;
            }
        }

        private static string NormalizeTheme(string? theme)
        {
            if (string.Equals(theme, ThemeLight, StringComparison.OrdinalIgnoreCase)) return ThemeLight;
            if (string.Equals(theme, ThemeDark, StringComparison.OrdinalIgnoreCase)) return ThemeDark;
            if (string.Equals(theme, ThemeGlass, StringComparison.OrdinalIgnoreCase)) return ThemeGlass;
            return ThemeSystem;
        }

        /// <summary>On-disk shape of settings.json. Add new settings here with a default value.</summary>
        private class SettingsData
        {
            public string Theme { get; set; } = ThemeSystem;
            public string Language { get; set; } = NormalizeLanguage(null);
            public string LastPage { get; set; } = string.Empty;
            public string CurrencySymbol { get; set; } = string.Empty;
            public string DateFormat { get; set; } = DateFormatSystem;

            public bool AutoBackup { get; set; } = true;
            public int BackupKeepCount { get; set; } = 14;
            public string BackupFolder { get; set; } = string.Empty;
            public DateTime? LastAutoBackup { get; set; }

            public bool RemindersEnabled { get; set; } = true;
            public DateTime? LastReminderDate { get; set; }
            public List<string> HiddenFindSidebars { get; set; } = new List<string>();
            public List<string> CollapsedSections { get; set; } = new List<string>();
            public string LoansTab { get; set; } = "Active";
            public Dictionary<string, string> GridSorts { get; set; } = new Dictionary<string, string>();
            public List<string> FavoritePages { get; set; } = new List<string>();
            public List<string> RecentPages { get; set; } = new List<string>();
            public int UiScalePercent { get; set; } = 100;

            public string UnitSystem { get; set; } = UnitsMetric;

            public string PinHash { get; set; } = string.Empty;
            public string PinSalt { get; set; } = string.Empty;
            public int PinIterations { get; set; } = 100_000;
            public int AutoLockMinutes { get; set; }
        }
    }
}
