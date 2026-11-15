using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for IncomeView.xaml
    ///
    /// Money coming in that isn't a loan payment: salary, side jobs, sales...
    /// Each record can go into an account (its balance goes up), and counts in the
    /// Personal Report's "Money in" and "Left over". Data and rules: IncomeManager;
    /// this file only drives the UI (list, Find sidebar, summary footer, dialogs).
    /// </summary>
    public partial class IncomeView : UserControl
    {
        private readonly IncomeManager _incomes = IncomeManager.Instance;
        private readonly ListCollectionView _view;
        private Income _editing;
        private Income _pendingDelete;

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private static string T(string key) => Loc.Get("Str_Income_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Income_" + key, args);

        public IncomeView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridIncome, BuildIncomeMenu);

            _view = new ListCollectionView(_incomes.Incomes) { Filter = item => IncomeManager.Matches(item as Income, CurrentFilter()) };
            _view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(Income.Date), System.ComponentModel.ListSortDirection.Descending));
            _view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(Income.Id), System.ComponentModel.ListSortDirection.Descending));
            DataGridIncome.ItemsSource = _view;

            CmbCategory.ItemsSource = IncomeCategories.All;
            FillCategoryFilter();

            Loaded += (s, e) =>
            {
                try { _incomes.EnsureLoaded(); }
                catch (Exception ex)
                {
                    MessageBox.Show(T("LoadFailed", _incomes.FilePath, ex.Message), T("Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                _incomes.Incomes.CollectionChanged -= Incomes_CollectionChanged;
                _incomes.Incomes.CollectionChanged += Incomes_CollectionChanged;
                Finance.Refresh();   // account names / balances for the grid and the picker
                FillCategoryFilter();
                RefreshAll();
            };
            Unloaded += (s, e) => _incomes.Incomes.CollectionChanged -= Incomes_CollectionChanged;

            _viewConstructed = true;
        }

        private void Incomes_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RefreshAll();

        /// <summary>"All categories" first, then the categories (rebuilt so the names follow the language).</summary>
        private void FillCategoryFilter()
        {
            int index = Math.Max(0, CmbCategoryFilter.SelectedIndex);
            CmbCategoryFilter.ItemsSource = new object[] { T("AllCategories") }.Concat(IncomeCategories.All).ToList();
            CmbCategoryFilter.SelectedIndex = index;
        }

        // ================================================================ filter + summary

        /// <summary>The Find sidebar choices, read from each item's Tag / selected value (not its position).</summary>
        private IncomeFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return IncomeFilter.None;

            Enum.TryParse((CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Tag as string, out IncomePeriod period);
            IncomeCategory? category = (CmbCategoryFilter.SelectedItem as IncomeCategories.Info)?.Category;
            return new IncomeFilter(TxtSearch.Text, period, category, DpFilterFrom.SelectedDate, DpFilterTo.SelectedDate);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed || !IsLoaded) return;
            RefreshAll();
        }

        /// <summary>Shows the From / To pickers only for the "Custom range" choice, then re-filters.</summary>
        private void PeriodFilter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed) return;
            PanelCustomRange.Visibility = ((CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Tag as string) == "Custom" ? Visibility.Visible : Visibility.Collapsed;
            Filter_Changed(sender, e);
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbPeriodFilter.SelectedIndex = 0;
            CmbCategoryFilter.SelectedIndex = 0;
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

        private void RefreshAll()
        {
            var selected = DataGridIncome.SelectedItem;
            _view.Refresh();
            if (selected != null && _view.Cast<object>().Contains(selected)) DataGridIncome.SelectedItem = selected;

            var visible = _view.Cast<Income>().ToList();
            var summary = _incomes.Summarize(visible);

            SetText(TxtIncomeCount, summary.Shown == summary.Total ? summary.Total.ToString() : T("CountOf", summary.Shown, summary.Total));
            SetText(TxtListTotal, summary.Sum.ToMoney());

            TxtSummaryScope.Text = (CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Content?.ToString();
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumTotal, summary.Sum.ToMoney());
            SetText(TxtSumAverage, summary.Average.HasValue ? summary.Average.Value.ToMoney() : "-");
            SetText(TxtSumMonthly, summary.PerMonth.HasValue ? summary.PerMonth.Value.ToMoney() : "-");

            ListByCategory.ItemsSource = summary.ByCategory;
            TxtNoCategories.Visibility = summary.ByCategory.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (summary.Total == 0)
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

        private void DataGridIncome_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionState();

        private IEnumerable<Control> BuildIncomeMenu(object row)
        {
            var selected = DataGridIncome.SelectedItems.OfType<Income>().ToList();
            if (selected.Count > 1)
            {
                yield return GridMenu.Item(T("BulkDelete", selected.Count), "DeleteOutline", () => BulkDelete(selected), "Del");
                yield break;
            }

            var income = (Income)row;
            yield return GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditIncome);
            yield return GridMenu.Item(Loc.Get("Str_Common_Duplicate"), "ContentCopy", () => OpenEditor(null, income));
            yield return GridMenu.Divider();
            yield return GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteIncome, "Del");
        }

        /// <summary>Deletes the selected records after one confirmation; the undo bar can bring them all back.</summary>
        private void BulkDelete(List<Income> selected)
        {
            if (MessageBox.Show(T("BulkDeleteMsg", selected.Count), Loc.Get("Str_Nav_Income"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            var removed = new List<Income>();
            try
            {
                foreach (var x in selected)
                {
                    _incomes.Delete(x);
                    removed.Add(x);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldntRemove", ex.Message), Loc.Get("Str_Nav_Income"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Finance.Refresh();
            RefreshAll();
            if (removed.Count == 0) return;
            UndoService.Offer(Loc.Format("Str_Undo_DeletedMany", removed.Count), () =>
            {
                foreach (var x in removed) _incomes.Add(x.Clone());
                Finance.Refresh();
                RefreshAll();
            });
        }

        private void UpdateSelectionState()
        {
            int selectedCount = DataGridIncome.SelectedItems.Count;
            var income = selectedCount == 1 ? DataGridIncome.SelectedItem as Income : null;
            BtnEditIncome.IsEnabled = income != null;
            BtnDeleteIncome.IsEnabled = selectedCount >= 1;
            TxtHeaderHint.Text = selectedCount > 1
                ? T("HintMany", selectedCount, DataGridIncome.SelectedItems.OfType<Income>().Sum(x => x.Amount).ToMoney())
                : income == null
                ? T("HeaderHintDefault")
                : T("HintSelected", income.Source, income.Amount.ToMoney(), income.Date.ToDateText())
                  + (income.AccountId.HasValue ? T("HintInto", AccountManager.Instance.Find(income.AccountId)?.Name) : T("HintNoAccount"));
        }

        private void DataGridIncome_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(DataGridIncome, source) is DataGridRow row
                && row.Item is Income income)
                OpenEditor(income);
        }

        // ================================================================ buttons

        private void BtnAddIncome_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void BtnEditIncome_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridIncome.SelectedItem is Income income) OpenEditor(income);
        }

        private void BtnDeleteIncome_Click(object sender, RoutedEventArgs e)
        {
            var selected = DataGridIncome.SelectedItems.OfType<Income>().ToList();
            if (selected.Count > 1) BulkDelete(selected);
            else if (selected.Count == 1) OpenDelete(selected[0]);
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => EditorCard.Visibility == Visibility.Visible || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            EditorCard.Visibility = card == EditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
            EditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editing = null;
            _pendingDelete = null;
            DataGridIncome.Focus();
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void IncomeView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete && DataGridIncome.IsKeyboardFocusWithin && DataGridIncome.SelectedItem is Income)
                {
                    BtnDeleteIncome_Click(this, e);   // one row: the confirm dialog; several: the bulk delete
                    e.Handled = true;
                }
                return;
            }
            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;
            if (EditorCard.Visibility == Visibility.Visible && BtnConfirm.IsEnabled
                && !TxtNotes.IsKeyboardFocusWithin && !CmbCategory.IsDropDownOpen && !CmbAccount.IsDropDownOpen && !DpDate.IsKeyboardFocusWithin)
            {
                Save();
                e.Handled = true;
            }
        }

        // ================================================================ editor

        /// <param name="template">Duplicate: a new record that starts with this one's source, category, amount, account and notes (date: today).</param>
        private void OpenEditor(Income income, Income template = null)
        {
            _editing = income;
            bool isEdit = income != null;
            var src = income ?? template;
            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorAddTitle");
            TxtEditorSubtitle.Text = isEdit ? income.DisplayId : T("EditorAddSubtitle");
            BtnConfirm.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Add");

            // A new record starts like the last one (same category and account) - handy for salaries.
            var last = _incomes.Incomes.OrderByDescending(i => i.Date).ThenByDescending(i => i.Id).FirstOrDefault();
            TxtSource.Text = src?.Source ?? string.Empty;
            CmbCategory.SelectedItem = IncomeCategories.For(src?.Category ?? last?.Category ?? IncomeCategory.Salary);
            TxtAmount.Text = src != null ? src.Amount.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            DpDate.SelectedDate = income?.Date ?? DateTime.Today;
            AccountPicker.Fill(CmbAccount, src != null ? src.AccountId : last?.AccountId);
            TxtNotes.Text = src?.Notes ?? string.Empty;
            CmbIncomeRepeat.SelectedIndex = (int)(income?.Repeat ?? ExpenseRepeat.None);   // a duplicate does not start a second schedule

            Validate();
            ShowOverlay(EditorCard);
            FocusLater(isEdit ? (IInputElement)TxtAmount : TxtSource);
        }

        private void Editor_Changed(object sender, EventArgs e)
        {
            if (!IsLoaded || EditorCard.Visibility != Visibility.Visible) return;
            Validate();
        }

        private Income Validate()
        {
            BtnConfirm.IsEnabled = false;
            var raw = (TxtAmount.Text ?? string.Empty).Trim();
            if (raw.Length == 0) { SetMessage(T("ValEnterAmount"), false); return null; }
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
                && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
            {
                SetMessage(T("ValAmountInvalid"), true);
                return null;
            }
            if (DpDate.SelectedDate == null) { SetMessage(T("ValDateMissing"), true); return null; }

            var details = new Income
            {
                Source = TxtSource.Text,
                Category = (CmbCategory.SelectedItem as IncomeCategories.Info)?.Category ?? IncomeCategory.Other,
                Amount = amount,
                Date = DpDate.SelectedDate.Value,
                AccountId = AccountPicker.SelectedId(CmbAccount),
                Notes = TxtNotes.Text,
                Repeat = (ExpenseRepeat)Math.Max(0, CmbIncomeRepeat.SelectedIndex)
            };
            if (string.IsNullOrWhiteSpace(details.Source))
                details.Source = IncomeCategories.For(details.Category).Label;

            var issue = _incomes.Check(details);
            if (issue.Error != IncomeError.None) { SetMessage(IssueText(issue), true); return null; }

            var account = AccountManager.Instance.Find(details.AccountId);
            SetMessage(account == null
                ? T("ValNoAccount", amount.ToMoney(), details.Source)
                : T("ValAccount", amount.ToMoney(), details.Source, account.Name), false);
            BtnConfirm.IsEnabled = true;
            return details;
        }

        /// <summary>The translated text for a problem found by <see cref="IncomeManager.Check"/>.</summary>
        private static string IssueText(IncomeIssue issue)
            => issue.Error == IncomeError.SourceTooLong || issue.Error == IncomeError.NotesTooLong
                ? T("Err_" + issue.Error, issue.Arg)
                : T("Err_" + issue.Error);

        private void SetMessage(string text, bool error)
        {
            TxtValidation.Text = text;
            // Theme token, so the colour follows Light/Dark switches.
            TxtValidation.SetResourceReference(TextBlock.ForegroundProperty, error ? "SidebarErrorFg" : "SidebarTextMuted");
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e) => Save();

        private void Save()
        {
            var details = Validate();
            if (details == null) return;
            Income saved;
            try
            {
                if (_editing == null) saved = _incomes.Add(details);
                else { _incomes.Update(_editing, details); saved = _editing; }
            }
            catch (Exception ex)
            {
                SetMessage(T("CouldntSave", ex.Message), true);
                return;
            }
            CloseOverlay();
            Finance.Refresh();
            RefreshAll();
            if (_view.Cast<object>().Contains(saved))
            {
                DataGridIncome.SelectedItem = saved;
                DataGridIncome.ScrollIntoView(saved);
            }
        }

        // ================================================================ delete

        private void OpenDelete(Income income)
        {
            _pendingDelete = income;
            TxtDeleteTitle.Text = T("DeleteTitle");
            var account = income.AccountId.HasValue ? AccountManager.Instance.Find(income.AccountId) : null;
            TxtDeleteMessage.Text = account != null
                ? T("DeleteMsgAccount", income.Source, income.Amount.ToMoney(), income.Date.ToDateText(), account.Name)
                : T("DeleteMsg", income.Source, income.Amount.ToMoney(), income.Date.ToDateText());
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingDelete == null) { CloseOverlay(); return; }
            var removed = _pendingDelete;
            try { _incomes.Delete(removed); }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Finance.Refresh();
            RefreshAll();
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", removed.Source), () =>
            {
                _incomes.Add(removed.Clone());
                Finance.Refresh();
                RefreshAll();
            });
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
            => _incomes.BuildExport(DataGridIncome.Items.OfType<Income>().ToList(),
                (CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? string.Empty, key => Loc.Get(key));
    }
}
