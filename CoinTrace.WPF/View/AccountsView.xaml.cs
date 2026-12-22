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
/// The Accounts page. Section "Accounts": create, edit and delete accounts, with what each one has now. Section "History": every line that moved
/// money in or out, with the balance after it. Only movements made by hand can be edited or deleted here; loans, deposits and expenses are changed
/// on their own page and the history follows.
/// </summary>
public partial class AccountsView : UserControl
{
    private static AccountStore Store => AccountStore.Instance;

    private sealed record AccountRow(Account Account, decimal Balance, string TypeText, PackIconKind TypeIcon, string TypeColor)
    {
        public string Id => Account.Id;
        public string Name => Account.Name;
        public string Subtitle => $"{Id} · {TypeText}";
        public string Bank => Account.Bank;
        public string Last4Text => Account.Last4.Length == 0 ? "" : "•••• " + Account.Last4;
        public string Currency => Account.Currency;
        public string BalanceText => Money(Balance, Account.Currency);
    }

    private sealed record HistoryRow(LedgerEntry Entry, Account Owner, int Order)
    {
        public string DateText => Entry.Date.ToString("d", CultureInfo.CurrentUICulture);
        public string Account => Owner.Name;
        public EntryKind Kind => Entry.Kind;
        public string KindText => Loc.T($"Str_Entry_{Kind}");
        public string Details => Entry.Text;
        public decimal Amount => Entry.Amount;
        public bool IsOut => Amount < 0;
        public string AmountText => (Amount > 0 ? "+" : "") + Money(Amount, Owner.Currency);
        public decimal Balance => Entry.Balance;
        public string BalanceText => Money(Balance, Owner.Currency);
        public bool IsManual => Kind is EntryKind.In or EntryKind.Out or EntryKind.TransferIn or EntryKind.TransferOut;
    }

    private readonly List<AccountRow> _accounts = [];
    private readonly List<HistoryRow> _history = [];
    private readonly ListCollectionView _accountsView, _historyView;
    private bool _loading;

