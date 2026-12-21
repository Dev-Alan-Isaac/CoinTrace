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
        foreach (int m in AppLock.AutoLockChoices)
            CmbAutoLock.Items.Add(new ComboBoxItem { Tag = m, Content = m == 0 ? Loc.T("Str_Settings_Never") : Loc.F("Str_Settings_Minutes", m) });

        // the page follows the lock while it is open (locked from the title bar, password set or removed, ...)
        Loaded += (_, _) => { AppLock.Instance.Changed += OnLockChanged; Load(); };
        Unloaded += (_, _) => AppLock.Instance.Changed -= OnLockChanged;
    }

    private void OnLockChanged(object? sender, EventArgs e) => Load();

    private void Load()
    {
        _loading = true;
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
