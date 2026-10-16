using System.Windows;
using Application = System.Windows.Application;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Swaps the app's active language at runtime, the same way ThemeManager
    /// swaps Light.xaml/Dark.xaml: find the currently-merged Strings
    /// dictionary (if any), remove it, and merge in the requested one
    /// instead. Every Text="{DynamicResource Str_...}" in the views picks
    /// up the change immediately - no restart, no rebuild.
    /// </summary>
    public static class LanguageManager
    {
        /// <summary>
        /// Supported language codes, in the order they should appear in
        /// any language picker. Add a new entry here + a matching
        /// Strings/{code}.xaml file (with the exact same x:Key set as
        /// Strings/en.xaml) to add a language - nothing else to touch.
        /// </summary>
        public static readonly (string Code, string DisplayName)[] Supported =
        {
            ("en", "English"),
            ("es", "Español"),
        };

        private const string FallbackCode = "en";

        /// <summary>Raised after a language has been applied.</summary>
        public static event EventHandler? LanguageChanged;

        /// <summary>
        /// en.xaml/es.xaml live in the same /Themes/ folder as
        /// Light.xaml/Dark.xaml, so the currently-active language
        /// dictionary can't be found by folder alone - that would also
        /// match (and risk removing) the active theme dictionary. Instead,
        /// match by filename against the known language codes.
        /// </summary>
        private static string FileNameOf(Uri uri) =>
            uri.OriginalString.Split('/', '\\').Last();

        public static void Apply(string languageCode)
        {
            string code = Supported.Any(l => l.Code == languageCode)
                ? languageCode
                : FallbackCode;

            var appResources = Application.Current.Resources.MergedDictionaries;

            var existing = appResources.FirstOrDefault(d =>
                d.Source != null &&
                Supported.Any(l => string.Equals(FileNameOf(d.Source), $"{l.Code}.xaml", StringComparison.OrdinalIgnoreCase)));

            if (existing != null)
                appResources.Remove(existing);

            var replacement = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Language/{code}.xaml", UriKind.Absolute)
            };

            appResources.Add(replacement);

            // Only the UI culture follows the language. Numbers and dates keep the Windows
            // region (and the currency / date format chosen in Settings), as before.
            var culture = new System.Globalization.CultureInfo(code);
            Thread.CurrentThread.CurrentUICulture = culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;

            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}