    public AccountsView()
    {
        InitializeComponent();
        _accountsView = new ListCollectionView(_accounts) { Filter = MatchesAccount };
        _historyView = new ListCollectionView(_history) { Filter = MatchesHistory };
        GridAccounts.ItemsSource = _accountsView;
        GridHistory.ItemsSource = _historyView;

        Loaded += (_, _) =>
        {
            Store.Changed += OnChanged;
            LoanStore.Instance.Changed += OnChanged;   // also raised when the deposits change
            ExpenseStore.Instance.Changed += OnChanged;
            DebtStore.Instance.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            Reload();
            Focus();
        };
        Unloaded += (_, _) =>
        {
            Store.Changed -= OnChanged;
            LoanStore.Instance.Changed -= OnChanged;
            ExpenseStore.Instance.Changed -= OnChanged;
            DebtStore.Instance.Changed -= OnChanged;
            Preferences.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static string Money(decimal value, string currency)
        => (value < 0 ? "-" : "") + Preferences.SymbolOf(currency) + Math.Abs(value).ToString("N2", CultureInfo.CurrentUICulture);

    private bool OnHistory => TabHistory.IsChecked == true;

    // =================================================================
    //  Read
    // =================================================================

    private void Reload()
    {
        _loading = true;
        string? keepAccount = (GridAccounts.SelectedItem as AccountRow)?.Id;
        var keepEntry = (GridHistory.SelectedItem as HistoryRow)?.Entry;

        var accounts = Store.All;
        var entries = AccountLedger.Build(accounts, Store.Movements, LoanStore.Instance.All, DepositStore.Instance.All, ExpenseStore.Instance.All, DebtStore.Instance.All);
        var balances = AccountLedger.Balances(entries);
        var byId = accounts.ToDictionary(a => a.Id);

        _accounts.Clear();
        var types = AccountTypeStore.Instance.Items().ToDictionary(t => t.Id);
        _accounts.AddRange(accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a =>
            types.TryGetValue(a.Type, out var type)
                ? new AccountRow(a, balances[a.Id], type.Name, CategoryPicker.Kind(type.Icon), type.Color)
                : new AccountRow(a, balances[a.Id], a.Type, PackIconKind.TagOutline, PickColors.Or(null, a.Type))));

        // newest first; Order keeps the ledger's order inside one day, so the balance column reads right
        _history.Clear();
        _history.AddRange(entries.Select((e, i) => (e, i))
            .OrderByDescending(x => x.e.Date).ThenByDescending(x => x.e.Created).ThenByDescending(x => x.i)
            .Select((x, n) => new HistoryRow(x.e, byId[x.e.AccountId], -n)));

        BuildFilters();
        _accountsView.Refresh();
        _historyView.Refresh();
        GridAccounts.SelectedItem = _accounts.FirstOrDefault(r => r.Id == keepAccount);
        GridHistory.SelectedItem = keepEntry == null ? null : _history.FirstOrDefault(r => r.Entry.SourceId == keepEntry.SourceId && r.Entry.Kind == keepEntry.Kind);

        ShowNotice();
        ShowPaydays(accounts);
        _loading = false;
        UpdateState();
    }

    /// <summary>One line for each account with a payday that has arrived: the amount (editable), Confirm and Skip.</summary>
    private void ShowPaydays(IReadOnlyList<Account> accounts)
    {
        PaydayRows.Children.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var account in accounts.Where(a => a.Payday != null).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var pending = PaySchedule.Pending(account.Payday!, today);
            if (pending.Count == 0) continue;

            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            text.Text = Loc.F("Str_Pay_Line", account.Name, pending[0].Paid.ToString("d", CultureInfo.CurrentCulture))
                + (pending.Count > 1 ? "  " + Loc.F("Str_Pay_More", pending.Count - 1) : "");

            var symbol = new TextBlock { Text = Preferences.SymbolOf(account.Currency), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            symbol.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var amount = new TextBox { Width = 120, Text = account.Payday!.Amount.ToString("0.##", CultureInfo.CurrentCulture), VerticalAlignment = VerticalAlignment.Center };

            var confirm = new Button { Content = Loc.T("Str_Pay_Confirm"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0) };
            confirm.SetResourceReference(StyleProperty, "AccentPrimaryButtonStyle");
            confirm.Click += (_, _) =>
            {
                decimal.TryParse(amount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal value);   // 0 is refused by the store
                Report(Store.ConfirmPayday(account.Id, value, Loc.T("Str_Pay_Note")));
            };
            var skip = new Button { Content = Loc.T("Str_Pay_Skip"), Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0) };
            skip.Click += (_, _) => Report(Store.SkipPayday(account.Id));

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (UIElement part in new UIElement[] { symbol, amount, confirm, skip }) actions.Children.Add(part);
            DockPanel.SetDock(actions, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(actions);
            row.Children.Add(text);
            PaydayRows.Children.Add(row);
        }
        PaydayCard.Visibility = PaydayRows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        void Report(string? problem)
        {
            TxtPayError.Text = problem == null ? "" : Loc.T(problem);
            TxtPayError.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>A file was damaged and replaced, or something this page adds up cannot be read (the balances would be wrong).</summary>
    private void ShowNotice()
    {
        var notices = new List<string>();
        if (Store.LoadError != null) notices.Add(Loc.T(Store.LoadError));
        else if (Store.Recovery is { } r) notices.Add(BackupService.RecoveryText(r.File == AccountStore.AccountsFile ? "Str_Account" : "Str_Movement", r.Done));
        if (LoanStore.Instance.LoadError != null || DepositStore.Instance.LoadError != null || ExpenseStore.Instance.LoadError != null
            || DebtStore.Instance.LoadError != null)
            notices.Add(Loc.T("Str_Account_BalancesIncomplete"));
        TxtBanner.Text = string.Join(Environment.NewLine, notices);
        UnreadableBanner.Visibility = notices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Account, type of line and month (their texts follow the language); what was chosen stays chosen.</summary>
    private void BuildFilters()
    {
        string? account = SelectedAccount;
        EntryKind? kind = SelectedKind;
        DateOnly? month = SelectedMonth;

        Fill(CmbAccountFilter, "Str_Account_AllAccounts", _accounts.Select(a => ((object)a.Id, a.Name)), account);
        Fill(CmbKindFilter, "Str_Account_AllKinds", Enum.GetValues<EntryKind>().Select(k => ((object)k, Loc.T($"Str_Entry_{k}"))), kind);
        var months = _history.Select(r => new DateOnly(r.Entry.Date.Year, r.Entry.Date.Month, 1))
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

    private string? SelectedAccount => (CmbAccountFilter.SelectedItem as ComboBoxItem)?.Tag as string;

    private EntryKind? SelectedKind => (CmbKindFilter.SelectedItem as ComboBoxItem)?.Tag as EntryKind?;

    private DateOnly? SelectedMonth => (CmbMonthFilter.SelectedItem as ComboBoxItem)?.Tag as DateOnly?;

    private bool Contains(params string[] values)
    {
        string text = TxtFilter.Text.Trim();
        return text.Length == 0 || values.Any(v => v.Contains(text, StringComparison.CurrentCultureIgnoreCase));
    }

    private bool MatchesAccount(object item)
    {
        var row = (AccountRow)item;
        return Contains(row.Id, row.Name, row.TypeText, row.Bank, row.Account.Last4, row.Currency);
    }

    private bool MatchesHistory(object item)
    {
        var row = (HistoryRow)item;
        if (SelectedAccount is { } id && row.Entry.AccountId != id) return false;
        if (SelectedKind is { } kind && row.Kind != kind) return false;
        if (SelectedMonth is { } m && (row.Entry.Date.Year != m.Year || row.Entry.Date.Month != m.Month)) return false;
        return Contains(row.Account, row.KindText, row.Details, row.Entry.SourceId);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_loading) UpdateState();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        _historyView.Refresh();
        UpdateState();
    }

    private void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        TxtFilterHint.Visibility = TxtFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading || !IsLoaded) return;
        _accountsView.Refresh();
        _historyView.Refresh();
        UpdateState();
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateState();
    }

    private void UpdateState()
    {
        bool history = OnHistory;
        GridAccounts.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
        GridHistory.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        CmbAccountFilter.Visibility = CmbKindFilter.Visibility = CmbMonthFilter.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        BtnNew.Visibility = history ? Visibility.Collapsed : Visibility.Visible;

        bool canChange = Store.LoadError == null;
        bool selected = history
            ? GridHistory.SelectedItem is HistoryRow { IsManual: true }
            : GridAccounts.SelectedItem is AccountRow;
        BtnNew.IsEnabled = canChange;
        BtnMove.IsEnabled = canChange && _accounts.Count > 0;
        BtnEdit.IsEnabled = BtnDelete.IsEnabled = canChange && selected;

        var view = history ? _historyView : _accountsView;
        TxtEmpty.Text = Loc.T(_accounts.Count == 0 ? "Str_Account_Empty" : "Str_Account_NoMatch");
        TxtEmpty.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
    }

    /// <summary>
    /// One total per currency (they are never added together). Accounts: what you have, and what came in and went out this month.
    /// History: the same for the lines shown. Transfers between your accounts count as neither in nor out.
    /// </summary>
    private void UpdateSummary()
    {
        var today = DateTime.Today;
        bool history = OnHistory;
        var shown = history
            ? _historyView.Cast<HistoryRow>().ToList()
            : _history.Where(r => r.Entry.Date.Year == today.Year && r.Entry.Date.Month == today.Month).ToList();
        var moved = shown.Where(r => r.Kind is not (EntryKind.Opening or EntryKind.TransferIn or EntryKind.TransferOut)).ToList();

        var accounts = history && SelectedAccount is { } id ? _accounts.Where(a => a.Id == id).ToList() : _accounts;
        LblSumCount.Text = Loc.T(history ? "Str_Account_SumLines" : "Str_Account_SumCount");
        LblSumIn.Text = Loc.T(history ? "Str_Account_SumInShown" : "Str_Account_SumIn");
        LblSumOut.Text = Loc.T(history ? "Str_Account_SumOutShown" : "Str_Account_SumOut");
        SumCount.Text = (history ? shown.Count : _accounts.Count).ToString(CultureInfo.CurrentUICulture);
        SumBalance.Text = Totals(accounts.Select(a => (a.Currency, a.Balance)));
        SumIn.Text = Totals(moved.Where(r => r.Amount > 0).Select(r => (r.Owner.Currency, r.Amount)));
        SumOut.Text = Totals(moved.Where(r => r.Amount < 0).Select(r => (r.Owner.Currency, -r.Amount)));
    }

    private static string Totals(IEnumerable<(string Currency, decimal Value)> values)
    {
        var parts = values.GroupBy(v => v.Currency).OrderBy(g => g.Key).Select(g => Money(g.Sum(v => v.Value), g.Key)).ToList();
        return parts.Count == 0 ? "—" : string.Join("  ·  ", parts);
    }

    // =================================================================
    //  Create, update, delete
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnNew_Click(object sender, RoutedEventArgs e)
        => Window.ShowModalCard(close => new AccountDialogView(null, (name, type, currency, opening, bank, last4, payday)
            => Store.Add(name, type, currency, opening, bank, last4, out _, payday), close));

    private void BtnMove_Click(object sender, RoutedEventArgs e)
    {
        if (Store.LoadError != null || _accounts.Count == 0) return;
        string? preset = OnHistory ? SelectedAccount : (GridAccounts.SelectedItem as AccountRow)?.Id;
        Window.ShowModalCard(close => new MovementDialogView(null, preset, close));
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void EditSelected()
    {
        if (Store.LoadError != null) return;
        if (OnHistory)
        {
            if (GridHistory.SelectedItem is HistoryRow { IsManual: true } line && Store.GetMovement(line.Entry.SourceId) is { } movement)
                Window.ShowModalCard(close => new MovementDialogView(movement, null, close));
        }
        else if (GridAccounts.SelectedItem is AccountRow row && Store.Get(row.Id) is { } account)
        {
            Window.ShowModalCard(close => new AccountDialogView(account, (name, type, currency, opening, bank, last4, payday)
                => Store.Update(account.Id, name, type, currency, opening, bank, last4, payday), close));
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        if (Store.LoadError != null) return;
        if (OnHistory)
        {
            if (GridHistory.SelectedItem is HistoryRow { IsManual: true } line)
                Confirm(Loc.T("Str_Movement_DeleteTitle"), Loc.F("Str_Movement_DeleteText", line.KindText, line.DateText, line.AmountText),
                    () => Store.DeleteMovement(line.Entry.SourceId));
        }
        else if (GridAccounts.SelectedItem is AccountRow row)
        {
            Confirm(Loc.T("Str_Account_DeleteTitle"), Loc.F("Str_Account_DeleteText", row.Name), () => Store.Delete(row.Id));
        }
    }

    private static void Confirm(string title, string text, Func<string?> delete)
        => Window.ShowModalCard(close => new ConfirmDialogView(title, text, Loc.T("Str_Expense_Delete"), danger: true, () =>
        {
            if (delete() is { } problem)
                Window.ShowModalCard(c => new ConfirmDialogView(Loc.T("Str_Expense_CannotDelete"), Loc.T(problem), Loc.T("Str_Common_Ok"), danger: false, () => { }, c));
        }, close));

    // ---- money in or out (chosen in the card) and transfer, straight from a row

    private void BtnRowMoney_Click(object sender, RoutedEventArgs e) => RowMovement(sender, MovementKind.In);

    private void BtnRowTransfer_Click(object sender, RoutedEventArgs e) => RowMovement(sender, MovementKind.Transfer);

    private void RowMovement(object sender, MovementKind kind)
    {
        if (Store.LoadError != null || ((FrameworkElement)sender).DataContext is not AccountRow row) return;
        GridAccounts.SelectedItem = row;
        Window.ShowModalCard(close => new MovementDialogView(null, row.Id, close, kind));
    }

    private void BtnRowHistory_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AccountRow row) return;
        TxtFilter.Clear();
        TabHistory.IsChecked = true;
        CmbKindFilter.SelectedIndex = 0;
        CmbMonthFilter.SelectedIndex = 0;
        CmbAccountFilter.SelectedItem = CmbAccountFilter.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, row.Id));
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not DataGridRow)
        {
            if (d is Button) return;
            d = VisualTreeHelper.GetParent(d);
        }
        if (d is DataGridRow) EditSelected();
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { EditSelected(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (OnHistory) BtnMove_Click(this, new RoutedEventArgs());
            else if (Store.LoadError == null) BtnNew_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }
}
