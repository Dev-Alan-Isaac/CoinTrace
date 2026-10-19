using System.Windows;

namespace CoinTrace.WPF
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            // The language must be in place before MainWindow (and the pages it creates as
            // fields) is constructed, so code-behind text never falls back to a raw Str_ key.
            Services.LanguageManager.Apply(Services.AppSettingsStore.Language);
            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            base.OnExit(e);
            // Perform any cleanup logic here
        }
    }

}
