using System.Windows;
using CoinTrace.WPF.Modules;
using CoinTrace.WPF.View;

namespace CoinTrace.WPF;

public partial class App : Application
{
    private bool _started;
    private Action? _afterExit;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Theme and language before any window exists, so nothing is ever drawn in the wrong one.
        ThemeManager.ApplyAtStart();
        base.OnStartup(e);

        // Before anything reads the data: a question window must not end the app when it closes.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!InstallChecks(e.Args))
        {
            Shutdown();
            return;
        }
        ShutdownMode = ShutdownMode.OnLastWindowClose;

        _started = true;
        BackupService.Instance.StartWatching();   // the automatic backup follows the data files
        SessionEnding += (_, _) => TrayManager.Exiting = true;   // Windows is shutting down: do not hide to the tray
        TrayManager.Start();
        LoanReminders.Start();   // reminds about lent payments that are due or overdue
        GoalReminders.Start();   // and about goals that are near their date or behind

        // Made here and not with StartupUri, which would open it even when the checks above say to stop.
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    /// <summary>"--uninstall" (from Windows' installed apps), or the offer to install or update. False = this copy stops here.</summary>
    private bool InstallChecks(string[] args)
    {
        if (args.Contains(AppInstaller.UninstallArgument, StringComparer.OrdinalIgnoreCase))
        {
            if (!AppInstaller.IsInstalledCopy) return false;
            if (AppInstaller.IsInstalledCopyRunning()) MessageBox.Show(Loc.T("Str_Install_CloseFirst"), AppInstaller.ProductName);
            else if (InstallWindow.ConfirmUninstall(null)) _afterExit = AppInstaller.Uninstall;
            return false;
        }

        // A release copy opened from its folder offers to install itself (the first time), or to update an older installed copy.
        if (args.Length > 0 || !AppInstaller.IsReleaseCopy || AppInstaller.IsInstalledCopy) return true;
        string? installed = AppInstaller.InstalledVersion();
        if (installed != null && !AppInstaller.CanUpdateInstalled) return true;
        string running = UpdateCheck.CurrentVersion, question = installed == null ? "install" : $"{installed}>{running}";
        if (UpdateSettings.DeclinedInstall == question) return true;
        var window = installed == null ? InstallWindow.ForInstall(atStart: true) : InstallWindow.ForUpdate(installed, running, atStart: true);
        window.ShowDialog();
        if (window.Declined) UpdateSettings.DeclinedInstall = question;
        if (window.InstalledExe is not { } exe) return true;
        _afterExit = () => AppInstaller.Launch(exe);
        return false;
    }

    /// <summary>Closes the app and then runs <paramref name="then"/>, when nothing uses the data any more.</summary>
    public void ExitAndThen(Action then)
    {
        _afterExit = then;
        TrayManager.Exiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_started)
        {
            LoanReminders.Stop();
            GoalReminders.Stop();
            BackupService.Instance.Dispose();
            TrayManager.Dispose();
        }
        base.OnExit(e);
        _afterExit?.Invoke();
    }
}
