using System;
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

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for IncomeView.xaml
    ///
    /// Money coming in that isn't a loan payment: salary, side jobs, sales...
    /// Each record can go into an account (its balance goes up), and counts in the
    /// Personal Report's "Money in" and "Left over". Data: IncomeManager.
    /// </summary>
    public partial class IncomeView : UserControl
    {
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));

        private readonly IncomeManager _incomes = IncomeManager.Instance;
        private readonly ListCollectionView _view;
        private Income _editing;
        private Income _pendingDelete;

        private const string AllCategories = "All categories";

        public IncomeView()
        {
            InitializeComponent();

            _view = new ListCollectionView(_incomes.Incomes) { Filter = FilterIncome };
            _view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(Income.Date), System.ComponentModel.ListSortDirection.Descending));
            _view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(Income.Id), System.ComponentModel.ListSortDirection.Descending));
            DataGridIncome.ItemsSource = _view;

            CmbCategory.ItemsSource = IncomeCategories.All;
            CmbCategoryFilter.ItemsSource = new object[] { AllCategories }.Concat(IncomeCategories.All).ToList();
            CmbCategoryFilter.SelectedIndex = 0;

            Loaded += (s, e) =>
            {
                try { _incomes.EnsureLoaded(); }
                catch (Exception ex)
                {
                    MessageBox.Show($"Couldn't load income from:\n{_incomes.FilePath}\n\n{ex.Message}", "Income", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                _incomes.Incomes.CollectionChanged -= Incomes_CollectionChanged;
                _incomes.Incomes.CollectionChanged += Incomes_CollectionChanged;
                Finance.Refresh();   // account names / balances for the grid and the picker
                RefreshAll();
            };
            Unloaded += (s, e) => _incomes.Incomes.CollectionChanged -= Incomes_CollectionChanged;
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        private void Incomes_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RefreshAll();

        // ================================================================ filter + summary

        private (DateTime? From, DateTime? To) PeriodRange()
        {
            var today = DateTime.Today;
            var month = new DateTime(today.Year, today.Month, 1);
            switch (CmbPeriodFilter?.SelectedIndex ?? 0)
            {
                case 1: return (today, today);
                case 2: return (today.AddDays(-6), today);
                case 3: return (month, month.AddMonths(1).AddDays(-1));
                case 4: return (month.AddMonths(-1), month.AddDays(-1));
                case 5: return (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31));
                default: return (null, null);
            }
        }

        private bool FilterIncome(object item)
        {
            if (!(item is Income income)) return false;

            var (from, to) = PeriodRange();
            if (from.HasValue && income.Date < from.Value) return false;
            if (to.HasValue && income.Date > to.Value) return false;

            if (CmbCategoryFilter?.SelectedItem is IncomeCategories.Info info && income.Category != info.Category) return false;

            var search = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            return Contains(income.Source, search) || Contains(income.Notes, search)
                || Contains(income.DisplayId, search) || Contains(income.CategoryLabel, search);
        }

        private static bool Contains(string text, string search) => text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (_view == null || !IsLoaded) return;
            RefreshAll();
        }

        private void RefreshAll()
        {
            var selected = DataGridIncome.SelectedItem;
            _view.Refresh();
            if (selected != null && _view.Cast<object>().Contains(selected)) DataGridIncome.SelectedItem = selected;

            var visible = _view.Cast<Income>().ToList();
            int total = _incomes.Incomes.Count;
            TxtIncomeCount.Text = visible.Count == total ? total.ToString() : $"{visible.Count} of {total}";

            decimal sum = visible.Sum(i => i.Amount);
            TxtSummaryScope.Text = ((ComboBoxItem)CmbPeriodFilter.SelectedItem)?.Content?.ToString();
            TxtSumCount.Text = visible.Count.ToString();
            TxtSumTotal.Text = sum.ToMoney();
            TxtSumAverage.Text = visible.Count == 0 ? "-" : (sum / visible.Count).ToMoney();
            int months = visible.Count == 0 ? 0 : visible.Select(i => new DateTime(i.Date.Year, i.Date.Month, 1)).Distinct().Count();
            TxtSumMonthly.Text = months == 0 ? "-" : (sum / months).ToMoney();

            var byCategory = visible.GroupBy(i => i.Category)
                .Select(g => new { IncomeCategories.For(g.Key).Label, IncomeCategories.For(g.Key).Icon, IncomeCategories.For(g.Key).Color, Amount = g.Sum(i => i.Amount) })
                .OrderByDescending(x => x.Amount).ToList();
            ListByCategory.ItemsSource = byCategory;
            TxtNoCategories.Visibility = byCategory.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (total == 0)
            {
                TxtEmptyTitle.Text = "No income recorded yet";
                TxtEmptyHint.Text = "Click Add Income for your salary, a side job or a sale.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = "Nothing matches the filter";
                TxtEmptyHint.Text = "Try another period, category or search.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else EmptyState.Visibility = Visibility.Collapsed;

            UpdateSelectionState();
        }

        private void DataGridIncome_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionState();

        private void UpdateSelectionState()
        {
            var income = DataGridIncome.SelectedItem as Income;
            BtnEditIncome.IsEnabled = income != null;
            BtnDeleteIncome.IsEnabled = income != null;
            TxtHeaderHint.Text = income == null
                ? "Select an income record to edit or remove it. Pick an account to add it to that account's balance."
                : $"{income.Source} · {income.Amount.ToMoney()} on {income.Date.ToDateText()}"
                  + (income.AccountId.HasValue ? $" · into {AccountManager.Instance.Find(income.AccountId)?.Name}" : " · not linked to an account");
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
            if (DataGridIncome.SelectedItem is Income income) OpenDelete(income);
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            EditorCard.Visibility = card == EditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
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
                if (e.Key == Key.Delete && DataGridIncome.IsKeyboardFocusWithin && DataGridIncome.SelectedItem is Income selected)
                {
                    OpenDelete(selected);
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

        private void OpenEditor(Income income)
        {
            _editing = income;
            bool isEdit = income != null;
            TxtEditorTitle.Text = isEdit ? "Edit Income" : "Add Income";
            TxtEditorSubtitle.Text = isEdit ? income.DisplayId : "Salary, a side job, a sale - any money you received.";
            BtnConfirm.Content = isEdit ? "Save" : "Add";

            // A new record starts like the last one (same category and account) - handy for salaries.
            var last = _incomes.Incomes.OrderByDescending(i => i.Date).ThenByDescending(i => i.Id).FirstOrDefault();
            TxtSource.Text = income?.Source ?? string.Empty;
            CmbCategory.SelectedItem = IncomeCategories.For(income?.Category ?? last?.Category ?? IncomeCategory.Salary);
            TxtAmount.Text = isEdit ? income.Amount.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            DpDate.SelectedDate = income?.Date ?? DateTime.Today;
            AccountPicker.Fill(CmbAccount, isEdit ? income.AccountId : last?.AccountId);
            TxtNotes.Text = income?.Notes ?? string.Empty;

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
            if (raw.Length == 0) { SetMessage("Enter the amount.", false); return null; }
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount)
                && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
            {
                SetMessage("The amount isn't a valid number.", true);
                return null;
            }
            if (DpDate.SelectedDate == null) { SetMessage("Pick the date it was received.", true); return null; }

            var details = new Income
            {
                Source = TxtSource.Text,
                Category = (CmbCategory.SelectedItem as IncomeCategories.Info)?.Category ?? IncomeCategory.Other,
                Amount = amount,
                Date = DpDate.SelectedDate.Value,
                AccountId = AccountPicker.SelectedId(CmbAccount),
                Notes = TxtNotes.Text
            };
            if (string.IsNullOrWhiteSpace(details.Source))
                details.Source = IncomeCategories.For(details.Category).Label;

            var error = _incomes.Validate(details);
            if (error != null) { SetMessage(error, true); return null; }

            var account = AccountManager.Instance.Find(details.AccountId);
            SetMessage(account == null
                ? $"{amount.ToMoney()} from {details.Source}. Not added to any account."
                : $"{amount.ToMoney()} from {details.Source} goes into {account.Name}.", false);
            BtnConfirm.IsEnabled = true;
            return details;
        }

        private void SetMessage(string text, bool error)
        {
            TxtValidation.Text = text;
            if (error) TxtValidation.Foreground = ErrorBrush;
            else TxtValidation.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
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
                SetMessage($"Couldn't save: {ex.Message}", true);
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
            TxtDeleteTitle.Text = "Remove this income?";
            TxtDeleteMessage.Text = $"{income.Source} · {income.Amount.ToMoney()} on {income.Date.ToDateText()} will be removed"
                + (income.AccountId.HasValue ? $", and taken back off {AccountManager.Instance.Find(income.AccountId)?.Name}'s balance." : ".");
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingDelete == null) { CloseOverlay(); return; }
            try { _incomes.Delete(_pendingDelete); }
            catch (Exception ex)
            {
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Finance.Refresh();
            RefreshAll();
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var rows = DataGridIncome.Items.OfType<Income>().ToList();
            var doc = new ExportDocument
            {
                Title = "Income",
                Subtitle = ((ComboBoxItem)CmbPeriodFilter.SelectedItem)?.Content + "  ·  " + ExportHelper.ShownText(rows.Count, _incomes.Incomes.Count, "record")
            };
            var t = doc.AddSection();
            t.AddColumn("ID", ExportKind.Text, 0.6).AddColumn("Received", ExportKind.Date, 0.9).AddColumn("From / for", ExportKind.Text, 1.8)
             .AddColumn("Category", ExportKind.Text, 1).AddColumn("Amount", ExportKind.Money, 1).AddColumn("Account", ExportKind.Text, 1)
             .AddColumn("Notes", ExportKind.Text, 1.8);
            foreach (var i in rows)
                t.AddRow(i.DisplayId, i.Date, i.Source, i.CategoryLabel, i.Amount, AccountManager.Instance.Find(i.AccountId)?.Name ?? string.Empty, i.Notes);
            t.Totals = new object[] { null, null, "Total", null, rows.Sum(i => i.Amount), null, null };
            return doc;
        }
    }
}
