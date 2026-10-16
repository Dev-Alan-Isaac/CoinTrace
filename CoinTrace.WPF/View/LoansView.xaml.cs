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
    /// and two overlay dialogs (New/Edit loan, Remove) that share one scrim -
    /// click outside or Esc to close. Payments are recorded on the Deposits
    /// page (DepositManager), which updates Paid / Left / Status here.
    /// </summary>
    public partial class LoansView : UserControl
    {

        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));

        private readonly LoanManager _loans = LoanManager.Instance;
        private readonly BorrowerManager _borrowers = BorrowerManager.Instance;
        private readonly DepositManager _deposits = DepositManager.Instance;
        private readonly ICollectionView _view;

        private Loan _editing;          // null while the editor is in "New Loan" mode
        private Loan _pendingDelete;    // loan waiting on the delete confirmation
        private Loan _returnToDetails;  // editor opened from the details panel: go back there after

        // First instalment date: follows "start + one period" until the user picks it by hand.
        private bool _firstDueSuggested = true;

        private sealed class FrequencyChoice
        {
            public FrequencyChoice(PaymentFrequency value, string label) { Value = value; Label = label; }
            public PaymentFrequency Value { get; }
            public string Label { get; }
            public override string ToString() => Label;
        }

        private static readonly FrequencyChoice[] Frequencies =
        {
            new FrequencyChoice(PaymentFrequency.Monthly, "Monthly"),
            new FrequencyChoice(PaymentFrequency.TwiceAMonth, "Twice a month"),
            new FrequencyChoice(PaymentFrequency.EveryTwoWeeks, "Every 2 weeks"),
            new FrequencyChoice(PaymentFrequency.Weekly, "Weekly"),
            new FrequencyChoice(PaymentFrequency.Daily, "Daily")
        };

        // Suggested end date: follows "start + term" until the user picks an end
        // date by hand; the Term buttons (1 month, 3 months, ...) set the term.
        private const int DefaultTermMonths = 1;
        private int _termMonths = DefaultTermMonths;   // 0 = no end date
        private bool _endIsSuggested = true;
        private bool _settingDates;                    // true while code (not the user) changes the pickers

        private Loan _payingLoan;      // loan the payment dialog is for


        public LoansView()
        {
            InitializeComponent();

            // Own view (not the collection's shared default view), so this page's
            // filter/sort never leaks into anything else bound to the same list.
            _view = new ListCollectionView(_loans.Loans) { Filter = FilterLoan };
            DataGridLoans.ItemsSource = _view;

            CmbLoanBorrower.ItemsSource = _borrowers.Borrowers;
            CmbLoanPriority.ItemsSource = Enum.GetValues(typeof(LoanPriority));
            CmbFrequency.ItemsSource = Frequencies;
            CmbFrequency.SelectedIndex = 0;

            LoanDetails.CloseRequested += (s, e) => CloseOverlay();
            LoanDetails.PaymentRequested += (s, e) =>
            {
                _returnToDetails = e.Loan;
                OpenPayment(e.Loan);
            };
            LoanDetails.EditRequested += (s, e) =>
            {
                _returnToDetails = e.Loan;
                OpenEditor(e.Loan);
            };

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
                _deposits.EnsureLoaded();   // loads borrowers + loans + deposits; no-op after the first time
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Couldn't load your loan data:\n\n{ex.Message}",
                    "Loans",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            // The managers are app-wide singletons: subscribe only while this page is
            // on screen, so a page that's navigated away from can be garbage-collected.
            _loans.Loans.CollectionChanged -= Loans_CollectionChanged;
            _loans.Loans.CollectionChanged += Loans_CollectionChanged;

            _deposits.RefreshIfDayChanged();   // after midnight, payments can turn late and fees fall due
            RefreshAll();

            // Back from the Deposits page with the details open: show the new payments.
            if (LoanDetails.Visibility == Visibility.Visible)
                LoanDetails.Refresh();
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
            TxtSumLent.Text = visible.Sum(l => l.Principal).ToMoney();
            TxtSumExpected.Text = visible.Sum(l => l.TotalOwed).ToMoney();   // includes late fees charged
            TxtSumCollected.Text = visible.Sum(l => Math.Min(l.AmountPaid, l.TotalOwed)).ToMoney();
            TxtSumOutstanding.Text = visible.Sum(l => l.Remaining).ToMoney();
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
                OpenDetails(loan);
            }
        }

        private void UpdateSelectionState()
        {
            var loan = DataGridLoans.SelectedItem as Loan;
            bool hasSelection = loan != null;

            if (!hasSelection)
                TxtHeaderHint.Text = "Right-click a loan to record a payment, see its details, edit or remove it. Double-click opens its details.";
            else if (loan.Status == LoanStatus.Paid)
                TxtHeaderHint.Text = $"{loan.DisplayName} · {loan.Borrower?.Name} - fully paid.";
            else
                TxtHeaderHint.Text = $"{loan.DisplayName} · {loan.Borrower?.Name} - {loan.Remaining.ToMoney()} left of {loan.TotalOwed.ToMoney()}"
                    + (loan.NextDueDate.HasValue
                        ? $" · next {loan.NextAmountDue.ToMoney()} {loan.DueText.ToLowerInvariant()} ({loan.NextDueDate.ToDateText()})."
                        : ".")
                    + (loan.LateFees > 0m ? $" Includes {loan.LateFees.ToMoney()} in late fees." : string.Empty);
        }

        private void SelectAndReveal(Loan loan)
        {
            if (!_view.Cast<object>().Contains(loan)) return;   // hidden by the current filter
            DataGridLoans.SelectedItem = loan;
            DataGridLoans.ScrollIntoView(loan);
        }

        // ================================================================ header buttons

        private void BtnAddLoan_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void OpenDetails(Loan loan)
        {
            LoanDetails.ShowLoan(loan);
            ShowOverlay(LoanDetails);
        }

        // ================================================================ row menu

        /// <summary>Right-click selects the row under the pointer first, so the menu acts on what was clicked.</summary>
        private void DataGridLoans_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source != null
                && ItemsControl.ContainerFromElement(DataGridLoans, source) is DataGridRow row)
            {
                row.IsSelected = true;
                row.Focus();
            }
        }

        private void DataGridLoans_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (!(DataGridLoans.SelectedItem is Loan loan))
            {
                e.Handled = true;   // right-click on empty space: no menu
                return;
            }

            var menu = new ContextMenu();

            var pay = MenuEntry("Record payment", "CashPlus", () => OpenPayment(loan));
            pay.IsEnabled = loan.Remaining > 0m;
            pay.InputGestureText = "P";
            menu.Items.Add(pay);
            menu.Items.Add(MenuEntry("Details", "TextBoxSearchOutline", () => OpenDetails(loan)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("Edit", "PencilOutline", () => OpenEditor(loan)));

            var remove = MenuEntry("Remove", "DeleteOutline", () => OpenDeleteConfirm(loan));
            remove.InputGestureText = "Del";
            menu.Items.Add(remove);

            DataGridLoans.ContextMenu = menu;
        }

        private static MenuItem MenuEntry(string header, string icon, Action action)
        {
            var item = new MenuItem
            {
                Header = header,
                Icon = new MaterialDesignThemes.Wpf.PackIcon
                {
                    Kind = (MaterialDesignThemes.Wpf.PackIconKind)Enum.Parse(typeof(MaterialDesignThemes.Wpf.PackIconKind), icon),
                    Width = 16,
                    Height = 16
                }
            };
            item.Click += (s, e) => action();
            return item;
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            LoanEditorCard.Visibility = card == LoanEditorCard ? Visibility.Visible : Visibility.Collapsed;
            PaymentCard.Visibility = card == PaymentCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            LoanDetails.Visibility = card == LoanDetails ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            // The editor was opened from the details panel: go back there instead.
            if (_returnToDetails != null
                && (LoanEditorCard.Visibility == Visibility.Visible || PaymentCard.Visibility == Visibility.Visible))
            {
                var back = _returnToDetails;
                _returnToDetails = null;
                _editing = null;
                _payingLoan = null;
                if (_loans.Loans.Contains(back))
                {
                    OpenDetails(back);
                    return;
                }
            }

            OverlayScrim.Visibility = Visibility.Collapsed;
            LoanEditorCard.Visibility = Visibility.Collapsed;
            PaymentCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            LoanDetails.Visibility = Visibility.Collapsed;
            _editing = null;
            _payingLoan = null;
            _pendingDelete = null;
            _returnToDetails = null;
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
                else if (e.Key == Key.P
                    && Keyboard.Modifiers == ModifierKeys.None
                    && DataGridLoans.IsKeyboardFocusWithin
                    && DataGridLoans.SelectedItem is Loan toPay
                    && toPay.Remaining > 0m)
                {
                    OpenPayment(toPay);
                    e.Handled = true;
                }
                return;
            }

            // The details panel handles its own keys (its inner dialogs first).
            if (LoanDetails.Visibility == Visibility.Visible)
            {
                if (LoanDetails.HandleKey(e)) e.Handled = true;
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

            if (PaymentCard.Visibility == Visibility.Visible
                && BtnConfirmPayment.IsEnabled
                && !TxtPayNote.IsKeyboardFocusWithin
                && !CmbPayAccount.IsDropDownOpen
                && !DpPayDate.IsKeyboardFocusWithin)
            {
                SavePayment();
                e.Handled = true;
                return;
            }

            // Date boxes are left out too: Enter there commits the typed date first.
            if (LoanEditorCard.Visibility == Visibility.Visible
                && BtnConfirmLoan.IsEnabled
                && !TxtLoanNotes.IsKeyboardFocusWithin
                && !CmbLoanBorrower.IsDropDownOpen
                && !CmbLoanPriority.IsDropDownOpen
                && !CmbFrequency.IsDropDownOpen
                && !CmbLoanAccount.IsDropDownOpen
                && !DpStartDate.IsKeyboardFocusWithin
                && !DpEndDate.IsKeyboardFocusWithin
                && !DpFirstDue.IsKeyboardFocusWithin)
            {
                SaveLoan();
                e.Handled = true;
            }
        }


        // ================================================================ record a payment

        /// <summary>Opens the payment dialog for <paramref name="loan"/> (same rules and storage as the Deposits page).</summary>
        private void OpenPayment(Loan loan)
        {
            if (loan == null) return;
            _payingLoan = loan;

            TxtPaySubtitle.Text = $"{loan.DisplayName} · money received on this loan.";
            TxtPayPerson.Text = loan.Borrower == null
                ? "(unknown borrower)"
                : $"{loan.Borrower.Name}  ·  {loan.Borrower.DisplayId}";
            TxtPayTotal.Text = loan.TotalOwed.ToMoney();
            TxtPayPaid.Text = loan.AmountPaid.ToMoney();
            TxtPayLeft.Text = _deposits.AvailableFor(loan).ToMoney();

            TxtPayAmount.Text = string.Empty;
            DpPayDate.SelectedDate = DateTime.Today;
            TxtPayNote.Text = string.Empty;

            // Suggest the account used for the last payment.
            var lastAccount = _deposits.Deposits.Where(d => d.AccountId.HasValue).OrderByDescending(d => d.Id).FirstOrDefault()?.AccountId;
            Finance.Refresh();
            AccountPicker.Fill(CmbPayAccount, lastAccount);

            ValidatePayment();
            ShowOverlay(PaymentCard);
            FocusLater(TxtPayAmount);
        }

        private void Payment_Changed(object sender, EventArgs e)
        {
            if (!IsLoaded || _payingLoan == null) return;
            ValidatePayment();
        }

        private void DpPayDate_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _payingLoan == null) return;
            ValidatePayment();
        }

        private void BtnPayFull_Click(object sender, RoutedEventArgs e)
        {
            if (_payingLoan == null) return;
            TxtPayAmount.Text = FormatInput(_deposits.AvailableFor(_payingLoan));
            TxtPayAmount.Focus();
            TxtPayAmount.SelectAll();
        }

        private void ShowPayMessage(string message, string brushKey = "SidebarTextMuted")
        {
            TxtPayValidation.Text = message;
            TxtPayValidation.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        }

        /// <summary>Reads the form into a Deposit (or null if something is missing or wrong) and sets the message line.</summary>
        private Deposit ValidatePayment()
        {
            BtnConfirmPayment.IsEnabled = false;
            var loan = _payingLoan;
            if (loan == null) return null;

            if (string.IsNullOrWhiteSpace(TxtPayAmount.Text))
            {
                ShowPayMessage("Enter the amount received.");
                return null;
            }
            if (!TryParseAmount(TxtPayAmount.Text, false, out var amount))
            {
                ShowPayMessage("The amount is not a valid number.", "StatusErrorFg");
                return null;
            }
            if (DpPayDate.SelectedDate == null)
            {
                ShowPayMessage("Pick the date it was paid (or type one, e.g. " + DateTime.Today.ToString("d") + ").", "StatusErrorFg");
                return null;
            }

            var details = new Deposit
            {
                LoanId = loan.Id,
                Amount = amount,
                Date = DpPayDate.SelectedDate.Value,
                Note = TxtPayNote.Text,
                AccountId = AccountPicker.SelectedId(CmbPayAccount)
            };

            var error = _deposits.Validate(details);
            if (error != null)
            {
                ShowPayMessage(error, "StatusErrorFg");
                return null;
            }

            var leftAfter = _deposits.AvailableFor(loan) - amount;
            if (leftAfter <= 0m)
                ShowPayMessage("This pays the loan off in full - its status will change to Paid.", "StatusSuccessFg");
            else
                ShowPayMessage($"{leftAfter.ToMoney()} will be left on {loan.DisplayName} after this payment.");

            BtnConfirmPayment.IsEnabled = true;
            return details;
        }

        private void BtnConfirmPayment_Click(object sender, RoutedEventArgs e) => SavePayment();

        private void SavePayment()
        {
            var details = ValidatePayment();
            if (details == null) return;

            var loan = _payingLoan;
            try
            {
                _deposits.Add(details);
            }
            catch (Exception ex)
            {
                // Keep the dialog open so nothing typed is lost.
                ShowPayMessage($"Couldn't save: {ex.Message}", "StatusErrorFg");
                return;
            }

            CloseOverlay();      // back to the details panel if the payment started there
            RefreshAll();
            UpdateSelectionState();
            if (LoanDetails.Visibility == Visibility.Visible)
                LoanDetails.Refresh();
            SelectAndReveal(loan);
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
                ? $"{loan.DisplayId} · started {loan.StartDate.ToDateText()}"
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
            // Paid: on a new loan, optional money paid before tracking started; on an
            // existing loan it's read-only - it only changes through deposits.
            TxtLoanPaid.Text = isEdit ? FormatInput(loan.AmountPaid) : "0";
            TxtLoanPaid.IsReadOnly = isEdit;
            TxtLoanPaid.Focusable = !isEdit;
            LblLoanPaid.Text = isEdit ? "Amount paid so far" : "Already paid before today";
            int depositCount = isEdit ? _deposits.CountForLoan(loan) : 0;
            TxtLoanPaidHint.Text = !isEdit
                ? "Usually 0. Later payments are recorded on the Deposits page."
                : depositCount == 0
                    ? "Changes only through deposits - add payments on the Deposits page."
                    : $"From {depositCount} deposit{(depositCount == 1 ? "" : "s")} - add, edit or remove payments on the Deposits page.";
            TxtLoanNotes.Text = loan?.Notes ?? string.Empty;

            // Payment plan + late fee
            _settingDates = true;
            bool plan = loan?.HasInstallments == true;
            RbPlanInstallments.IsChecked = plan;
            RbPlanSingle.IsChecked = !plan;
            TxtInstallmentCount.Text = plan ? loan.InstallmentCount.ToString(CultureInfo.CurrentCulture) : "6";
            CmbFrequency.SelectedItem = Frequencies.First(f => f.Value == (loan?.Frequency ?? PaymentFrequency.Monthly));
            _firstDueSuggested = !plan;
            DpFirstDue.SelectedDate = plan ? loan.FirstDueDate : SuggestFirstDue(DpStartDate.SelectedDate ?? DateTime.Today, SelectedFrequency);
            TxtLateFee.Text = loan != null && loan.LateFee > 0m ? FormatInput(loan.LateFee) : string.Empty;
            TxtGraceDays.Text = (loan?.LateFeeGraceDays ?? 3).ToString(CultureInfo.CurrentCulture);
            Finance.Refresh();
            AccountPicker.Fill(CmbLoanAccount, loan?.AccountId);
            _settingDates = false;
            UpdatePlanPanels();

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
            if (_firstDueSuggested)
                ApplySuggestedFirstDue();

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

        // ---------------------------------------------------------------- payment plan

        private PaymentFrequency SelectedFrequency
            => (CmbFrequency.SelectedItem as FrequencyChoice)?.Value ?? PaymentFrequency.Monthly;

        private bool PlanIsInstallments => RbPlanInstallments.IsChecked == true;

        /// <summary>One period after the start: a month, half a month, 2 weeks, a week or a day.</summary>
        private static DateTime SuggestFirstDue(DateTime start, PaymentFrequency frequency)
        {
            switch (frequency)
            {
                case PaymentFrequency.TwiceAMonth: return start.AddDays(15);
                case PaymentFrequency.EveryTwoWeeks: return start.AddDays(14);
                case PaymentFrequency.Weekly: return start.AddDays(7);
                case PaymentFrequency.Daily: return start.AddDays(1);
                default: return start.AddMonths(1);
            }
        }

        private void ApplySuggestedFirstDue()
        {
            _settingDates = true;
            DpFirstDue.SelectedDate = SuggestFirstDue(DpStartDate.SelectedDate ?? DateTime.Today, SelectedFrequency);
            _settingDates = false;
        }

        private void Plan_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _settingDates) return;
            UpdatePlanPanels();
            ValidateEditor();
        }

        /// <summary>Instalments: show their fields; the end date then follows the last instalment.</summary>
        private void UpdatePlanPanels()
        {
            bool installments = PlanIsInstallments;
            PanelInstallments.Visibility = installments ? Visibility.Visible : Visibility.Collapsed;
            PanelTerms.Visibility = installments ? Visibility.Collapsed : Visibility.Visible;
            DpEndDate.IsEnabled = !installments;
            LblEndDate.Text = installments ? "Last payment due" : "Suggested end date";
        }

        private void CmbFrequency_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _settingDates) return;
            if (_firstDueSuggested) ApplySuggestedFirstDue();
            ValidateEditor();
        }

        private void DpFirstDue_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _settingDates) return;
            _firstDueSuggested = false;   // picked by hand
            ValidateEditor();
        }

        /// <summary>The line under the dates: how long the loan runs and whether the end is suggested or custom.</summary>
        private void UpdateTermHint(DateTime? start, DateTime? end)
        {
            if (PlanIsInstallments)
            {
                TxtTermHint.Text = end.HasValue ? "Set by the payment plan below." : string.Empty;
                return;
            }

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
                TxtPreviewInterest.Text = Loan.CalculateInterest(principal, rate).ToMoney();
                TxtPreviewTotal.Text = Loan.CalculateTotal(principal, rate).ToMoney();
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

            // Payment plan
            bool installments = PlanIsInstallments;
            int count = 0;
            if (installments)
            {
                if (!int.TryParse((TxtInstallmentCount.Text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out count) || count < 2)
                {
                    SetMessage(TxtLoanValidation, "Enter how many payments (2 or more), or choose One payment.", ErrorBrush);
                    return null;
                }
                if (DpFirstDue.SelectedDate == null)
                {
                    SetMessage(TxtLoanValidation, "Pick when the first payment is due.", ErrorBrush);
                    return null;
                }
                endDate = LoanSchedule.LastDueDate(count, SelectedFrequency, DpFirstDue.SelectedDate);
                _settingDates = true;
                DpEndDate.SelectedDate = endDate;   // shows where the plan ends
                _settingDates = false;
            }

            if (!TryParseAmount(TxtLateFee.Text, emptyIsZero: true, out var lateFee) || lateFee < 0m)
            {
                SetMessage(TxtLoanValidation, "Late fee isn't a valid amount.", ErrorBrush);
                return null;
            }
            var graceText = (TxtGraceDays.Text ?? string.Empty).Trim();
            int grace = 3;
            if (graceText.Length > 0 && !int.TryParse(graceText, NumberStyles.Integer, CultureInfo.CurrentCulture, out grace))
            {
                SetMessage(TxtLoanValidation, "Grace days must be a whole number.", ErrorBrush);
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
                Notes = TxtLoanNotes.Text,
                InstallmentCount = installments ? count : 0,
                Frequency = SelectedFrequency,
                FirstDueDate = installments ? DpFirstDue.SelectedDate : null,
                LateFee = lateFee,
                LateFeeGraceDays = grace,
                AccountId = AccountPicker.SelectedId(CmbLoanAccount)
            };

            // Late fees already charged on this loan may already have been paid.
            if (_editing != null)
                details.ApplySchedule(_editing.Schedule, _editing.LateFees);

            UpdatePlanPreview(details);

            var error = _loans.Validate(details);
            if (error != null)
            {
                SetMessage(TxtLoanValidation, error, ErrorBrush);
                return null;
            }

            var total = Loan.CalculateTotal(principal, rate) + details.LateFees;
            var left = total - paid;
            SetMessage(TxtLoanValidation, left <= 0m
                ? $"{borrower.Name} has paid this loan in full."
                : $"{borrower.Name} will pay {total.ToMoney()} in total · {left.ToMoney()} left"
                  + (endDate.HasValue ? $" · {(installments ? "last payment" : "due")} {endDate.Value.ToDateText()}." : "."));

            BtnConfirmLoan.IsEnabled = true;
            return details;
        }

        /// <summary>The plan line ("6 monthly payments of ₱3,325.00 · Oct 15 to Mar 15") and the late-fee line.</summary>
        private void UpdatePlanPreview(Loan details)
        {
            if (details.HasInstallments && details.FirstDueDate.HasValue)
            {
                var last = LoanSchedule.LastDueDate(details.InstallmentCount, details.Frequency, details.FirstDueDate);
                TxtPlanPreview.Text = $"{LoanSchedule.DescribePlan(details)} · {details.FirstDueDate.ToDateText()} to {last.ToDateText()}";
            }
            else
            {
                TxtPlanPreview.Text = $"One payment of {details.TotalDue.ToMoney()}"
                    + (details.EndDate.HasValue ? $", due {details.EndDate.ToDateText()}" : " - no due date");
            }

            TxtLateFeeHint.Text = details.LateFee > 0m
                ? $"{details.LateFee.ToMoney()} is added once to any payment still unpaid {details.LateFeeGraceDays} day{(details.LateFeeGraceDays == 1 ? "" : "s")} after its due date."
                : "No late fee. Enter an amount to charge one automatically when a payment is late.";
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

            bool backToDetails = _returnToDetails != null;
            CloseOverlay();   // returns to the details panel if the editor came from there
            RefreshAll();
            SelectAndReveal(saved);
            if (backToDetails && LoanDetails.Visibility == Visibility.Visible)
                LoanDetails.Refresh();
        }

        // ================================================================ delete

        private void OpenDeleteConfirm(Loan loan)
        {
            _pendingDelete = loan;

            var who = loan.Borrower?.Name ?? "(unknown borrower)";
            int depositCount = _deposits.CountForLoan(loan);
            string depositsLine = depositCount == 0
                ? string.Empty
                : $"\n\nIts {depositCount} deposit{(depositCount == 1 ? "" : "s")} on the Deposits page will be removed too.";

            int collateralCount = 0;
            try { CollateralManager.Instance.EnsureLoaded(); collateralCount = CollateralManager.Instance.ForLoan(loan).Count(); } catch { }
            if (collateralCount > 0)
                depositsLine += $"\n\nIts {collateralCount} collateral record{(collateralCount == 1 ? "" : "s")} (and photos) will be removed too.";

            TxtDeleteMessage.Text = (loan.Remaining > 0m
                ? $"\"{loan.DisplayName}\" for {who} still has {loan.Remaining.ToMoney()} left to pay. Removing it deletes the record permanently."
                : $"\"{loan.DisplayName}\" for {who} (fully paid) will be permanently removed.")
                + depositsLine;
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
                _deposits.DeleteLoanWithDeposits(removed);   // the loan + its deposits, together
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            // Its collateral (and photos) go too. The loan is already gone, so a
            // failure here only leaves an orphaned record - not worth blocking on.
            try { CollateralManager.Instance.DeleteForLoan(removed); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[LoansView] Couldn't remove collateral: {ex.Message}"); }

            CloseOverlay();
            RefreshAll();
        }

        // ================================================================ find

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbStatusFilter.SelectedIndex = 0;
            CmbPriorityFilter.SelectedIndex = 0;
            TxtSearch.Focus();
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
        {
            var rows = DataGridLoans.Items.OfType<Loan>().ToList();
            var document = new ExportDocument
            {
                Title = "Loans",
                Subtitle = ExportHelper.ShownText(rows.Count, _loans.Loans.Count, "loan")
            };

            var table = document.AddSection();
            table.AddColumn("ID", ExportKind.Text, 0.6)
                 .AddColumn("Loan", ExportKind.Text, 1.6)
                 .AddColumn("Borrower", ExportKind.Text, 1.4)
                 .AddColumn("Priority", ExportKind.Text, 0.7)
                 .AddColumn("Borrowed", ExportKind.Money, 1.1)
                 .AddColumn("Interest", ExportKind.Percent, 0.7)
                 .AddColumn("Total", ExportKind.Money, 1.1)
                 .AddColumn("Paid", ExportKind.Money, 1.1)
                 .AddColumn("Left", ExportKind.Money, 1.1)
                 .AddColumn("Status", ExportKind.Text, 0.7)
                 .AddColumn("Start", ExportKind.Date, 0.9)
                 .AddColumn("Next due", ExportKind.Date, 0.9);
            foreach (var l in rows)
                table.AddRow(l.DisplayId, l.DisplayName, l.Borrower?.Name ?? string.Empty, l.Priority.ToString(),
                    l.Principal, l.InterestRate, l.TotalOwed, l.AmountPaid, l.Remaining, l.Status.ToString(), l.StartDate,
                    l.Remaining > 0m ? l.NextDueDate : null);
            table.Totals = new object[]
            {
                null, "Total", null, null, rows.Sum(l => l.Principal), null,
                rows.Sum(l => l.TotalOwed), rows.Sum(l => l.AmountPaid), rows.Sum(l => l.Remaining), null, null, null
            };
            return document;
        }
    }
}
