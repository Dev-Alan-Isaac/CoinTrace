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

    /// <summary>A page you can open from the sidebar, the title bar or the search. A null Create is the empty Home.</summary>
    private sealed record PageEntry(string TitleKey, PackIconKind Icon, RadioButton? Button, Func<UIElement?> Create);

    /// <summary>One line in the search suggestions.</summary>
    private sealed record SearchHit(PageEntry Page, string Name)
    {
        public PackIconKind Icon => Page.Icon;
    }

    private readonly List<PageEntry> _pages;

    public MainWindow()
    {
        InitializeComponent();
        _pages =
        [
            new("Str_Main_Home", PackIconKind.HomeOutline, BtnHome, () => null),
            new("Str_Nav_Borrowers", PackIconKind.AccountMultipleOutline, BtnBorrowers, () => new BorrowersView()),
            new("Str_Nav_Lent", PackIconKind.HandCoinOutline, BtnLent, () => new LentView()),
            new("Str_Nav_Reports", PackIconKind.ChartBoxOutline, BtnReports, () => new ReportsView()),
            new("Str_Nav_Deposits", PackIconKind.CashMultiple, BtnDeposits, () => new DepositsView()),
            new("Str_Nav_Expenses", PackIconKind.CartOutline, BtnExpenses, () => new ExpensesView()),
            new("Str_Nav_Budgets", PackIconKind.WalletOutline, BtnBudgets, () => new BudgetsView()),
            new("Str_Nav_Accounts", PackIconKind.BankOutline, BtnAccounts, () => new AccountsView()),
            new("Str_Nav_Goals", PackIconKind.BullseyeArrow, BtnGoals, () => new GoalsView()),
            new("Str_Nav_Calculator", PackIconKind.CalculatorVariantOutline, BtnCalculator, () => new CalculatorView()),
            new("Str_Nav_LoanCalculator", PackIconKind.BankTransfer, BtnLoanCalculator, () => new LoanCalculatorView()),
            new("Str_Nav_VehicleCalculator", PackIconKind.CarOutline, BtnVehicleCalculator, () => new VehicleCalculatorView()),
            new("Str_Nav_HouseholdCalculator", PackIconKind.HomeLightningBolt, BtnHouseholdCalculator, () => new HouseholdCalculatorView()),
            new("Str_Nav_ConstructionCalculator", PackIconKind.HammerWrench, BtnConstructionCalculator, () => new ConstructionCalculatorView()),
            new("Str_Nav_Debts", PackIconKind.CreditCardClockOutline, BtnDebts, () => new DebtsView()),
            new("Str_Shell_Contact", PackIconKind.EmailOutline, null, () => new ContactDeveloperView()),
            new("Str_Nav_Settings", PackIconKind.CogOutline, BtnSettings, () => new SettingsView()),
        ];
        ThemeManager.ThemeChanged += (_, _) => UpdateThemeToggleIcon();
        UpdateThemeToggleIcon();
        Window_StateChanged(null, EventArgs.Empty);   // the window starts maximized

        AppLock.Instance.Changed += (_, _) => UpdateLockUi();
        AppLock.Instance.Attach(this);
        UpdateLockUi();   // with a password set the app starts locked
        ContentRendered += (_, _) => CheckForUpdatesAtStart();
    }

    // =================================================================
    //  New version
    // =================================================================

    /// <summary>A card may be shown by itself now: the window is on screen, not locked, and no other card is open.</summary>
    public bool CanShowPrompt =>
        IsVisible && WindowState != WindowState.Minimized && !AppLock.Instance.IsLocked && ModalHost.Visibility != Visibility.Visible;

    /// <summary>At most once a day, asks GitHub for a newer version. Waits until the app is unlocked and on screen, so the question is never missed.</summary>
    private async void CheckForUpdatesAtStart()
    {
        if (!UpdateSettings.Enabled || !UpdateCheck.IsDue(UpdateSettings.LastCheckUtc, DateTime.UtcNow)) return;
        do await Task.Delay(TimeSpan.FromSeconds(8));   // also lets the start finish first
        while (!CanShowPrompt);
        if (UpdateSettings.Enabled) await UpdateDialogView.CheckAndAskAsync(this, userAsked: false);
    }

    // =================================================================
    //  Custom title bar (WindowChrome)
    // =================================================================

    private void BtnWinMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnWinMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void BtnWinClose_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>With "keep running when closed" the close button only hides the window to the tray.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (TrayManager.OnClosing(this)) e.Cancel = true;
        base.OnClosing(e);
    }

    /// <summary>
    /// A maximized WindowChrome window overflows the screen by its resize frame, so pull the content back in
    /// by the same amount, and swap the maximize/restore glyph.
    /// </summary>
    private void Window_StateChanged(object? sender, EventArgs e)
    {
        TrayManager.RememberState(this);
        if (WindowState == WindowState.Minimized) TrayManager.OnMinimized(this);
        bool maximized = WindowState == WindowState.Maximized;
        RootGrid.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        BtnWinMaximize.Content = maximized ? "\uE923" : "\uE922";
    }

    /// <summary>
    /// The search sits in the exact middle of the title bar, whatever the page name is. Its width depends only on the window width,
    /// and the page name in the title bar gets what is left between it and the search.
    /// </summary>
    private void TitleBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        const double sideReserve = 330;   // what the window buttons and their neighbours need on the right
        double width = Math.Max(44, Math.Min(360, TitleBar.ActualWidth - 2 * sideReserve - 16));
        SearchBox.Width = width;
        SearchKeyChip.Visibility = width >= 300 ? Visibility.Visible : Visibility.Collapsed;
        TxtSearch.Visibility = width >= 120 ? Visibility.Visible : Visibility.Collapsed;
        TxtSearchHint.Visibility = width >= 120 && TxtSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        double fixedLeft = TitleLeft.ActualWidth - (BreadcrumbPanel.Visibility == Visibility.Visible ? TxtBreadcrumbActive.ActualWidth : 0);
        double room = TitleBar.ActualWidth / 2 - width / 2 - 12 - fixedLeft;
        BreadcrumbPanel.Visibility = room >= 70 ? Visibility.Visible : Visibility.Collapsed;
        TxtBreadcrumbActive.MaxWidth = Math.Min(320, Math.Max(0, room));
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
            CloseSearchResults();
            ShowMemorial();
            return;
        }

        UpdateSearchResults();
    }

    /// <summary>Lists the pages whose name has the typed text in it (in the current language), best matches (starting with it) first.</summary>
    private void UpdateSearchResults()
    {
        string text = TxtSearch.Text.Trim();
        if (text.Length == 0 || AppLock.Instance.IsLocked)
        {
            CloseSearchResults();
            return;
        }

        var hits = _pages
            .Select(p => new SearchHit(p, Loc.T(p.TitleKey)))
            .Where(h => h.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(h => h.Name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        if (hits.Count == 0)
        {
            CloseSearchResults();
            return;
        }

        SearchResults.ItemsSource = hits;
        SearchResults.SelectedIndex = 0;
        SearchPopupCard.Width = Math.Max(SearchBox.ActualWidth, 240) + 16;
        SearchPopup.IsOpen = true;
    }

    private void CloseSearchResults() => SearchPopup.IsOpen = false;

    private void TxtSearch_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CloseSearchResults();

    private void TxtSearch_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SearchPopup.IsOpen) return;
        switch (e.Key)
        {
            case Key.Down:
                SearchResults.SelectedIndex = Math.Min(SearchResults.Items.Count - 1, SearchResults.SelectedIndex + 1);
                e.Handled = true;
                break;
            case Key.Up:
                SearchResults.SelectedIndex = Math.Max(0, SearchResults.SelectedIndex - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                OpenSearchHit(SearchResults.SelectedItem as SearchHit);
                e.Handled = true;
                break;
            case Key.Escape:
                CloseSearchResults();
                e.Handled = true;
                break;
        }
    }

    private void SearchResults_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindListBoxItem(d)?.DataContext is SearchHit hit) OpenSearchHit(hit);
    }

    private static ListBoxItem? FindListBoxItem(DependencyObject d)
    {
        while (d != null && d is not ListBoxItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private void OpenSearchHit(SearchHit? hit)
    {
        if (hit == null) return;
        TxtSearch.Clear();
        CloseSearchResults();
        OpenPage(hit.Page);
        Keyboard.ClearFocus();
    }

    // =================================================================
    //  Pages (Home is empty for now)
    // =================================================================

    /// <summary>Every sidebar and title bar page button comes here; the table says which page it opens.</summary>
    private void NavButton_Click(object sender, RoutedEventArgs e)
        => OpenPage(_pages.First(p => ReferenceEquals(p.Button, sender)));

    /// <summary>Opens a page by its title key (for example "Str_Nav_Debts"), the same as clicking it.</summary>
    public void OpenPage(string titleKey) => OpenPage(_pages.First(p => p.TitleKey == titleKey));

    private void OpenPage(PageEntry page)
    {
        // a page without a sidebar/title button (Contact) leaves every button unchecked
        foreach (var p in _pages) if (p.Button != null) p.Button.IsChecked = ReferenceEquals(p, page);
        MainContentArea.Content = page.Create();
        IconActiveTool.Kind = page.Icon;
        TxtBreadcrumbActive.SetResourceReference(TextBlock.TextProperty, page.TitleKey);
    }

    // =================================================================
    //  Lock
    // =================================================================

    private void BtnContactDeveloper_Click(object sender, RoutedEventArgs e) => OpenPage("Str_Shell_Contact");

    private void BtnLock_Click(object sender, RoutedEventArgs e) => AppLock.Instance.Lock();

    /// <summary>Shows or hides the lock screen and the controls that depend on the lock.</summary>
    private void UpdateLockUi()
    {
        var l = AppLock.Instance;
        BtnLock.Visibility = l.HasPassword ? Visibility.Visible : Visibility.Collapsed;
        bool wasLocked = LockScreen.Visibility == Visibility.Visible;
        LockScreen.Visibility = l.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.IsEnabled = !l.IsLocked;
        if (l.IsLocked) CloseSearchResults();
        BtnHome.IsEnabled = !l.IsLocked;
        BtnBorrowers.IsEnabled = !l.IsLocked;
        BtnLent.IsEnabled = !l.IsLocked;
        BtnContactDeveloper.IsEnabled = !l.IsLocked;
        BtnReports.IsEnabled = !l.IsLocked;
        BtnDeposits.IsEnabled = !l.IsLocked;
        BtnExpenses.IsEnabled = !l.IsLocked;
        BtnBudgets.IsEnabled = !l.IsLocked;
        BtnAccounts.IsEnabled = !l.IsLocked;
        BtnGoals.IsEnabled = !l.IsLocked;
        BtnDebts.IsEnabled = !l.IsLocked;
        BtnCalculator.IsEnabled = !l.IsLocked;
        BtnLoanCalculator.IsEnabled = !l.IsLocked;
        BtnVehicleCalculator.IsEnabled = !l.IsLocked;
        BtnHouseholdCalculator.IsEnabled = !l.IsLocked;
        BtnConstructionCalculator.IsEnabled = !l.IsLocked;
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
