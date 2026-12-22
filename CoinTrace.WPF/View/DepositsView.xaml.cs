using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// The Deposits page: the payments received on loans, with create (New), read (grid and summary), update (Edit, or double-click) and delete (Del).
/// A deposit adds to what its loan has paid, so the Lent and Borrowers pages change with it.
/// </summary>
public partial class DepositsView : UserControl
{
    private static DepositStore Store => DepositStore.Instance;

    /// <summary>One line of the grid.</summary>
    private sealed record Row(Deposit Deposit, string BorrowerName, string LoanName)
    {
        public string Id => Deposit.Id;
        public string LoanId => Deposit.LoanId;
        public DateOnly Date => Deposit.Date;
        public decimal Amount => Deposit.Amount;
        public string Note => Deposit.Note.ReplaceLineEndings(" ");
        public string DateText => Date.ToString("d", CultureInfo.CurrentUICulture);
        public string AmountText => Money(Amount);
    }

    private readonly ListCollectionView _view;
    private readonly List<Row> _rows = [];

    public DepositsView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;

        Loaded += (_, _) =>
        {
            // the loan store also reports deposit and borrower changes, so this is enough
            LoanStore.Instance.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            LoanStore.Instance.Changed -= OnChanged;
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
        var loans = LoanStore.Instance.All.ToDictionary(l => l.Id);
        _rows.Clear();
        // newest first
        foreach (var d in Store.All.OrderByDescending(d => d.Date).ThenByDescending(d => d.Id))
        {
            string borrower = loans.TryGetValue(d.LoanId, out var loan) ? BorrowerStore.Instance.Get(loan.BorrowerId)?.Name ?? loan.BorrowerId : "—";
            _rows.Add(new Row(d, borrower, loans.TryGetValue(d.LoanId, out var ln) && ln.Name.Length > 0 ? ln.Name : "—"));
        }
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Id == keepId);

        // the file was damaged and replaced (the notice), or could not be read at all (nothing can be changed)
        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } r ? BackupService.RecoveryText("Str_Deposit", r) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
        UpdateState();
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0
            || row.Id.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.LoanId.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.LoanName.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.BorrowerName.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Note.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnClearFilter.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!IsLoaded) return;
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
        TxtEmpty.Text = Loc.T(_rows.Count == 0 ? "Str_Deposit_Empty" : "Str_Deposit_NoMatch");
        TxtEmpty.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool canChange = Store.LoadError == null;
        bool selected = Grid.SelectedItem is Row;
        BtnEdit.IsEnabled = canChange && selected;
        BtnDelete.IsEnabled = canChange && selected;
        BtnNew.IsEnabled = canChange;
    }

    /// <summary>Counts every deposit: how many, the total collected, this month, the largest and the latest date.</summary>
    private void UpdateSummary()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        SumCount.Text = _rows.Count.ToString(CultureInfo.CurrentUICulture);
        SumTotal.Text = Money(_rows.Sum(r => r.Amount));
        SumMonth.Text = Money(_rows.Where(r => r.Date.Year == today.Year && r.Date.Month == today.Month).Sum(r => r.Amount));
        SumLargest.Text = Money(_rows.Count == 0 ? 0 : _rows.Max(r => r.Amount));
        SumLast.Text = _rows.Count == 0 ? "—" : _rows.Max(r => r.Date).ToString("d", CultureInfo.CurrentUICulture);
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new DepositDialogView(null, (loan, date, amount, note, account) =>
        {
            string? problem = Store.Add(loan, date, amount, note, out var created, account);
            if (problem == null && created != null) Select(created.Id);
            return problem;
        }, close));

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        var deposit = Store.Get(row.Id);
        if (deposit == null) return;
        Window.ShowModalCard(close => new DepositDialogView(deposit, (_, date, amount, note, account)
            => Store.Update(deposit.Id, date, amount, note, account), close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Deposit_DeleteTitle"),
            Loc.F("Str_Deposit_DeleteText", row.Id, row.AmountText, row.LoanId),
            Loc.T("Str_Deposit_Delete"), danger: true,
            () =>
            {
                string? problem = Store.Delete(row.Id);
                if (problem != null) Window.ShowModalCard(close2 => new ConfirmDialogView(
                    Loc.T("Str_Deposit_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close2));
            }, close));
    }

    /// <summary>Selects a deposit after it was created; the filter is cleared if it would hide it.</summary>
    private void Select(string id)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            if (!_view.Contains(row)) TxtFilter.Clear();
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindRow(d) != null) EditSelected();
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
