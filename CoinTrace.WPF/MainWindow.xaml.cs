using CoinTrace.WPF.Services;
using CoinTrace.WPF.View;
using MaterialDesignThemes.Wpf;
using Smart_Tools.WPF.Views;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoinTrace.WPF
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    ///
    /// Navigation model:
    ///   - Every sidebar RadioButton (GroupName="MainNav") maps to one view.
    ///     Checking it swaps that view into MainContentArea and updates the
    ///     breadcrumb. Views are created once and reused, so each page keeps
    ///     its state (selection, filters, scroll position) when you come back.
    ///   - Contact Developer and the Memorial easter egg are NOT in the nav
    ///     group. Opening them clears the nav selection, so clicking the page
    ///     you came from works again (a RadioButton that's already checked
    ///     doesn't raise Checked a second time).
    ///   - Memorial's back button returns to whatever was on screen before,
    ///     and re-highlights that page's sidebar entry.
    ///   - The last sidebar page and the theme are remembered in
    ///     AppSettingsStore, so the app reopens the way it was left.
    ///
    /// Privacy and safety:
    ///   - With a PIN set (Settings > PIN lock), the window opens locked, can be
    ///     locked with the sidebar button or Ctrl+L, and locks itself after the
    ///     chosen idle time. While locked the pages are hidden, not just covered.
    ///   - Once a day, on start, BackupService makes an automatic backup.
    /// </summary>
    public partial class MainWindow : Window
    {

        // ---------------- Memorial easter egg ----------------
        // Not linked from any visible button - clicking the app title
        // this many times in a row, each click within the reset window
        // of the last, quietly opens the memorial page. Any pause longer
        // than the window, or any other navigation click in between,
        // resets the count back to zero.
        private const int MemorialEasterEggClickCount = 7;
        private static readonly TimeSpan MemorialEasterEggResetWindow = TimeSpan.FromSeconds(3);
        private int _titleClickCount;
        private DateTime _lastTitleClickTime;

        // Remembers whatever was on screen right before Memorial was opened,
        // so its back button can return there instead of always landing on
        // a fixed default page.
        private UIElement? _previousView;
        private string? _previousLabel;

        // ---------------- Views ----------------
        // Created once, reused on every visit.
        private readonly MemorialView _memorialView = new MemorialView();
        private readonly ContactDeveloperView _contactDeveloperView = new ContactDeveloperView();
        private readonly BorrowerView _borrowerView = new BorrowerView();
        private readonly LoansView _loansView = new LoansView();

        private readonly DepositsView _depositsView = new DepositsView();

        private readonly ExpensesView _expensesView = new ExpensesView();

        private readonly SavingsView _savingsView = new SavingsView();
        private readonly IncomeView _incomeView = new IncomeView();
        private readonly AccountsView _accountsView = new AccountsView();
        private readonly DebtsView _debtsView = new DebtsView();
        private readonly NetWorthView _netWorthView = new NetWorthView();
        private readonly CalculatorsView _calcHomeView = new CalculatorsView(CalcGroup.HomeConstruction);
        private readonly CalculatorsView _calcLoansView = new CalculatorsView(CalcGroup.LoansMoney);
        private readonly CalculatorsView _calcVehiclesView = new CalculatorsView(CalcGroup.Vehicles);
        private readonly CalculatorsView _calcHouseholdView = new CalculatorsView(CalcGroup.Household);
        private readonly ProjectsView _projectsView = new ProjectsView();

        private readonly PersonalReport _reportsView = new PersonalReport();
        private readonly LendReport _lendReportView = new LendReport();

        private readonly SettingsView _settingsView = new SettingsView();

        // ---------------- Lock ----------------
        private bool _isLocked;
        private bool _unlockThrottled;   // throttle message is on screen
        private DateTime _lastInput = DateTime.Now;
        private readonly DispatcherTimer _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        private readonly DispatcherTimer _retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        // ---------------- Formats ----------------
        // Bumped when Settings changes the currency symbol or date format; a page
        // shown at an older version gets its lists redrawn when it's shown again.
        private int _formatVersion;
        private readonly Dictionary<UIElement, int> _formatVersionShown = new Dictionary<UIElement, int>();

        static MainWindow()
        {
            // WPF formats bound text (and date pickers) as en-US unless told otherwise.
            // Use the Windows region settings instead, same as the rest of the app.
            try
            {
                FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                    new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MainWindow] Couldn't set the UI language: {ex.Message}");
            }
        }

        // Which sidebar entry owns which view - used to re-highlight the right
        // entry when Memorial's back button returns to a page.
        private readonly Dictionary<UIElement, RadioButton> _navButtonForView = new Dictionary<UIElement, RadioButton>();

        public MainWindow()
        {
            // Apply the saved theme before the window builds its visuals, so it
            // opens in the right colors instead of flashing the default first.
            ThemeManager.Apply(AppSettingsStore.Theme);

            InitializeComponent();
            UpdateThemeToggleIcon();

            Closing += MainWindow_Closing;
            Closed += MainWindow_Closed;
            Loaded += MainWindow_Loaded;

            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            Fmt.FormatChanged += Fmt_FormatChanged;
            LanguageManager.LanguageChanged += Fmt_FormatChanged;   // pages rebuild code-set text when shown again
            PinService.Instance.PinChanged += Pin_PinChanged;
            ToolsNavigation.Requested += ToolsNavigation_Requested;
            PinService.Instance.LockRequested += Pin_LockRequested;

            // Ctrl+L locks right away (when a PIN is set).
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control && !_isLocked && PinService.Instance.HasPin)
                {
                    Lock();
                    e.Handled = true;
                }
            };

            // Idle auto-lock: any key or mouse input counts as activity.
            InputManager.Current.PreProcessInput += InputManager_PreProcessInput;
            _idleTimer.Tick += IdleTimer_Tick;
            _retryTimer.Tick += (s, e) => UpdateRetryCountdown();

            // Locked from the very first frame, so no data flashes up before the PIN.
            UpdateLockButton();
            if (PinService.Instance.HasPin)
                Lock();

            _memorialView.BackRequested += MemorialView_BackRequested;

            _navButtonForView[_borrowerView] = BtnBorrower;
            _navButtonForView[_loansView] = BtnLoans;
            _navButtonForView[_depositsView] = BtnDeposits;
            _navButtonForView[_lendReportView] = BtnLendReport;
            _navButtonForView[_expensesView] = BtnExpenses;
            _navButtonForView[_savingsView] = BtnSavings;
            _navButtonForView[_incomeView] = BtnIncome;
            _navButtonForView[_accountsView] = BtnAccounts;
            _navButtonForView[_debtsView] = BtnDebts;
            _navButtonForView[_netWorthView] = BtnNetWorth;
            _navButtonForView[_calcHomeView] = BtnCalcHome;
            _navButtonForView[_calcLoansView] = BtnCalcLoans;
            _navButtonForView[_calcVehiclesView] = BtnCalcVehicles;
            _navButtonForView[_calcHouseholdView] = BtnCalcHousehold;
            _navButtonForView[_projectsView] = BtnProjects;
            _navButtonForView[_reportsView] = BtnReports;
            _navButtonForView[_settingsView] = BtnSettings;

            // Reopen the page that was open last time (Borrowers on first run).
            // Setting IsChecked raises Checked, which does the actual navigation.
            var startPage = _navButtonForView.Values.FirstOrDefault(b => b.Name == AppSettingsStore.LastPage)
                            ?? BtnBorrower;
            startPage.IsChecked = true;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _idleTimer.Start();

            // Once a day: back up the data files. Runs after the window is up so it
            // never delays opening; never throws (a failed backup is only logged).
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => BackupService.Instance.RunAutoBackupIfDue()));

            // Once a month (the latest value in the month is kept): record net worth,
            // so the Net Worth chart grows even if that page is never opened. Never throws.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(Finance.RecordMonthlySnapshot));
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            // Static events would otherwise keep this window alive.
            ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
            Fmt.FormatChanged -= Fmt_FormatChanged;
            LanguageManager.LanguageChanged -= Fmt_FormatChanged;
            PinService.Instance.PinChanged -= Pin_PinChanged;
            ToolsNavigation.Requested -= ToolsNavigation_Requested;
            PinService.Instance.LockRequested -= Pin_LockRequested;
            InputManager.Current.PreProcessInput -= InputManager_PreProcessInput;
            _idleTimer.Stop();
            _retryTimer.Stop();
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            // Borrowers and loans are already saved on every change; this only
            // remembers which page to reopen next time.
            var openPage = _navButtonForView.Values.FirstOrDefault(b => b.IsChecked == true);
            if (openPage != null)
                AppSettingsStore.LastPage = openPage.Name;

            AppSettingsStore.Save();
        }

        private void Window_Closing(object sender, ContextMenuEventArgs e)
        {
            // No custom context-menu-closing behavior yet. (Saving on exit
            // lives in MainWindow_Closing, hooked up in the constructor.)
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // No responsive layout logic needed yet.
        }

        // ================================================================ theme

        private void BtnThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            // A quick toggle only makes sense as a binary switch - if the
            // stored preference is "Match System" (or anything else),
            // treat that the same as "currently light" so the button
            // always has an unambiguous next state to flip to. The full
            // Light/Dark/Match System choice still lives in Settings for
            // anyone who wants that third option back.
            //
            // Flips what's actually on screen (ThemeManager.CurrentTheme), so
            // with "System" the first click always visibly changes something.
            string newTheme = ThemeManager.CurrentTheme == AppSettingsStore.ThemeDark
                ? AppSettingsStore.ThemeLight
                : AppSettingsStore.ThemeDark;

            AppSettingsStore.Theme = newTheme;
            AppSettingsStore.Save();
            ThemeManager.Apply(newTheme);

            UpdateThemeToggleIcon();
        }

        // Theme changed somewhere else (Settings page) - keep the sun/moon in step.
        private void ThemeManager_ThemeChanged(object? sender, EventArgs e) => UpdateThemeToggleIcon();

        private void UpdateThemeToggleIcon()
        {
            // Sun while dark (click for light), moon while light (click for dark).
            var kind = ThemeManager.CurrentTheme == AppSettingsStore.ThemeDark
                ? PackIconKind.WeatherSunny
                : PackIconKind.WeatherNight;
            bool changed = IconThemeToggle.Kind != kind;
            IconThemeToggle.Kind = kind;
            if (changed && IsLoaded) UiMotion.Pop(IconThemeToggle, fromScale: 0.5);
        }

        // ================================================================ sidebar navigation
        //
        // These are wired to each RadioButton's Checked event (the "_Click"
        // names come from the XAML). Checked only fires when a button goes
        // from unchecked to checked, so re-clicking the current page is a no-op.

        private void BtnBorrower_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_borrowerView, Loc.Get("Str_Nav_Borrowers"));

        private void BtnLoans_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_loansView, Loc.Get("Str_Nav_Loans"));

        private void BtnDeposits_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_depositsView, Loc.Get("Str_Nav_Deposits"));

        private void BtnLendReport_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_lendReportView, Loc.Get("Str_Nav_LendingReport"));

        private void BtnExpenses_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_expensesView, Loc.Get("Str_Nav_Expenses"));

        private void BtnSavings_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_savingsView, Loc.Get("Str_Nav_Savings"));

        private void BtnIncome_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_incomeView, Loc.Get("Str_Nav_Income"));

        private void BtnAccounts_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_accountsView, Loc.Get("Str_Nav_Accounts"));

        private void BtnDebts_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_debtsView, Loc.Get("Str_Nav_Debts"));

        private void BtnNetWorth_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_netWorthView, Loc.Get("Str_Nav_NetWorth"));

        private void BtnCalcHome_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_calcHomeView, Loc.Get("Str_Nav_HomeConstruction"));

        private void BtnCalcLoans_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_calcLoansView, Loc.Get("Str_Nav_LoansMoney"));

        private void BtnCalcVehicles_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_calcVehiclesView, Loc.Get("Str_Nav_Vehicles"));

        private void BtnCalcHousehold_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_calcHouseholdView, Loc.Get("Str_Nav_Household"));

        private void BtnProjects_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_projectsView, Loc.Get("Str_Nav_ProjectEstimator"));

        /// <summary>The calculator pages and Projects link to each other.</summary>
        private void ToolsNavigation_Requested(string page)
        {
            UIElement view;
            RadioButton target;
            string label;
            if (page == ToolsNavigation.Projects)
            {
                view = _projectsView; target = BtnProjects; label = Loc.Get("Str_Nav_ProjectEstimator");
            }
            else if (page == ToolsNavigation.Calculators)
            {
                switch (ToolsNavigation.CalculatorGroup)
                {
                    case CalcGroup.LoansMoney: view = _calcLoansView; target = BtnCalcLoans; label = Loc.Get("Str_Nav_LoansMoney"); break;
                    case CalcGroup.Vehicles: view = _calcVehiclesView; target = BtnCalcVehicles; label = Loc.Get("Str_Nav_Vehicles"); break;
                    case CalcGroup.Household: view = _calcHouseholdView; target = BtnCalcHousehold; label = Loc.Get("Str_Nav_Household"); break;
                    default: view = _calcHomeView; target = BtnCalcHome; label = Loc.Get("Str_Nav_HomeConstruction"); break;
                }
            }
            else return;

            if (target.IsChecked == true)
            {
                // Already there - Checked won't fire again.
                NavigateFromSidebar(view, label);
                return;
            }
            target.IsChecked = true;
        }

        private void BtnReports_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_reportsView, Loc.Get("Str_Nav_PersonalReport"));

        private void BtnSettings_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_settingsView, Loc.Get("Str_Nav_Settings"));

        /// <summary>Any real navigation click also breaks an in-progress easter-egg streak.</summary>
        private void NavigateFromSidebar(UIElement view, string label)
        {
            ResetEasterEgg();
            NavigateTo(view, label);
        }

        // ================================================================ off-nav pages

        private void BtnContactDeveloper_Click(object sender, RoutedEventArgs e)
        {
            ResetEasterEgg();
            ClearNavSelection();
            NavigateTo(_contactDeveloperView, Loc.Get("Str_Nav_ContactDeveloper"));
        }

        private void TxtAppTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var now = DateTime.Now;

            // Too slow since the last click - this click starts a new streak.
            if (now - _lastTitleClickTime > MemorialEasterEggResetWindow)
                _titleClickCount = 0;

            _titleClickCount++;
            _lastTitleClickTime = now;

            if (_titleClickCount < MemorialEasterEggClickCount)
                return;

            ResetEasterEgg();

            if (ReferenceEquals(MainContentArea.Content, _memorialView))
                return;   // already there

            ClearNavSelection();
            NavigateTo(_memorialView, Loc.Get("Str_Nav_Memorial"));
        }

        private void MemorialView_BackRequested(object? sender, EventArgs e)
        {
            // Nothing recorded (Memorial was somehow the first page) - fall back to Borrowers.
            if (_previousView == null || ReferenceEquals(_previousView, _memorialView))
            {
                BtnBorrower.IsChecked = true;
                if (!ReferenceEquals(MainContentArea.Content, _borrowerView))
                    NavigateTo(_borrowerView, Loc.Get("Str_Nav_Borrowers"));
                return;
            }

            if (_navButtonForView.TryGetValue(_previousView, out var navButton))
            {
                // A sidebar page: re-check its entry. That raises Checked,
                // which navigates and restores the highlight in one go.
                navButton.IsChecked = true;
            }
            else
            {
                // An off-nav page (e.g. Contact Developer): just put it back.
                NavigateTo(_previousView, _previousLabel ?? string.Empty);
            }
        }

        private void ResetEasterEgg()
        {
            _titleClickCount = 0;
            _lastTitleClickTime = DateTime.MinValue;
        }

        /// <summary>
        /// Unchecks every sidebar entry. Needed when showing a page that isn't in
        /// the nav group - otherwise the old entry stays checked, and clicking it
        /// again wouldn't raise Checked, so you couldn't get back to that page.
        /// </summary>
        private void ClearNavSelection()
        {
            foreach (var navButton in _navButtonForView.Values)
                navButton.IsChecked = false;
        }

        // ================================================================ core

        private void NavigateTo(UIElement view, string label)
        {
            // Capture whatever's currently showing before we replace it, so
            // Memorial's back button has somewhere real to return to.
            if (MainContentArea.Content is UIElement current && !ReferenceEquals(current, view))
            {
                _previousView = current;
                _previousLabel = TxtBreadcrumbActive.Text;
            }

            if (_formatVersionShown.TryGetValue(view, out var shownAt) && shownAt != _formatVersion)
                RedrawLists(view);
            _formatVersionShown[view] = _formatVersion;

            bool changed = !ReferenceEquals(MainContentArea.Content, view);

            MainContentArea.Content = view;
            TxtBreadcrumbActive.Text = label;

            // Page change: the page fades and rises into place, the breadcrumb
            // text follows it, and the dot pops. (No-ops under reduced motion.)
            if (changed && IsLoaded)
            {
                UiMotion.FadeIn(MainContentArea, risePx: 10, durationMs: 240);
                UiMotion.FadeIn(TxtBreadcrumbActive, risePx: 4);
                UiMotion.Pop(BreadcrumbDot);
            }
        }

        // ================================================================ formats

        private void Fmt_FormatChanged(object? sender, EventArgs e)
        {
            _formatVersion++;
            // The page on screen (Settings) is current by definition.
            if (MainContentArea.Content is UIElement current)
                _formatVersionShown[current] = _formatVersion;
        }

        /// <summary>
        /// Makes every grid/list in a page re-create its rows, so amounts and dates
        /// pick up a new currency symbol or date format. (Recycled rows would
        /// otherwise keep the text they were drawn with.) Selection is kept.
        /// </summary>
        private static void RedrawLists(DependencyObject root)
        {
            foreach (var list in FindAll<ItemsControl>(root))
            {
                if (list is ComboBox || list is System.Windows.Controls.Primitives.MenuBase || list.ItemsSource == null) continue;

                var source = list.ItemsSource;
                var selected = (list as System.Windows.Controls.Primitives.Selector)?.SelectedItem;
                list.ItemsSource = null;
                list.ItemsSource = source;
                if (selected != null && list is System.Windows.Controls.Primitives.Selector selector)
                    selector.SelectedItem = selected;
            }
        }

        private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match)
                {
                    yield return match;
                    continue;   // rows inside a grid are re-created anyway
                }
                foreach (var nested in FindAll<T>(child))
                    yield return nested;
            }
        }

        // ================================================================ PIN lock

        private void Pin_PinChanged(object? sender, EventArgs e) => UpdateLockButton();

        private void Pin_LockRequested(object? sender, EventArgs e) => Lock();

        private void BtnLock_Click(object sender, RoutedEventArgs e) => Lock();

        private void UpdateLockButton()
            => BtnLock.Visibility = PinService.Instance.HasPin ? Visibility.Visible : Visibility.Collapsed;

        private void InputManager_PreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            var input = e.StagingItem.Input;
            if (input is KeyboardEventArgs || input is MouseButtonEventArgs || input is MouseWheelEventArgs
                || (input is MouseEventArgs && input.RoutedEvent == Mouse.MouseMoveEvent))
                _lastInput = DateTime.Now;
        }

        private void IdleTimer_Tick(object? sender, EventArgs e)
        {
            int minutes = AppSettingsStore.AutoLockMinutes;
            if (_isLocked || minutes <= 0 || !PinService.Instance.HasPin) return;
            if (DateTime.Now - _lastInput >= TimeSpan.FromMinutes(minutes))
                Lock();
        }

        /// <summary>Shows the lock screen and hides everything behind it.</summary>
        public void Lock()
        {
            if (!PinService.Instance.HasPin || _isLocked) return;
            _isLocked = true;

            SidebarRoot.Visibility = Visibility.Hidden;
            SidebarShadow.Visibility = Visibility.Hidden;
            ContentRoot.Visibility = Visibility.Hidden;
            LockOverlay.Visibility = Visibility.Visible;
            UiMotion.FadeIn(LockOverlay, risePx: 0, durationMs: 200);

            PbUnlock.Clear();
            TxtForgotPin.Visibility = Visibility.Collapsed;
            UpdateRetryCountdown();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => PbUnlock.Focus()));
        }

        private void Unlock()
        {
            _isLocked = false;
            _retryTimer.Stop();
            LockOverlay.Visibility = Visibility.Collapsed;
            SidebarRoot.Visibility = Visibility.Visible;
            SidebarShadow.Visibility = Visibility.Visible;
            ContentRoot.Visibility = Visibility.Visible;
            UiMotion.FadeIn(ContentRoot, risePx: 0, durationMs: 250);
            PbUnlock.Clear();
            TxtUnlockError.Visibility = Visibility.Collapsed;
            _lastInput = DateTime.Now;
        }

        private void BtnUnlock_Click(object sender, RoutedEventArgs e) => TryUnlock();

        private void PbUnlock_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TryUnlock();
                e.Handled = true;
            }
        }

        private void PbUnlock_PreviewTextInput(object sender, TextCompositionEventArgs e)
            => e.Handled = !e.Text.All(char.IsDigit);

        private void TryUnlock()
        {
            var pin = PinService.Instance;
            if (pin.SecondsUntilRetry() > 0)
            {
                UpdateRetryCountdown();
                return;
            }

            if (pin.Verify(PbUnlock.Password))
            {
                Unlock();
                return;
            }

            PbUnlock.Clear();
            PbUnlock.Focus();
            int left = PinService.FreeAttempts - pin.FailedAttempts;
            if (left > 0)
                ShowUnlockError(left == 1 ? Loc.Get("Str_Nav_WrongPinOneTry")
                    : left == 2 ? Loc.Format("Str_Nav_WrongPinTries", left)
                    : Loc.Get("Str_Nav_WrongPin"));
            else
                UpdateRetryCountdown();
        }

        /// <summary>While throttled: "Try again in 27 s", counting down; the box and button are disabled.</summary>
        private void UpdateRetryCountdown()
        {
            int wait = PinService.Instance.SecondsUntilRetry();
            bool waiting = wait > 0;

            PbUnlock.IsEnabled = !waiting;
            BtnUnlock.IsEnabled = !waiting;

            if (waiting)
            {
                _unlockThrottled = true;
                ShowUnlockError(Loc.Format("Str_Nav_TooManyTries", wait));
                if (!_retryTimer.IsEnabled) _retryTimer.Start();
            }
            else
            {
                _retryTimer.Stop();
                if (_unlockThrottled)
                    TxtUnlockError.Visibility = Visibility.Collapsed;
                _unlockThrottled = false;
                if (_isLocked) PbUnlock.Focus();
            }
        }

        private void ShowUnlockError(string message)
        {
            TxtUnlockError.Text = message;
            TxtUnlockError.Visibility = Visibility.Visible;
        }

        private void LinkForgotPin_Click(object sender, RoutedEventArgs e)
        {
            TxtForgotPin.Text = Loc.Format("Str_Nav_ForgotPin", AppSettingsStore.FilePath);
            TxtForgotPin.Visibility = TxtForgotPin.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
