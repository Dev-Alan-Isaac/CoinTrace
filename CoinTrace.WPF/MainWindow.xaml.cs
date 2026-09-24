using CoinTrace.WPF.Services;
using CoinTrace.WPF.View;
using MaterialDesignThemes.Wpf;
using Smart_Tools.WPF.Views;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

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

        // Sections without a real page yet show a placeholder. When the real
        // view exists, replace the PlaceholderView with it - that's the only
        // change needed, the nav wiring below already points here.
        private readonly UIElement _depositsView = new PlaceholderView(
            "Deposits",
            "Track money coming in - savings, deposits and collections - alongside your loans.",
            PackIconKind.BankTransferIn);

        private readonly UIElement _expensesView = new PlaceholderView(
            "Expenses",
            "Log your own spending and see where your money goes each month.",
            PackIconKind.CartOutline);

        private readonly UIElement _savingsView = new PlaceholderView(
            "Savings",
            "Set savings goals and track how close you are to each one.",
            PackIconKind.PiggyBankOutline);

        private readonly UIElement _reportsView = new PlaceholderView(
            "Reports",
            "Totals and trends across your loans, payments, expenses and savings.",
            PackIconKind.ChartBar);

        private readonly UIElement _settingsView = new PlaceholderView(
            "Settings",
            "Use the sun / moon button at the top of the sidebar to switch between light and dark theme.",
            PackIconKind.Cog);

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

            _memorialView.BackRequested += MemorialView_BackRequested;

            _navButtonForView[_borrowerView] = BtnBorrower;
            _navButtonForView[_loansView] = BtnLoans;
            _navButtonForView[_depositsView] = BtnDeposits;
            _navButtonForView[_expensesView] = BtnExpenses;
            _navButtonForView[_savingsView] = BtnSavings;
            _navButtonForView[_reportsView] = BtnReports;
            _navButtonForView[_settingsView] = BtnSettings;

            // Reopen the page that was open last time (Borrowers on first run).
            // Setting IsChecked raises Checked, which does the actual navigation.
            var startPage = _navButtonForView.Values.FirstOrDefault(b => b.Name == AppSettingsStore.LastPage)
                            ?? BtnBorrower;
            startPage.IsChecked = true;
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

        private void UpdateThemeToggleIcon()
        {
            // Sun while dark (click for light), moon while light (click for dark).
            IconThemeToggle.Kind = ThemeManager.CurrentTheme == AppSettingsStore.ThemeDark
                ? PackIconKind.WeatherSunny
                : PackIconKind.WeatherNight;
        }

        // ================================================================ sidebar navigation
        //
        // These are wired to each RadioButton's Checked event (the "_Click"
        // names come from the XAML). Checked only fires when a button goes
        // from unchecked to checked, so re-clicking the current page is a no-op.

        private void BtnBorrower_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_borrowerView, "Borrowers");

        private void BtnLoans_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_loansView, "Loans");

        private void BtnDeposits_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_depositsView, "Deposits");

        private void BtnExpenses_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_expensesView, "Expenses");

        private void BtnSavings_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_savingsView, "Savings");

        private void BtnReports_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_reportsView, "Reports");

        private void BtnSettings_Click(object sender, RoutedEventArgs e) => NavigateFromSidebar(_settingsView, "Settings");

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
            NavigateTo(_contactDeveloperView, "Contact Developer");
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
            NavigateTo(_memorialView, "Memorial");
        }

        private void MemorialView_BackRequested(object? sender, EventArgs e)
        {
            // Nothing recorded (Memorial was somehow the first page) - fall back to Borrowers.
            if (_previousView == null || ReferenceEquals(_previousView, _memorialView))
            {
                BtnBorrower.IsChecked = true;
                if (!ReferenceEquals(MainContentArea.Content, _borrowerView))
                    NavigateTo(_borrowerView, "Borrowers");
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

            MainContentArea.Content = view;
            TxtBreadcrumbActive.Text = label;
        }
    }
}
