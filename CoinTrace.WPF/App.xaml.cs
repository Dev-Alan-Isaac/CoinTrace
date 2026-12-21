using System.IO;
using System.Windows;
using CoinTrace.Core;
using CoinTrace.Core.Data;
using CoinTrace.Core.Lending;
using CoinTrace.WPF.Services;
using CoinTrace.WPF.View;
using CoinTrace.WPF.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CoinTrace.WPF;

public partial class App : Application
{
    /// <summary>The app's data: one SQLite file. Files of older Coin Trace versions in the same folder are never read or changed.</summary>
    public static string DataFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "CoinTrace.db");

    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary>Everything the app uses, wired once. Pages are singletons: they keep their filters while you move around.</summary>
    public static IServiceProvider Build(string dataFile)
    {
        var s = new ServiceCollection();
        s.AddSingleton(new Database(dataFile));
        s.AddSingleton<IClock, SystemClock>();
        s.AddSingleton<LendingStore>();
        s.AddSingleton<SettingsStore>();
        s.AddSingleton<LendingService>();
        s.AddSingleton<AppSettings>();
        s.AddSingleton<DialogHost>();
        s.AddSingleton<LendingActions>();

        s.AddSingleton<HomeViewModel>();
        s.AddSingleton<BorrowersViewModel>();
        s.AddSingleton<LoansViewModel>();
        s.AddSingleton<PaymentsViewModel>();
        s.AddSingleton<SettingsViewModel>();
        s.AddSingleton<MemorialViewModel>();
        s.AddSingleton<ShellViewModel>();
        s.AddSingleton<MainWindow>();
        return s.BuildServiceProvider();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Services = Build(DataFile);
        Services.GetRequiredService<AppSettings>().ApplyAll();   // theme + language before any window is built

        var window = Services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }
}
