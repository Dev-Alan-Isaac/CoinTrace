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
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for LoansView.xaml
    ///
    /// Data work goes through <see cref="LoanManager"/> (which shares its
    /// borrower list with the Borrowers page via BorrowerManager.Instance).
    /// This file only drives the UI: the filtered grid, the sidebar summary,
    /// and three overlay dialogs (New/Edit loan, Record Payment, Remove)
    /// that share one scrim - click outside or Esc to close.
    /// </summary>
    public partial class LoansView : UserControl
    {
        private const double ExpandedSidebarWidth = 300;
        private const double CollapsedSidebarWidth = 56;

        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
        private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));

        private readonly LoanManager _loans = LoanManager.Instance;
        private readonly BorrowerManager _borrowers = BorrowerManager.Instance;
        private readonly ICollectionView _view;

        private Loan _editing;          // null while the editor is in "New Loan" mode
        private Loan _paymentLoan;      // loan the payment dialog is for
        private Loan _pendingDelete;    // loan waiting on the delete confirmation

        // Suggested end date: follows "start + term" until the user picks an end
        // date by hand; the Term buttons (1 month, 3 months, ...) set the term.
        private const int DefaultTermMonths = 1;
        private int _termMonths = DefaultTermMonths;   // 0 = no end date
        private bool _endIsSuggested = true;
        private bool _settingDates;                    // true while code (not the user) changes the pickers

        private bool _sidebarCollapsed;

        public LoansView()
        {
            InitializeComponent();

            // Own view (not the collection's shared default view), so this page's
            // filter/sort never leaks into anything else bound to the same list.
            _view = new ListCollectionView(_loans.Loans) { Filter = FilterLoan };
            DataGridLoans.ItemsSource = _view;

            CmbLoanBorrower.ItemsSource = _borrowers.Borrowers;
            CmbLoanPriority.ItemsSource = Enum.GetValues(typeof(LoanPriority));

            Loaded += LoansView_Loaded;
            Unloaded += LoansView_Unloaded;
        }

        private void Loans_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        private static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        // ================================================================ load

        private void LoansView_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _loans.EnsureLoaded();   // no-op after the first time
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Couldn't load loans from:\n{_loans.FilePath}\n\n{ex.Message}",
                    "Loans",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            // The managers are app-wide singletons: subscribe only while this page is
            // on screen, so a page that's navigated away from can be garbage-collected.
            _loans.Loans.CollectionChanged -= Loans_CollectionChanged;
            _loans.Loans.CollectionChanged += Loans_CollectionChanged;

            RefreshAll();
        }

        private void LoansView_Unloaded(object sender, RoutedEventArgs e)
            => _loans.Loans.CollectionChanged -= Loans_CollectionChanged;

        // ================================================================ filter + summary

        private bool FilterLoan(object item)
        {
            if (!(item is Loan loan)) return false;

            // Status filter: 0 All, 1 Unpaid, 2 Partial, 3 Paid, 4 Overdue, 5 Not fully paid
            switch (CmbStatusFilter?.SelectedIndex ?? 0)
            {
                case 1 when loan.Status != LoanStatus.Unpaid: return false;
                case 2 when loan.Status != LoanStatus.Partial: return false;
                case 3 when loan.Status != LoanStatus.Paid: return false;
                case 4 when loan.Status != LoanStatus.Overdue: return false;
                case 5 when loan.Status == LoanStatus.Paid: return false;
            }

            // Priority filter: 0 All, 1 High, 2 Medium, 3 Low
            switch (CmbPriorityFilter?.SelectedIndex ?? 0)
            {
                case 1 when loan.Priority != LoanPriority.High: return false;
                case 2 when loan.Priority != LoanPriority.Medium: return false;
                case 3 when loan.Priority != LoanPriority.Low: return false;
            }

            var search = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            return Contains(loan.Name, search)
                || Contains(loan.Borrower?.Name, search)
                || Contains(loan.Borrower?.DisplayId, search)
                || Contains(loan.DisplayId, search);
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
            var selected = DataGridLoans.SelectedItem;

            _view.Refresh();

            // Refresh can drop the selection; put it back if the loan is still visible.
            if (selected != null && _view.Cast<object>().Contains(selected))
                DataGridLoans.SelectedItem = selected;

            var visible = _view.Cast<Loan>().ToList();
            int total = _loans.Loans.Count;

            TxtLoanCount.Text = visible.Count == total
                ? total.ToString()
                : $"{visible.Count} of {total}";

            TxtSummaryScope.Text = visible.Count == total ? "All loans" : $"Filtered: {visible.Count} of {total} loans";
            TxtSumCount.Text = visible.Count.ToString();
            TxtSumLent.Text = visible.Sum(l => l.Principal).ToString("N2");
            TxtSumExpected.Text = visible.Sum(l => l.TotalDue).ToString("N2");
            TxtSumCollected.Text = visible.Sum(l => Math.Min(l.AmountPaid, l.TotalDue)).ToString("N2");
            TxtSumOutstanding.Text = visible.Sum(l => l.Remaining).ToString("N2");
            TxtSumOverdue.Text = visible.Count(l => l.Status == LoanStatus.Overdue).ToString();

            if (total == 0)
            {
                TxtEmptyTitle.Text = "No loans yet";
                TxtEmptyHint.Text = _borrowers.Borrowers.Count == 0
                    ? "Register a borrower first, then click New Loan."
                    : "Click New Loan to lend to a borrower.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = "No loans match the filter";
                TxtEmptyHint.Text = "Try a different search, status or priority.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyState.Visibility = Visibility.Collapsed;
            }

            UpdateSelectionState();
        }

        // ================================================================ grid

        private void DataGridLoans_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateSelectionState();

        private void DataGridLoans_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source == null) return;

            if (ItemsControl.ContainerFromElement(DataGridLoans, source) is DataGridRow row
                && row.Item is Loan loan)
            {
                OpenEditor(loan);
            }
        }

        private void UpdateSelectionState()
        {
            var loan = DataGridLoans.SelectedItem as Loan;
            bool hasSelection = loan != null;

            BtnEditLoan.IsEnabled = hasSelection;
            BtnDeleteLoan.IsEnabled = hasSelection;
            BtnRecordPayment.IsEnabled = hasSelection && loan.Remaining > 0m;

            if (!hasSelection)
                TxtHeaderHint.Text = "Select a loan to edit it, remove it or record a payment.";
            else if (loan.Status == LoanStatus.Paid)
                TxtHeaderHint.Text = $"{loan.DisplayName} · {loan.Borrower?.Name} - fully paid.";
            else
                TxtHeaderHint.Text = $"{loan.DisplayName} · {loan.Borrower?.Name} - {loan.Remaining:N2} left of {loan.TotalDue:N2}"
                    + (loan.EndDate.HasValue ? $" · {loan.DueText.ToLowerInvariant()} ({loan.EndDate:d})." : ".");
        }

        private void SelectAndReveal(Loan loan)
        {
            if (!_view.Cast<object>().Contains(loan)) return;   // hidden by the current filter
            DataGridLoans.SelectedItem = loan;
            DataGridLoans.ScrollIntoView(loan);
        }

        // ================================================================ header buttons

        private void BtnAddLoan_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void BtnEditLoan_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridLoans.SelectedItem is Loan loan) OpenEditor(loan);
        }

        private void BtnDeleteLoan_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridLoans.SelectedItem is Loan loan) OpenDeleteConfirm(loan);
        }

        private void BtnRecordPayment_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridLoans.SelectedItem is Loan loan) OpenPayment(loan);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            LoanEditorCard.Visibility = card == LoanEditorCard ? Visibility.Visible : Visibility.Collapsed;
            PaymentCard.Visibility = card == PaymentCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            LoanEditorCard.Visibility = Visibility.Collapsed;
            PaymentCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editing = null;
            _paymentLoan = null;
            _pendingDelete = null;
            DataGridLoans.Focus();
        }

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void LoansView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete
                    && DataGridLoans.IsKeyboardFocusWithin
                    && DataGridLoans.SelectedItem is Loan selected)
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

            // Enter confirms, except in Notes (new line), on an open dropdown (picks
            // the item) or on a focused button (clicks that button). The delete card
            // is left out on purpose: Enter there presses the focused button, which
            // starts on Cancel.
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            // Date boxes are left out too: Enter there commits the typed date first.
            if (LoanEditorCard.Visibility == Visibility.Visible
                && BtnConfirmLoan.IsEnabled
                && !TxtLoanNotes.IsKeyboardFocusWithin
                && !CmbLoanBorrower.IsDropDownOpen
                && !CmbLoanPriority.IsDropDownOpen
                && !DpStartDate.IsKeyboardFocusWithin
                && !DpEndDate.IsKeyboardFocusWithin)
            {
                SaveLoan();
                e.Handled = true;
            }
            else if (PaymentCard.Visibility == Visibility.Visible && BtnConfirmPayment.IsEnabled)
            {
                SavePayment();
                e.Handled = true;
            }
        }

        // ================================================================ number parsing

        /// <summary>
        /// Parses "15000", "15,000", "15,000.50" or "33%" in the user's culture.
        /// Empty text counts as 0 only when <paramref name="emptyIsZero"/> is true.
        /// </summary>
        private static bool TryParseAmount(string text, bool emptyIsZero, out decimal value)
        {
            var cleaned = (text ?? string.Empty).Trim().TrimEnd('%').Trim();

            if (cleaned.Length == 0)
            {
                value = 0m;
                return emptyIsZero;
            }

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

        // ================================================================ new / edit loan

        private void OpenEditor(Loan loan)
        {
            _editing = loan;
            bool isEdit = loan != null;

            TxtEditorTitle.Text = isEdit ? "Edit Loan" : "New Loan";
            TxtEditorSubtitle.Text = isEdit
                ? $"{loan.DisplayId} · started {loan.StartDate:d}"
                : "Lend money to one of your borrowers.";
            BtnConfirmLoan.Content = isEdit ? "Save" : "Create";

            TxtLoanName.Text = loan?.Name ?? string.Empty;
            CmbLoanPriority.SelectedItem = loan?.Priority ?? LoanPriority.Medium;

            // Dates: a new loan starts today and suggests an end date one term later;
            // an existing loan keeps the dates it has.
            _settingDates = true;
            DpStartDate.SelectedDate = loan?.StartDate ?? DateTime.Today;
            if (isEdit)
            {
                DpEndDate.SelectedDate = loan.EndDate;
                _endIsSuggested = false;
            }
            else
            {
                _termMonths = DefaultTermMonths;
                _endIsSuggested = true;
                DpEndDate.SelectedDate = DateTime.Today.AddMonths(_termMonths);
            }
            _settingDates = false;

            CmbLoanBorrower.SelectedItem = loan?.Borrower;
            if (!isEdit && _borrowers.Borrowers.Count == 1)
                CmbLoanBorrower.SelectedIndex = 0;   // only one choice - save a click

            TxtLoanPrincipal.Text = isEdit ? FormatInput(loan.Principal) : string.Empty;
            TxtLoanRate.Text = isEdit ? FormatInput(loan.InterestRate) : string.Empty;
            TxtLoanPaid.Text = isEdit ? FormatInput(loan.AmountPaid) : "0";
            TxtLoanNotes.Text = loan?.Notes ?? string.Empty;

            ValidateEditor();
            ShowOverlay(LoanEditorCard);

            FocusLater(isEdit ? (IInputElement)TxtLoanName
                : CmbLoanBorrower.SelectedItem == null ? CmbLoanBorrower
                : (IInputElement)TxtLoanName);
        }

        // ---------------------------------------------------------------- dates

        private void DpStartDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _settingDates) return;

            // Moving the start moves a suggested end with it (a hand-picked end stays put).
            if (_endIsSuggested)
                ApplySuggestedEndDate();

            ValidateEditor();
        }

        private void DpEndDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _settingDates) return;

            _endIsSuggested = false;   // the user chose this date themselves
            ValidateEditor();
        }

        private void BtnTerm_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is FrameworkElement element) || !int.TryParse(element.Tag?.ToString(), out var months))
                return;

            _termMonths = months;
            _endIsSuggested = true;
            ApplySuggestedEndDate();
            ValidateEditor();
        }

        private void ApplySuggestedEndDate()
        {
            var start = DpStartDate.SelectedDate ?? DateTime.Today;

            _settingDates = true;
            DpEndDate.SelectedDate = _termMonths > 0 ? start.AddMonths(_termMonths) : (DateTime?)null;
            _settingDates = false;
        }

        /// <summary>The line under the dates: how long the loan runs and whether the end is suggested or custom.</summary>
        private void UpdateTermHint(DateTime? start, DateTime? end)
        {
            if (end == null)
            {
                TxtTermHint.Text = "No end date - this loan will never show as Overdue.";
                return;
            }

            if (start == null)
            {
                TxtTermHint.Text = string.Empty;
                return;
            }

            string length = DescribeTerm(start.Value, end.Value);
            TxtTermHint.Text = _endIsSuggested
                ? $"Suggested: {length} after the start. Pick another date or term to change it."
                : $"Custom end date: {length} after the start.";
        }

        /// <summary>"1 month", "6 months", "1 year", or "45 days" when it isn't a whole number of months.</summary>
        private static string DescribeTerm(DateTime start, DateTime end)
        {
            for (int months = 1; months <= 120; months++)
            {
                if (start.AddMonths(months).Date == end.Date)
                {
                    if (months % 12 == 0)
                        return months == 12 ? "1 year" : $"{months / 12} years";
                    return months == 1 ? "1 month" : $"{months} months";
                }
            }

            int days = (int)(end.Date - start.Date).TotalDays;
            return days == 1 ? "1 day" : $"{days} days";
        }

        private void LoanEditor_Changed(object sender, EventArgs e)
        {
            // TextChanged/SelectionChanged fire during InitializeComponent too.
            if (!IsLoaded) return;
            ValidateEditor();
        }

        /// <summary>
        /// Reads the form into a Loan (or null if a number can't be parsed),
        /// updates the Interest / Total preview, and sets the message line.
        /// </summary>
        private Loan ValidateEditor()
        {
            BtnConfirmLoan.IsEnabled = false;

            bool principalOk = TryParseAmount(TxtLoanPrincipal.Text, emptyIsZero: false, out var principal);
            bool rateOk = TryParseAmount(TxtLoanRate.Text, emptyIsZero: true, out var rate);
            bool paidOk = TryParseAmount(TxtLoanPaid.Text, emptyIsZero: true, out var paid);

            // Live preview - shows as soon as the amounts make sense.
            if (principalOk && rateOk && principal >= 0m && rate >= 0m)
            {
                TxtPreviewInterest.Text = Loan.CalculateInterest(principal, rate).ToString("N2");
                TxtPreviewTotal.Text = Loan.CalculateTotal(principal, rate).ToString("N2");
            }
            else
            {
                TxtPreviewInterest.Text = "-";
                TxtPreviewTotal.Text = "-";
            }

            var borrower = CmbLoanBorrower.SelectedItem as Borrower;
            var startDate = DpStartDate.SelectedDate;
            var endDate = DpEndDate.SelectedDate;

            UpdateTermHint(startDate, endDate);

            if (_borrowers.Borrowers.Count == 0)
            {
                SetMessage(TxtLoanValidation, "Register a borrower on the Borrowers page first.", ErrorBrush);
                return null;
            }

            // A fresh, untouched form gets a neutral prompt rather than red errors.
            if (borrower == null && string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text))
            {
                SetMessage(TxtLoanValidation, "Pick a borrower and enter an amount.");
                return null;
            }

            if (!principalOk)
            {
                SetMessage(TxtLoanValidation,
                    string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text) ? "Enter the amount borrowed." : "Amount borrowed isn't a valid number.",
                    string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text) ? null : ErrorBrush);
                return null;
            }
            if (!rateOk)
            {
                SetMessage(TxtLoanValidation, "Interest isn't a valid number.", ErrorBrush);
                return null;
            }
            if (!paidOk)
            {
                SetMessage(TxtLoanValidation, "Amount paid isn't a valid number.", ErrorBrush);
                return null;
            }
            if (startDate == null)
            {
                SetMessage(TxtLoanValidation, "Pick a start date (or type one, e.g. " + DateTime.Today.ToString("d") + ").", ErrorBrush);
                return null;
            }

            var details = new Loan
            {
                BorrowerId = borrower?.Id ?? 0,
                Name = TxtLoanName.Text,
                Priority = CmbLoanPriority.SelectedItem is LoanPriority priority ? priority : LoanPriority.Medium,
                Principal = principal,
                InterestRate = rate,
                AmountPaid = paid,
                StartDate = startDate.Value,
                EndDate = endDate,
                Notes = TxtLoanNotes.Text
            };

            var error = _loans.Validate(details);
            if (error != null)
            {
                SetMessage(TxtLoanValidation, error, ErrorBrush);
                return null;
            }

            var total = Loan.CalculateTotal(principal, rate);
            var left = total - paid;
            SetMessage(TxtLoanValidation, left <= 0m
                ? $"{borrower.Name} has paid this loan in full."
                : $"{borrower.Name} will pay {total:N2} in total · {left:N2} left"
                  + (endDate.HasValue ? $" · due {endDate.Value:d}." : "."));

            BtnConfirmLoan.IsEnabled = true;
            return details;
        }

        private void BtnConfirmLoan_Click(object sender, RoutedEventArgs e) => SaveLoan();

        private void SaveLoan()
        {
            var details = ValidateEditor();
            if (details == null) return;

            Loan saved;
            try
            {
                if (_editing == null)
                {
                    saved = _loans.Add(details);
                }
                else
                {
                    _loans.Update(_editing, details);
                    saved = _editing;
                }
            }
            catch (Exception ex)
            {
                SetMessage(TxtLoanValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectAndReveal(saved);
        }

        // ================================================================ record payment

        private void OpenPayment(Loan loan)
        {
            _paymentLoan = loan;

            TxtPaymentSubtitle.Text = $"{loan.DisplayName} · {loan.Borrower?.Name ?? "(unknown borrower)"}"
                + (loan.EndDate.HasValue ? $" · {loan.DueText.ToLowerInvariant()}" : string.Empty);
            TxtPayTotal.Text = loan.TotalDue.ToString("N2");
            TxtPayPaid.Text = loan.AmountPaid.ToString("N2");
            TxtPayLeft.Text = loan.Remaining.ToString("N2");

            TxtPaymentAmount.Text = string.Empty;
            ValidatePayment();

            ShowOverlay(PaymentCard);
            FocusLater(TxtPaymentAmount);
        }

        private void TxtPaymentAmount_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            ValidatePayment();
        }

        private void BtnPayFullBalance_Click(object sender, RoutedEventArgs e)
        {
            if (_paymentLoan == null) return;
            TxtPaymentAmount.Text = FormatInput(_paymentLoan.Remaining);
            TxtPaymentAmount.Focus();
            TxtPaymentAmount.SelectAll();
        }

        /// <summary>Returns the valid payment amount, or null (and explains why).</summary>
        private decimal? ValidatePayment()
        {
            BtnConfirmPayment.IsEnabled = false;
            if (_paymentLoan == null) return null;

            if (string.IsNullOrWhiteSpace(TxtPaymentAmount.Text))
            {
                SetMessage(TxtPaymentValidation, "Enter how much was paid.");
                return null;
            }

            if (!TryParseAmount(TxtPaymentAmount.Text, emptyIsZero: false, out var amount))
            {
                SetMessage(TxtPaymentValidation, "That isn't a valid amount.", ErrorBrush);
                return null;
            }

            var error = LoanManager.ValidatePayment(_paymentLoan, amount);
            if (error != null)
            {
                SetMessage(TxtPaymentValidation, error, ErrorBrush);
                return null;
            }

            var leftAfter = _paymentLoan.Remaining - amount;
            if (leftAfter <= 0m)
                SetMessage(TxtPaymentValidation, "This pays the loan off in full - status will change to Paid.", SuccessBrush);
            else
                SetMessage(TxtPaymentValidation, $"{leftAfter:N2} will be left after this payment.");

            BtnConfirmPayment.IsEnabled = true;
            return amount;
        }

        private void BtnConfirmPayment_Click(object sender, RoutedEventArgs e) => SavePayment();

        private void SavePayment()
        {
            var amount = ValidatePayment();
            if (amount == null || _paymentLoan == null) return;

            var loan = _paymentLoan;
            try
            {
                _loans.RecordPayment(loan, amount.Value);
            }
            catch (Exception ex)
            {
                SetMessage(TxtPaymentValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
                return;
            }

            CloseOverlay();
            RefreshAll();          // status may have changed -> filter/summary change too
            SelectAndReveal(loan);
        }

        // ================================================================ delete

        private void OpenDeleteConfirm(Loan loan)
        {
            _pendingDelete = loan;

            var who = loan.Borrower?.Name ?? "(unknown borrower)";
            TxtDeleteMessage.Text = loan.Remaining > 0m
                ? $"\"{loan.DisplayName}\" for {who} still has {loan.Remaining:N2} left to pay. Removing it deletes the record permanently."
                : $"\"{loan.DisplayName}\" for {who} (fully paid) will be permanently removed.";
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
                _loans.Delete(_pendingDelete);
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
    }
}
