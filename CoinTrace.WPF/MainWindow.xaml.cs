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
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoinTrace.WPF
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    ///
    /// Navigation model:
    ///   - The pages and sections come from <see cref="PageCatalog"/>. The sidebar entries are built
    ///     from it (<see cref="BuildNav"/>), together with Home (pinned at the top) and Settings (pinned
    ///     at the bottom), which are in the XAML. Every entry is a RadioButton (GroupName="MainNav")
    ///     whose Tag is the page id; checking it shows that page in MainContentArea and fills the header
    ///     card (icon, section, name). Views are created once and reused, so each page keeps its state.
    ///   - Contact Developer and the Memorial easter egg are NOT in the nav group. Opening them clears
    ///     the nav selection, so clicking the page you came from works again (a RadioButton that is
    ///     already checked doesn't raise Checked a second time).
    ///   - The Back button in the header card returns through a short
    ///     history of the pages visited (<see cref="_history"/>), re-highlighting the sidebar entry.
    ///   - The last sidebar page and the theme are remembered in AppSettingsStore.
    ///
    /// Privacy and safety:
    ///   - With a PIN set (Settings > PIN lock), the window opens locked, can be locked with the header
    ///     button or Ctrl+L, and locks itself after the chosen idle time. While locked the pages are
    ///     hidden, not just covered.
    ///   - Once a day, on start, BackupService makes an automatic backup.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>What the header card shows for a page: its name, section (null = general) and icon.</summary>
        private sealed record PageMeta(string Id, string NameKey, string? Section, PackIconKind Icon);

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

        // ---------------- Views ----------------
        // Created once, reused on every visit.
        private readonly HomeView _homeView = new HomeView();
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

        // ---------------- Pages ----------------
        private const string ContactId = "Contact";
        private const string MemorialId = "Memorial";

        private readonly Dictionary<string, UIElement> _viewById = new Dictionary<string, UIElement>();
        private readonly Dictionary<UIElement, PageMeta> _meta = new Dictionary<UIElement, PageMeta>();

        // Sidebar entries by page id (Home and Settings included; Contact and Memorial are off-nav).
        private readonly Dictionary<string, RadioButton> _navButtonById = new Dictionary<string, RadioButton>();

        // Pages visited before the current one, newest last (the Back button).
        private readonly List<UIElement> _history = new List<UIElement>();
        private const int MaxHistory = 30;
        private bool _goingBack;

        // ---------------- Sidebar ----------------
        private sealed class SectionUi
        {
            public string Section = "";
            public Button Header = null!;
            public StackPanel Items = null!;
            public PackIcon Chevron = null!;
            public bool Collapsed;
        }

        private readonly List<SectionUi> _sectionUis = new List<SectionUi>();
        private readonly List<RadioButton> _allNavButtons = new List<RadioButton>();
        private readonly List<FrameworkElement> _navLabels = new List<FrameworkElement>();
        private bool _isCompact;
        private const double CompactThreshold = 760;

        // ---------------- Undo bar ----------------
        private Action _undoAction;
        private Action _undoDiscard;
        private readonly DispatcherTimer _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };

        // Pages whose Find sidebar state was already restored this run (it is applied once, then the user is in charge).
        private readonly HashSet<string> _sidebarRestored = new HashSet<string>();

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

        public MainWindow()
        {
            // Apply the saved theme before the window builds its visuals, so it
            // opens in the right colors instead of flashing the default first.
            ThemeManager.Apply(AppSettingsStore.Theme);

            InitializeComponent();
            UpdateThemeToggleIcon();
            Window_StateChanged(null, EventArgs.Empty);   // the window starts maximized
            ApplyUiScale();
            AppSettingsStore.UiScaleChanged += AppSettingsStore_UiScaleChanged;

            SourceInitialized += (_, _) => ApplyUiScale();   // the monitor is only known once the window handle exists
            SourceInitialized += (_, _) => GlassWindow.Apply(this, ThemeManager.CurrentTheme == AppSettingsStore.ThemeGlass);
            Closing += MainWindow_Closing;
            Closed += MainWindow_Closed;
            Loaded += MainWindow_Loaded;

            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            Fmt.FormatChanged += Fmt_FormatChanged;
            LanguageManager.LanguageChanged += Fmt_FormatChanged;   // pages rebuild code-set text when shown again
            LanguageManager.LanguageChanged += Language_Changed;    // the header card text follows at once
            PinService.Instance.PinChanged += Pin_PinChanged;
            ToolsNavigation.Requested += ToolsNavigation_Requested;
            PinService.Instance.LockRequested += Pin_LockRequested;
            UndoService.Offered += UndoService_Offered;
            _undoTimer.Tick += (_, _) => HideUndoBar();

            // Ctrl+L locks right away (when a PIN is set).
            PreviewKeyDown += (s, e) =>
            {
                if (AppModal.IsOpen) return;   // an in-app modal owns the keyboard (Esc / Enter / Tab are handled by the modal)
                if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control && !_isLocked && PinService.Instance.HasPin)
                {
                    Lock();
                    e.Handled = true;
                }
                else if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && !_isLocked)
                {
                    // Ctrl+K: the command palette (pages, actions, borrowers)
                    ShowCommandPalette();
                    e.Handled = true;
                }
                else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.OemPlus || e.Key == Key.Add))
                {
                    StepUiScale(+1);   // Ctrl+ +: bigger
                    e.Handled = true;
                }
                else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
                {
                    StepUiScale(-1);   // Ctrl+ -: smaller
                    e.Handled = true;
                }
                else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.D0 || e.Key == Key.NumPad0))
                {
                    AppSettingsStore.UiScalePercent = 100;   // Ctrl+0: normal size
                    AppSettingsStore.Save();
                    e.Handled = true;
                }
                else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && !_isLocked)
                {
                    e.Handled = NewOnThisPage();
                }
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !_isLocked)
                {
                    e.Handled = FocusSearchOnThisPage();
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

            _homeView.PageRequested += OpenPage;

            RegisterPages();
            BuildNav();

            // Reopen the page that was open last time (Home on first run).
            // Setting IsChecked raises Checked, which does the actual navigation.
            string last = AppSettingsStore.LastPage;
            var startPage = _navButtonById.TryGetValue(last, out var saved) ? saved : BtnHome;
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

            // Repeating income (salary): add the copies that came due since the app was last open. Never throws.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    var incomes = IncomeManager.Instance;
                    incomes.EnsureLoaded();
                    if (incomes.GenerateDue(DateTime.Today) > 0) Finance.Refresh();
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Income repeat] {ex.Message}"); }
            }));

            // Once a day: one notification when payments are due or overdue (counts only; never throws).
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(ReminderService.NotifyIfDue));
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            // Static events would otherwise keep this window alive.
            ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
            Fmt.FormatChanged -= Fmt_FormatChanged;
            LanguageManager.LanguageChanged -= Fmt_FormatChanged;
            LanguageManager.LanguageChanged -= Language_Changed;
            PinService.Instance.PinChanged -= Pin_PinChanged;
            ToolsNavigation.Requested -= ToolsNavigation_Requested;
            PinService.Instance.LockRequested -= Pin_LockRequested;
            UndoService.Offered -= UndoService_Offered;
            AppSettingsStore.UiScaleChanged -= AppSettingsStore_UiScaleChanged;
            InputManager.Current.PreProcessInput -= InputManager_PreProcessInput;
            _idleTimer.Stop();
            _retryTimer.Stop();
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            // Borrowers and loans are already saved on every change; this only
            // remembers which page to reopen next time.
            RememberFindSidebar(MainContentArea.Content as FrameworkElement);
            if (_undoAction != null) HideUndoBar();   // an offer still open at exit counts as not undone

            var openPage = _navButtonById.Values.FirstOrDefault(b => b.IsChecked == true);
            if (openPage != null)
                AppSettingsStore.LastPage = (string)openPage.Tag;

            AppSettingsStore.Save();
        }

        // ================================================================ custom title bar (WindowChrome)

        private void BtnWinMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void BtnWinMaximize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void BtnWinClose_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>
        /// A maximized WindowChrome window overflows the screen by its resize frame, so pull the
        /// content back in by the same amount, and swap the maximize/restore glyph.
        /// </summary>
        private void Window_StateChanged(object? sender, EventArgs e)
        {
            bool maximized = WindowState == WindowState.Maximized;
            RootGrid.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            BtnWinMaximize.Content = maximized ? "" : "";
        }

        // ================================================================ narrow windows: icon-only sidebar

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool shouldBeCompact = ActualWidth < CompactThreshold;
            if (shouldBeCompact == _isCompact) return;
            _isCompact = shouldBeCompact;
            ApplySidebarLayout(_isCompact);
        }

        /// <summary>Icon-only sidebar: labels, section headers and the brand text hidden, icons centred.</summary>
        private void ApplySidebarLayout(bool compact)
        {
            SidebarColumn.Width = new GridLength(compact ? 76 : 252);

            var vis = compact ? Visibility.Collapsed : Visibility.Visible;
            BrandTexts.Visibility = vis;
            BrandButtons.Visibility = vis;
            foreach (var label in _navLabels) label.Visibility = vis;
            foreach (var s in _sectionUis)
            {
                s.Header.Visibility = vis;
                s.Items.Visibility = compact || !s.Collapsed ? Visibility.Visible : Visibility.Collapsed;
            }

            BrandArea.Padding = compact ? new Thickness(0, 20, 0, 16) : new Thickness(18, 20, 18, 16);
            BrandStack.Margin = compact ? new Thickness(0) : new Thickness(-10, 0, 0, 0);
            BrandStack.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            BrandBadge.Margin = compact ? new Thickness(0) : new Thickness(0, 0, 10, 0);

            foreach (var button in _allNavButtons)
            {
                button.Padding = compact ? new Thickness(0, 10, 0, 10) : new Thickness(18, 9, 18, 9);
                button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                if (button.Content is StackPanel content)
                    foreach (var icon in content.Children.OfType<PackIcon>())
                        icon.Margin = compact ? new Thickness(0) : new Thickness(0, 0, 10, 0);
            }
        }

        // ================================================================ theme

        private void BtnThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            // Light -> Dark -> Glass -> Light, from what is actually on screen (so with "Match Windows" the first
            // click always visibly changes something). The full choice (and "Match Windows") is in Settings.
            string newTheme = NextTheme(ThemeManager.CurrentTheme);

            AppSettingsStore.Theme = newTheme;
            AppSettingsStore.Save();
            ThemeManager.Apply(newTheme);

            UpdateThemeToggleIcon();
        }

        private static string NextTheme(string current) =>
            current == AppSettingsStore.ThemeLight ? AppSettingsStore.ThemeDark
            : current == AppSettingsStore.ThemeDark ? AppSettingsStore.ThemeGlass
            : AppSettingsStore.ThemeLight;

        // Theme changed (button or Settings page): keep the icon in step and switch the see-through window backdrop on or off.
        private void ThemeManager_ThemeChanged(object? sender, EventArgs e)
        {
            UpdateThemeToggleIcon();
            GlassWindow.Apply(this, ThemeManager.CurrentTheme == AppSettingsStore.ThemeGlass);
        }

        private void UpdateThemeToggleIcon()
        {
            // The icon shows what the next click gives: moon (Dark) while light, blur (Glass) while dark, sun (Light) while glass.
            string next = NextTheme(ThemeManager.CurrentTheme);
            var kind = next == AppSettingsStore.ThemeDark ? PackIconKind.WeatherNight
                     : next == AppSettingsStore.ThemeGlass ? PackIconKind.Blur
                     : PackIconKind.WeatherSunny;
            bool changed = IconThemeToggle.Kind != kind;
            IconThemeToggle.Kind = kind;
            if (changed && IsLoaded) UiMotion.Pop(IconThemeToggle, fromScale: 0.5);
        }

        // ================================================================ pages and sidebar

        /// <summary>Tells the window which view belongs to which page id, and what its header shows.</summary>
        private void RegisterPages()
        {
            void Register(string id, UIElement view, string nameKey, string? section, PackIconKind icon)
            {
                _viewById[id] = view;
                _meta[view] = new PageMeta(id, nameKey, section, icon);
            }

            Register(PageCatalog.HomeId, _homeView, "Str_Main_Home", null, PackIconKind.HomeOutline);
            Register(PageCatalog.SettingsId, _settingsView, "Str_Nav_Settings", null, PackIconKind.Cog);

            var byId = new Dictionary<string, UIElement>
            {
                ["BtnBorrower"] = _borrowerView,
                ["BtnLoans"] = _loansView,
                ["BtnDeposits"] = _depositsView,
                ["BtnLendReport"] = _lendReportView,
                ["BtnIncome"] = _incomeView,
                ["BtnExpenses"] = _expensesView,
                ["BtnSavings"] = _savingsView,
                ["BtnAccounts"] = _accountsView,
                ["BtnDebts"] = _debtsView,
                ["BtnNetWorth"] = _netWorthView,
                ["BtnReports"] = _reportsView,
                ["BtnCalcHome"] = _calcHomeView,
                ["BtnCalcLoans"] = _calcLoansView,
                ["BtnCalcVehicles"] = _calcVehiclesView,
                ["BtnCalcHousehold"] = _calcHouseholdView,
                ["BtnProjects"] = _projectsView,
            };
            foreach (var page in PageCatalog.All)
                Register(page.Id, byId[page.Id], page.NameKey, page.Section, page.Icon);

            // Off-nav pages: they are in _meta (for the header) but have no sidebar entry.
            _meta[_contactDeveloperView] = new PageMeta(ContactId, "Str_Nav_ContactDeveloper", null, PackIconKind.EmailOutline);
            _meta[_memorialView] = new PageMeta(MemorialId, "Str_Nav_Memorial", null, PackIconKind.Flower);
        }

        /// <summary>Builds the collapsible sections and their pages from <see cref="PageCatalog"/>.</summary>
        private void BuildNav()
        {
            _navButtonById[PageCatalog.HomeId] = BtnHome;
            _navButtonById[PageCatalog.SettingsId] = BtnSettings;
            _allNavButtons.Add(BtnHome);
            _allNavButtons.Add(BtnSettings);
            _navLabels.Add(LblHome);
            _navLabels.Add(LblSettings);

            foreach (string section in PageCatalog.Sections)
            {
                var pages = PageCatalog.All.Where(p => p.Section == section).ToList();
                var ui = new SectionUi { Section = section, Items = new StackPanel() };

                // Section header: chevron, title, count. Click folds the section.
                ui.Chevron = new PackIcon { Kind = PackIconKind.ChevronDown, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };

                var title = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                title.SetResourceReference(TextBlock.TextProperty, PageCatalog.SectionTitleKey(section));

                var count = new TextBlock { FontSize = 10.5, Text = pages.Count.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
                Grid.SetColumn(count, 2);

                var headerGrid = new Grid();
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(title, 1);
                headerGrid.Children.Add(ui.Chevron);
                headerGrid.Children.Add(title);
                headerGrid.Children.Add(count);

                ui.Header = new Button { Style = (Style)FindResource("SidebarSectionButtonStyle"), Content = headerGrid };
                ui.Header.Click += (_, _) => SetSectionCollapsed(ui, !ui.Collapsed);

                foreach (var page in pages)
                {
                    var icon = new PackIcon { Kind = page.Icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                    var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                    label.SetResourceReference(TextBlock.TextProperty, page.NameKey);

                    var content = new StackPanel { Orientation = Orientation.Horizontal };
                    content.Children.Add(icon);
                    content.Children.Add(label);

                    var button = new RadioButton
                    {
                        Name = page.Id,
                        Tag = page.Id,
                        GroupName = "MainNav",
                        Style = (Style)FindResource("SidebarNavButtonStyle"),
                        Content = content,
                    };
                    button.SetResourceReference(ToolTipProperty, page.DescKey);
                    button.Checked += NavButton_Checked;

                    ui.Items.Children.Add(button);
                    _navButtonById[page.Id] = button;
                    _allNavButtons.Add(button);
                    _navLabels.Add(label);
                }

                NavPanel.Children.Add(ui.Header);
                NavPanel.Children.Add(ui.Items);
                _sectionUis.Add(ui);

                if (AppSettingsStore.IsSectionCollapsed(section)) SetSectionCollapsed(ui, true);   // folded last time
            }
        }

        private void SetSectionCollapsed(SectionUi ui, bool collapsed)
        {
            ui.Collapsed = collapsed;
            AppSettingsStore.SetSectionCollapsed(ui.Section, collapsed);
            ui.Items.Visibility = collapsed && !_isCompact ? Visibility.Collapsed : Visibility.Visible;
            ui.Chevron.Kind = collapsed ? PackIconKind.ChevronRight : PackIconKind.ChevronDown;
        }

        /// <summary>Every sidebar entry raises this when it becomes checked; its Tag is the page id.</summary>
        private void NavButton_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is not RadioButton { Tag: string id } || !_viewById.TryGetValue(id, out var view)) return;
            ResetEasterEgg();
            if (id != PageCatalog.HomeId && id != PageCatalog.SettingsId) AppSettingsStore.PushRecentPage(id);
            NavigateTo(view);
        }

        // ================================================================ command palette (Ctrl+K)

        private void ShowCommandPalette()
        {
            var actions = new List<PaletteAction>
            {
                new("Str_Palette_NewLoan", PackIconKind.CashPlus, () => OpenAndPressNew("BtnLoans")),
                new("Str_Palette_NewExpense", PackIconKind.CartPlus, () => OpenAndPressNew("BtnExpenses")),
                new("Str_Palette_NewIncome", PackIconKind.CashPlus, () => OpenAndPressNew("BtnIncome")),
                new("Str_Palette_BackupNow", PackIconKind.BackupRestore, BackupNowFromPalette),
                new("Str_Palette_ToggleTheme", PackIconKind.ThemeLightDark, () => BtnThemeToggle_Click(this, new RoutedEventArgs())),
            };
            if (PinService.Instance.HasPin)
                actions.Add(new("Str_Palette_LockApp", PackIconKind.LockOutline, Lock));

            CommandPalette.Show(OpenPage, actions, OpenBorrowerByName);
        }

        /// <summary>Opens a page and presses its "New ..." button once the page is on screen.</summary>
        private void OpenAndPressNew(string pageId)
        {
            OpenPage(pageId);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => NewOnThisPage()));
        }

        /// <summary>Opens Borrowers with the search box filled in, so the borrower is the only row left.</summary>
        private void OpenBorrowerByName(string name)
        {
            OpenPage("BtnBorrower");
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (FocusSearchOnThisPage() && MainContentArea.Content is FrameworkElement page && page.FindName("TxtSearch") is TextBox box)
                    box.Text = name;
            }));
        }

        private void BackupNowFromPalette()
        {
            try
            {
                BackupService.Instance.CreateBackup(BackupService.BackupKind.Manual);
                AppDialog.Show(this, Loc.Get("Str_Palette_BackupDone"), Loc.Get("Str_Palette_BackupNow"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppDialog.Show(this, Loc.Format("Str_Settings_BackupFailed", ex.Message), Loc.Get("Str_Palette_BackupNow"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>Opens a page by id from anywhere (Home tiles, Ctrl+K, links between pages).</summary>
        private void OpenPage(string id)
        {
            if (!_navButtonById.TryGetValue(id, out var button) || !_viewById.TryGetValue(id, out var view)) return;

            if (button.IsChecked == true)
            {
                // Already highlighted (e.g. Home was left through an off-nav page) - Checked won't fire again.
                NavigateTo(view);
                return;
            }
            button.IsChecked = true;
        }

        /// <summary>The calculator pages and Projects link to each other.</summary>
        private void ToolsNavigation_Requested(string page)
        {
            string id;
            if (page == ToolsNavigation.Projects)
            {
                id = "BtnProjects";
            }
            else if (page == ToolsNavigation.Calculators)
            {
                id = ToolsNavigation.CalculatorGroup switch
                {
                    CalcGroup.LoansMoney => "BtnCalcLoans",
                    CalcGroup.Vehicles => "BtnCalcVehicles",
                    CalcGroup.Household => "BtnCalcHousehold",
                    _ => "BtnCalcHome",
                };
            }
            else return;

            OpenPage(id);
        }

        // ================================================================ off-nav pages

        private void BtnContactDeveloper_Click(object sender, RoutedEventArgs e)
        {
            ResetEasterEgg();
            ClearNavSelection();
            NavigateTo(_contactDeveloperView);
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
            NavigateTo(_memorialView);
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
            foreach (var navButton in _navButtonById.Values)
                navButton.IsChecked = false;
        }

        // ================================================================ text size (zoom)

        private void AppSettingsStore_UiScaleChanged(object sender, EventArgs e) => ApplyUiScale();

        /// <summary>Scales the sidebar and the pages (not the title bar). The layout adapts to the new size, so nothing is cut off.</summary>
        private void ApplyUiScale()
        {
            double scale = AppSettingsStore.UiScalePercent / 100.0 * ScreenAutoScale();
            ShellGrid.LayoutTransform = Math.Abs(scale - 1.0) < 0.001 ? Transform.Identity : new ScaleTransform(scale, scale);
        }

        // Keeps the physical size of the text about the same on every monitor: a 1440p/4K screen left at 100% Windows scaling
        // would otherwise show the app smaller than a 1080p one. 1080p tall = 1.0; never below 1.0 (Windows' own scaling is respected).
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        private double ScreenAutoScale()
        {
            try
            {
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return 1.0;
                var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return 1.0;
                double pixelsHigh = info.Monitor.Bottom - info.Monitor.Top;
                double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleY;
                // Square root: a full pixel-ratio boost (1.33x at 1440p) is too big, because bigger screens are also physically bigger.
                return Math.Clamp(Math.Sqrt(pixelsHigh / 1080.0 / dpiScale), 1.0, 1.5);
            }
            catch (Exception) { return 1.0; }
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            ApplyUiScale();
        }

        private static void StepUiScale(int direction)
        {
            var steps = AppSettingsStore.UiScaleSteps;
            int index = Array.IndexOf(steps, AppSettingsStore.UiScalePercent);
            index = Math.Clamp(index + direction, 0, steps.Length - 1);
            AppSettingsStore.UiScalePercent = steps[index];
            AppSettingsStore.Save();
        }

        // ================================================================ keyboard: Ctrl+N / Ctrl+F on any page

        // The "new record" button of each page, by name. Listed (not guessed) so a page's other Add buttons are never pressed.
        private static readonly string[] NewButtonNames =
        {
            "BtnAddLoan", "BtnAddDeposit", "BtnAddExpense", "BtnAddIncome", "BtnAddDebt",
            "BtnAddGoal", "BtnAddAccount", "BtnAddBorrower", "BtnNewProject"
        };

        private static void Press(Button button)
            => (new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) as IInvokeProvider)?.Invoke();

        private static bool DialogOpen(FrameworkElement page)
            => page.FindName("OverlayScrim") is UIElement { IsVisible: true };

        /// <summary>Ctrl+N: presses the page's "new" button (not while a dialog is open). False = nothing to press.</summary>
        private bool NewOnThisPage()
        {
            if (MainContentArea.Content is not FrameworkElement page || DialogOpen(page)) return false;

            foreach (string name in NewButtonNames)
            {
                if (page.FindName(name) is Button { IsVisible: true, IsEnabled: true } button)
                {
                    Press(button);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Ctrl+F: puts the cursor in the page's search box, opening the Find sidebar first if it is hidden.</summary>
        private bool FocusSearchOnThisPage()
        {
            if (MainContentArea.Content is not FrameworkElement page || DialogOpen(page)) return false;
            if (page.FindName("TxtSearch") is not TextBox box) return false;

            if (!box.IsVisible)
            {
                if (page.FindName("BtnToggleFind") is not Button { IsEnabled: true } toggle) return false;
                Press(toggle);
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { box.Focus(); box.SelectAll(); }));
                return true;
            }

            box.Focus();
            box.SelectAll();
            return true;
        }

        // ================================================================ undo bar

        private void UndoService_Offered(string message, Action undo, Action discard)
        {
            if (_isLocked) { SafeRun(discard); return; }
            SafeRun(_undoDiscard);   // the previous offer was not used
            _undoDiscard = discard;
            _undoAction = undo;
            TxtUndoMessage.Text = message;
            BtnUndo.Visibility = Visibility.Visible;
            UiMotion.FadeVisibility(UndoBar, true);
            _undoTimer.Interval = TimeSpan.FromSeconds(8);
            _undoTimer.Stop();
            _undoTimer.Start();
        }

        private static void SafeRun(Action action)
        {
            try { action?.Invoke(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Undo discard] {ex.Message}"); }
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            var action = _undoAction;
            _undoAction = null;
            _undoDiscard = null;   // used: nothing to discard
            _undoTimer.Stop();
            BtnUndo.Visibility = Visibility.Collapsed;

            try
            {
                action?.Invoke();
                TxtUndoMessage.Text = Loc.Get("Str_Undo_Restored");
            }
            catch (Exception ex)
            {
                TxtUndoMessage.Text = Loc.Format("Str_Undo_Failed", ex.Message);
            }

            _undoTimer.Interval = TimeSpan.FromSeconds(3);   // leave the result readable for a moment
            _undoTimer.Start();
        }

        private void BtnUndoClose_Click(object sender, RoutedEventArgs e) => HideUndoBar();

        private void HideUndoBar()
        {
            _undoTimer.Stop();
            _undoAction = null;
            SafeRun(_undoDiscard);   // not undone
            _undoDiscard = null;
            UiMotion.FadeVisibility(UndoBar, false);
        }

        // ================================================================ remembered Find sidebar

        /// <summary>Saves whether the page's Find sidebar is hidden (pages that have one). Called when leaving a page and on exit.</summary>
        private void RememberFindSidebar(FrameworkElement page)
        {
            if (page == null || !_meta.TryGetValue(page, out var meta)) return;
            if (page.FindName("FindSidebar") is UIElement sidebar)
                AppSettingsStore.SetFindSidebarHidden(meta.Id, sidebar.Visibility != Visibility.Visible);
        }

        /// <summary>The first time a page is shown in a run, hides its Find sidebar if it was hidden last time.</summary>
        private void RestoreFindSidebar(UIElement view)
        {
            if (view is not FrameworkElement page || !_meta.TryGetValue(view, out var meta) || !_sidebarRestored.Add(meta.Id)) return;
            if (page.FindName("FindSidebar") is UIElement sidebar && AppSettingsStore.IsFindSidebarHidden(meta.Id))
                sidebar.Visibility = Visibility.Collapsed;
        }

        // ================================================================ core

        private void NavigateTo(UIElement view)
        {
            bool changed = !ReferenceEquals(MainContentArea.Content, view);
            if (changed) RememberFindSidebar(MainContentArea.Content as FrameworkElement);

            // Remember the page being left, for the Back button (not while going back).
            if (changed && !_goingBack && MainContentArea.Content is UIElement current)
            {
                if (_history.Count == 0 || !ReferenceEquals(_history[^1], current)) _history.Add(current);
                if (_history.Count > MaxHistory) _history.RemoveAt(0);
            }

            if (_formatVersionShown.TryGetValue(view, out var shownAt) && shownAt != _formatVersion)
                RedrawLists(view);
            _formatVersionShown[view] = _formatVersion;

            MainContentArea.Content = view;
            RestoreFindSidebar(view);
            ApplyHeader(view);
            EnsureSectionOpen(view);
            UpdateBackButton();

            // Page change: the page fades and rises into place and the header badge pops.
            // (No-ops under reduced motion.)
            if (changed && IsLoaded)
            {
                UiMotion.FadeIn(MainContentArea, risePx: 10, durationMs: 240);
                UiMotion.Pop(ActiveToolBadge);
            }
        }

        /// <summary>Fills the header card: icon, "Coin Trace › section" and the page name, in the current language.</summary>
        private void ApplyHeader(UIElement? view)
        {
            if (view == null || !_meta.TryGetValue(view, out var meta)) return;

            TxtBreadcrumbActive.Text = Loc.Get(meta.NameKey);
            TxtBreadcrumbSection.Text = Loc.Get(meta.Section == null ? "Str_Shell_SecGeneral" : PageCatalog.SectionNameKey(meta.Section));
            IconActiveTool.Kind = meta.Icon;
        }

        private void Language_Changed(object? sender, EventArgs e) => ApplyHeader(MainContentArea.Content as UIElement);

        /// <summary>A page opened from Home, Back or a link must not stay hidden inside a folded section.</summary>
        private void EnsureSectionOpen(UIElement view)
        {
            if (!_meta.TryGetValue(view, out var meta) || meta.Section == null) return;
            var ui = _sectionUis.FirstOrDefault(s => s.Section == meta.Section);
            if (ui is { Collapsed: true }) SetSectionCollapsed(ui, false);
        }

        // ================================================================ back

        private void BtnBack_Click(object sender, RoutedEventArgs e) => GoBack();

        private void UpdateBackButton()
            => BtnBack.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>Returns to the page open before this one, re-highlighting its sidebar entry.</summary>
        private void GoBack()
        {
            UIElement? target = null;
            while (_history.Count > 0 && target == null)
            {
                var candidate = _history[^1];
                _history.RemoveAt(_history.Count - 1);
                if (!ReferenceEquals(candidate, MainContentArea.Content)) target = candidate;
            }

            if (target == null)
            {
                UpdateBackButton();
                return;
            }

            _goingBack = true;
            try
            {
                if (_meta.TryGetValue(target, out var meta) && _navButtonById.TryGetValue(meta.Id, out var button))
                {
                    // A sidebar page: checking its entry raises Checked, which navigates and
                    // restores the highlight in one go.
                    if (button.IsChecked == true) NavigateTo(target);
                    else button.IsChecked = true;
                }
                else
                {
                    // An off-nav page (Contact Developer, Memorial): just put it back.
                    ClearNavSelection();
                    NavigateTo(target);
                }
            }
            finally
            {
                _goingBack = false;
            }
            UpdateBackButton();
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
            HideUndoBar();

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
