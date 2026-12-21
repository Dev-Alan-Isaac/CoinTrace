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
        BackupService.Instance.StartWatching();   // the automatic backup follows the data files
        SessionEnding += (_, _) => TrayManager.Exiting = true;   // Windows is shutting down: do not hide to the tray
        TrayManager.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        BackupService.Instance.Dispose();
        TrayManager.Dispose();
        base.OnExit(e);
    }
}
