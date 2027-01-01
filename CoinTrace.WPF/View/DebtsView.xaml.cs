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

/// <summary>
/// The Debts page. Section "Debts": create, edit and delete what you owe, and record a payment. Section "Payment history": every payment, with what
/// was still owed after it; a payment can be corrected or deleted there.
/// </summary>
public partial class DebtsView : UserControl
{
    private static DebtStore Store => DebtStore.Instance;

    private sealed record DebtRow(Debt Debt, DebtState State)
    {
        public string Name => Debt.Name;
        public string Subtitle => $"{Debt.Id} · {DebtCategories.NameOf(Debt.Category)}";
        public PackIconKind CategoryIcon => CategoryPicker.Kind(DebtCategories.Of(Debt.Category).Icon);
        public string CategoryColor => DebtCategories.Of(Debt.Category).Color;
        public double Percent => Debt.TotalToPay <= 0 ? 0 : (double)Math.Min(100, Debt.TotalPaid * 100 / Debt.TotalToPay);
        public string PercentText => Math.Floor(Percent).ToString("0", CultureInfo.CurrentUICulture) + "%";   // never "100%" while something is owed
        public decimal Amount => Debt.Amount;
        public string AmountText => Money(Amount);
        public decimal Interest => Debt.InterestPercent;
        public string InterestText => Interest.ToString("0.##", CultureInfo.CurrentUICulture) + "%";
        public decimal Paid => Debt.TotalPaid;
        public string PaidText => Money(Paid);
        public decimal Balance => Debt.Balance;
        public string BalanceText => Money(Balance);
        public DateOnly DueOrder => State == DebtState.Paid ? DateOnly.MaxValue : Debt.NextDue;
        public string DueText => State == DebtState.Paid ? "—" : Debt.NextDue.ToString("d", CultureInfo.CurrentUICulture);
        public string StateText => Loc.T($"Str_Debt_State_{State}");
        public bool CanPay => State != DebtState.Paid;
    }

    private sealed record PaymentRow(string DebtId, DebtPayment Payment, string Debt, string Account, decimal Balance, int Order)
    {
        public string DateText => Payment.Date.ToString("d", CultureInfo.CurrentUICulture);
        public decimal Amount => Payment.Amount;
        public string AmountText => Money(Amount);
        public string Note => Payment.Note.ReplaceLineEndings(" ");
        public string BalanceText => Money(Balance);
    }

    private readonly List<DebtRow> _debts = [];
    private readonly List<PaymentRow> _payments = [];
    private readonly ListCollectionView _debtsView, _paymentsView;
    private bool _loading;

