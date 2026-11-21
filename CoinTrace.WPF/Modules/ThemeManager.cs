using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Switches the app between the Light and Dark theme dictionaries.
    ///
    /// Every view uses {DynamicResource ...} for its colors (ContentBg,
    /// SidebarBg, AccentColor, ...), so swapping the theme ResourceDictionary
    /// in Application.Resources recolors the whole app instantly - no restart.
    ///
    /// How it finds the theme file: it looks in App.xaml's MergedDictionaries
    /// for the one whose file name contains "Light" or "Dark" (for example
    /// Themes/Light.xaml, Themes/DarkTheme.xaml, Themes/Colors.Dark.xaml) and
    /// swaps that word, so no paths are hard-coded. If your files are named
    /// differently, set <see cref="LightThemeUri"/> / <see cref="DarkThemeUri"/>
    /// once at startup instead.
    ///
    /// If anything goes wrong (file not found, bad XAML) the current theme
    /// is kept and the error is logged - a theme switch never crashes the app.
    /// </summary>
    public static class ThemeManager
    {
        /// <summary>Optional explicit theme files; when both are set, they're used instead of the name-swapping lookup.</summary>
        public static Uri? LightThemeUri { get; set; }
        public static Uri? DarkThemeUri { get; set; }

        /// <summary>"Light" or "Dark" - what's actually on screen right now (never "System").</summary>
        public static string CurrentTheme { get; private set; } = AppSettingsStore.ThemeLight;

        /// <summary>Raised after the theme actually changes (e.g. to update a toggle icon).</summary>
        public static event EventHandler? ThemeChanged;

        /// <summary>
        /// Applies "Light", "Dark" or "System". "System" resolves to the
        /// Windows app theme (Settings > Personalization > Colors).
        /// </summary>
        public static void Apply(string? theme)
        {
            string resolved = Resolve(theme);

            var app = Application.Current;
            if (app == null) return;

            try
            {
                var dictionaries = app.Resources.MergedDictionaries;

                int index = FindThemeDictionaryIndex(dictionaries);
                if (index < 0)
                {
                    // No recognizable Light/Dark dictionary is merged yet. If explicit
                    // URIs were given, merge one in; otherwise there's nothing to swap.
                    var explicitUri = ExplicitUriFor(resolved);
                    if (explicitUri == null)
                    {
                        Debug.WriteLine("[ThemeManager] No Light/Dark theme dictionary found in App.xaml MergedDictionaries.");
                        return;
                    }

                    dictionaries.Add(new ResourceDictionary { Source = explicitUri });
                    SetCurrent(resolved);
                    return;
                }

                var current = dictionaries[index];
                var targetUri = ExplicitUriFor(resolved) ?? SwapThemeWord(current.Source, resolved);

                if (targetUri == null || UriEquals(targetUri, current.Source))
                {
                    SetCurrent(resolved);   // already showing this theme
                    return;
                }

                // Load first, then swap - if the file is missing this throws and
                // the old dictionary is still in place.
                var replacement = new ResourceDictionary { Source = targetUri };
                dictionaries[index] = replacement;

                SetCurrent(resolved);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ThemeManager] Could not apply '{resolved}' theme: {ex.Message}");
            }
        }

        /// <summary>Turns "System" (or anything unknown) into "Light" or "Dark".</summary>
        public static string Resolve(string? theme)
        {
            if (string.Equals(theme, AppSettingsStore.ThemeDark, StringComparison.OrdinalIgnoreCase))
                return AppSettingsStore.ThemeDark;
            if (string.Equals(theme, AppSettingsStore.ThemeGlass, StringComparison.OrdinalIgnoreCase))
                return AppSettingsStore.ThemeGlass;
            if (string.Equals(theme, AppSettingsStore.ThemeLight, StringComparison.OrdinalIgnoreCase))
                return AppSettingsStore.ThemeLight;

            return IsWindowsInDarkMode() ? AppSettingsStore.ThemeDark : AppSettingsStore.ThemeLight;
        }

        /// <summary>Reads the Windows "app mode" setting. Defaults to light if it can't be read.</summary>
        public static bool IsWindowsInDarkMode()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int useLight && useLight == 0;
            }
            catch
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- helpers

        private static void SetCurrent(string resolved)
        {
            bool changed = !string.Equals(CurrentTheme, resolved, StringComparison.Ordinal);
            CurrentTheme = resolved;
            if (changed)
                ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        private static Uri? ExplicitUriFor(string resolved)
        {
            if (LightThemeUri == null || DarkThemeUri == null) return null;
            return resolved == AppSettingsStore.ThemeDark ? DarkThemeUri : LightThemeUri;
        }

        private static int FindThemeDictionaryIndex(System.Collections.ObjectModel.Collection<ResourceDictionary> dictionaries)
        {
            for (int i = 0; i < dictionaries.Count; i++)
            {
                var source = dictionaries[i].Source;
                if (source == null) continue;

                if (LightThemeUri != null && DarkThemeUri != null
                    && (UriEquals(source, LightThemeUri) || UriEquals(source, DarkThemeUri)))
                    return i;

                if (ThemeWord.IsMatch(FileNameOf(source)))
                    return i;
            }
            return -1;
        }

        // "light"/"dark" as its own word inside the file name. Matches Light.xaml,
        // DarkTheme.xaml, AppDark.xaml, Colors.Dark.xaml, theme-light.xaml,
        // dark_theme.xaml - but not Highlight.xaml, Darker.xaml or Controls.xaml.
        private static readonly Regex ThemeWord = new Regex(
            @"(?<![a-z])(light|dark|glass)(?![a-z])|(Light|Dark|Glass)(?=[A-Z]|[^a-zA-Z]|$)",
            RegexOptions.Compiled);

        private static Uri? SwapThemeWord(Uri? source, string resolved)
        {
            if (source == null) return null;

            string original = source.OriginalString;
            string fileName = FileNameOf(source);
            if (!ThemeWord.IsMatch(fileName)) return null;

            // Keep the file's own casing style: Light -> Dark, light -> dark.
            string newFileName = ThemeWord.Replace(fileName, m =>
            {
                string word = m.Value;
                string target = resolved;                               // "Light" / "Dark"
                return char.IsLower(word[0]) ? target.ToLowerInvariant() : target;
            }, 1);

            int cut = original.LastIndexOf(fileName, StringComparison.Ordinal);
            if (cut < 0) return null;

            string swapped = original.Substring(0, cut) + newFileName + original.Substring(cut + fileName.Length);
            return new Uri(swapped, source.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative);
        }

        private static string FileNameOf(Uri uri)
        {
            string path = uri.OriginalString.Replace('\\', '/');
            int q = path.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) path = path.Substring(0, q);
            int slash = path.LastIndexOf('/');
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }

        private static bool UriEquals(Uri? a, Uri? b)
            => a != null && b != null
               && string.Equals(a.OriginalString, b.OriginalString, StringComparison.OrdinalIgnoreCase);
    }
}
