using System.Windows;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Theme and language before MainWindow exists, so nothing is ever drawn in the wrong one.
        ThemeManager.ApplyAtStart();
        base.OnStartup(e);
    }
}
