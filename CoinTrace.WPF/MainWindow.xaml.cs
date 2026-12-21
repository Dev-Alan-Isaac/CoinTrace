using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Modules;
using CoinTrace.WPF.View;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF;

public partial class MainWindow : Window
{
    private const string MemorialWord = "toxy";

    public MainWindow()
    {
        InitializeComponent();
        ThemeManager.ThemeChanged += (_, _) => UpdateThemeToggleIcon();
        UpdateThemeToggleIcon();
        Window_StateChanged(null, EventArgs.Empty);   // the window starts maximized

        AppLock.Instance.Changed += (_, _) => UpdateLockUi();
        AppLock.Instance.Attach(this);
        UpdateLockUi();   // with a password set the app starts locked
    }

    // =================================================================
    //  Custom title bar (WindowChrome)
    // =================================================================

    private void BtnWinMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnWinMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnWinClose_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// A maximized WindowChrome window overflows the screen by its resize frame, so pull the content back in
    /// by the same amount, and swap the maximize/restore glyph.
    /// </summary>
    private void Window_StateChanged(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootGrid.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        BtnWinMaximize.Content = maximized ? "\uE923" : "\uE922";
    }

    /// <summary>On a narrow window the search shrinks (and loses its Ctrl+K chip) so the window buttons always fit.</summary>
    private void TitleBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double room = TitleBar.ActualWidth - 560;   // what the left side and the right side leave
        double width = Math.Max(44, Math.Min(420, room));
        SearchBox.Width = width;
        SearchKeyChip.Visibility = width >= 300 ? Visibility.Visible : Visibility.Collapsed;
        TxtSearch.Visibility = width >= 120 ? Visibility.Visible : Visibility.Collapsed;
        TxtSearchHint.Visibility = width >= 120 && TxtSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BreadcrumbPanel.Visibility = TitleBar.ActualWidth >= 760 ? Visibility.Visible : Visibility.Collapsed;
    }

    // =================================================================
    //  Theme
    // =================================================================

    private void BtnThemeToggle_Click(object sender, RoutedEventArgs e) => ThemeManager.Toggle();

    /// <summary>Shows what clicking will switch TO: a moon on Light, a sun on Dark.</summary>
    private void UpdateThemeToggleIcon()
        => IconThemeToggle.Kind = ThemeManager.Current == ThemeManager.Light ? PackIconKind.WeatherNight : PackIconKind.WeatherSunny;

    // =================================================================
    //  Search and keys
    // =================================================================

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ModalHost.Visibility == Visibility.Visible)
        {
            CloseModal();
            e.Handled = true;
        }
        else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && ModalHost.Visibility != Visibility.Visible)
        {
            TxtSearch.Focus();
            TxtSearch.SelectAll();
            e.Handled = true;
        }
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtSearchHint.Visibility = TxtSearch.Text.Length == 0 && SearchBox.Width >= 120 ? Visibility.Visible : Visibility.Collapsed;

        // The memorial easter egg: Toxy's name, any case, spaces around ignored.
        if (string.Equals(TxtSearch.Text.Trim(), MemorialWord, StringComparison.OrdinalIgnoreCase))
        {
            TxtSearch.Clear();
            ShowMemorial();
        }
    }

    // =================================================================
    //  Pages (Home is empty for now)
    // =================================================================

    private void BtnHome_Click(object sender, RoutedEventArgs e) => ShowPage(null, PackIconKind.HomeOutline, "Str_Main_Home");

    private void BtnBorrowers_Click(object sender, RoutedEventArgs e) => ShowPage(new BorrowersView(), PackIconKind.AccountMultipleOutline, "Str_Nav_Borrowers");

    private void BtnLent_Click(object sender, RoutedEventArgs e) => ShowPage(new LentView(), PackIconKind.HandCoinOutline, "Str_Nav_Lent");

    private void BtnReports_Click(object sender, RoutedEventArgs e) => ShowPage(new ReportsView(), PackIconKind.ChartBoxOutline, "Str_Nav_Reports");

    private void BtnDeposits_Click(object sender, RoutedEventArgs e) => ShowPage(new DepositsView(), PackIconKind.CashMultiple, "Str_Nav_Deposits");

    private void BtnAccounts_Click(object sender, RoutedEventArgs e) => ShowPage(new AccountsView(), PackIconKind.BankOutline, "Str_Nav_Accounts");

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => ShowPage(new SettingsView(), PackIconKind.CogOutline, "Str_Nav_Settings");

    private void ShowPage(UIElement? page, PackIconKind icon, string titleKey)
    {
        MainContentArea.Content = page;
        IconActiveTool.Kind = icon;
        TxtBreadcrumbActive.SetResourceReference(TextBlock.TextProperty, titleKey);
    }

    // =================================================================
    //  Lock
    // =================================================================

    private void BtnLock_Click(object sender, RoutedEventArgs e) => AppLock.Instance.Lock();

    /// <summary>Shows or hides the lock screen and the controls that depend on the lock.</summary>
    private void UpdateLockUi()
    {
        var l = AppLock.Instance;
        BtnLock.Visibility = l.HasPassword ? Visibility.Visible : Visibility.Collapsed;
        bool wasLocked = LockScreen.Visibility == Visibility.Visible;
        LockScreen.Visibility = l.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.IsEnabled = !l.IsLocked;
        BtnHome.IsEnabled = !l.IsLocked;
        BtnBorrowers.IsEnabled = !l.IsLocked;
        BtnLent.IsEnabled = !l.IsLocked;
        BtnReports.IsEnabled = !l.IsLocked;
        BtnDeposits.IsEnabled = !l.IsLocked;
        BtnAccounts.IsEnabled = !l.IsLocked;
        BtnSettings.IsEnabled = !l.IsLocked;
        BtnLock.IsEnabled = !l.IsLocked;
        if (l.IsLocked && !wasLocked)
        {
            CloseModal();   // a dialog must not stay open over a locked app
            LockScreen.Reset();
        }
    }

    // =================================================================
    //  Modal layer
    // =================================================================

    private void ShowMemorial() => ShowModal(MemorialView.Create(CloseModal, out var focus), focus);

    /// <summary>Shows the card <paramref name="build"/> makes (it is given the action that closes it) over the whole window.</summary>
    public void ShowModalCard(Func<Action, UIElement> build) => ShowModal(build(CloseModal));

    /// <summary>Shows a card over the whole window (title bar included) until <see cref="CloseModal"/>. Esc or a click outside closes it.</summary>
    private void ShowModal(UIElement card, IInputElement? focus = null)
    {
        if (ModalHost.Visibility != Visibility.Visible) ModalState.Opened();
        ModalContent.Content = card;
        ModalHost.Visibility = Visibility.Visible;
        if (focus != null) Dispatcher.BeginInvoke(() => Keyboard.Focus(focus));
    }

    private void CloseModal()
    {
        if (ModalHost.Visibility != Visibility.Visible) return;
        ModalHost.Visibility = Visibility.Collapsed;
        ModalContent.Content = null;   // unloads the card, which stops its animations
        ModalState.Closed();
    }

    private void ModalScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseModal();
}
