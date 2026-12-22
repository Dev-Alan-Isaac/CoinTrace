using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>
/// The Budgets page: how much to spend on each category in a month (create, read, update, delete), next to what the Expenses page holds for that month.
/// It is linked to the expenses by the category name: what is spent is every expense due in the month in that category (paid or still pending, so the
/// bills that are coming count too). A category with expenses but no budget is listed too, with a quick "Set budget" button. The month filter picks the month.
/// </summary>
public partial class BudgetsView : UserControl
{
    private static BudgetStore Store => BudgetStore.Instance;

    /// <summary>One line of the grid: a category in the chosen month, with its budget when it has one.</summary>
    private sealed record Row(Budget? Budget, string Category, DateOnly Month, decimal Spent)
    {
        public PackIconKind CategoryIcon { get; init; } = PackIconKind.TagOutline;
        public string CategoryColor { get; init; } = "";
        public string Id => Budget?.Id ?? "—";
        public string Notes => Budget?.Notes.ReplaceLineEndings(" ") ?? "";
        public decimal Amount => Budget?.Amount ?? 0;
        public decimal Remaining => Amount - Spent;
        public string PeriodText => Budget == null ? "—" : Budget.Month == null ? Loc.T("Str_Budget_EveryMonthShort") : Budget.Month.Value.ToString("MMM yyyy", CultureInfo.CurrentUICulture);
        public int PeriodSort => Budget?.Month == null ? 0 : 1;
        public BudgetState State => Budget == null ? BudgetState.NoBudget : Budget.StateFor(Amount, Spent);
        public string StateText => Loc.T($"Str_Budget_State_{State}");
        public decimal Percent => Budget == null ? 0 : Spent * 100 / Amount;
        public double BarPercent => (double)Math.Min(100, Percent);
        public string PercentText => Budget == null ? "" : Math.Round(Percent).ToString("0", CultureInfo.CurrentUICulture) + "%";
        public string BudgetText => Budget == null ? "—" : Money(Amount);
        public string SpentText => Money(Spent);
        public string RemainingText => Budget == null ? "—" : Money(Remaining);
    }

    private readonly ListCollectionView _view;
    private readonly List<Row> _rows = [];
    private bool _loading;

    public BudgetsView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;

