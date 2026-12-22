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
/// The Expenses page: what you have to pay, with create (New), read (grid and summary), update (Edit, or double-click), delete (Del) and mark as paid
/// (the button on each row, or Ctrl+P). The month filter picks the month the summary adds up, so it can be compared with
/// the budget of that month (the Budgets page will read the same categories).
/// </summary>
public partial class ExpensesView : UserControl
{
    private static ExpenseStore Store => ExpenseStore.Instance;

    /// <summary>One line of the grid.</summary>
    private sealed record Row(Expense Expense, DateOnly Today, PackIconKind CategoryIcon, string CategoryColor)
    {
        public string Id => Expense.Id;
        public string Category => Expense.Category;
        public DateOnly DueDate => Expense.DueDate;
        public string DueText => DueDate.ToString("d", CultureInfo.CurrentUICulture);
        public ExpenseRepeat Repeat => Expense.Repeat;
        public string RepeatText => ExpenseDialogView.RepeatText(Repeat);
        public decimal Amount => Expense.Amount;
        public string AmountText => Money(Amount);
        public ExpenseState State => Expense.StateOn(Today);
        public string StateText => Loc.T($"Str_Expense_State_{State}");
        public string Notes => Expense.Notes.ReplaceLineEndings(" ");
        public bool IsPaid => State == ExpenseState.Paid;
        public string QuickText => Loc.T(IsPaid ? "Str_Expense_Undo" : "Str_Expense_MarkPaid");
        public PackIconKind QuickIcon => IsPaid ? PackIconKind.Undo : PackIconKind.CheckCircleOutline;
    }

    private readonly ListCollectionView _view;
    private readonly List<Row> _rows = [];
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _loading;

