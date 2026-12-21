using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// The Borrowers page: a list you can filter and sort, with create (New), read (the grid and the summary), update (Edit, or double-click)
/// and delete (Delete, or the Del key). The data and its rules are in <see cref="BorrowerStore"/>.
/// </summary>
public partial class BorrowersView : UserControl
{
    private static BorrowerStore Store => BorrowerStore.Instance;

    /// <summary>One line of the grid: a borrower plus what the loans say about it.</summary>
    private sealed record Row(Borrower Borrower, BorrowerStats Stats, string BalanceText)
    {
        public string Id => Borrower.Id;
        public string Name => Borrower.Name;
        public BorrowerStatus Status => Borrower.Status;
        public string StatusText => BorrowerDialogView.StatusText(Borrower.Status);
        public int Loans => Stats.Loans;
        public decimal Balance => Stats.Balance;
        public Attention Attention => Stats.Attention;
        public int Score => Stats.Score ?? -1;
        public bool Good => Stats.Score >= 80 && Stats.Attention == Attention.None;

        /// <summary>The follow-up in one line: the score and what to do.</summary>
        public string RecordsText => Stats.Score is not { } score ? "—"
            : Loc.F("Str_Borrower_Records_Line", score, Loc.T(Stats.Attention switch
            {
                Attention.Overdue => "Str_Borrower_Rec_Overdue",
                Attention.Watch => "Str_Borrower_Rec_Watch",
                _ => "Str_Borrower_Rec_Ok",
            }));

        /// <summary>What you wrote, then the note the app writes from how the loans are going.</summary>
        public string Notes => string.Join("  ·  ", new[] { Borrower.Notes.ReplaceLineEndings(" "), AutoNote() }.Where(n => n.Length > 0));

        private string AutoNote()
        {
            var s = Stats;
            if (s.Loans == 0 || s.Score == null) return "";
            if (s.Overdue > 0) return Loc.F("Str_Borrower_Auto_Overdue", s.Overdue);
            if (s.Behind > 0) return Loc.F("Str_Borrower_Auto_Behind", s.Behind);
            if (s.PaidLate > 0) return Loc.T("Str_Borrower_Auto_PaidLate");
            return Loc.T("Str_Borrower_Auto_Ok");
        }
    }

    private readonly ListCollectionView _view;
    private readonly List<Row> _rows = [];
    private bool _loading;

