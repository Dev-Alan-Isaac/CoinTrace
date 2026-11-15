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
        private static string T(string key) => Loc.Get("Str_Expense_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Expense_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private readonly ExpenseManager _expenses = ExpenseManager.Instance;
        private readonly ListCollectionView _view;

        private Expense _editing;        // null while the editor is in "New Expense" mode
        private Expense _paying;         // bill the Mark as Paid dialog is for
        private Expense _pendingDelete;  // expense waiting on the delete confirmation

        // Name follows the category ("Internet", "Credit card"...) until the user types their own.
        private string _autoName = string.Empty;
        private bool _settingName;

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

            GridMenu.Attach(DataGridExpenses, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditExpense),
                GridMenu.FromButton(TxtTogglePaid.Text, IconTogglePaid.Kind == PackIconKind.Undo ? "Undo" : "CheckCircleOutline", BtnTogglePaid),
                GridMenu.Divider(),
                GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteExpense, "Del")
            });

            _view = new ListCollectionView(_expenses.Expenses) { Filter = item => ExpenseManager.Matches(item as Expense, CurrentFilter()), CustomSort = new DueOrder() };
            DataGridExpenses.ItemsSource = _view;

            CmbExpenseCategory.ItemsSource = ExpenseCategories.All;

            FillCategoryFilter();

            Loaded += ExpensesView_Loaded;
            Unloaded += ExpensesView_Unloaded;

            _viewConstructed = true;
        }

        /// <summary>"All" + every category (rebuilt so the names follow the language).</summary>
        private void FillCategoryFilter()
        {
            int index = Math.Max(0, CmbCategoryFilter.SelectedIndex);
            CmbCategoryFilter.Items.Clear();
            CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = T("AllCategories") });
            foreach (var info in ExpenseCategories.All)
                CmbCategoryFilter.Items.Add(new ComboBoxItem { Content = info.Label, Tag = info.Category });
            CmbCategoryFilter.SelectedIndex = Math.Min(index, CmbCategoryFilter.Items.Count - 1);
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
                    T("LoadFailed", _expenses.FilePath, ex.Message),
                    T("Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            try { BudgetManager.Instance.EnsureLoaded(); }
            catch (Exception ex) { TxtBudgetAlert.Text = T("BudgetReadFailed", ex.Message); TxtBudgetAlert.Visibility = Visibility.Visible; }

            _expenses.Expenses.CollectionChanged -= Expenses_CollectionChanged;
            _expenses.Expenses.CollectionChanged += Expenses_CollectionChanged;

            FillCategoryFilter();
            RefreshAll();   // also re-evaluates "due soon" / "overdue" for today's date
        }

        private void ExpensesView_Unloaded(object sender, RoutedEventArgs e)
            => _expenses.Expenses.CollectionChanged -= Expenses_CollectionChanged;

        private void Expenses_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        // ================================================================ filter + summary

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private ExpenseFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return ExpenseFilter.None;

            static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

            ExpenseCategory? category = (CmbCategoryFilter.SelectedItem as ComboBoxItem)?.Tag is ExpenseCategory c ? c : null;
            Enum.TryParse(TagOf(CmbStatusFilter), out ExpenseStatusFilter status);
            Enum.TryParse(TagOf(CmbPeriodFilter), out ExpensePeriod period);
            return new ExpenseFilter(TxtSearch.Text, category, status, period);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed || !IsLoaded) return;
            RefreshAll();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbCategoryFilter.SelectedIndex = 0;
            CmbStatusFilter.SelectedIndex = 0;
            CmbPeriodFilter.SelectedIndex = 0;
            TxtSearch.Focus();
        }

        private void BtnToggleFind_Click(object sender, RoutedEventArgs e)
            => UiMotion.FadeVisibility(FindSidebar, FindSidebar.Visibility != Visibility.Visible);

        /// <summary>Sets a number's text and gives it a small pop when the value really changed.</summary>
        private void SetText(TextBlock label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            if (IsLoaded && label.IsLoaded)
                UiMotion.Pop(label.Parent is Border pill ? pill : label);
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
            var summary = _expenses.Summarize(visible);
            int total = summary.Total;

            SetText(TxtExpenseCount, summary.Shown == total ? total.ToString() : T("CountOf", summary.Shown, total));
            SetText(TxtListUnpaid, summary.Unpaid.ToMoney());
            TxtSummaryScope.Text = summary.Shown == total ? T("SummaryAll") : T("SummaryFiltered", summary.Shown, total);
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumTotal, summary.Sum.ToMoney());
            SetText(TxtSumPaid, summary.Paid.ToMoney());
            SetText(TxtSumUnpaid, summary.Unpaid.ToMoney());
            SetText(TxtSumOverdue, summary.Overdue.ToString());

            CategoryBreakdown.ItemsSource = summary.ByCategory;
            TxtNoCategories.Visibility = summary.ByCategory.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            RefreshBudgets();

            if (total == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoneTitle");
                TxtEmptyHint.Text = T("EmptyNoneHint");
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoMatchTitle");
                TxtEmptyHint.Text = T("EmptyNoMatchHint");
            }
            UiMotion.FadeVisibility(EmptyState, visible.Count == 0);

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
            TxtTogglePaid.Text = isPaid ? T("MarkUnpaid") : T("MarkPaid");
            IconTogglePaid.Kind = isPaid ? PackIconKind.Undo : PackIconKind.CheckCircleOutline;
            BtnTogglePaid.ToolTip = isPaid ? T("MarkUnpaidTip") : T("MarkPaidTip");

            if (!hasSelection)
                TxtHeaderHint.Text = T("HeaderHintDefault");
            else
                TxtHeaderHint.Text = T("HintSelected", expense.Name, expense.Amount.ToMoney(), expense.DueDate.ToDateText(), expense.DueText.ToLowerInvariant())
                    + (expense.Repeat != ExpenseRepeat.None ? T("HintRepeats", expense.RepeatLabel.ToLowerInvariant()) : string.Empty);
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
                MessageBox.Show(T("CouldntUpdate", ex.Message), T("Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            RefreshAll();
            SelectAndReveal(expense);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => BudgetCard.Visibility == Visibility.Visible
            || ExpenseEditorCard.Visibility == Visibility.Visible
            || PayCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            BudgetCard.Visibility = card == BudgetCard ? Visibility.Visible : Visibility.Collapsed;
            ExpenseEditorCard.Visibility = card == ExpenseEditorCard ? Visibility.Visible : Visibility.Collapsed;
            PayCard.Visibility = card == PayCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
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

        /// <summary>Message line under a form; the colour is a theme token so it follows Light/Dark.</summary>
        private static void SetMessage(TextBlock target, string message, string brushKey = null)
        {
            target.Text = message;
            target.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "SidebarTextMuted");
        }

        // ================================================================ new / edit expense

        private void OpenEditor(Expense expense)
        {
            _editing = expense;
            bool isEdit = expense != null;

            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorNewTitle");
            TxtEditorSubtitle.Text = isEdit
                ? $"{expense.DisplayId} · {expense.CategoryLabel}"
                : T("EditorNewSubtitle");
            BtnConfirmExpense.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Add");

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
                SetMessage(TxtExpenseValidation, T("ValEnterAmount"));
                return null;
            }
            if (!TryParseAmount(TxtExpenseAmount.Text, out var amount))
            {
                SetMessage(TxtExpenseValidation, T("ValAmountInvalid"), "SidebarErrorFg");
                return null;
            }
            if (DpExpenseDue.SelectedDate == null)
            {
                SetMessage(TxtExpenseValidation, T("ValDueMissing", DateTime.Today.ToString("d")), "SidebarErrorFg");
                return null;
            }
            if (isPaid && DpExpensePaid.SelectedDate == null)
            {
                SetMessage(TxtExpenseValidation, T("ValPaidMissing"), "SidebarErrorFg");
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

            var issue = _expenses.Check(details);
            if (issue.Error != ExpenseError.None)
            {
                SetMessage(TxtExpenseValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            string when = details.DueDate == DateTime.Today ? T("ValToday") : details.DueDate.ToDateText();
            string message = isPaid
                ? T("ValPaidOn", amount.ToMoney(), details.PaidDate.ToDateText())
                : T("ValDueOn", amount.ToMoney(), when);
            if (repeat != ExpenseRepeat.None)
                message += T("ValRepeats", ExpenseCategories.LabelFor(repeat).ToLowerInvariant());
            SetMessage(TxtExpenseValidation, message);

            BtnConfirmExpense.IsEnabled = true;
            return details;
        }

        /// <summary>The translated text for a problem found by <see cref="ExpenseManager.Check"/>.</summary>
        private static string IssueText(ExpenseIssue issue)
            => issue.Error == ExpenseError.NameTooLong || issue.Error == ExpenseError.NotesTooLong
                ? T("Err_" + issue.Error, issue.Arg)
                : T("Err_" + issue.Error);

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
                SetMessage(TxtExpenseValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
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

            TxtPaySubtitle.Text = T("PaySubtitle", expense.Name, expense.Amount.ToMoney(), expense.DueDate.ToDateText(), expense.DueText.ToLowerInvariant());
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
                SetMessage(TxtPayMessage, T("ValPaidMissing"), "SidebarErrorFg");
                return null;
            }

            if (!ExpenseManager.IsPaidDateAllowed(date.Value))
            {
                SetMessage(TxtPayMessage, T("Err_PaidDateFuture"), "SidebarErrorFg");
                return null;
            }

            var nextDue = _expenses.NextBillThatWouldBeCreated(_paying);
            if (nextDue.HasValue)
                SetMessage(TxtPayMessage, T("PayNext", _paying.Name, _paying.Amount.ToMoney(), nextDue.Value.ToDateText()), "SidebarSuccessFg");
            else if (_paying.Repeat != ExpenseRepeat.None)
                SetMessage(TxtPayMessage, T("PayNextExists"));
            else
                SetMessage(TxtPayMessage, T("PayOneOff"));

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
                SetMessage(TxtPayMessage, T("CouldntSave", ex.Message), "SidebarErrorFg");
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

            TxtDeleteMessage.Text = T("DeleteMsg", expense.Name, expense.DisplayId, expense.Amount.ToMoney(), expense.DueDate.ToDateText())
                + (expense.Repeat != ExpenseRepeat.None ? T("DeleteSeries") : string.Empty);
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

            var removed = _pendingDelete;
            try
            {
                _expenses.Delete(removed);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", removed.Name), () =>
            {
                _expenses.Add(removed.Clone());
                RefreshAll();
            });
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
            => _expenses.BuildExport(DataGridExpenses.Items.OfType<Expense>().ToList(), key => Loc.Get(key));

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
            TxtBudgetHeader.Text = T("BudgetsHeader", DateTime.Today.ToString("MMMM").ToUpperInvariant());

            var over = lines.Where(l => l.Level == BudgetLevel.Over).ToList();
            var close = lines.Where(l => l.Level == BudgetLevel.Warning).ToList();
            if (over.Count > 0)
            {
                TxtBudgetAlert.Text = over.Count == 1 ? T("BudgetOverOne", over[0].Label) : T("BudgetOverMany", over.Count);
                TxtBudgetAlert.SetResourceReference(TextBlock.ForegroundProperty, "SidebarErrorFg");
                TxtBudgetAlert.Visibility = Visibility.Visible;
            }
            else if (close.Count > 0)
            {
                TxtBudgetAlert.Text = close.Count == 1 ? T("BudgetCloseOne", close[0].Label, close[0].Percent.ToString("0")) : T("BudgetCloseMany", close.Count);
                TxtBudgetAlert.SetResourceReference(TextBlock.ForegroundProperty, "SidebarWarningFg");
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
            MessageBox.Show(Window.GetWindow(this), warning, T("BudgetTitle"), MessageBoxButton.OK,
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
                var sub = new TextBlock { Text = T("BudgetPaidThisMonth", spent.ToMoney()), FontSize = 10.5 };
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
                    ToolTip = T("BudgetLimitTip")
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
                    TxtBudgetValidation.Text = T("BudgetInvalid", ExpenseCategories.For(category).Label);
                    TxtBudgetValidation.SetResourceReference(TextBlock.ForegroundProperty, "SidebarErrorFg");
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
                TxtBudgetValidation.Text = T("CouldntSave", ex.Message);
                TxtBudgetValidation.SetResourceReference(TextBlock.ForegroundProperty, "SidebarErrorFg");
                return;
            }
            CloseOverlay();
            RefreshBudgets();
        }
    }
}
