using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// The Lent page: the loans with create (New), read (grid and summary), update (Edit) and delete (Del).
/// Double-click or Enter opens the details of a loan.
/// The tabs keep the loans that are still being paid apart from the ones already paid.
/// </summary>
public partial class LentView : UserControl
{
    private static LoanStore Store => LoanStore.Instance;

    /// <summary>One line of the grid.</summary>
    private sealed record Row(Loan Loan, string BorrowerName, DateOnly Today)
    {
        public string Id => Loan.Id;
        public string BorrowerId => Loan.BorrowerId;
        public string Name => Loan.Name.Length > 0 ? Loan.Name : "—";
        public LoanPriority Priority => Loan.Priority;
        public string PriorityText => Loc.T($"Str_Loan_Priority_{Loan.Priority}");
        public LoanState State => Loan.StateOn(Today);
        public string StateText => Loc.T($"Str_Loan_State_{State}");
        public decimal Amount => Loan.Amount;
        public decimal InterestPercent => Loan.InterestPercent;
        public decimal Total => Loan.TotalToPay;
        public decimal Paid => Loan.TotalPaid;
        public decimal Outstanding => Loan.Outstanding;
        /// <summary>"In full", or "6 × $183.33".</summary>
        public string PlanText => Loan.InInstallments ? Loc.F("Str_Loan_PlanLine", Loan.Installments, Money(Loan.InstallmentAmount)) : Loc.T("Str_Loan_PlanFull");
        public bool CanDeposit => Loan.Outstanding > 0;
        public DateOnly Start => Loan.Start;
        public DateOnly End => Loan.End;
        public string AmountText => Money(Amount);
        public string InterestText => InterestPercent.ToString("0.##", CultureInfo.CurrentUICulture) + "%";
        public string TotalText => Money(Total);
        public string PaidText => Money(Paid);
        public string OutstandingText => Money(Outstanding);
        public string StartText => Start.ToString("d", CultureInfo.CurrentUICulture);
        public string EndText => End.ToString("d", CultureInfo.CurrentUICulture);
    }

    private readonly ListCollectionView _view;
    private readonly List<Row> _rows = [];

    public LentView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;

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
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    // =================================================================
    //  Read
    // =================================================================

    private void Reload()
    {
        string? keepId = (Grid.SelectedItem as Row)?.Id;
        var today = DateOnly.FromDateTime(DateTime.Today);
        _rows.Clear();
        // the ones that need the most care first: overdue, then by priority, then by the nearest finish date (a header click sorts on top of this)
        foreach (var loan in Store.All
            .OrderBy(l => l.StateOn(today) == LoanState.Overdue ? 0 : 1)
            .ThenByDescending(l => l.Priority)
            .ThenBy(l => l.End))
            _rows.Add(new Row(loan, BorrowerStore.Instance.Get(loan.BorrowerId)?.Name ?? loan.BorrowerId, today));
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Id == keepId);

