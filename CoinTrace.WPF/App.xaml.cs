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
            base.OnStartup(e);
            // Perform any startup logic here
        }

        protected override void OnExit(ExitEventArgs e)
        {
            base.OnExit(e);
            // Perform any cleanup logic here
        }
    }

}
