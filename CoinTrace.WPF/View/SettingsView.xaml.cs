using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

public partial class SettingsView : UserControl
{
    private bool _loading;

    public SettingsView()
    {
        InitializeComponent();

        // the page follows the lock while it is open (locked from the title bar, password set or removed, ...)
        Loaded += (_, _) =>
        {
            AppLock.Instance.Changed += OnLockChanged;
            ThemeManager.LanguageChanged += OnLanguageChanged;
            Load();
        };
        Unloaded += (_, _) =>
        {
            AppLock.Instance.Changed -= OnLockChanged;
            ThemeManager.LanguageChanged -= OnLanguageChanged;
        };
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Load();   // texts made in code need to be made again

    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        if (GeneralSection == null || CategoriesSection == null || TypesSection == null || SecuritySection == null || BackupSection == null) return;   // fires while the page is being built
        GeneralSection.Visibility = BtnNavGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CategoriesSection.Visibility = BtnNavCategories.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TypesSection.Visibility = BtnNavTypes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SecuritySection.Visibility = BtnNavSecurity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        BackupSection.Visibility = BtnNavBackup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Each language is shown with its own name, so it can be found even when the app is in a language you can't read.</summary>
    private static string LanguageName(string code) => code == "es" ? "Español" : "English";

    private void CmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbLanguage.SelectedItem is not ComboBoxItem { Tag: string code }) return;
        ThemeManager.SetLanguage(code);
    }

    private void OnLockChanged(object? sender, EventArgs e) => Load();

    private void Load()
    {
        _loading = true;

        CmbLanguage.Items.Clear();
        foreach (string code in ThemeManager.Languages)
            CmbLanguage.Items.Add(new ComboBoxItem { Tag = code, Content = LanguageName(code) });
        CmbLanguage.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeManager.Languages, ThemeManager.CurrentLanguage));

        CmbAutoLock.Items.Clear();
        foreach (int m in AppLock.AutoLockChoices)
            CmbAutoLock.Items.Add(new ComboBoxItem { Tag = m, Content = m == 0 ? Loc.T("Str_Settings_Never") : Loc.F("Str_Settings_Minutes", m) });

        CmbScoreWeight.Items.Clear();
        foreach (int w in ScoreSettings.PunctualityChoices)
            CmbScoreWeight.Items.Add(new ComboBoxItem { Tag = w, Content = Loc.F("Str_Settings_ScoreWeightItem", w, 100 - w) });
        CmbScoreWeight.SelectedIndex = Math.Max(0, Array.IndexOf(ScoreSettings.PunctualityChoices, ScoreSettings.Punctuality));
        CmbScoreBehind.Items.Clear();
        foreach (int b in ScoreSettings.BehindChoices)
            CmbScoreBehind.Items.Add(new ComboBoxItem { Tag = b, Content = Loc.F("Str_Settings_ScoreBehindItem", b) });
        CmbScoreBehind.SelectedIndex = Math.Max(0, Array.IndexOf(ScoreSettings.BehindChoices, ScoreSettings.Behind));

        ChkLentRem.IsChecked = LoanReminders.Enabled;
        LentRemOptions.IsEnabled = LoanReminders.Enabled;
        LentRemOptions.Opacity = LoanReminders.Enabled ? 1 : 0.5;
        CmbLentRemBefore.Items.Clear();
        foreach (int d in LoanReminders.DaysBeforeChoices)
            CmbLentRemBefore.Items.Add(new ComboBoxItem { Tag = d, Content = d == 0 ? Loc.T("Str_Settings_LentRemSameDay") : Loc.F("Str_Settings_LentRemDays", d) });
        CmbLentRemBefore.SelectedIndex = Math.Max(0, Array.IndexOf(LoanReminders.DaysBeforeChoices, LoanReminders.DaysBefore));
        CmbLentRemRepeat.Items.Clear();
        foreach (int r in LoanReminders.RepeatChoices)
            CmbLentRemRepeat.Items.Add(new ComboBoxItem { Tag = r, Content = r == 0 ? Loc.T("Str_Settings_LentRemOnce") : r == 1 ? Loc.T("Str_Settings_LentRemDaily") : Loc.F("Str_Settings_LentRemEvery", r) });
        CmbLentRemRepeat.SelectedIndex = Math.Max(0, Array.IndexOf(LoanReminders.RepeatChoices, LoanReminders.RepeatEvery));

        ChkGoalRem.IsChecked = GoalReminders.Enabled;
        GoalRemOptions.IsEnabled = GoalReminders.Enabled;
        GoalRemOptions.Opacity = GoalReminders.Enabled ? 1 : 0.5;
        CmbGoalRemBefore.Items.Clear();
        foreach (int d in GoalReminders.DaysBeforeChoices)
            CmbGoalRemBefore.Items.Add(new ComboBoxItem { Tag = d, Content = d == 0 ? Loc.T("Str_Settings_LentRemSameDay") : Loc.F("Str_Settings_LentRemDays", d) });
        CmbGoalRemBefore.SelectedIndex = Math.Max(0, Array.IndexOf(GoalReminders.DaysBeforeChoices, GoalReminders.DaysBefore));
        CmbGoalRemRepeat.Items.Clear();
        foreach (int r in GoalReminders.RepeatChoices)
            CmbGoalRemRepeat.Items.Add(new ComboBoxItem { Tag = r, Content = r == 0 ? Loc.T("Str_Settings_LentRemOnce") : r == 1 ? Loc.T("Str_Settings_LentRemDaily") : Loc.F("Str_Settings_LentRemEvery", r) });
        CmbGoalRemRepeat.SelectedIndex = Math.Max(0, Array.IndexOf(GoalReminders.RepeatChoices, GoalReminders.RepeatEvery));

        ChkUpdates.IsChecked = UpdateSettings.Enabled;
        TxtUpdateResult.Text = Loc.F("Str_Settings_UpdateCurrent", UpdateCheck.CurrentVersion);
        LoadInstall();
        ChkReminders.IsChecked = Reminders.Enabled;
        ChkMinimizeTray.IsChecked = TrayManager.MinimizeToTray;
        ChkCloseTray.IsChecked = TrayManager.CloseToTray;

        CmbCurrency.Items.Clear();
        foreach (var (code, symbol) in Preferences.Currencies)
            CmbCurrency.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });
        CmbCurrency.SelectedIndex = Math.Max(0, Preferences.Currencies.Select(c => c.Code).ToList().IndexOf(Preferences.Currency));
        BtnRemoveCurrency.Visibility = Preferences.Currencies.Any(c => Preferences.IsCustom(c.Code)) ? Visibility.Visible : Visibility.Collapsed;
        RdoMetric.IsChecked = Preferences.Units == Preferences.Metric;
        RdoImperial.IsChecked = Preferences.Units == Preferences.Imperial;

        var l = AppLock.Instance;
        bool has = l.HasPassword;

        TxtPasswordState.Text = Loc.T(has ? "Str_Settings_PasswordOn" : "Str_Settings_PasswordOff");
        PasswordState.SetResourceReference(Border.BackgroundProperty, has ? "StatusSuccessBg" : "StatusWarningBg");
        IconPasswordState.SetResourceReference(MaterialDesignThemes.Wpf.PackIcon.ForegroundProperty, has ? "StatusSuccessFg" : "StatusWarningFg");
        TxtPasswordState.SetResourceReference(TextBlock.ForegroundProperty, has ? "StatusSuccessFg" : "StatusWarningFg");
        IconPasswordState.Kind = has ? MaterialDesignThemes.Wpf.PackIconKind.LockCheckOutline : MaterialDesignThemes.Wpf.PackIconKind.LockOpenAlertOutline;

        BtnSetPassword.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        BtnChangePassword.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        BtnRemovePassword.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

        TxtLockNeedsPassword.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        LockOptions.IsEnabled = has;
        LockOptions.Opacity = has ? 1 : 0.5;
        CmbAutoLock.SelectedIndex = Math.Max(0, Array.IndexOf(AppLock.AutoLockChoices, l.AutoLockMinutes));
        ChkLockMinimize.IsChecked = l.LockOnMinimize;
        ChkLockSession.IsChecked = l.LockOnSessionLock;
        _loading = false;
    }

    // =================================================================
    //  Currency and units (nothing uses them yet: the pages read them when they need them)
    // =================================================================

    private void CmbCurrency_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbCurrency.SelectedItem is not ComboBoxItem { Tag: string code }) return;
        Preferences.Currency = code;
        BtnRemoveCurrency.Visibility = Preferences.Currencies.Any(c => Preferences.IsCustom(c.Code)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnAddCurrency_Click(object sender, RoutedEventArgs e)
    {
        TxtNewCode.Clear();
        TxtNewSymbol.Clear();
        TxtCurrencyError.Visibility = Visibility.Collapsed;
        NewCurrencyPanel.Visibility = Visibility.Visible;
        TxtNewCode.Focus();
    }

    private void BtnCancelCurrency_Click(object sender, RoutedEventArgs e) => NewCurrencyPanel.Visibility = Visibility.Collapsed;

    private void BtnSaveCurrency_Click(object sender, RoutedEventArgs e)
    {
        string? problem = Preferences.AddCurrency(TxtNewCode.Text, TxtNewSymbol.Text);
        if (problem != null)
        {
            TxtCurrencyError.Text = Loc.T(problem);
            TxtCurrencyError.Visibility = Visibility.Visible;
            return;
        }
        NewCurrencyPanel.Visibility = Visibility.Collapsed;
        Load();   // the list now has the new currency, and it is the chosen one
    }

    /// <summary>Lists the currencies you added; the one in use is shown but cannot be picked.</summary>
    private void BtnRemoveCurrency_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = BtnRemoveCurrency, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (code, symbol) in Preferences.Currencies.Where(c => Preferences.IsCustom(c.Code)))
        {
            bool inUse = code == Preferences.Currency;
            var item = new MenuItem { Header = inUse ? $"{code}  ({symbol})  ·  {Loc.T("Str_Currency_InUse")}" : $"{code}  ({symbol})", IsEnabled = !inUse };
            item.Click += (_, _) =>
            {
                string? problem = Preferences.RemoveCurrency(code);
                if (problem != null)
                {
                    TxtCurrencyError.Text = Loc.T(problem);
                    TxtCurrencyError.Visibility = Visibility.Visible;
                }
                Load();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Units_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Preferences.Units = RdoImperial.IsChecked == true ? Preferences.Imperial : Preferences.Metric;
    }

    // =================================================================
    //  Updates
    // =================================================================

    private void ChkUpdates_Click(object sender, RoutedEventArgs e) => UpdateSettings.Enabled = ChkUpdates.IsChecked == true;

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdates.IsEnabled = false;
        TxtUpdateResult.Text = Loc.T("Str_Settings_UpdateChecking");
        var result = await UpdateDialogView.CheckAndAskAsync(Window, userAsked: true);
        TxtUpdateResult.Text = result.Outcome switch
        {
            UpdateCheckOutcome.UpToDate => Loc.F("Str_Settings_UpdateUpToDate", UpdateCheck.CurrentVersion),
            UpdateCheckOutcome.NewVersion => Loc.F("Str_Settings_UpdateFound", result.Release!.Version),
            _ => Loc.T("Str_Settings_UpdateFailed"),
        };
        BtnCheckUpdates.IsEnabled = true;
    }

    // =================================================================
    //  Installation
    // =================================================================

    private void LoadInstall()
    {
        string? installed = AppInstaller.InstalledVersion();
        bool canInstall = AppInstaller.IsReleaseCopy && installed == null, canUpdate = AppInstaller.CanUpdateInstalled;
        TxtInstallState.Text =
            AppInstaller.IsInstalledCopy ? Loc.T("Str_Settings_InstallThis")
            : installed != null ? Loc.F("Str_Settings_InstallOther", installed, UpdateCheck.CurrentVersion)
            : Loc.T(canInstall ? "Str_Settings_InstallNone" : "Str_Settings_InstallDev");
        BtnInstall.Content = Loc.T(canUpdate ? "Str_InstallUpdate_Yes" : "Str_Install_Yes");
        BtnInstall.Visibility = canInstall || canUpdate ? Visibility.Visible : Visibility.Collapsed;
        BtnUninstall.Visibility = AppInstaller.IsInstalledCopy ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Installs this copy (or updates the older installed one), then closes and opens the installed copy.</summary>
    private void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        var window = AppInstaller.InstalledVersion() is { } installed
            ? InstallWindow.ForUpdate(installed, UpdateCheck.CurrentVersion, atStart: false)
            : InstallWindow.ForInstall(atStart: false);
        window.Owner = Window;
        window.ShowDialog();
        if (window.InstalledExe is { } exe) ((App)Application.Current).ExitAndThen(() => AppInstaller.Launch(exe));
        else LoadInstall();
    }

    private void BtnUninstall_Click(object sender, RoutedEventArgs e)
    {
        if (InstallWindow.ConfirmUninstall(Window)) ((App)Application.Current).ExitAndThen(AppInstaller.Uninstall);
    }

    // =================================================================
    //  Borrower score
    // =================================================================

    private void CmbScoreWeight_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbScoreWeight.SelectedItem is ComboBoxItem { Tag: int w }) ScoreSettings.Punctuality = w;
    }

    private void CmbScoreBehind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbScoreBehind.SelectedItem is ComboBoxItem { Tag: int b }) ScoreSettings.Behind = b;
    }

    private void BtnScoreReset_Click(object sender, RoutedEventArgs e)
    {
        ScoreSettings.Reset();
        _loading = true;
        CmbScoreWeight.SelectedIndex = Array.IndexOf(ScoreSettings.PunctualityChoices, ScoreSettings.DefaultPunctuality);
        CmbScoreBehind.SelectedIndex = Array.IndexOf(ScoreSettings.BehindChoices, ScoreSettings.DefaultBehind);
        _loading = false;
    }

    // =================================================================
    //  System tray
    // =================================================================

    private void ChkMinimizeTray_Click(object sender, RoutedEventArgs e) => TrayManager.MinimizeToTray = ChkMinimizeTray.IsChecked == true;

    private void ChkCloseTray_Click(object sender, RoutedEventArgs e) => TrayManager.CloseToTray = ChkCloseTray.IsChecked == true;

    // =================================================================
    //  Reminders
    // =================================================================

    private void ChkReminders_Click(object sender, RoutedEventArgs e) => Reminders.Enabled = ChkReminders.IsChecked == true;

    private void BtnTestReminder_Click(object sender, RoutedEventArgs e)
    {
        bool shown = Reminders.Show(Loc.T("Str_App_Title"), Loc.T("Str_Settings_RemindersTestBody"));
        TxtReminderResult.Text = Loc.T("Str_Settings_RemindersBlocked");
        TxtReminderResult.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
    }

    // =================================================================
    //  Lent reminders
    // =================================================================

    private void ChkLentRem_Click(object sender, RoutedEventArgs e)
    {
        LoanReminders.Enabled = ChkLentRem.IsChecked == true;
        LentRemOptions.IsEnabled = LoanReminders.Enabled;
        LentRemOptions.Opacity = LoanReminders.Enabled ? 1 : 0.5;
    }

    private void CmbLentRemBefore_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbLentRemBefore.SelectedItem is ComboBoxItem { Tag: int d }) LoanReminders.DaysBefore = d;
    }

    private void CmbLentRemRepeat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbLentRemRepeat.SelectedItem is ComboBoxItem { Tag: int r }) LoanReminders.RepeatEvery = r;
    }

    /// <summary>Shows now whatever would be reminded today, even what was already reminded, and says how many there were.</summary>
    private async void BtnLentRemNow_Click(object sender, RoutedEventArgs e)
    {
        int count = await Task.Run(() => LoanReminders.Check(force: true));
        TxtLentRemResult.Text = count == 0 ? Loc.T("Str_Settings_LentRemNone") : Loc.F("Str_Settings_LentRemSent", count);
        TxtLentRemResult.Visibility = Visibility.Visible;
    }

    private void ChkGoalRem_Click(object sender, RoutedEventArgs e)
    {
        GoalReminders.Enabled = ChkGoalRem.IsChecked == true;
        GoalRemOptions.IsEnabled = GoalReminders.Enabled;
        GoalRemOptions.Opacity = GoalReminders.Enabled ? 1 : 0.5;
    }

    private void CmbGoalRemBefore_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbGoalRemBefore.SelectedItem is ComboBoxItem { Tag: int d }) GoalReminders.DaysBefore = d;
    }

    private void CmbGoalRemRepeat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && CmbGoalRemRepeat.SelectedItem is ComboBoxItem { Tag: int r }) GoalReminders.RepeatEvery = r;
    }

    /// <summary>Shows now whatever would be reminded today, even what was already reminded, and says how many there were.</summary>
    private async void BtnGoalRemNow_Click(object sender, RoutedEventArgs e)
    {
        int count = await Task.Run(() => GoalReminders.Check(force: true));
        TxtGoalRemResult.Text = count == 0 ? Loc.T("Str_Settings_GoalRemNone") : Loc.F("Str_Settings_GoalRemSent", count);
        TxtGoalRemResult.Visibility = Visibility.Visible;
    }

    // =================================================================
    //  Locking options
    // =================================================================

    private void CmbAutoLock_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbAutoLock.SelectedItem is not ComboBoxItem { Tag: int minutes }) return;
        AppLock.Instance.SetAutoLockMinutes(minutes);
    }

    private void ChkLockMinimize_Click(object sender, RoutedEventArgs e) => AppLock.Instance.SetLockOnMinimize(ChkLockMinimize.IsChecked == true);

    private void ChkLockSession_Click(object sender, RoutedEventArgs e) => AppLock.Instance.SetLockOnSessionLock(ChkLockSession.IsChecked == true);

    // =================================================================
    //  Password (each button opens the password card in the window's modal layer)
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private static string? CheckNew(char[] password, char[] again)
    {
        if (password.Length < AppLock.MinPasswordLength) return Loc.F("Str_Pwd_TooShort", AppLock.MinPasswordLength);
        if (!password.AsSpan().SequenceEqual(again)) return Loc.T("Str_Pwd_Mismatch");
        return null;
    }

    private void BtnSetPassword_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new PasswordDialogView(
            Loc.T("Str_Pwd_SetTitle"), Loc.F("Str_Pwd_SetIntro", AppLock.MinPasswordLength),
            [Loc.T("Str_Pwd_New"), Loc.T("Str_Pwd_Confirm")],
            async typed =>
            {
                string? problem = CheckNew(typed[0], typed[1]);
                if (problem != null) return problem;
                await AppLock.Instance.SetPasswordAsync(typed[0]);
                return null;
            }, close));

    private void BtnChangePassword_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new PasswordDialogView(
            Loc.T("Str_Pwd_ChangeTitle"), Loc.F("Str_Pwd_SetIntro", AppLock.MinPasswordLength),
            [Loc.T("Str_Pwd_Current"), Loc.T("Str_Pwd_New"), Loc.T("Str_Pwd_Confirm")],
            async typed =>
            {
                if (!await AppLock.Instance.VerifyAsync(typed[0])) return Loc.T("Str_Pwd_WrongCurrent");
                string? problem = CheckNew(typed[1], typed[2]);
                if (problem != null) return problem;
                await AppLock.Instance.SetPasswordAsync(typed[1]);
                return null;
            }, close));

    private void BtnRemovePassword_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new PasswordDialogView(
            Loc.T("Str_Pwd_RemoveTitle"), Loc.T("Str_Pwd_RemoveIntro"),
            [Loc.T("Str_Pwd_Current")],
            async typed =>
            {
                if (!await AppLock.Instance.VerifyAsync(typed[0])) return Loc.T("Str_Pwd_WrongCurrent");
                AppLock.Instance.RemovePassword();
                return null;
            }, close));
}