    public ExpensesView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastBox.Visibility = Visibility.Collapsed; };

        Loaded += (_, _) =>
        {
            Store.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            Preferences.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
            _toastTimer.Stop();
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    private static string MonthName(DateOnly first) => first.ToString("MMMM yyyy", CultureInfo.CurrentUICulture);

    // =================================================================
    //  Read
    // =================================================================

    /// <summary>The month the filter shows (the first day of it), or null for every month.</summary>
    private DateOnly? SelectedMonth => (CmbMonthFilter.SelectedItem as ComboBoxItem)?.Tag as DateOnly?;

    private ExpenseState? SelectedState => (CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as ExpenseState?;

    private void Reload()
    {
        _loading = true;
        string? keepId = (Grid.SelectedItem as Row)?.Id;
        var today = DateOnly.FromDateTime(DateTime.Today);

        _rows.Clear();
        var looks = CategoryStore.Instance.Items().ToDictionary(c => c.Id, StringComparer.CurrentCultureIgnoreCase);
        foreach (var e in Store.All.OrderBy(e => e.DueDate).ThenBy(e => e.Id))
        {
            var look = looks.GetValueOrDefault(e.Category);
            _rows.Add(new Row(e, today, CategoryPicker.Kind(look?.Icon ?? ""), PickColors.Or(look?.Color, e.Category)));
        }

        BuildFilters(today);
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Id == keepId);

        // the file was damaged and replaced (the notice), or could not be read at all (nothing can be changed)
        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } r ? BackupService.RecoveryText("Str_Expense", r) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        UpdateSummary();
        UpdateState();
    }

    /// <summary>The status and month filters (their texts follow the language). The month list is every month that has an expense, plus the current one and the chosen one.</summary>
    private void BuildFilters(DateOnly today)
    {
        int status = Math.Max(0, CmbStatusFilter.SelectedIndex);
        CmbStatusFilter.Items.Clear();
        CmbStatusFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Expense_AllStatuses") });
        foreach (var s in Enum.GetValues<ExpenseState>())
            CmbStatusFilter.Items.Add(new ComboBoxItem { Tag = s, Content = Loc.T($"Str_Expense_State_{s}") });
        CmbStatusFilter.SelectedIndex = status;

        // first run: the month of today. Afterwards: what was chosen (even when it has no expenses now).
        bool first = CmbMonthFilter.Items.Count == 0;
        DateOnly? chosen = first ? new DateOnly(today.Year, today.Month, 1) : SelectedMonth;
        bool all = !first && chosen == null;
        var months = _rows.Select(r => new DateOnly(r.DueDate.Year, r.DueDate.Month, 1))
            .Append(new DateOnly(today.Year, today.Month, 1)).Concat(chosen is { } c ? [c] : [])
            .Distinct().OrderByDescending(m => m).ToList();
        CmbMonthFilter.Items.Clear();
        CmbMonthFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Expense_AllMonths") });
        foreach (var m in months) CmbMonthFilter.Items.Add(new ComboBoxItem { Tag = m, Content = MonthName(m) });
        CmbMonthFilter.SelectedIndex = all ? 0 : months.IndexOf(chosen!.Value) + 1;
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        if (SelectedMonth is { } month && (row.DueDate.Year != month.Year || row.DueDate.Month != month.Month)) return false;
        if (SelectedState is { } state && row.State != state) return false;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0
            || row.Id.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Category.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Notes.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.StateText.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.RepeatText.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _view.Refresh();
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
        TxtEmpty.Text = Loc.T(_rows.Count == 0 ? "Str_Expense_Empty" : filtered || SelectedMonth == null ? "Str_Expense_NoMatch" : "Str_Expense_NoneMonth");
        TxtEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool canChange = Store.LoadError == null;
        var selected = Grid.SelectedItem as Row;
        BtnEdit.IsEnabled = canChange && selected != null;
        BtnDelete.IsEnabled = canChange && selected != null;
        BtnNew.IsEnabled = canChange;
    }

    /// <summary>Adds up the month chosen in the filter (every month when "All months"): how many, the total, what is paid, pending and overdue, and the biggest category.</summary>
    private void UpdateSummary()
    {
        var ci = CultureInfo.CurrentUICulture;
        var mine = _rows.Where(r => SelectedMonth is not { } m || (r.DueDate.Year == m.Year && r.DueDate.Month == m.Month)).ToList();
        SummaryHeader.Content = SelectedMonth is { } month ? $"{Loc.T("Str_Borrower_Summary")} · {MonthName(month)}" : Loc.T("Str_Borrower_Summary");
        SumCount.Text = mine.Count.ToString(ci);
        SumTotal.Text = Money(mine.Sum(r => r.Amount));
        SumPaid.Text = Money(mine.Where(r => r.State == ExpenseState.Paid).Sum(r => r.Amount));
        SumPending.Text = Money(mine.Where(r => r.State == ExpenseState.Pending).Sum(r => r.Amount));
        var overdue = mine.Where(r => r.State == ExpenseState.Overdue).ToList();
        SumOverdue.Text = Money(overdue.Sum(r => r.Amount));
        SumOverdueCount.Text = Loc.F("Str_Expense_SumOverdueCount", overdue.Count);
        var top = mine.GroupBy(r => r.Category, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (Name: g.First().Category, Total: g.Sum(r => r.Amount))).OrderByDescending(g => g.Total).FirstOrDefault();
        SumTop.Text = top.Name ?? "—";
        SumTopAmount.Text = top.Name == null ? "" : Money(top.Total);
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new ExpenseDialogView(null, (category, amount, due, repeat, status, notes, account) =>
        {
            string? problem = Store.Add(category, amount, due, repeat, status, notes, out var created, account);
            if (problem == null && created != null) Select(created.Id);
            return problem;
        }, close));

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        var expense = Store.Get(row.Id);
        if (expense == null) return;
        Window.ShowModalCard(close => new ExpenseDialogView(expense, (category, amount, due, repeat, status, notes, account)
            => Store.Update(expense.Id, category, amount, due, repeat, status, notes, account), close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Expense_DeleteTitle"),
            Loc.F("Str_Expense_DeleteText", row.Id, row.Category, row.AmountText),
            Loc.T("Str_Expense_Delete"), danger: true,
            () => ShowProblem(Store.Delete(row.Id), "Str_Expense_CannotDelete"), close));
    }

    private static void ShowProblem(string? problem, string titleKey)
    {
        if (problem != null)
            Window.ShowModalCard(close => new ConfirmDialogView(Loc.T(titleKey), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close));
    }

    // =================================================================
    //  Mark as paid (one click)
    // =================================================================

    private void BtnRowPay_Click(object sender, RoutedEventArgs e) => TogglePaid(((FrameworkElement)sender).DataContext as Row);

    private void TogglePaid(Row? row)
    {
        if (row == null || Store.LoadError != null) return;
        bool pay = !row.IsPaid;
        string? problem = Store.SetPaid(row.Id, pay, out var next);
        if (problem != null) { ShowProblem(problem, "Str_Expense_CannotChange"); return; }
        Toast(pay
            ? next != null ? Loc.F("Str_Expense_PaidNext", row.Category, next.DueDate.ToString("d", CultureInfo.CurrentUICulture)) : Loc.F("Str_Expense_Paid", row.Category)
            : Loc.F("Str_Expense_Unpaid", row.Category));
    }

    private void Toast(string text)
    {
        TxtToast.Text = text;
        ToastBox.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>Selects an expense after it was created; the filters change if they would hide it.</summary>
    private void Select(string id)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            if (!_view.Contains(row))
            {
                TxtFilter.Clear();
                CmbStatusFilter.SelectedIndex = 0;
                CmbMonthFilter.SelectedIndex = 0;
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
        else if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control) { TogglePaid(Grid.SelectedItem as Row); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { BtnNew_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
