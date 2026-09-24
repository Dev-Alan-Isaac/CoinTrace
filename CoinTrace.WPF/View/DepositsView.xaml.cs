using System;
using System.ComponentModel;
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
    /// Interaction logic for DepositsView.xaml
    ///
    /// Payments received on loans. All data work goes through
    /// <see cref="DepositManager"/>, which also keeps each loan's Paid / Left /
    /// Status in step. This file only drives the UI: the filtered grid (newest
    /// first), the sidebar summary, and the New/Edit and Remove dialogs that
    /// share one scrim - click outside or Esc to close.
    /// </summary>
    public partial class DepositsView : UserControl
    {
        private const double ExpandedSidebarWidth = 300;
        private const double CollapsedSidebarWidth = 56;

        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
        private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));

        private readonly DepositManager _deposits = DepositManager.Instance;
        private readonly LoanManager _loans = LoanManager.Instance;

        private readonly ListCollectionView _view;        // the grid: filtered, newest first
        private readonly ListCollectionView _loanPicker;  // the dialog's loan list: only loans with money left

        private Deposit _editing;        // null while the dialog is in "New Deposit" mode
        private Deposit _pendingDelete;  // deposit waiting on the delete confirmation

        private bool _sidebarCollapsed;

        public DepositsView()
        {
            InitializeComponent();

            _view = new ListCollectionView(_deposits.Deposits) { Filter = FilterDeposit };
            _view.SortDescriptions.Add(new SortDescription(nameof(Deposit.Date), ListSortDirection.Descending));
            _view.SortDescriptions.Add(new SortDescription(nameof(Deposit.Id), ListSortDirection.Descending));
            DataGridDeposits.ItemsSource = _view;

            _loanPicker = new ListCollectionView(_loans.Loans) { Filter = IsPickableLoan };
            _loanPicker.SortDescriptions.Add(new SortDescription("Borrower.Name", ListSortDirection.Ascending));
            _loanPicker.SortDescriptions.Add(new SortDescription(nameof(Loan.Id), ListSortDirection.Ascending));
            CmbDepositLoan.ItemsSource = _loanPicker;

            Loaded += DepositsView_Loaded;
            Unloaded += DepositsView_Unloaded;
        }

        private static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        // ================================================================ load

        private void DepositsView_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _deposits.EnsureLoaded();   // loads borrowers + loans too; no-op after the first time
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Couldn't load deposits from:\n{_deposits.FilePath}\n\n{ex.Message}",
                    "Deposits",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            // The managers are app-wide singletons: only listen while this page is on screen.
            _deposits.Deposits.CollectionChanged -= Deposits_CollectionChanged;
            _deposits.Deposits.CollectionChanged += Deposits_CollectionChanged;

            _deposits.RefreshIfDayChanged();   // late fees that fell due since yesterday count in "left"
            RefreshAll();
        }

        private void DepositsView_Unloaded(object sender, RoutedEventArgs e)
            => _deposits.Deposits.CollectionChanged -= Deposits_CollectionChanged;

        private void Deposits_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        // ================================================================ filter + summary

        private bool FilterDeposit(object item)
        {
            if (!(item is Deposit deposit)) return false;

            var today = DateTime.Today;
            switch (CmbPeriodFilter?.SelectedIndex ?? 0)
            {
                case 1 when deposit.Date != today: return false;                                     // Today
                case 2 when deposit.Date < today.AddDays(-6): return false;                           // Last 7 days
                case 3 when deposit.Date.Year != today.Year || deposit.Date.Month != today.Month:     // This month
                    return false;
                case 4:                                                                               // Last month
                    var lastMonth = today.AddMonths(-1);
                    if (deposit.Date.Year != lastMonth.Year || deposit.Date.Month != lastMonth.Month) return false;
                    break;
                case 5 when deposit.Date.Year != today.Year: return false;                            // This year
            }

            var search = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            return Contains(deposit.DisplayId, search)
                || Contains(deposit.Note, search)
                || Contains(deposit.Loan?.Name, search)
                || Contains(deposit.Loan?.DisplayId, search)
                || Contains(deposit.Loan?.Borrower?.Name, search)
                || Contains(deposit.Loan?.Borrower?.DisplayId, search);
        }

        private static bool Contains(string text, string search)
            => text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Filter_Changed(object sender, EventArgs e)
        {
            // Fires once during InitializeComponent (ComboBox SelectedIndex="0") before _view exists.
            if (_view == null) return;
            RefreshAll();
        }

        /// <summary>Re-applies the filter and recomputes the counts, summary and empty state.</summary>
        private void RefreshAll()
        {
            var selected = DataGridDeposits.SelectedItem;

            _view.Refresh();

            if (selected != null && _view.Contains(selected))
                DataGridDeposits.SelectedItem = selected;

            var visible = _view.Cast<Deposit>().ToList();
            int total = _deposits.Deposits.Count;
            decimal sum = visible.Sum(d => d.Amount);

            TxtDepositCount.Text = visible.Count == total ? total.ToString() : $"{visible.Count} of {total}";
            TxtSummaryScope.Text = visible.Count == total ? "All deposits" : $"Filtered: {visible.Count} of {total} deposits";
            TxtSumCount.Text = visible.Count.ToString();
            TxtSumTotal.Text = sum.ToMoney();
            TxtSumAverage.Text = (visible.Count == 0 ? 0m : Math.Round(sum / visible.Count, 2)).ToMoney();
            TxtSumOwed.Text = _loans.TotalOutstanding.ToMoney();

            if (total == 0)
            {
                TxtEmptyTitle.Text = "No deposits yet";
                TxtEmptyHint.Text = _loans.Loans.Any(l => l.Remaining > 0m)
                    ? "Click New Deposit when someone pays on a loan."
                    : "Create a loan on the Loans page first, then record payments here.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = "No deposits match the filter";
                TxtEmptyHint.Text = "Try a different search or time period.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyState.Visibility = Visibility.Collapsed;
            }

            UpdateSelectionState();
        }

        // ================================================================ grid

        private void DataGridDeposits_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateSelectionState();

        private void DataGridDeposits_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source == null) return;

            if (ItemsControl.ContainerFromElement(DataGridDeposits, source) is DataGridRow row
                && row.Item is Deposit deposit)
            {
                OpenEditor(deposit);
            }
        }

        private void UpdateSelectionState()
        {
            var deposit = DataGridDeposits.SelectedItem as Deposit;
            bool hasSelection = deposit != null;

            BtnEditDeposit.IsEnabled = hasSelection;
            BtnDeleteDeposit.IsEnabled = hasSelection;
            BtnReceipt.IsEnabled = hasSelection;

            if (!hasSelection)
            {
                TxtHeaderHint.Text = "Select a deposit to edit or remove it.";
            }
            else
            {
                var loan = deposit.Loan;
                TxtHeaderHint.Text = loan == null
                    ? $"{deposit.DisplayId} · {deposit.Amount.ToMoney()} on {deposit.Date.ToDateText()}"
                    : $"{deposit.DisplayId} · {deposit.Amount.ToMoney()} from {loan.Borrower?.Name} on {loan.DisplayName} · "
                      + (loan.Remaining > 0m ? $"{loan.Remaining.ToMoney()} still left on the loan." : "loan fully paid.");
            }
        }

        private void SelectAndReveal(Deposit deposit)
        {
            if (!_view.Contains(deposit)) return;   // hidden by the current filter
            DataGridDeposits.SelectedItem = deposit;
            DataGridDeposits.ScrollIntoView(deposit);
        }

        // ================================================================ header buttons

        private void BtnAddDeposit_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void BtnEditDeposit_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridDeposits.SelectedItem is Deposit deposit) OpenEditor(deposit);
        }

        private void BtnDeleteDeposit_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridDeposits.SelectedItem is Deposit deposit) OpenDeleteConfirm(deposit);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            DepositEditorCard.Visibility = card == DepositEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            DepositEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editing = null;
            _pendingDelete = null;
            DataGridDeposits.Focus();
        }

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void DepositsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete
                    && DataGridDeposits.IsKeyboardFocusWithin
                    && DataGridDeposits.SelectedItem is Deposit selected)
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

            // Enter saves - except in the Note (new line), an open loan list (picks the
            // item), the date box (commits the typed date) or on a focused button. The
            // delete card is left out on purpose: Enter there presses the focused
            // button, which starts on Cancel.
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (DepositEditorCard.Visibility == Visibility.Visible
                && BtnConfirmDeposit.IsEnabled
                && !TxtDepositNote.IsKeyboardFocusWithin
                && !CmbDepositLoan.IsDropDownOpen
                && !CmbDepositAccount.IsDropDownOpen
                && !DpDepositDate.IsKeyboardFocusWithin)
            {
                SaveDeposit();
                e.Handled = true;
            }
        }

        // ================================================================ helpers

        /// <summary>Parses "5000", "5,000" or "5,000.50" in the user's culture.</summary>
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

        // ================================================================ new / edit deposit

        /// <summary>Loans you can deposit to: anything with money left, plus the one being edited.</summary>
        private bool IsPickableLoan(object item)
            => item is Loan loan && (loan.Remaining > 0m || (_editing != null && loan.Id == _editing.LoanId));

        private void OpenEditor(Deposit deposit)
        {
            _editing = deposit;
            bool isEdit = deposit != null;

            _loanPicker.Refresh();   // paid-off loans drop out, the edited deposit's loan stays in

            TxtEditorTitle.Text = isEdit ? "Edit Deposit" : "New Deposit";
            TxtEditorSubtitle.Text = isEdit
                ? $"{deposit.DisplayId} · recorded for {deposit.Date.ToDateText()}"
                : "Record money received on a loan.";
            BtnConfirmDeposit.Content = isEdit ? "Save" : "Deposit";

            CmbDepositLoan.SelectedItem = deposit?.Loan;
            if (!isEdit && _loanPicker.Count == 1)
                CmbDepositLoan.SelectedIndex = 0;   // only one choice - save a click

            TxtDepositAmount.Text = isEdit ? FormatInput(deposit.Amount) : string.Empty;
            DpDepositDate.SelectedDate = deposit?.Date ?? DateTime.Today;
            TxtDepositNote.Text = deposit?.Note ?? string.Empty;

            // A new payment suggests the account used last time.
            var lastAccount = _deposits.Deposits.Where(d => d.AccountId.HasValue).OrderByDescending(d => d.Id).FirstOrDefault()?.AccountId;
            Finance.Refresh();
            AccountPicker.Fill(CmbDepositAccount, isEdit ? deposit.AccountId : lastAccount);

            ValidateEditor();
            ShowOverlay(DepositEditorCard);

            FocusLater(CmbDepositLoan.SelectedItem == null ? (IInputElement)CmbDepositLoan : TxtDepositAmount);
        }

        private void DepositEditor_Changed(object sender, EventArgs e)
        {
            // TextChanged/SelectionChanged fire during InitializeComponent too.
            if (!IsLoaded) return;
            ValidateEditor();
        }

        private void DpDepositDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ValidateEditor();
        }

        private void BtnFullBalance_Click(object sender, RoutedEventArgs e)
        {
            if (!(CmbDepositLoan.SelectedItem is Loan loan)) return;

            TxtDepositAmount.Text = FormatInput(_deposits.AvailableFor(loan, _editing));
            TxtDepositAmount.Focus();
            TxtDepositAmount.SelectAll();
        }

        /// <summary>Shows who the picked loan belongs to and where it stands (Total / Paid / Left).</summary>
        private void UpdateLoanInfo(Loan loan)
        {
            if (loan == null)
            {
                LoanInfoPanel.Visibility = Visibility.Collapsed;
                return;
            }

            LoanInfoPanel.Visibility = Visibility.Visible;
            TxtLoanPerson.Text = loan.Borrower == null
                ? "(unknown borrower)"
                : $"{loan.Borrower.Name}  ·  {loan.Borrower.DisplayId}";

            // While editing, this deposit's own amount isn't "paid" yet from the form's point of view.
            decimal ownAmount = _editing != null && _editing.LoanId == loan.Id ? _editing.Amount : 0m;
            TxtLoanTotal.Text = loan.TotalOwed.ToMoney();   // includes late fees charged
            TxtLoanTotal.ToolTip = loan.LateFees > 0m
                ? $"{loan.TotalDue.ToMoney()} + {loan.LateFees.ToMoney()} late fees"
                : null;
            TxtLoanPerson.ToolTip = loan.NextInstallment != null && loan.Remaining > 0m
                ? $"Next: {loan.NextAmountDue.ToMoney()} · {loan.DueText.ToLowerInvariant()}. Payments go to the oldest unpaid instalment first."
                : null;
            TxtLoanPaid.Text = (loan.AmountPaid - ownAmount).ToMoney();
            TxtLoanLeft.Text = _deposits.AvailableFor(loan, _editing).ToMoney();
        }

        /// <summary>
        /// Reads the form into a Deposit (or null if something's missing or wrong),
        /// refreshes the loan info, and sets the message line.
        /// </summary>
        private Deposit ValidateEditor()
        {
            BtnConfirmDeposit.IsEnabled = false;

            var loan = CmbDepositLoan.SelectedItem as Loan;
            UpdateLoanInfo(loan);

            if (_loanPicker.Count == 0)
            {
                SetMessage(TxtDepositValidation, "There are no loans with money left. Create a loan on the Loans page first.", ErrorBrush);
                return null;
            }

            // Untouched form - a neutral prompt, not red errors.
            if (loan == null && string.IsNullOrWhiteSpace(TxtDepositAmount.Text))
            {
                SetMessage(TxtDepositValidation, "Pick a loan and enter the amount.");
                return null;
            }
            if (loan == null)
            {
                SetMessage(TxtDepositValidation, "Pick the loan this payment is for.");
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtDepositAmount.Text))
            {
                SetMessage(TxtDepositValidation, "Enter the amount received.");
                return null;
            }
            if (!TryParseAmount(TxtDepositAmount.Text, out var amount))
            {
                SetMessage(TxtDepositValidation, "The amount isn't a valid number.", ErrorBrush);
                return null;
            }
            if (DpDepositDate.SelectedDate == null)
            {
                SetMessage(TxtDepositValidation, "Pick the date it was paid (or type one, e.g. " + DateTime.Today.ToString("d") + ").", ErrorBrush);
                return null;
            }

            var details = new Deposit
            {
                LoanId = loan.Id,
                Amount = amount,
                Date = DpDepositDate.SelectedDate.Value,
                Note = TxtDepositNote.Text,
                AccountId = AccountPicker.SelectedId(CmbDepositAccount)
            };

            var error = _deposits.Validate(details, _editing);
            if (error != null)
            {
                SetMessage(TxtDepositValidation, error, ErrorBrush);
                return null;
            }

            var leftAfter = _deposits.AvailableFor(loan, _editing) - amount;
            if (leftAfter <= 0m)
                SetMessage(TxtDepositValidation, "This pays the loan off in full - its status will change to Paid.", SuccessBrush);
            else
                SetMessage(TxtDepositValidation, $"{leftAfter.ToMoney()} will be left on {loan.DisplayName} after this deposit.");

            BtnConfirmDeposit.IsEnabled = true;
            return details;
        }

        private void BtnConfirmDeposit_Click(object sender, RoutedEventArgs e) => SaveDeposit();

        private void SaveDeposit()
        {
            var details = ValidateEditor();
            if (details == null) return;

            Deposit saved;
            try
            {
                if (_editing == null)
                {
                    saved = _deposits.Add(details);
                }
                else
                {
                    _deposits.Update(_editing, details);
                    saved = _editing;
                }
            }
            catch (Exception ex)
            {
                // Keep the dialog open so nothing typed is lost.
                SetMessage(TxtDepositValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
                return;
            }

            CloseOverlay();
            RefreshAll();       // edits don't change the collection, so refresh sort/filter/summary here
            SelectAndReveal(saved);
        }

        // ================================================================ delete

        private void OpenDeleteConfirm(Deposit deposit)
        {
            _pendingDelete = deposit;

            var loan = deposit.Loan;
            TxtDeleteMessage.Text = loan == null
                ? $"{deposit.DisplayId} ({deposit.Amount.ToMoney()} on {deposit.Date.ToDateText()}) will be permanently removed."
                : $"{deposit.DisplayId}: {deposit.Amount.ToMoney()} from {loan.Borrower?.Name ?? "(unknown)"} on \"{loan.DisplayName}\" ({deposit.Date.ToDateText()}).\n\n"
                  + $"The loan's paid amount goes back down by {deposit.Amount.ToMoney()}, so {(loan.Remaining + deposit.Amount).ToMoney()} will be left on it.";
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);   // a stray Enter shouldn't delete anything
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
                _deposits.Delete(_pendingDelete);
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
            var rows = DataGridDeposits.Items.OfType<Deposit>().ToList();
            var document = new ExportDocument
            {
                Title = "Deposits",
                Subtitle = ExportHelper.ShownText(rows.Count, _deposits.Deposits.Count, "deposit")
            };

            var table = document.AddSection();
            table.AddColumn("ID", ExportKind.Text, 0.6)
                 .AddColumn("Date paid", ExportKind.Date, 0.9)
                 .AddColumn("Loan", ExportKind.Text, 1.6)
                 .AddColumn("Person", ExportKind.Text, 1.4)
                 .AddColumn("Amount", ExportKind.Money, 1)
                 .AddColumn("Note", ExportKind.Text, 2.4);
            foreach (var d in rows)
                table.AddRow(d.DisplayId, d.Date, d.Loan?.DisplayName ?? string.Empty, d.Loan?.Borrower?.Name ?? string.Empty, d.Amount, d.Note);
            table.Totals = new object[] { null, "Total", null, null, rows.Sum(d => d.Amount), null };
            return document;
        }

        // ================================================================ receipt

        /// <summary>A printable receipt for the selected payment: what it paid off and the balance after it.</summary>
        private void BtnReceipt_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataGridDeposits.SelectedItem is Deposit deposit)) return;
            try
            {
                var doc = LoanDocuments.Receipt(deposit, _deposits.Deposits);
                ExportHelper.SavePdf((FrameworkElement)sender, doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), $"Couldn't make the receipt:\n\n{ex.Message}", "Receipt",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