        Loaded += (_, _) =>
        {
            Store.Changed += OnChanged;
            ExpenseStore.Instance.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            ExpenseStore.Instance.Changed -= OnChanged;
            Preferences.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    private static string MonthName(DateOnly first) => first.ToString("MMMM yyyy", CultureInfo.CurrentUICulture);

    private static DateOnly FirstOfMonth(DateOnly d) => new(d.Year, d.Month, 1);

    // =================================================================
    //  Read
    // =================================================================

    /// <summary>The month the filter shows (the first day of it).</summary>
    private DateOnly SelectedMonth => (CmbMonthFilter.SelectedItem as ComboBoxItem)?.Tag as DateOnly? ?? FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));

    private BudgetState? SelectedState => (CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as BudgetState?;

    private void Reload()
    {
        _loading = true;
        string? keepCategory = (Grid.SelectedItem as Row)?.Category;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var budgets = Store.All;
        var expenses = ExpenseStore.Instance.All;

        BuildFilters(today, budgets, expenses);
        BuildRows(budgets, expenses);
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Category == keepCategory);

        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } r ? BackupService.RecoveryText("Str_Budget", r) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        UpdateSummary();
        UpdateState();
    }

    /// <summary>The categories of the chosen month: each with a budget in force, then the ones with expenses and no budget.</summary>
    private void BuildRows(IReadOnlyList<Budget> budgets, IReadOnlyList<Expense> expenses)
    {
        var month = SelectedMonth;
        var spent = expenses.Where(e => e.DueDate.Year == month.Year && e.DueDate.Month == month.Month)
            .GroupBy(e => e.Category.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(g => g.Key, g => (Name: g.First().Category, Total: g.Sum(e => e.Amount)), StringComparer.CurrentCultureIgnoreCase);

        _rows.Clear();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var name in budgets.Where(b => b.AppliesTo(month)).Select(b => b.Category).Distinct(StringComparer.CurrentCultureIgnoreCase))
        {
            var b = BudgetStore.Effective(budgets, name, month)!;
            _rows.Add(new Row(b, b.Category, month, spent.TryGetValue(name, out var s) ? s.Total : 0));
            seen.Add(name);
        }
        foreach (var (key, s) in spent)
            if (!seen.Contains(key)) _rows.Add(new Row(null, s.Name, month, s.Total));
        var looks = CategoryStore.Instance.Items().ToDictionary(c => c.Id, StringComparer.CurrentCultureIgnoreCase);
        for (int i = 0; i < _rows.Count; i++)
        {
            var look = looks.GetValueOrDefault(_rows[i].Category);
            _rows[i] = _rows[i] with { CategoryIcon = CategoryPicker.Kind(look?.Icon ?? ""), CategoryColor = PickColors.Or(look?.Color, _rows[i].Category) };
        }
        _rows.Sort((a, b) => a.State == BudgetState.NoBudget != (b.State == BudgetState.NoBudget)
            ? (a.State == BudgetState.NoBudget).CompareTo(b.State == BudgetState.NoBudget)
            : string.Compare(a.Category, b.Category, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The status and month filters (their texts follow the language). The months are the ones with expenses or a budget for just that month, plus this one, the next one and the chosen one.</summary>
    private void BuildFilters(DateOnly today, IReadOnlyList<Budget> budgets, IReadOnlyList<Expense> expenses)
    {
        int status = Math.Max(0, CmbStatusFilter.SelectedIndex);
        CmbStatusFilter.Items.Clear();
        CmbStatusFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Budget_AllStatuses") });
        foreach (var s in Enum.GetValues<BudgetState>())
            CmbStatusFilter.Items.Add(new ComboBoxItem { Tag = s, Content = Loc.T($"Str_Budget_State_{s}") });
        CmbStatusFilter.SelectedIndex = status;

        var thisMonth = FirstOfMonth(today);
        var chosen = CmbMonthFilter.Items.Count == 0 ? thisMonth : SelectedMonth;
        var months = expenses.Select(e => FirstOfMonth(e.DueDate))
            .Concat(budgets.Where(b => b.Month != null).Select(b => b.Month!.Value))
            .Append(thisMonth).Append(thisMonth.AddMonths(1)).Append(chosen)
            .Distinct().OrderByDescending(m => m).ToList();
        CmbMonthFilter.Items.Clear();
        foreach (var m in months) CmbMonthFilter.Items.Add(new ComboBoxItem { Tag = m, Content = MonthName(m) });
        CmbMonthFilter.SelectedIndex = months.IndexOf(chosen);
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        if (SelectedState is { } state && row.State != state) return false;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0
            || row.Id.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Category.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Notes.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.StateText.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>The month changes which expenses are added up, so the rows are made again.</summary>
    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        if (ReferenceEquals(sender, CmbMonthFilter))
        {
            BuildRows(Store.All, ExpenseStore.Instance.All);
            _view.Refresh();
        }
        else _view.Refresh();
        UpdateSummary();
        UpdateState();
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnClearFilter.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_loading || !IsLoaded) return;
        _view.Refresh();
        UpdateState();
    }

    private void BtnClearFilter_Click(object sender, RoutedEventArgs e)
    {
        TxtFilter.Clear();
        TxtFilter.Focus();
    }

    private void UpdateState()
    {
        bool filtered = TxtFilter.Text.Trim().Length > 0 || SelectedState != null;
        TxtEmpty.Text = Loc.T(_rows.Count == 0 ? "Str_Budget_Empty" : "Str_Budget_NoMatch");
        TxtEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _ = filtered;

        bool canChange = Store.LoadError == null;
        var selected = Grid.SelectedItem as Row;
        BtnNew.IsEnabled = canChange;
        BtnEdit.IsEnabled = canChange && selected?.Budget != null;
        BtnDelete.IsEnabled = canChange && selected?.Budget != null;
    }

    /// <summary>Adds up the chosen month: what is budgeted, what was spent, what is left, how much of the budget is used, and the categories over budget or without one.</summary>
    private void UpdateSummary()
    {
        var ci = CultureInfo.CurrentUICulture;
        var budgeted = _rows.Where(r => r.Budget != null).ToList();
        decimal total = budgeted.Sum(r => r.Amount), spentOnBudgeted = budgeted.Sum(r => r.Spent);
        var over = budgeted.Where(r => r.State == BudgetState.Over).ToList();
        var none = _rows.Where(r => r.State == BudgetState.NoBudget).ToList();

        SummaryHeader.Content = $"{Loc.T("Str_Borrower_Summary")} · {MonthName(SelectedMonth)}";
        SumBudgeted.Text = Money(total);
        SumCategories.Text = Loc.F("Str_Budget_SumCategories", budgeted.Count);
        SumSpent.Text = Money(_rows.Sum(r => r.Spent));
        SumRemaining.Text = Money(total - spentOnBudgeted);
        SumUsed.Text = total > 0 ? Math.Round(spentOnBudgeted * 100 / total).ToString("0", ci) + "%" : "—";
        SumOver.Text = over.Count.ToString(ci);
        SumOverAmount.Text = over.Count == 0 ? "" : Loc.F("Str_Budget_SumOverAmount", Money(over.Sum(r => r.Spent - r.Amount)));
        SumNone.Text = none.Count.ToString(ci);
        SumNoneCount.Text = none.Count == 0 ? "" : Loc.F("Str_Budget_SumNoneAmount", Money(none.Sum(r => r.Spent)));
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e) => NewBudget("", 0);

    private void NewBudget(string category, decimal spent)
        => Window.ShowModalCard(close => new BudgetDialogView(null, SelectedMonth, category, spent, (cat, amount, month, notes) =>
        {
            string? problem = Store.Add(cat, amount, month, notes, out var created);
            if (problem == null && created != null) Select(created.Category);
            return problem;
        }, close));

    private void BtnRowSet_Click(object sender, RoutedEventArgs e)
    {
        if (Store.LoadError == null && ((FrameworkElement)sender).DataContext is Row row) NewBudget(row.Category, row.Spent);
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row { Budget: { } shown }) return;
        var budget = Store.Get(shown.Id);
        if (budget == null) return;
        Window.ShowModalCard(close => new BudgetDialogView(budget, SelectedMonth, "", 0, (cat, amount, month, notes)
            => Store.Update(budget.Id, cat, amount, month, notes), close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row { Budget: { } budget }) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Budget_DeleteTitle"),
            Loc.F("Str_Budget_DeleteText", budget.Id, budget.Category, Money(budget.Amount)),
            Loc.T("Str_Budget_Delete"), danger: true,
            () => ShowProblem(Store.Delete(budget.Id), "Str_Budget_CannotDelete"), close));
    }

    private static void ShowProblem(string? problem, string titleKey)
    {
        if (problem != null)
            Window.ShowModalCard(close => new ConfirmDialogView(Loc.T(titleKey), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close));
    }

    /// <summary>Selects the row of a category after its budget was created; the filters change if they would hide it.</summary>
    private void Select(string category)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var row = _rows.FirstOrDefault(r => string.Equals(r.Category, category, StringComparison.CurrentCultureIgnoreCase));
            if (row == null) return;
            if (!_view.Contains(row))
            {
                TxtFilter.Clear();
                CmbStatusFilter.SelectedIndex = 0;
            }
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
        }, DispatcherPriority.Background);
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindRow(d) != null && !IsInButton(d)) EditSelected();
    }

    private static bool IsInButton(DependencyObject d)
    {
        while (d != null && d is not DataGridRow) { if (d is Button) return true; d = System.Windows.Media.VisualTreeHelper.GetParent(d); }
        return false;
    }

    private static DataGridRow? FindRow(DependencyObject d)
    {
        while (d != null && d is not DataGridRow) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as DataGridRow;
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { EditSelected(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { BtnNew_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