    public DebtsView()
    {
        InitializeComponent();
        _debtsView = new ListCollectionView(_debts) { Filter = MatchesDebt };
        _paymentsView = new ListCollectionView(_payments) { Filter = MatchesPayment };
        GridDebts.ItemsSource = _debtsView;
        GridHistory.ItemsSource = _paymentsView;

        Loaded += (_, _) =>
        {
            Store.Changed += OnChanged;
            AccountStore.Instance.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            AccountStore.Instance.Changed -= OnChanged;
            Preferences.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    private bool OnHistory => TabHistory.IsChecked == true;

    // =================================================================
    //  Read
    // =================================================================

    private void Reload()
    {
        _loading = true;
        string? keepDebt = (GridDebts.SelectedItem as DebtRow)?.Debt.Id;
        string? keepPayment = (GridHistory.SelectedItem as PaymentRow)?.Payment.Id;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var debts = Store.All;
        var accounts = AccountStore.Instance.All.ToDictionary(a => a.Id, a => a.Name);

        _debts.Clear();
        _debts.AddRange(debts.Select(d => new DebtRow(d, d.StateOn(today))).OrderBy(r => r.DueOrder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));

        // what was owed after each payment, going through them from the oldest; then newest first
        var lines = new List<(Debt Debt, DebtPayment Payment, decimal After)>();
        foreach (var d in debts)
        {
            decimal owed = d.TotalToPay - d.Paid;
            foreach (var p in d.Payments.OrderBy(p => p.Date).ThenBy(p => p.Created))
                lines.Add((d, p, Math.Max(0, owed -= p.Amount)));
        }
        _payments.Clear();
        _payments.AddRange(lines.OrderByDescending(x => x.Payment.Date).ThenByDescending(x => x.Payment.Created)
            .Select((x, n) => new PaymentRow(x.Debt.Id, x.Payment, x.Debt.Name, accounts.GetValueOrDefault(x.Payment.AccountId, "—"), x.After, -n)));

        BuildFilters();
        _debtsView.Refresh();
        _paymentsView.Refresh();
        GridDebts.SelectedItem = _debts.FirstOrDefault(r => r.Debt.Id == keepDebt);
        GridHistory.SelectedItem = _payments.FirstOrDefault(r => r.Payment.Id == keepPayment);

        string? notice = Store.LoadError != null ? Loc.T(Store.LoadError) : Store.Recovery is { } rec ? BackupService.RecoveryText("Str_Debt", rec) : null;
        TxtBanner.Text = notice ?? "";
        UnreadableBanner.Visibility = notice != null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        UpdateState();
    }

    private void BuildFilters()
    {
        var state = SelectedState;
        string? debt = SelectedDebt;
        DateOnly? month = SelectedMonth;

        Fill(CmbStateFilter, "Str_Expense_AllStatuses", Enum.GetValues<DebtState>().Select(s => ((object)s, Loc.T($"Str_Debt_State_{s}"))), state);
        Fill(CmbDebtFilter, "Str_Debt_AllDebts", _debts.Select(d => ((object)d.Debt.Id, d.Name)), debt);
        var months = _payments.Select(r => new DateOnly(r.Payment.Date.Year, r.Payment.Date.Month, 1))
            .Concat(month is { } m ? [m] : []).Distinct().OrderByDescending(x => x);
        Fill(CmbMonthFilter, "Str_Expense_AllMonths", months.Select(x => ((object)x, x.ToString("MMMM yyyy", CultureInfo.CurrentUICulture))), month);

        static void Fill(ComboBox box, string allKey, IEnumerable<(object Tag, string Text)> items, object? chosen)
        {
            box.Items.Clear();
            box.Items.Add(new ComboBoxItem { Content = Loc.T(allKey) });
            foreach (var (tag, text) in items) box.Items.Add(new ComboBoxItem { Tag = tag, Content = text });
            box.SelectedIndex = Math.Max(0, box.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => Equals(i.Tag, chosen)));
        }
    }

    private DebtState? SelectedState => (CmbStateFilter.SelectedItem as ComboBoxItem)?.Tag as DebtState?;

    private string? SelectedDebt => (CmbDebtFilter.SelectedItem as ComboBoxItem)?.Tag as string;

    private DateOnly? SelectedMonth => (CmbMonthFilter.SelectedItem as ComboBoxItem)?.Tag as DateOnly?;

    private bool Contains(params string[] values)
    {
        string text = TxtFilter.Text.Trim();
        return text.Length == 0 || values.Any(v => v.Contains(text, StringComparison.CurrentCultureIgnoreCase));
    }

    private bool MatchesDebt(object item)
    {
        var row = (DebtRow)item;
        if (SelectedState is { } state && row.State != state) return false;
        return Contains(row.Debt.Id, row.Name, row.StateText);
    }

    private bool MatchesPayment(object item)
    {
        var row = (PaymentRow)item;
        if (SelectedDebt is { } id && row.DebtId != id) return false;
        if (SelectedMonth is { } m && (row.Payment.Date.Year != m.Year || row.Payment.Date.Month != m.Month)) return false;
        return Contains(row.Debt, row.Account, row.Note, row.Payment.Id);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_loading) UpdateState();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _debtsView.Refresh();
        _paymentsView.Refresh();
        UpdateState();
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading || !IsLoaded) return;
        _debtsView.Refresh();
        _paymentsView.Refresh();
        UpdateState();
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateState();
    }

    private void UpdateState()
    {
        bool history = OnHistory;
        GridDebts.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        GridHistory.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        CmbStateFilter.Visibility = BtnNew.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        CmbDebtFilter.Visibility = CmbMonthFilter.Visibility = history ? Visibility.Visible : Visibility.Collapsed;

        bool canChange = Store.LoadError == null;
        bool selected = history ? GridHistory.SelectedItem is PaymentRow : GridDebts.SelectedItem is DebtRow;
        BtnNew.IsEnabled = canChange;
        BtnPay.IsEnabled = canChange && _debts.Any(d => d.CanPay);
        BtnEdit.IsEnabled = BtnDelete.IsEnabled = canChange && selected;

        var view = history ? _paymentsView : _debtsView;
        TxtEmpty.Text = Loc.T(_debts.Count == 0 ? "Str_Debt_Empty" : history && _payments.Count == 0 ? "Str_Debt_NoPayments" : "Str_Account_NoMatch");
        TxtEmpty.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
    }

    /// <summary>All your debts, whatever the filters show; the next due is the soonest one not paid off.</summary>
    private void UpdateSummary()
    {
        SumCount.Text = _debts.Count.ToString(CultureInfo.CurrentUICulture);
        SumTotal.Text = Money(_debts.Sum(d => d.Debt.TotalToPay));
        SumPaid.Text = Money(_debts.Sum(d => d.Paid));
        SumBalance.Text = Money(_debts.Sum(d => d.Balance));
        var next = _debts.Where(d => d.CanPay).OrderBy(d => d.DueOrder).FirstOrDefault();
        SumNext.Text = next == null ? "—" : $"{next.DueText} · {next.Name}";
    }

    // =================================================================
    //  Create, pay, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e) => Window.ShowModalCard(close => new DebtDialogView(null, close));

    private void BtnPay_Click(object sender, RoutedEventArgs e)
        => Pay(OnHistory ? SelectedDebt : (GridDebts.SelectedItem as DebtRow)?.Debt.Id);

    private void BtnRowPay_Click(object sender, RoutedEventArgs e) => Pay((((FrameworkElement)sender).DataContext as DebtRow)?.Debt.Id);

    private void Pay(string? debtId)
    {
        if (Store.LoadError == null) Window.ShowModalCard(close => new PaymentDialogView(debtId, null, close));
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null) return;
        if (OnHistory)
        {
            if (GridHistory.SelectedItem is PaymentRow row)
                Window.ShowModalCard(close => new PaymentDialogView(row.DebtId, row.Payment, close));
        }
        else if (GridDebts.SelectedItem is DebtRow row && Store.Get(row.Debt.Id) is { } debt)
        {
            Window.ShowModalCard(close => new DebtDialogView(debt, close));
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null) return;
        if (OnHistory)
        {
            if (GridHistory.SelectedItem is PaymentRow row)
                Confirm(Loc.T("Str_Debt_DeletePaymentTitle"), Loc.F("Str_Debt_DeletePaymentText", row.AmountText, row.Debt, row.DateText),
                    () => Store.DeletePayment(row.DebtId, row.Payment.Id));
        }
        else if (GridDebts.SelectedItem is DebtRow row)
        {
            Confirm(Loc.T("Str_Debt_DeleteTitle"), Loc.F("Str_Debt_DeleteText", row.Name), () => Store.Delete(row.Debt.Id));
        }
    }

    private static void Confirm(string title, string text, Func<string?> delete)
        => Window.ShowModalCard(close => new ConfirmDialogView(title, text, Loc.T("Str_Expense_Delete"), danger: true, () =>
        {
            if (delete() is { } problem)
                Window.ShowModalCard(c => new ConfirmDialogView(Loc.T("Str_Expense_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, c));
        }, close));

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not DataGridRow)
        {
            if (d is Button) return;
            d = VisualTreeHelper.GetParent(d);
        }
        if (d != null) EditSelected();
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { EditSelected(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && Store.LoadError == null)
        {
            if (OnHistory) BtnPay_Click(this, new RoutedEventArgs()); else BtnNew_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }
}
