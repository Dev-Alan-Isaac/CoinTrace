using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>The Goals page: create, edit and delete savings goals, and see how far each one is (the balance of its account).</summary>
public partial class GoalsView : UserControl
{
    private static GoalStore Store => GoalStore.Instance;

    private sealed record Row(Goal Goal, GoalStatus Status, string Account)
    {
        public string Name => Goal.Name;
        public string Id => Goal.Id;
        public PackIconKind Icon => CategoryPicker.Kind(GoalIcons.Of(Goal.Icon).Icon);
        public string IconColor => GoalIcons.Of(Goal.Icon).Color;
        public LoanPriority Priority => Goal.Priority;
        public string PriorityText => Loc.T($"Str_Loan_Priority_{Priority}");
        public decimal Saved => Status.Saved;
        public string SavedText => Money(Saved, Goal.Currency);
        public decimal Target => Goal.Target;
        public string TargetText => Money(Target, Goal.Currency);
        public int Percent => Status.Percent;
        public string PercentText => Percent + "%";
        public DateOnly DateOrder => Goal.TargetDate ?? DateOnly.MaxValue;
        public string DateText => Goal.TargetDate?.ToString("d", CultureInfo.CurrentUICulture) ?? "—";
        public decimal PerMonth => Status.PerMonth ?? 0;
        public string PerMonthText => Status.PerMonth is { } p ? Money(p, Goal.Currency) : "—";
        public GoalState State => Status.State;
        public string StateText => Loc.T($"Str_Goal_State_{State}");
        public string Notes => Goal.Notes.ReplaceLineEndings(" ");
    }

    private readonly List<Row> _rows = [];
    private readonly ListCollectionView _view;
    private bool _loading;

    public GoalsView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;

        Loaded += (_, _) =>
        {
            Store.Changed += OnChanged;
            AccountStore.Instance.Changed += OnChanged;
            LoanStore.Instance.Changed += OnChanged;   // also raised when the deposits change
            ExpenseStore.Instance.Changed += OnChanged;
            DebtStore.Instance.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            AccountStore.Instance.Changed -= OnChanged;
            LoanStore.Instance.Changed -= OnChanged;
            ExpenseStore.Instance.Changed -= OnChanged;
            DebtStore.Instance.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value, string currency)
        => (value < 0 ? "-" : "") + Preferences.SymbolOf(currency) + Math.Abs(value).ToString("N2", CultureInfo.CurrentUICulture);

    private void Reload()
    {
        _loading = true;
        string? keep = (Grid.SelectedItem as Row)?.Goal.Id;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var accounts = AccountStore.Instance.All.ToDictionary(a => a.Id, a => a.Name);
        var balances = AccountLedger.CurrentBalances();

        _rows.Clear();
        // without reliable balances nothing is shown as progress (the notice says why)
        if (balances != null)
            _rows.AddRange(Store.All
                .Select(g => new Row(g, GoalProgress.Of(g, balances.TryGetValue(g.AccountId, out var v) ? v : null, today), accounts.GetValueOrDefault(g.AccountId, "—")))
                .OrderByDescending(r => r.Priority).ThenBy(r => r.DateOrder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));

        BuildFilters();
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Goal.Id == keep);

        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError)
            : balances == null ? Loc.T("Str_Goal_NoBalance")
            : Store.Recovery is { } rec ? BackupService.RecoveryText("Str_Goal", rec) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        UpdateState();
        UpdateSummary();
    }

    private void BuildFilters()
    {
        int state = Math.Max(0, CmbStateFilter.SelectedIndex), priority = Math.Max(0, CmbPriorityFilter.SelectedIndex);
        CmbStateFilter.Items.Clear();
        CmbStateFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Expense_AllStatuses") });
        foreach (var s in Enum.GetValues<GoalState>())
            CmbStateFilter.Items.Add(new ComboBoxItem { Tag = s, Content = Loc.T($"Str_Goal_State_{s}") });
        CmbStateFilter.SelectedIndex = state;

        CmbPriorityFilter.Items.Clear();
        CmbPriorityFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Goal_AllPriorities") });
        foreach (var p in Enum.GetValues<LoanPriority>())
            CmbPriorityFilter.Items.Add(new ComboBoxItem { Tag = p, Content = Loc.T($"Str_Loan_Priority_{p}") });
        CmbPriorityFilter.SelectedIndex = priority;
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        if (CmbStateFilter.SelectedItem is ComboBoxItem { Tag: GoalState s } && row.State != s) return false;
        if (CmbPriorityFilter.SelectedItem is ComboBoxItem { Tag: LoanPriority p } && row.Priority != p) return false;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0 || new[] { row.Goal.Id, row.Name, row.Account, row.Notes, row.StateText }
            .Any(v => v.Contains(text, StringComparison.CurrentCultureIgnoreCase));
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _view.Refresh();
        UpdateState();
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading || !IsLoaded) return;
        _view.Refresh();
        UpdateState();
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateState();
    }

    private void UpdateState()
    {
        bool canChange = Store.LoadError == null;
        BtnNew.IsEnabled = canChange;
        BtnEdit.IsEnabled = BtnDelete.IsEnabled = canChange && Grid.SelectedItem is Row;
        TxtEmpty.Text = Loc.T(Store.All.Count > 0 ? "Str_Account_NoMatch" : AccountStore.Instance.All.Count == 0 ? "Str_Goal_NeedAccount" : "Str_Goal_Empty");
        TxtEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>All the goals, whatever the filters show. Currencies are never added together.</summary>
    private void UpdateSummary()
    {
        var ci = CultureInfo.CurrentUICulture;
        SumCount.Text = _rows.Count.ToString(ci);
        SumReached.Text = _rows.Count(r => r.State == GoalState.Reached).ToString(ci);
        SumLate.Text = _rows.Count(r => r.State is GoalState.Behind or GoalState.Overdue).ToString(ci);
        SumSaved.Text = Totals(r => r.Saved);
        SumRemaining.Text = Totals(r => r.Status.Remaining);

        string Totals(Func<Row, decimal> value)
        {
            var parts = _rows.GroupBy(r => r.Goal.Currency).OrderBy(g => g.Key).Select(g => Money(g.Sum(value), g.Key)).ToList();
            return parts.Count == 0 ? "—" : string.Join("  ·  ", parts);
        }
    }

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new GoalDialogView(null, close));

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError == null && Grid.SelectedItem is Row row && Store.Get(row.Goal.Id) is { } goal)
            Window.ShowModalCard(close => new GoalDialogView(goal, close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        Window.ShowModalCard(close => new ConfirmDialogView(Loc.T("Str_Goal_DeleteTitle"), Loc.F("Str_Goal_DeleteText", row.Name),
            Loc.T("Str_Expense_Delete"), danger: true, () =>
            {
                if (Store.Delete(row.Goal.Id) is { } problem)
                    Window.ShowModalCard(c => new ConfirmDialogView(Loc.T("Str_Expense_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, c));
            }, close));
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not DataGridRow) d = VisualTreeHelper.GetParent(d);
        if (d != null) EditSelected();
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { EditSelected(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && Store.LoadError == null) { BtnNew_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