    public BorrowersView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = Matches };
        Grid.ItemsSource = _view;

        Loaded += (_, _) =>
        {
            Store.Changed += OnStoreChanged;
            LoanStore.Instance.Changed += OnStoreChanged;
            Preferences.Changed += OnStoreChanged;
            ThemeManager.LanguageChanged += OnStoreChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnStoreChanged;
            LoanStore.Instance.Changed -= OnStoreChanged;
            Preferences.Changed -= OnStoreChanged;
            ThemeManager.LanguageChanged -= OnStoreChanged;
        };
    }

    // the store can change from another thread (a restore), the language and currency change texts
    private void OnStoreChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    // =================================================================
    //  Read: the rows, the filter, the summary
    // =================================================================

    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    private void Reload()
    {
        _loading = true;
        string? keepId = (Grid.SelectedItem as Row)?.Id;

        // the status filter (its texts follow the language)
        int filter = Math.Max(0, CmbStatusFilter.SelectedIndex);
        CmbStatusFilter.Items.Clear();
        CmbStatusFilter.Items.Add(new ComboBoxItem { Content = Loc.T("Str_Borrower_AllStatuses") });
        foreach (var status in Enum.GetValues<BorrowerStatus>())
            CmbStatusFilter.Items.Add(new ComboBoxItem { Tag = status, Content = BorrowerDialogView.StatusText(status) });
        CmbStatusFilter.SelectedIndex = filter;

        var all = Store.All;
        _rows.Clear();
        foreach (var b in all)
        {
            var stats = Store.StatsFor(b.Id);
            _rows.Add(new Row(b, stats, Money(stats.Balance)));
        }
        _view.Refresh();
        Grid.SelectedItem = _rows.FirstOrDefault(r => r.Id == keepId);

        // the file was damaged and replaced (the notice), or could not be read at all (nothing can be changed)
        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } r ? BackupService.RecoveryText("Str_Borrower", r) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        UpdateSummary();
        UpdateState();
    }

    private bool Matches(object item)
    {
        var row = (Row)item;
        if (CmbStatusFilter.SelectedItem is ComboBoxItem { Tag: BorrowerStatus wanted } && row.Status != wanted) return false;
        string text = TxtFilter.Text.Trim();
        return text.Length == 0
            || row.Id.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Notes.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    private void ApplyFilter()
    {
        if (_loading) return;
        _view.Refresh();
        UpdateState();
    }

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

    private void CmbStatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    /// <summary>The text over the empty list, and which buttons can be used.</summary>
    private void UpdateState()
    {
        bool none = _view.Count == 0;
        TxtEmpty.Text = Loc.T(_rows.Count == 0 ? "Str_Borrower_Empty" : "Str_Borrower_NoMatch");
        TxtEmpty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;

        bool canChange = Store.LoadError == null;
        bool selected = Grid.SelectedItem is Row;
        BtnEdit.IsEnabled = canChange && selected;
        BtnDelete.IsEnabled = canChange && selected;
        BtnNew.IsEnabled = canChange;
    }

    /// <summary>The summary counts all the borrowers, not only the ones the filter shows.</summary>
    private void UpdateSummary()
    {
        SumBorrowers.Text = _rows.Count.ToString(CultureInfo.CurrentUICulture);
        SumActive.Text = _rows.Count(r => r.Status == BorrowerStatus.Active).ToString(CultureInfo.CurrentUICulture);
        SumInactive.Text = _rows.Count(r => r.Status == BorrowerStatus.Inactive).ToString(CultureInfo.CurrentUICulture);
        SumBlocked.Text = _rows.Count(r => r.Status == BorrowerStatus.Blocked).ToString(CultureInfo.CurrentUICulture);
        SumLoans.Text = _rows.Sum(r => r.Loans).ToString(CultureInfo.CurrentUICulture);
        SumBalance.Text = Money(_rows.Sum(r => r.Balance));
        SumAttention.Text = _rows.Count(r => r.Attention != Attention.None).ToString(CultureInfo.CurrentUICulture);
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new BorrowerDialogView(null,
            (name, status, notes) =>
            {
                string? problem = Store.Add(name, status, notes, out var created);
                if (problem == null && created != null) Select(created.Id);
                return problem;
            }, close));

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        var borrower = Store.Get(row.Id);
        if (borrower == null) return;
        Window.ShowModalCard(close => new BorrowerDialogView(borrower,
            (name, status, notes) => Store.Update(borrower.Id, name, status, notes), close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null || Grid.SelectedItem is not Row row) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Borrower_DeleteTitle"),
            Loc.F("Str_Borrower_DeleteText", row.Name, row.Id),
            Loc.T("Str_Borrower_Delete"), danger: true,
            () =>
            {
                string? problem = Store.Delete(row.Id);
                if (problem != null) Window.ShowModalCard(close2 => new ConfirmDialogView(
                    Loc.T("Str_Borrower_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, close2));
            }, close));
    }

    /// <summary>Selects (and scrolls to) a borrower after it was created; the filter is cleared if it would hide it.</summary>
    private void Select(string id)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            if (!_view.Contains(row)) { TxtFilter.Clear(); CmbStatusFilter.SelectedIndex = 0; }
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // only a double-click on a row (not on the header or the scrollbar)
        if (e.OriginalSource is DependencyObject d && FindRow(d) != null) EditSelected();
    }

    private static DataGridRow? FindRow(DependencyObject d)
    {
        while (d != null && d is not DataGridRow) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as DataGridRow;
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;   // typing in a field: Del and Enter are for the text
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { EditSelected(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { BtnNew_Click(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
