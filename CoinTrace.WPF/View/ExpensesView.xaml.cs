using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Controllers;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for ExpensesView.xaml
    ///
    /// Bills and spending (credit card, internet, utilities...). All data work
    /// goes through <see cref="ExpenseManager"/>; this file only drives the UI:
    /// the filtered grid (bills still to pay first, soonest due on top), the
    /// sidebar summary and per-category breakdown, and three overlay dialogs
    /// (New/Edit, Mark as Paid, Remove) sharing one scrim.
    /// </summary>
    public partial class ExpensesView : UserControl
    {
        private const double ExpandedSidebarWidth = 300;
        private const double CollapsedSidebarWidth = 56;

        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
        private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));

        private readonly ExpenseManager _expenses = ExpenseManager.Instance;
        private readonly ListCollectionView _view;

        private Expense _editing;        // null while the editor is in "New Expense" mode
        private Expense _paying;         // bill the Mark as Paid dialog is for
        private Expense _pendingDelete;  // expense waiting on the delete confirmation

        // Name follows the category ("Internet", "Credit card"...) until the user types their own.
        private string _autoName = string.Empty;
        private bool _settingName;

        private bool _sidebarCollapsed;

        /// <summary>One row of the sidebar's "By category" list.</summary>
        public sealed class CategoryTotal
        {
            public string Label { get; set; }
            public string Icon { get; set; }
            public string Color { get; set; }
            public decimal Amount { get; set; }
            public double Percent { get; set; }
        }

        /// <summary>Default order: still-to-pay bills first (soonest due on top), then paid ones (latest first).</summary>
        private sealed class DueOrder : IComparer
        {
            public int Compare(object x, object y)
            {
                var a = (Expense)x;
                var b = (Expense)y;
                if (a.IsPaid != b.IsPaid) return a.IsPaid ? 1 : -1;
                int byDate = a.IsPaid ? b.DueDate.CompareTo(a.DueDate) : a.DueDate.CompareTo(b.DueDate);
                return byDate != 0 ? byDate : a.Id.CompareTo(b.Id);
            }
        }

        public ExpensesView()
        {
            InitializeComponent();

            _view = new ListCollectionView(_expenses.Expenses) { Filter = FilterExpense, CustomSort = new DueOrder() };
            DataGridExpenses.ItemsSource = _view;

            CmbExpenseCategory.ItemsSource = ExpenseCategories.All;

            // Category filter: "All" + every category.
            CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = "All" });
            foreach (var info in ExpenseCategories.All)
                CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = info.Label, Tag = info.Category });
            CmbCategoryFilter.SelectedIndex = 0;

            Loaded += ExpensesView_Loaded;
            Unloaded += ExpensesView_Unloaded;
        }

        private static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        // ================================================================ load

        private void ExpensesView_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _expenses.EnsureLoaded();   // no-op after the first time
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Couldn't load expenses from:\n{_expenses.FilePath}\n\n{ex.Message}",
                    "Expenses",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            try { BudgetManager.Instance.EnsureLoaded(); }
            catch (Exception ex) { TxtBudgetAlert.Text = $"Couldn't read budgets: {ex.Message}"; TxtBudgetAlert.Visibility = Visibility.Visible; }

            _expenses.Expenses.CollectionChanged -= Expenses_CollectionChanged;
            _expenses.Expenses.CollectionChanged += Expenses_CollectionChanged;

            RefreshAll();   // also re-evaluates "due soon" / "overdue" for today's date
        }

        private void ExpensesView_Unloaded(object sender, RoutedEventArgs e)
            => _expenses.Expenses.CollectionChanged -= Expenses_CollectionChanged;

        private void Expenses_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        // ================================================================ filter + summary

        private bool FilterExpense(object item)
        {
            if (!(item is Expense expense)) return false;

            // Category
            if (CmbCategoryFilter?.SelectedItem is ComboBoxItem categoryItem
                && categoryItem.Tag is ExpenseCategory category
                && expense.Category != category)
                return false;

            // Status: 0 All, 1 Not paid yet, 2 Due soon, 3 Overdue, 4 Upcoming, 5 Paid
            switch (CmbStatusFilter?.SelectedIndex ?? 0)
            {
                case 1 when expense.IsPaid: return false;
                case 2 when expense.Status != ExpenseStatus.DueSoon: return false;
                case 3 when expense.Status != ExpenseStatus.Overdue: return false;
                case 4 when expense.Status != ExpenseStatus.Upcoming: return false;
                case 5 when !expense.IsPaid: return false;
            }

            // Due: 0 Any time, 1 This month, 2 Next month, 3 Last month, 4 Next 30 days, 5 This year
            var today = DateTime.Today;
            var due = expense.DueDate;
            switch (CmbPeriodFilter?.SelectedIndex ?? 0)
            {
                case 1 when !SameMonth(due, today): return false;
                case 2 when !SameMonth(due, today.AddMonths(1)): return false;
                case 3 when !SameMonth(due, today.AddMonths(-1)): return false;
                case 4 when due < today || due > today.AddDays(30): return false;
                case 5 when due.Year != today.Year: return false;
            }

            var search = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            return Contains(expense.Name, search)
                || Contains(expense.Notes, search)
                || Contains(expense.DisplayId, search)
                || Contains(expense.CategoryLabel, search);
        }

        private static bool SameMonth(DateTime a, DateTime b) => a.Year == b.Year && a.Month == b.Month;

        private static bool Contains(string text, string search)
            => text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Filter_Changed(object sender, EventArgs e)
        {
            // Fires during InitializeComponent / constructor before _view exists.
            if (_view == null || !IsLoaded) return;
            RefreshAll();
        }

        /// <summary>Re-applies filter + order and recomputes the counts, summary, breakdown and empty state.</summary>
        private void RefreshAll()
        {
            var selected = DataGridExpenses.SelectedItem;

            // Clicking a column header replaces the default order; put it back if nothing's sorted.
            if (_view.SortDescriptions.Count == 0 && _view.CustomSort == null)
                _view.CustomSort = new DueOrder();

            _view.Refresh();

            if (selected != null && _view.Contains(selected))
                DataGridExpenses.SelectedItem = selected;

            var visible = _view.Cast<Expense>().ToList();
            int total = _expenses.Expenses.Count;

            decimal sum = visible.Sum(x => x.Amount);
            decimal paid = visible.Where(x => x.IsPaid).Sum(x => x.Amount);

            TxtExpenseCount.Text = visible.Count == total ? total.ToString() : $"{visible.Count} of {total}";
            TxtSummaryScope.Text = visible.Count == total ? "All expenses" : $"Filtered: {visible.Count} of {total} expenses";
            TxtSumCount.Text = visible.Count.ToString();
            TxtSumTotal.Text = sum.ToMoney();
            TxtSumPaid.Text = paid.ToMoney();
            TxtSumUnpaid.Text = (sum - paid).ToMoney();
            TxtSumOverdue.Text = visible.Count(x => x.Status == ExpenseStatus.Overdue).ToString();

            // By category - biggest first, bar = share of the total shown.
            var breakdown = visible
                .GroupBy(x => x.Category)
                .Select(g =>
                {
                    var info = ExpenseCategories.For(g.Key);
                    decimal amount = g.Sum(x => x.Amount);
                    return new CategoryTotal
                    {
                        Label = info.Label,
                        Icon = info.Icon,
                        Color = info.Color,
                        Amount = amount,
                        Percent = sum == 0m ? 0 : (double)(amount / sum * 100m)
                    };
                })
                .OrderByDescending(c => c.Amount)
                .ToList();
            CategoryBreakdown.ItemsSource = breakdown;
            TxtNoCategories.Visibility = breakdown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            RefreshBudgets();

            if (total == 0)
            {
                TxtEmptyTitle.Text = "No expenses yet";
                TxtEmptyHint.Text = "Add your bills - credit card, internet, electricity...";
                EmptyState.Visibility = Visibility.Visible;
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = "No expenses match the filter";
                TxtEmptyHint.Text = "Try a different search, category, status or month.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyState.Visibility = Visibility.Collapsed;
            }

            UpdateSelectionState();
        }

        // ================================================================ grid

        private void DataGridExpenses_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateSelectionState();

        private void DataGridExpenses_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source == null) return;

            if (ItemsControl.ContainerFromElement(DataGridExpenses, source) is DataGridRow row
                && row.Item is Expense expense)
            {
                OpenEditor(expense);
            }
        }

        private void UpdateSelectionState()
        {
            var expense = DataGridExpenses.SelectedItem as Expense;
            bool hasSelection = expense != null;

            BtnEditExpense.IsEnabled = hasSelection;
            BtnDeleteExpense.IsEnabled = hasSelection;
            BtnTogglePaid.IsEnabled = hasSelection;

            bool isPaid = expense?.IsPaid == true;
            TxtTogglePaid.Text = isPaid ? "Mark Unpaid" : "Mark Paid";
            IconTogglePaid.Kind = isPaid ? PackIconKind.Undo : PackIconKind.CheckCircleOutline;
            BtnTogglePaid.ToolTip = isPaid ? "Set the selected bill back to not paid" : "Mark the selected bill as paid";

            if (!hasSelection)
                TxtHeaderHint.Text = "Select an expense to edit it, remove it or mark it paid.";
            else
                TxtHeaderHint.Text = $"{expense.Name} · {expense.Amount.ToMoney()} · due {expense.DueDate.ToDateText()} - {expense.DueText.ToLowerInvariant()}"
                    + (expense.Repeat != ExpenseRepeat.None ? $" · repeats {expense.RepeatLabel.ToLowerInvariant()}" : string.Empty) + ".";
        }

        private void SelectAndReveal(Expense expense)
        {
            if (!_view.Contains(expense)) return;
            DataGridExpenses.SelectedItem = expense;
            DataGridExpenses.ScrollIntoView(expense);
        }

        // ================================================================ header buttons

        private void BtnAddExpense_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void BtnEditExpense_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridExpenses.SelectedItem is Expense expense) OpenEditor(expense);
        }

        private void BtnDeleteExpense_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridExpenses.SelectedItem is Expense expense) OpenDeleteConfirm(expense);
        }

        private void BtnTogglePaid_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataGridExpenses.SelectedItem is Expense expense)) return;

            if (!expense.IsPaid)
            {
                OpenPay(expense);
                return;
            }

            // Undo "paid" straight away - it's easy to redo, so no dialog.
            try
            {
                _expenses.MarkUnpaid(expense);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't update the expense:\n\n{ex.Message}", "Expenses", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            RefreshAll();
            SelectAndReveal(expense);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            BudgetCard.Visibility = card == BudgetCard ? Visibility.Visible : Visibility.Collapsed;
            ExpenseEditorCard.Visibility = card == ExpenseEditorCard ? Visibility.Visible : Visibility.Collapsed;
            PayCard.Visibility = card == PayCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            BudgetCard.Visibility = Visibility.Collapsed;
            ExpenseEditorCard.Visibility = Visibility.Collapsed;
            PayCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editing = null;
            _paying = null;
            _pendingDelete = null;
            DataGridExpenses.Focus();
        }

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void ExpensesView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete
                    && DataGridExpenses.IsKeyboardFocusWithin
                    && DataGridExpenses.SelectedItem is Expense selected)
                {
                    OpenDeleteConfirm(selected);
                    e.Handled = true;
                }
                return;
            }

            if (e.Key == Key.Escape)
            {
                CloseOverlay();
                e.Handled = true;
                return;
            }

            // Enter confirms - except in Notes, an open dropdown, a date box (Enter commits
            // the typed date there) or on a focused button. The delete card is left out on
            // purpose: Enter presses the focused button, which starts on Cancel.
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (ExpenseEditorCard.Visibility == Visibility.Visible
                && BtnConfirmExpense.IsEnabled
                && !TxtExpenseNotes.IsKeyboardFocusWithin
                && !CmbExpenseCategory.IsDropDownOpen
                && !CmbExpenseRepeat.IsDropDownOpen
                && !DpExpenseDue.IsKeyboardFocusWithin
                && !DpExpensePaid.IsKeyboardFocusWithin)
            {
                SaveExpense();
                e.Handled = true;
            }
            else if (PayCard.Visibility == Visibility.Visible
                     && BtnConfirmPay.IsEnabled
                     && !CmbPayAccount.IsDropDownOpen
                     && !DpPayDate.IsKeyboardFocusWithin)
            {
                SavePay();
                e.Handled = true;
            }
        }

        // ================================================================ helpers

        private static bool TryParseAmount(string text, out decimal value)
        {
            var cleaned = (text ?? string.Empty).Trim();
            value = 0m;
            if (cleaned.Length == 0) return false;

            return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                || decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private static string FormatInput(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);

        private static void SetMessage(TextBlock target, string message, Brush brush = null)
        {
            target.Text = message;
            if (brush != null)
                target.Foreground = brush;
            else
                target.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        // ================================================================ new / edit expense

        private void OpenEditor(Expense expense)
        {
            _editing = expense;
            bool isEdit = expense != null;

            TxtEditorTitle.Text = isEdit ? "Edit Expense" : "New Expense";
            TxtEditorSubtitle.Text = isEdit
                ? $"{expense.DisplayId} · {expense.CategoryLabel}"
                : "Add a bill or something you spent money on.";
            BtnConfirmExpense.Content = isEdit ? "Save" : "Add";

            var category = expense?.Category ?? ExpenseCategory.CreditCard;
            CmbExpenseCategory.SelectedItem = ExpenseCategories.For(category);
            CmbExpenseRepeat.SelectedIndex = (int)(expense?.Repeat ?? ExpenseRepeat.Monthly);

            // New: name starts as the category's name and follows it until the user types.
            _autoName = isEdit ? string.Empty : ExpenseCategories.For(category).Label;
            SetNameText(isEdit ? expense.Name : _autoName);

            TxtExpenseAmount.Text = isEdit ? FormatInput(expense.Amount) : string.Empty;
            DpExpenseDue.SelectedDate = expense?.DueDate ?? DateTime.Today;

            ChkExpensePaid.IsChecked = expense?.IsPaid == true;
            DpExpensePaid.SelectedDate = expense?.PaidDate ?? DateTime.Today;
            DpExpensePaid.IsEnabled = ChkExpensePaid.IsChecked == true;

            TxtExpenseNotes.Text = expense?.Notes ?? string.Empty;

            ValidateEditor();
            ShowOverlay(ExpenseEditorCard);

            FocusLater(isEdit ? (IInputElement)TxtExpenseAmount : CmbExpenseCategory);
        }

        private void SetNameText(string text)
        {
            _settingName = true;
            TxtExpenseName.Text = text;
            _settingName = false;
        }

        private void CmbExpenseCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;

            // Keep the suggested name in step with the category, unless the user typed their own.
            if (CmbExpenseCategory.SelectedItem is ExpenseCategories.Info info
                && (TxtExpenseName.Text.Trim().Length == 0 || TxtExpenseName.Text == _autoName))
            {
                _autoName = info.Label;
                SetNameText(info.Label);
            }

            ValidateEditor();
        }

        private void TxtExpenseName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (!_settingName) _autoName = string.Empty;   // user typed - stop auto-naming
            ValidateEditor();
        }

        private void ExpenseEditor_Changed(object sender, EventArgs e)
        {
            if (!IsLoaded) return;
            ValidateEditor();
        }

        private void ExpenseEditor_DateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ValidateEditor();
        }

        private void ChkExpensePaid_Changed(object sender, RoutedEventArgs e)
        {
            DpExpensePaid.IsEnabled = ChkExpensePaid.IsChecked == true;
            if (DpExpensePaid.IsEnabled && DpExpensePaid.SelectedDate == null)
                DpExpensePaid.SelectedDate = DateTime.Today;
            if (IsLoaded) ValidateEditor();
        }

        /// <summary>Reads the form into an Expense (or null), and sets the message line.</summary>
        private Expense ValidateEditor()
        {
            BtnConfirmExpense.IsEnabled = false;

            var info = CmbExpenseCategory.SelectedItem as ExpenseCategories.Info;
            var repeat = CmbExpenseRepeat.SelectedIndex >= 0 ? (ExpenseRepeat)CmbExpenseRepeat.SelectedIndex : ExpenseRepeat.None;
            bool isPaid = ChkExpensePaid.IsChecked == true;

            if (string.IsNullOrWhiteSpace(TxtExpenseAmount.Text))
            {
                SetMessage(TxtExpenseValidation, "Enter the amount.");
                return null;
            }
            if (!TryParseAmount(TxtExpenseAmount.Text, out var amount))
            {
                SetMessage(TxtExpenseValidation, "The amount isn't a valid number.", ErrorBrush);
                return null;
            }
            if (DpExpenseDue.SelectedDate == null)
            {
                SetMessage(TxtExpenseValidation, "Pick the due date (or type one, e.g. " + DateTime.Today.ToString("d") + ").", ErrorBrush);
                return null;
            }
            if (isPaid && DpExpensePaid.SelectedDate == null)
            {
                SetMessage(TxtExpenseValidation, "Pick the date it was paid.", ErrorBrush);
                return null;
            }

            var details = new Expense
            {
                Name = TxtExpenseName.Text,
                Category = info?.Category ?? ExpenseCategory.Other,
                Amount = amount,
                DueDate = DpExpenseDue.SelectedDate.Value,
                PaidDate = isPaid ? DpExpensePaid.SelectedDate : null,
                Repeat = repeat,
                Notes = TxtExpenseNotes.Text,
                AccountId = _editing?.AccountId   // chosen when paying (Pay dialog); kept on edit
            };

            var error = _expenses.Validate(details);
            if (error != null)
            {
                SetMessage(TxtExpenseValidation, error, ErrorBrush);
                return null;
            }

            string when = details.DueDate == DateTime.Today ? "today" : details.DueDate.ToDateText();
            string message = isPaid
                ? $"{amount.ToMoney()} - paid on {details.PaidDate.ToDateText()}."
                : $"{amount.ToMoney()} due {when}.";
            if (repeat != ExpenseRepeat.None)
                message += $" Repeats {ExpenseCategories.LabelFor(repeat).ToLowerInvariant()} - the next one is added when you mark this one paid.";
            SetMessage(TxtExpenseValidation, message);

            BtnConfirmExpense.IsEnabled = true;
            return details;
        }

        private void BtnConfirmExpense_Click(object sender, RoutedEventArgs e) => SaveExpense();

        private void SaveExpense()
        {
            var details = ValidateEditor();
            if (details == null) return;

            Expense saved;
            string budgetWarning = null;
            try
            {
                if (_editing == null)
                {
                    // Saved as not-paid first, then marked paid through MarkPaid, so a
                    // repeating bill entered as "already paid" still gets its next one.
                    var paidDate = details.PaidDate;
                    details.PaidDate = null;
                    saved = _expenses.Add(details);
                    _editing = saved;   // if marking paid fails, Save again updates instead of adding twice
                    if (paidDate.HasValue)
                    {
                        _expenses.MarkPaid(saved, paidDate.Value);
                        budgetWarning = BudgetCalculator.WarningAfterPaying(BudgetManager.Instance.Budgets, _expenses.Expenses, saved);
                    }
                }
                else
                {
                    _expenses.Update(_editing, details);
                    saved = _editing;
                }
            }
            catch (Exception ex)
            {
                SetMessage(TxtExpenseValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectAndReveal(saved);
            ShowBudgetWarning(budgetWarning);
        }

        // ================================================================ mark as paid

        private void OpenPay(Expense expense)
        {
            _paying = expense;

            TxtPaySubtitle.Text = $"{expense.Name} · {expense.Amount.ToMoney()} · due {expense.DueDate.ToDateText()} ({expense.DueText.ToLowerInvariant()})";
            DpPayDate.SelectedDate = DateTime.Today;
            // Suggest the account this bill was paid from last time (repeating bills carry it over).
            var suggested = expense.AccountId
                ?? _expenses.Expenses.Where(x => x.IsPaid && x.AccountId.HasValue).OrderByDescending(x => x.PaidDate).FirstOrDefault()?.AccountId;
            Finance.Refresh();
            AccountPicker.Fill(CmbPayAccount, suggested);
            ValidatePay();

            ShowOverlay(PayCard);
            FocusLater(BtnConfirmPay);
        }

        private void DpPayDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _paying == null) return;
            ValidatePay();
        }

        private DateTime? ValidatePay()
        {
            BtnConfirmPay.IsEnabled = false;
            if (_paying == null) return null;

            var date = DpPayDate.SelectedDate;
            if (date == null)
            {
                SetMessage(TxtPayMessage, "Pick the date it was paid.", ErrorBrush);
                return null;
            }

            var error = ExpenseManager.ValidatePaidDate(date.Value);
            if (error != null)
            {
                SetMessage(TxtPayMessage, error, ErrorBrush);
                return null;
            }

            var nextDue = _expenses.NextBillThatWouldBeCreated(_paying);
            if (nextDue.HasValue)
                SetMessage(TxtPayMessage, $"The next {_paying.Name} bill ({_paying.Amount.ToMoney()}) will be added, due {nextDue.Value.ToDateText()}.", SuccessBrush);
            else if (_paying.Repeat != ExpenseRepeat.None)
                SetMessage(TxtPayMessage, "The next bill is already on your list.");
            else
                SetMessage(TxtPayMessage, "One-off expense - nothing else will be added.");

            BtnConfirmPay.IsEnabled = true;
            return date;
        }

        private void BtnConfirmPay_Click(object sender, RoutedEventArgs e) => SavePay();

        private void SavePay()
        {
            var date = ValidatePay();
            if (date == null || _paying == null) return;

            var expense = _paying;
            try
            {
                _expenses.MarkPaid(expense, date.Value, AccountPicker.SelectedId(CmbPayAccount));
            }
            catch (Exception ex)
            {
                SetMessage(TxtPayMessage, $"Couldn't save: {ex.Message}", ErrorBrush);
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectAndReveal(expense);
            ShowBudgetWarning(BudgetCalculator.WarningAfterPaying(BudgetManager.Instance.Budgets, _expenses.Expenses, expense));
        }

        // ================================================================ delete

        private void OpenDeleteConfirm(Expense expense)
        {
            _pendingDelete = expense;

            TxtDeleteMessage.Text = $"\"{expense.Name}\" ({expense.DisplayId}) - {expense.Amount.ToMoney()} due {expense.DueDate.ToDateText()} - will be permanently removed."
                + (expense.Repeat != ExpenseRepeat.None ? " Other bills in the series stay on your list." : string.Empty);
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingDelete == null)
            {
                CloseOverlay();
                return;
            }

            try
            {
                _expenses.Delete(_pendingDelete);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();
        }

        // ================================================================ sidebar

        private void BtnCollapseOptions_Click(object sender, RoutedEventArgs e)
        {
            _sidebarCollapsed = !_sidebarCollapsed;

            OptionsColumn.Width = new GridLength(_sidebarCollapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth);

            var contentVisibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            TxtOptionsHeaderLabel.Visibility = contentVisibility;
            SepHeader.Visibility = contentVisibility;
            OptionsScrollViewer.Visibility = contentVisibility;
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
        {
            var rows = DataGridExpenses.Items.OfType<Expense>().ToList();
            var document = new ExportDocument
            {
                Title = "Expenses",
                Subtitle = ExportHelper.ShownText(rows.Count, _expenses.Expenses.Count, "bill")
            };

            var table = document.AddSection();
            table.AddColumn("Bill", ExportKind.Text, 1.6)
                 .AddColumn("Category", ExportKind.Text, 1.1)
                 .AddColumn("Amount", ExportKind.Money, 1)
                 .AddColumn("Due", ExportKind.Date, 0.9)
                 .AddColumn("Repeats", ExportKind.Text, 0.9)
                 .AddColumn("Status", ExportKind.Text, 0.8)
                 .AddColumn("Paid on", ExportKind.Date, 0.9)
                 .AddColumn("Notes", ExportKind.Text, 2);
            foreach (var x in rows)
                table.AddRow(x.Name, x.CategoryLabel, x.Amount, x.DueDate, x.RepeatLabel, x.StatusLabel, x.PaidDate, x.Notes);
            table.Totals = new object[] { "Total", null, rows.Sum(x => x.Amount), null, null, null, null, null };
            return document;
        }

        // ================================================================ budgets

        private void CmbPayAccount_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _paying == null) return;
            ValidatePay();
        }

        /// <summary>This month's budget lines in the sidebar, plus a red / amber line when something's over or close.</summary>
        private void RefreshBudgets()
        {
            var budgets = BudgetManager.Instance.Budgets;
            var lines = BudgetCalculator.ForMonth(budgets, _expenses.Expenses, DateTime.Today);
            BudgetLines.ItemsSource = lines;
            TxtNoBudgets.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TxtBudgetHeader.Text = $"BUDGETS - {DateTime.Today.ToString("MMMM").ToUpperInvariant()}";

            var over = lines.Where(l => l.Level == BudgetLevel.Over).ToList();
            var close = lines.Where(l => l.Level == BudgetLevel.Warning).ToList();
            if (over.Count > 0)
            {
                TxtBudgetAlert.Text = over.Count == 1 ? $"{over[0].Label} is over budget." : $"{over.Count} categories are over budget.";
                TxtBudgetAlert.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
                TxtBudgetAlert.Visibility = Visibility.Visible;
            }
            else if (close.Count > 0)
            {
                TxtBudgetAlert.Text = close.Count == 1 ? $"{close[0].Label} has used {close[0].Percent:0}% of its budget." : $"{close.Count} categories are at 80% or more.";
                TxtBudgetAlert.Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
                TxtBudgetAlert.Visibility = Visibility.Visible;
            }
            else
            {
                TxtBudgetAlert.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>Paying a bill pushed its category to 80% or over its limit: say so.</summary>
        private void ShowBudgetWarning(string warning)
        {
            if (string.IsNullOrEmpty(warning)) return;
            MessageBox.Show(Window.GetWindow(this), warning, "Budget", MessageBoxButton.OK,
                warning.Contains(" over ") ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        private void BtnBudgets_Click(object sender, RoutedEventArgs e) => OpenBudgets();

        private void OpenBudgets()
        {
            var monthLines = BudgetCalculator.ForMonth(ExpenseCategories.All.Select(i => new Budget { Category = i.Category, MonthlyLimit = decimal.MaxValue }),
                                                       _expenses.Expenses, DateTime.Today).ToDictionary(l => l.Category, l => l.Spent);
            BudgetRows.Children.Clear();
            foreach (var info in ExpenseCategories.All)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });

                var icon = new MaterialDesignThemes.Wpf.PackIcon { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
                if (Enum.TryParse(info.Icon, out MaterialDesignThemes.Wpf.PackIconKind kind)) icon.Kind = kind;
                icon.Foreground = (Brush)new BrushConverter().ConvertFromString(info.Color);
                row.Children.Add(icon);

                var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = new TextBlock { Text = info.Label, FontSize = 12.5 };
                name.SetResourceReference(TextBlock.ForegroundProperty, "SidebarText");
                label.Children.Add(name);
                monthLines.TryGetValue(info.Category, out var spent);
                var sub = new TextBlock { Text = $"{spent.ToMoney()} paid this month", FontSize = 10.5 };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
                label.Children.Add(sub);
                Grid.SetColumn(label, 1);
                row.Children.Add(label);

                decimal limit = BudgetManager.Instance.LimitFor(info.Category);
                var box = new TextBox
                {
                    Tag = info.Category,
                    Text = limit > 0m ? limit.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) : string.Empty,
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    FontFamily = new FontFamily("Consolas"),
                    ToolTip = "Monthly limit - leave empty for no budget"
                };
                Grid.SetColumn(box, 2);
                row.Children.Add(box);
                BudgetRows.Children.Add(row);
            }

            TxtBudgetValidation.Text = string.Empty;
            ShowOverlay(BudgetCard);
        }

        private void BtnSaveBudgets_Click(object sender, RoutedEventArgs e)
        {
            var limits = new Dictionary<ExpenseCategory, decimal>();
            foreach (var box in BudgetRows.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBox>()))
            {
                var category = (ExpenseCategory)box.Tag;
                var raw = (box.Text ?? string.Empty).Trim();
                if (raw.Length == 0) { limits[category] = 0m; continue; }
                if ((!decimal.TryParse(raw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out var value)
                     && !decimal.TryParse(raw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out value))
                    || value < 0m)
                {
                    TxtBudgetValidation.Text = $"The {ExpenseCategories.For(category).Label} budget isn't a valid amount.";
                    TxtBudgetValidation.Foreground = ErrorBrush;
                    box.Focus();
                    return;
                }
                limits[category] = value;
            }

            try
            {
                BudgetManager.Instance.SetLimits(limits);
            }
            catch (Exception ex)
            {
                TxtBudgetValidation.Text = $"Couldn't save: {ex.Message}";
                TxtBudgetValidation.Foreground = ErrorBrush;
                return;
            }
            CloseOverlay();
            RefreshBudgets();
        }
    }
}