        // the file was damaged and replaced (the notice), or could not be read at all (nothing can be changed)
        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } r ? BackupService.RecoveryText("Str_Loan", r) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
        UpdateState();
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        if (TabOngoing.IsChecked == true && row.State == LoanState.Paid) return false;
        if (TabPaid.IsChecked == true && row.State != LoanState.Paid) return false;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0
            || row.Id.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.BorrowerName.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.PriorityText.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.StateText.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    private void ApplyFilter()
    {
        if (!IsLoaded) return;
        _view.Refresh();
        UpdateState();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e) => ApplyFilter();

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnClearFilter.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyFilter();
    }

    private void BtnClearFilter_Click(object sender, RoutedEventArgs e)
    {
        TxtFilter.Clear();
        TxtFilter.Focus();
    }

    private void UpdateState()
    {
        bool none = _view.Count == 0;
        string key = _rows.Count == 0 ? "Str_Loan_Empty"
            : TxtFilter.Text.Trim().Length > 0 ? "Str_Loan_NoMatch"
            : TabPaid.IsChecked == true ? "Str_Loan_NonePaid"
            : TabOngoing.IsChecked == true ? "Str_Loan_NoneOngoing" : "Str_Loan_NoMatch";
        TxtEmpty.Text = Loc.T(key);
        TxtEmpty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;

        bool canChange = Store.LoadError == null;
        bool selected = Grid.SelectedItem is Row;
        BtnDetails.IsEnabled = selected;
        BtnEdit.IsEnabled = canChange && selected;
        BtnDelete.IsEnabled = canChange && selected;
        BtnNew.IsEnabled = canChange;
    }

    /// <summary>Counts every loan, ongoing and paid: how many are active, what was lent, what is to collect, collected, outstanding, overdue.</summary>
    private void UpdateSummary()
    {
        var ci = CultureInfo.CurrentUICulture;
        var ongoing = _rows.Where(r => r.State != LoanState.Paid).ToList();
        SumActive.Text = ongoing.Count.ToString(ci);
        SumLent.Text = Money(_rows.Sum(r => r.Amount));
        SumTotal.Text = Money(_rows.Sum(r => r.Total));
        SumInterest.Text = Loc.F("Str_Loan_SumInterest", Money(_rows.Sum(r => r.Total - r.Amount)));
        SumPaid.Text = Money(_rows.Sum(r => r.Paid));
        SumOutstanding.Text = Money(_rows.Sum(r => r.Outstanding));
        SumOverdue.Text = _rows.Count(r => r.State == LoanState.Overdue).ToString(ci);
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new LoanDialogView(null, (name, borrower, priority, amount, interest, paid, start, end, installments, account) =>
        {
            string? problem = Store.Add(name, borrower, priority, amount, interest, paid, start, end, installments, out var created, account);
            if (problem == null && created != null) Select(created.Id);
            return problem;
        }, close));

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void BtnDetails_Click(object sender, RoutedEventArgs e) => ShowDetails();

    private void ShowDetails()
    {
        if (Grid.SelectedItem is not Row row || Store.Get(row.Id) is not { } loan) return;
        Window.ShowModalCard(close => new LoanDetailsView(loan, row.BorrowerName, DepositStore.Instance.All,
            () => { close(); QuickDeposit(row); },
            () => { close(); Grid.SelectedItem = _rows.FirstOrDefault(r => r.Id == loan.Id); EditSelected(); },
            close));
    }

    private void EditSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        var loan = Store.Get(row.Id);
        if (loan == null) return;
        Window.ShowModalCard(close => new LoanDialogView(loan, (name, borrower, priority, amount, interest, paid, start, end, installments, account)
            => Store.Update(loan.Id, name, borrower, priority, amount, interest, paid, start, end, installments, account), close));
    }

    // ---- quick deposit: record a payment on a loan without going to the Deposits page

    private void BtnRowDeposit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row row) QuickDeposit(row);
    }

    private void QuickDeposit(Row row)
    {
        if (!row.CanDeposit) return;
        if (DepositStore.Instance.LoadError is { } problem)
        {
            Window.ShowModalCard(close => new ConfirmDialogView(
                Loc.T("Str_Deposit_CannotAdd"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close));
            return;
        }
        Grid.SelectedItem = row;
        Window.ShowModalCard(close => new DepositDialogView(null,
            (loan, date, amount, note, account) => DepositStore.Instance.Add(loan, date, amount, note, out _, account), close, row.Id));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Loan_DeleteTitle"),
            Loc.F("Str_Loan_DeleteText", row.Id, row.BorrowerName, row.AmountText, row.Name),
            Loc.T("Str_Loan_Delete"), danger: true,
            () =>
            {
                string? problem = Store.Delete(row.Id);
                if (problem != null) Window.ShowModalCard(close2 => new ConfirmDialogView(
                    Loc.T("Str_Loan_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close2));
            }, close));
    }

    /// <summary>Selects a loan after it was created; the tab and filter change if they would hide it.</summary>
    private void Select(string id)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            if (!_view.Contains(row))
            {
                TxtFilter.Clear();
                (row.State == LoanState.Paid ? TabPaid : TabOngoing).IsChecked = true;
            }
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindRow(d) != null && !IsInButton(d)) ShowDetails();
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
        else if (e.Key == Key.Enter) { ShowDetails(); e.Handled = true; }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && Grid.SelectedItem is Row picked) { QuickDeposit(picked); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { BtnNew_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
