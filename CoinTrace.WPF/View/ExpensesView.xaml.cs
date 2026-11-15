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

        // Receipt chosen in the editor but not saved yet (a file path), or "remove the saved one".
        private string _receiptSource;
        private bool _removeReceipt;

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

            GridMenu.Attach(DataGridExpenses, BuildExpenseMenu);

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
            return new ExpenseFilter(TxtSearch.Text, category, status, period, DpFilterFrom.SelectedDate, DpFilterTo.SelectedDate);
        }

        /// <summary>Shows the From / To pickers only for the "Custom range" choice, then re-filters.</summary>
        private void PeriodFilter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed) return;
            PanelCustomRange.Visibility = ((CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Tag as string) == "Custom" ? Visibility.Visible : Visibility.Collapsed;
            Filter_Changed(sender, e);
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
            DpFilterFrom.SelectedDate = null;
            DpFilterTo.SelectedDate = null;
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

        // ---------------------------------------------------------------- row menu and bulk actions

        private IEnumerable<Control> BuildExpenseMenu(object row)
        {
            var selected = DataGridExpenses.SelectedItems.OfType<Expense>().ToList();

            if (selected.Count > 1)
            {
                // Several rows: only what makes sense for all of them.
                int unpaid = selected.Count(x => !x.IsPaid);
                int paid = selected.Count - unpaid;
                yield return GridMenu.Item(T("BulkMarkPaid", unpaid), "CheckCircleOutline", () => BulkMarkPaid(selected), enabled: unpaid > 0);
                yield return GridMenu.Item(T("BulkMarkUnpaid", paid), "Undo", () => BulkMarkUnpaid(selected), enabled: paid > 0);
                yield return GridMenu.Divider();
                yield return GridMenu.Item(T("BulkDelete", selected.Count), "DeleteOutline", () => BulkDelete(selected), "Del");
                yield break;
            }

            var expense = (Expense)row;
            yield return GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditExpense);
            yield return GridMenu.Item(Loc.Get("Str_Common_Duplicate"), "ContentCopy", () => OpenEditor(null, expense));
            yield return GridMenu.Item(T("ViewReceipt"), "ReceiptTextOutline", () => OpenReceipt(expense), enabled: expense.HasReceipt);
            yield return GridMenu.FromButton(TxtTogglePaid.Text, IconTogglePaid.Kind == PackIconKind.Undo ? "Undo" : "CheckCircleOutline", BtnTogglePaid);
            yield return GridMenu.Divider();
            yield return GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteExpense, "Del");
        }

        /// <summary>Marks every unpaid selected bill as paid today (a repeating bill creates its next one, as when paid one by one).</summary>
        private void BulkMarkPaid(List<Expense> selected)
        {
            var done = new List<Expense>();
            try
            {
                foreach (var x in selected.Where(x => !x.IsPaid))
                {
                    _expenses.MarkPaid(x, DateTime.Today);
                    done.Add(x);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldntUpdate", ex.Message), Loc.Get("Str_Nav_Expenses"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            RefreshAll();
            if (done.Count == 0) return;
            TxtHeaderHint.Text = Loc.Format("Str_Undo_MarkedPaid", done.Count);
            UndoService.Offer(Loc.Format("Str_Undo_MarkedPaid", done.Count), () =>
            {
                foreach (var x in done) _expenses.MarkUnpaid(x);   // (a next bill made by a repeating one is kept, as with the single undo)
                RefreshAll();
            });
        }

        private void BulkMarkUnpaid(List<Expense> selected)
        {
            try
            {
                foreach (var x in selected.Where(x => x.IsPaid)) _expenses.MarkUnpaid(x);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldntUpdate", ex.Message), Loc.Get("Str_Nav_Expenses"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            RefreshAll();
        }

        /// <summary>Deletes the selected bills after one confirmation; the undo bar can bring them all back.</summary>
        private void BulkDelete(List<Expense> selected)
        {
            if (MessageBox.Show(T("BulkDeleteMsg", selected.Count), Loc.Get("Str_Nav_Expenses"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            var removed = new List<Expense>();
            try
            {
                foreach (var x in selected)
                {
                    _expenses.Delete(x);
                    removed.Add(x);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldntRemove", ex.Message), Loc.Get("Str_Nav_Expenses"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            RefreshAll();
            if (removed.Count == 0) return;
            UndoService.Offer(Loc.Format("Str_Undo_DeletedMany", removed.Count), () =>
            {
                foreach (var x in removed) _expenses.Add(x.Clone());
                RefreshAll();
            }, () =>
            {
                foreach (var x in removed) _expenses.DeleteReceiptFile(x.PhotoFile);
            });
        }

        private void UpdateSelectionState()
        {
            int selectedCount = DataGridExpenses.SelectedItems.Count;
            var expense = selectedCount == 1 ? DataGridExpenses.SelectedItem as Expense : null;
            bool hasSelection = expense != null;

            // Several rows: only Delete (and the right-click bulk menu) apply.
            BtnEditExpense.IsEnabled = hasSelection;
            BtnDeleteExpense.IsEnabled = selectedCount >= 1;
            BtnTogglePaid.IsEnabled = hasSelection;

            bool isPaid = expense?.IsPaid == true;
            TxtTogglePaid.Text = isPaid ? T("MarkUnpaid") : T("MarkPaid");
            IconTogglePaid.Kind = isPaid ? PackIconKind.Undo : PackIconKind.CheckCircleOutline;
            BtnTogglePaid.ToolTip = isPaid ? T("MarkUnpaidTip") : T("MarkPaidTip");

            if (selectedCount > 1)
                TxtHeaderHint.Text = T("HintMany", selectedCount, DataGridExpenses.SelectedItems.OfType<Expense>().Sum(x => x.Amount).ToMoney());
            else if (!hasSelection)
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
            var selected = DataGridExpenses.SelectedItems.OfType<Expense>().ToList();
            if (selected.Count > 1) BulkDelete(selected);
            else if (selected.Count == 1) OpenDeleteConfirm(selected[0]);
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
                    && DataGridExpenses.SelectedItem is Expense)
                {
                    BtnDeleteExpense_Click(this, e);   // one row: the confirm dialog; several: the bulk delete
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

        /// <param name="template">Duplicate: a new expense that starts with this one's category, repeat, name, amount and notes (due date: today, not paid).</param>
        private void OpenEditor(Expense expense, Expense template = null)
        {
            _editing = expense;
            bool isEdit = expense != null;
            var src = expense ?? template;

            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorNewTitle");
            TxtEditorSubtitle.Text = isEdit
                ? $"{expense.DisplayId} · {expense.CategoryLabel}"
                : T("EditorNewSubtitle");
            BtnConfirmExpense.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Add");

            var category = src?.Category ?? ExpenseCategory.CreditCard;
            CmbExpenseCategory.SelectedItem = ExpenseCategories.For(category);
            CmbExpenseRepeat.SelectedIndex = (int)(src?.Repeat ?? ExpenseRepeat.Monthly);

            // New: name starts as the category's name and follows it until the user types.
            // (An edit or a duplicate keeps the name it has.)
            _autoName = src != null ? string.Empty : ExpenseCategories.For(category).Label;
            SetNameText(src != null ? src.Name : _autoName);

            TxtExpenseAmount.Text = src != null ? FormatInput(src.Amount) : string.Empty;
            DpExpenseDue.SelectedDate = expense?.DueDate ?? DateTime.Today;

            ChkExpensePaid.IsChecked = expense?.IsPaid == true;
            DpExpensePaid.SelectedDate = expense?.PaidDate ?? DateTime.Today;
            DpExpensePaid.IsEnabled = ChkExpensePaid.IsChecked == true;

            TxtExpenseNotes.Text = src?.Notes ?? string.Empty;
            TxtExpenseTags.Text = src?.Tags ?? string.Empty;

            TxtCustomCategory.Text = src?.CustomCategory ?? string.Empty;
            var used = _expenses.CustomCategories();
            TxtCustomSuggest.Text = used.Count == 0 ? string.Empty : T("CustomUsedBefore", string.Join(" · ", used));
            TxtCustomSuggest.Visibility = used.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            PanelCustomCategory.Visibility = category == ExpenseCategory.Other ? Visibility.Visible : Visibility.Collapsed;

            _receiptSource = null;
            _removeReceipt = false;
            UpdateReceiptUi();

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

            PanelCustomCategory.Visibility = (CmbExpenseCategory.SelectedItem as ExpenseCategories.Info)?.Category == ExpenseCategory.Other
                ? Visibility.Visible : Visibility.Collapsed;

            ValidateEditor();
        }

        // ---------------------------------------------------------------- receipt

        private void BtnAttachReceipt_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = PhotoHelper.OpenFilter, Title = T("ReceiptAttach") };
            if (dialog.ShowDialog() != true) return;

            _receiptSource = dialog.FileName;
            _removeReceipt = false;
            UpdateReceiptUi();
        }

        private void BtnRemoveReceipt_Click(object sender, RoutedEventArgs e)
        {
            _receiptSource = null;
            _removeReceipt = true;
            UpdateReceiptUi();
        }

        /// <summary>Shows the picture that will be saved: the one just chosen, else the saved one (unless it is to be removed).</summary>
        private void UpdateReceiptUi()
        {
            string shown = _receiptSource ?? (_removeReceipt ? null : _editing?.ReceiptPath);
            var image = PhotoHelper.Load(shown, 160);

            ImgReceipt.Source = image;
            IconReceiptEmpty.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
            TxtReceiptName.Text = _receiptSource != null ? System.IO.Path.GetFileName(_receiptSource)
                : image != null ? T("ReceiptSaved") : T("ReceiptNone");
            BtnRemoveReceipt.IsEnabled = _receiptSource != null || (!_removeReceipt && _editing?.HasReceipt == true);
        }

        private void OpenReceipt(Expense expense)
        {
            try
            {
                if (expense?.ReceiptPath == null || !System.IO.File.Exists(expense.ReceiptPath)) { TxtHeaderHint.Text = T("ReceiptMissing"); return; }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(expense.ReceiptPath) { UseShellExecute = true });
            }
            catch (Exception ex) { TxtHeaderHint.Text = T("ReceiptOpenFailed", ex.Message); }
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
                AccountId = _editing?.AccountId,   // chosen when paying (Pay dialog); kept on edit
                CustomCategory = TxtCustomCategory.Text,
                Tags = TxtExpenseTags.Text,
                PhotoFile = _editing?.PhotoFile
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

            // Receipt: a newly chosen picture is shrunk and copied into the data folder first; nothing is deleted until the save worked.
            string oldReceipt = _editing?.PhotoFile;
            string newReceipt = null;
            try
            {
                if (_receiptSource != null)
                {
                    string prepared = PhotoHelper.PrepareForImport(_receiptSource);
                    try { newReceipt = _expenses.ImportReceipt(prepared); }
                    finally { PhotoHelper.CleanUp(prepared, _receiptSource); }
                    details.PhotoFile = newReceipt;
                }
                else
                {
                    details.PhotoFile = _removeReceipt ? string.Empty : (oldReceipt ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                SetMessage(TxtExpenseValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }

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
                if (newReceipt != null) _expenses.DeleteReceiptFile(newReceipt);   // not saved: do not leave the copy behind
                SetMessage(TxtExpenseValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }

            if (!string.IsNullOrEmpty(oldReceipt) && !string.Equals(oldReceipt, saved.PhotoFile, StringComparison.OrdinalIgnoreCase))
                _expenses.DeleteReceiptFile(oldReceipt);   // replaced or removed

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
                _expenses.Add(removed.Clone());   // keeps its receipt (the file is only deleted when the offer is not used)
                RefreshAll();
            }, () => _expenses.DeleteReceiptFile(removed.PhotoFile));
        }

        // ================================================================ export

        private void BtnImport_Click(object sender, RoutedEventArgs e)
            => CsvImports.Expenses(Window.GetWindow(this), RefreshAll);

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
