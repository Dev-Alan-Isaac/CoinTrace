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

        private static string T(string key) => Loc.Get("Str_Loan_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Loan_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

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

        private static readonly FrequencyChoice[] Frequencies = Enum.GetValues(typeof(PaymentFrequency))
            .Cast<PaymentFrequency>()
            .Select(f => new FrequencyChoice(f, T("Freq_" + f)))
            .ToArray();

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
            _view = new ListCollectionView(_loans.Loans) { Filter = item => LoanManager.Matches(item as Loan, CurrentFilter()) };
            DataGridLoans.ItemsSource = _view;
            GridMenu.Attach(DataGridLoans, BuildRowMenu);

            CmbLoanBorrower.ItemsSource = _borrowers.Borrowers;
            CmbLoanPriority.ItemsSource = Enum.GetValues(typeof(LoanPriority));
            CmbLoanPriority.ItemTemplate = BuildTextTemplate("Str_Loan_Priority_");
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

            _viewConstructed = true;

            // Reopen on the tab the page was left on (Active unless the user chose Completed).
            if (AppSettingsStore.LoansTab == "Completed") TabCompleted.IsChecked = true;
        }

        /// <summary>Dropdown items showing the translated name of an enum value.</summary>
        private static DataTemplate BuildTextTemplate(string prefix)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new EnumTextConverter(), ConverterParameter = prefix });
            return new DataTemplate { VisualTree = text };
        }

        private void Loans_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        // ================================================================ load

        private void LoansView_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _deposits.EnsureLoaded();   // loads borrowers + loans + deposits; no-op after the first time
            }
            catch (Exception ex)
            {
                AppDialog.Show(
                    T("LoadFailed", ex.Message),
                    T("Title"),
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

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private LoanFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return LoanFilter.None;

            static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

            var statusTag = TagOf(CmbStatusFilter);
            LoanStatus? status = Enum.TryParse(statusTag, out LoanStatus parsedStatus) ? parsedStatus : null;
            LoanPriority? priority = Enum.TryParse(TagOf(CmbPriorityFilter), out LoanPriority parsedPriority) ? parsedPriority : null;

            return new LoanFilter(TxtSearch.Text, status, statusTag == "NotFullyPaid", priority, CurrentSection());
        }

        /// <summary>The Active / Completed tab (Active until the view is built).</summary>
        private LoanSection CurrentSection()
            => !_viewConstructed ? LoanSection.Active : TabCompleted.IsChecked == true ? LoanSection.Completed : LoanSection.Active;

        private void SectionTab_Checked(object sender, RoutedEventArgs e)
        {
            if (!_viewConstructed) return;

            bool done = CurrentSection() == LoanSection.Completed;
            AppSettingsStore.LoansTab = done ? "Completed" : "Active";

            // Completed: show when it finished and whether it was on time instead of the balance columns, newest first.
            ColFinished.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
            ColLeft.Visibility = ColStatus.Visibility = ColEnd.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
            PanelDoneStats.Visibility = done ? Visibility.Visible : Visibility.Collapsed;

            using (_view.DeferRefresh())
            {
                _view.SortDescriptions.Clear();
                if (done)
                    _view.SortDescriptions.Add(new SortDescription(nameof(Loan.CompletedOn), ListSortDirection.Descending));
            }
            RefreshAll();
            if (IsLoaded) UiMotion.FadeIn(DataGridLoans, risePx: 6);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed) return;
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
            var summary = _loans.Summarize(visible);
            int total = summary.Total;

            // The tabs say how many loans each holds (all loans, whatever else is filtered).
            int doneCount = _loans.Loans.Count(l => l.IsCompleted);
            int activeCount = total - doneCount;
            TabActive.Content = T("TabActive", activeCount);
            TabCompleted.Content = T("TabDone", doneCount);

            bool done = CurrentSection() == LoanSection.Completed;
            int sectionTotal = done ? doneCount : activeCount;
            bool otherFilters = CurrentFilter().IsActive;

            SetText(TxtLoanCount, summary.Shown == sectionTotal ? sectionTotal.ToString() : T("CountOf", summary.Shown, sectionTotal));

            TxtSummaryScope.Text = summary.Shown != sectionTotal ? T("SummaryFiltered", summary.Shown, sectionTotal)
                : done ? T("SummaryDone") : T("SummaryActive");
            SetText(TxtSumOnTime, summary.FinishedOnTime.ToString());
            SetText(TxtSumFinishedLate, summary.FinishedLate.ToString());
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumLent, summary.Lent.ToMoney());
            SetText(TxtSumExpected, summary.Expected.ToMoney());
            SetText(TxtSumCollected, summary.Collected.ToMoney());
            SetText(TxtSumOutstanding, summary.Outstanding.ToMoney());
            SetText(TxtListTotal, summary.Outstanding.ToMoney());
            SetText(TxtSumOverdue, summary.Overdue.ToString());

            if (total == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoneTitle");
                TxtEmptyHint.Text = _borrowers.Borrowers.Count == 0 ? T("EmptyNoneNoBorrowers") : T("EmptyNoneHint");
            }
            else if (visible.Count == 0 && !otherFilters)
            {
                // Nothing filtered out by Find: this tab is simply empty.
                TxtEmptyTitle.Text = T(done ? "EmptyDoneTitle" : "EmptyActiveTitle");
                TxtEmptyHint.Text = T(done ? "EmptyDoneHint" : "EmptyActiveHint");
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoMatchTitle");
                TxtEmptyHint.Text = T("EmptyNoMatchHint");
            }
            UiMotion.FadeVisibility(EmptyState, visible.Count == 0);

            UpdateSelectionState();
        }

        /// <summary>Sets a number/label's text and gives it a small pop when the value really changed.</summary>
        private void SetText(TextBlock label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            if (IsLoaded && label.IsLoaded)
                UiMotion.Pop(label);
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
                TxtHeaderHint.Text = T("HeaderHintDefault");
            else if (loan.Status == LoanStatus.Paid)
                TxtHeaderHint.Text = T("HeaderHintPaid", loan.DisplayName, loan.Borrower?.Name)
                    + (string.IsNullOrEmpty(loan.CompletionText) ? string.Empty : " " + loan.CompletionText + ".");
            else
                TxtHeaderHint.Text = T("HeaderHintLeft", loan.DisplayName, loan.Borrower?.Name, loan.Remaining.ToMoney(), loan.TotalOwed.ToMoney())
                    + (loan.NextDueDate.HasValue
                        ? T("HeaderHintNext", loan.NextAmountDue.ToMoney(), loan.DueText.ToLowerInvariant(), loan.NextDueDate.ToDateText())
                        : ".")
                    + (loan.LateFees > 0m ? T("HeaderHintLateFees", loan.LateFees.ToMoney()) : string.Empty);
        }

        private void SelectAndReveal(Loan loan)
        {
            // On the other tab (e.g. a loan just paid off, or a new loan while Completed is open): switch to the tab it is on.
            if (loan.IsCompleted != (CurrentSection() == LoanSection.Completed))
            {
                (loan.IsCompleted ? TabCompleted : TabActive).IsChecked = true;
            }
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

        private IEnumerable<Control> BuildRowMenu(object row)
        {
            var loan = (Loan)row;

            yield return GridMenu.Item(T("MenuPay"), "CashPlus", () => OpenPayment(loan), "P", loan.Remaining > 0m);
            yield return GridMenu.Item(T("MenuDetails"), "TextBoxSearchOutline", () => OpenDetails(loan));

            // One-click reminder: only when something is due on this loan. The app never sends it; it opens the draft.
            string reminder = ReminderSender.MessageFor(loan);
            string contact = loan.Borrower?.Contact;
            yield return GridMenu.Item(T("MenuCopyReminder"), "ContentCopy", () => CopyReminder(reminder), enabled: reminder != null);
            if (reminder != null && ReminderSender.PhoneDigits(contact) != null)
                yield return GridMenu.Item(T("MenuWhatsApp"), "Send", () => OpenLink(ReminderSender.WhatsAppUrl(contact, reminder)));
            if (reminder != null && ReminderSender.EmailAddress(contact) != null)
                yield return GridMenu.Item(T("MenuEmail"), "EmailOutline", () => OpenLink(ReminderSender.MailtoUrl(contact, T("ReminderSubject", loan.DisplayName), reminder)));
            yield return GridMenu.Divider();
            yield return GridMenu.Item(T("MenuEdit"), "PencilOutline", () => OpenEditor(loan));
            yield return GridMenu.Item(Loc.Get("Str_Common_Duplicate"), "ContentCopy", () => OpenEditor(null, loan));
            yield return GridMenu.Item(T("MenuRemove"), "DeleteOutline", () => OpenDeleteConfirm(loan), "Del");
        }

        private void CopyReminder(string text)
        {
            try
            {
                Clipboard.SetText(text);
                TxtHeaderHint.Text = T("ReminderCopied");
            }
            catch (Exception)
            {
                TxtHeaderHint.Text = Loc.Get("Str_Reminder_ClipboardBusy");
            }
        }

        private void OpenLink(string url)
        {
            try { ReminderSender.Open(url); }
            catch (Exception ex) { TxtHeaderHint.Text = T("ReminderOpenFailed", ex.Message); }
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => LoanEditorCard.Visibility == Visibility.Visible
            || PaymentCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible
            || LoanDetails.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            LoanEditorCard.Visibility = card == LoanEditorCard ? Visibility.Visible : Visibility.Collapsed;
            PaymentCard.Visibility = card == PaymentCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            LoanDetails.Visibility = card == LoanDetails ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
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

            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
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

            TxtPaySubtitle.Text = T("PaySubtitle", loan.DisplayName);
            TxtPayPerson.Text = loan.Borrower == null
                ? T("UnknownBorrower")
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
                ShowPayMessage(T("PayEnter"));
                return null;
            }
            if (!TryParseAmount(TxtPayAmount.Text, false, out var amount))
            {
                ShowPayMessage(T("PayInvalid"), "SidebarErrorFg");
                return null;
            }
            if (DpPayDate.SelectedDate == null)
            {
                ShowPayMessage(T("PayDateMissing", DateTime.Today.ToString("d")), "SidebarErrorFg");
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
                ShowPayMessage(error, "SidebarErrorFg");
                return null;
            }

            var leftAfter = _deposits.AvailableFor(loan) - amount;
            if (leftAfter <= 0m)
                ShowPayMessage(T("PayPaysOff"), "SidebarSuccessFg");
            else
                ShowPayMessage(T("PayLeftAfter", leftAfter.ToMoney(), loan.DisplayName));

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
                ShowPayMessage(T("CouldntSave", ex.Message), "SidebarErrorFg");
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

        /// <summary>Message line under a form; the colour is a theme token so it follows Light/Dark.</summary>
        private static void SetMessage(TextBlock target, string message, string brushKey = null)
        {
            target.Text = message;
            target.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "SidebarTextMuted");
        }

        // ================================================================ new / edit loan

        /// <param name="template">Duplicate: a new loan that starts with this one's borrower, amount, rate, plan, late fee and notes (nothing paid, dates from today).</param>
        private void OpenEditor(Loan loan, Loan template = null)
        {
            _editing = loan;
            bool isEdit = loan != null;

            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorNewTitle");
            TxtEditorSubtitle.Text = isEdit
                ? T("EditorEditSubtitle", loan.DisplayId, loan.StartDate.ToDateText())
                : T("EditorNewSubtitle");
            BtnConfirmLoan.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Create");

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
            LblLoanPaid.Text = isEdit ? T("FieldPaidSoFar") : T("FieldPaidBefore");
            int depositCount = isEdit ? _deposits.CountForLoan(loan) : 0;
            TxtLoanPaidHint.Text = !isEdit
                ? T("PaidHintNewLong")
                : depositCount == 0
                    ? T("PaidHintNone")
                    : T("PaidHintFrom", depositCount);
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

            if (!isEdit && template != null) ApplyLoanTemplate(template);

            ValidateEditor();
            ShowOverlay(LoanEditorCard);

            FocusLater(isEdit ? (IInputElement)TxtLoanName
                : CmbLoanBorrower.SelectedItem == null ? CmbLoanBorrower
                : (IInputElement)TxtLoanName);
        }

        /// <summary>Fills the (new loan) editor from another loan. Money paid and dates are not copied: it starts today, same term.</summary>
        private void ApplyLoanTemplate(Loan t)
        {
            TxtLoanName.Text = t.Name;
            CmbLoanPriority.SelectedItem = t.Priority;
            CmbLoanBorrower.SelectedItem = t.Borrower;
            TxtLoanPrincipal.Text = FormatInput(t.Principal);
            TxtLoanRate.Text = FormatInput(t.InterestRate);
            TxtLoanNotes.Text = t.Notes;

            _settingDates = true;
            if (t.EndDate.HasValue)
            {
                // Same length of loan, counted from today.
                DpEndDate.SelectedDate = DateTime.Today.AddDays(Math.Max(0, (t.EndDate.Value - t.StartDate).TotalDays));
                _endIsSuggested = false;
            }
            bool plan = t.HasInstallments;
            RbPlanInstallments.IsChecked = plan;
            RbPlanSingle.IsChecked = !plan;
            TxtInstallmentCount.Text = plan ? t.InstallmentCount.ToString(CultureInfo.CurrentCulture) : "6";
            CmbFrequency.SelectedItem = Frequencies.First(f => f.Value == t.Frequency);
            _firstDueSuggested = true;
            DpFirstDue.SelectedDate = SuggestFirstDue(DateTime.Today, SelectedFrequency);
            TxtLateFee.Text = t.LateFee > 0m ? FormatInput(t.LateFee) : string.Empty;
            TxtGraceDays.Text = t.LateFeeGraceDays.ToString(CultureInfo.CurrentCulture);
            AccountPicker.Fill(CmbLoanAccount, t.AccountId);
            _settingDates = false;
            UpdatePlanPanels();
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
            LblEndDate.Text = installments ? T("FieldEndLast") : T("FieldEndSuggested");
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
                TxtTermHint.Text = end.HasValue ? T("TermFollowsPlan") : string.Empty;
                return;
            }

            if (end == null)
            {
                TxtTermHint.Text = T("TermNoEnd");
                return;
            }

            if (start == null)
            {
                TxtTermHint.Text = string.Empty;
                return;
            }

            string length = DescribeTerm(start.Value, end.Value);
            TxtTermHint.Text = _endIsSuggested ? T("TermSuggested", length) : T("TermCustom", length);
        }

        /// <summary>"1 month", "6 months", "1 year", or "45 days" when it isn't a whole number of months.</summary>
        private static string DescribeTerm(DateTime start, DateTime end)
        {
            for (int months = 1; months <= 120; months++)
            {
                if (start.AddMonths(months).Date == end.Date)
                {
                    if (months % 12 == 0)
                        return months == 12 ? T("Len1Year") : T("LenYears", months / 12);
                    return months == 1 ? T("Len1Month") : T("LenMonths", months);
                }
            }

            int days = (int)(end.Date - start.Date).TotalDays;
            return days == 1 ? T("Len1Day") : T("LenDays", days);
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
                SetMessage(TxtLoanValidation, T("ValRegisterBorrower"), "SidebarErrorFg");
                return null;
            }

            // A fresh, untouched form gets a neutral prompt rather than red errors.
            if (borrower == null && string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text))
            {
                SetMessage(TxtLoanValidation, T("ValidationPrompt"));
                return null;
            }

            if (!principalOk)
            {
                SetMessage(TxtLoanValidation,
                    string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text) ? T("ValEnterPrincipal") : T("ValPrincipalInvalid"),
                    string.IsNullOrWhiteSpace(TxtLoanPrincipal.Text) ? null : "SidebarErrorFg");
                return null;
            }
            if (!rateOk)
            {
                SetMessage(TxtLoanValidation, T("ValRateInvalid"), "SidebarErrorFg");
                return null;
            }
            if (!paidOk)
            {
                SetMessage(TxtLoanValidation, T("ValPaidInvalid"), "SidebarErrorFg");
                return null;
            }
            if (startDate == null)
            {
                SetMessage(TxtLoanValidation, T("ValStartMissing", DateTime.Today.ToString("d")), "SidebarErrorFg");
                return null;
            }

            // Payment plan
            bool installments = PlanIsInstallments;
            int count = 0;
            if (installments)
            {
                if (!int.TryParse((TxtInstallmentCount.Text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out count) || count < 2)
                {
                    SetMessage(TxtLoanValidation, T("ValPaymentsCount"), "SidebarErrorFg");
                    return null;
                }
                if (DpFirstDue.SelectedDate == null)
                {
                    SetMessage(TxtLoanValidation, T("ValFirstDueMissing"), "SidebarErrorFg");
                    return null;
                }
                endDate = LoanSchedule.LastDueDate(count, SelectedFrequency, DpFirstDue.SelectedDate);
                _settingDates = true;
                DpEndDate.SelectedDate = endDate;   // shows where the plan ends
                _settingDates = false;
            }

            if (!TryParseAmount(TxtLateFee.Text, emptyIsZero: true, out var lateFee) || lateFee < 0m)
            {
                SetMessage(TxtLoanValidation, T("ValLateFeeInvalid"), "SidebarErrorFg");
                return null;
            }
            var graceText = (TxtGraceDays.Text ?? string.Empty).Trim();
            int grace = 3;
            if (graceText.Length > 0 && !int.TryParse(graceText, NumberStyles.Integer, CultureInfo.CurrentCulture, out grace))
            {
                SetMessage(TxtLoanValidation, T("ValGraceInvalid"), "SidebarErrorFg");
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

            var issue = _loans.Check(details);
            if (issue.Error != LoanError.None)
            {
                SetMessage(TxtLoanValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            var total = Loan.CalculateTotal(principal, rate) + details.LateFees;
            var left = total - paid;
            SetMessage(TxtLoanValidation, left <= 0m
                ? T("ValPaidInFull", borrower.Name)
                : T("ValWillPay", borrower.Name, total.ToMoney(), left.ToMoney())
                  + (endDate.HasValue ? T(installments ? "ValLastPayment" : "ValDue", endDate.Value.ToDateText()) : "."));

            BtnConfirmLoan.IsEnabled = true;
            return details;
        }

        /// <summary>The translated text for a validation problem found by <see cref="LoanManager.Check"/>.</summary>
        private static string IssueText(LoanIssue issue)
        {
            switch (issue.Error)
            {
                case LoanError.PaidOverTotal: return T("Err_PaidOverTotal", ((decimal)issue.Arg).ToMoney());
                case LoanError.InterestTooHigh: return T("Err_InterestTooHigh", ((decimal)issue.Arg).ToString("0"));
                case LoanError.NameTooLong:
                case LoanError.InstallmentsRange:
                case LoanError.GraceRange: return T("Err_" + issue.Error, issue.Arg);
                default: return T("Err_" + issue.Error);
            }
        }

        /// <summary>The plan line ("6 monthly payments of ₱3,325.00 · Oct 15 to Mar 15") and the late-fee line.</summary>
        private void UpdatePlanPreview(Loan details)
        {
            if (details.HasInstallments && details.FirstDueDate.HasValue)
            {
                var last = LoanSchedule.LastDueDate(details.InstallmentCount, details.Frequency, details.FirstDueDate);
                TxtPlanPreview.Text = T("PlanRange", LoanSchedule.DescribePlan(details), details.FirstDueDate.ToDateText(), last.ToDateText());
            }
            else
            {
                TxtPlanPreview.Text = T("PlanOnePayment", details.TotalDue.ToMoney())
                    + (details.EndDate.HasValue ? T("PlanDue", details.EndDate.ToDateText()) : T("PlanNoDue"));
            }

            TxtLateFeeHint.Text = details.LateFee > 0m
                ? T("LateFeeHint", details.LateFee.ToMoney(), details.LateFeeGraceDays)
                : T("LateFeeNone");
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
                SetMessage(TxtLoanValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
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

            var who = loan.Borrower?.Name ?? T("UnknownBorrower");
            int depositCount = _deposits.CountForLoan(loan);
            string depositsLine = depositCount == 0
                ? string.Empty
                : "\n\n" + T("DeleteDeposits", depositCount);

            int collateralCount = 0;
            try { CollateralManager.Instance.EnsureLoaded(); collateralCount = CollateralManager.Instance.ForLoan(loan).Count(); } catch { }
            if (collateralCount > 0)
                depositsLine += "\n\n" + T("DeleteCollateral", collateralCount);

            TxtDeleteMessage.Text = (loan.Remaining > 0m
                ? T("DeleteOwes", loan.DisplayName, who, loan.Remaining.ToMoney())
                : T("DeletePaid", loan.DisplayName, who))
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
            var removedDeposits = _deposits.Deposits.Where(d => d.LoanId == removed.Id).Select(d => d.Clone()).OrderBy(d => d.Date).ThenBy(d => d.Id).ToList();
            var loanBackup = removed.Clone();
            try
            {
                _deposits.DeleteLoanWithDeposits(removed);   // the loan + its deposits, together
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();

            // Undo for 8 seconds: the loan comes back as a new record with its payments (re-added one by one, so the
            // paid amount and the schedule are rebuilt the normal way) and its collateral. The collateral and its photos
            // are only deleted for good when the undo offer ends, because a deleted photo cannot be brought back.
            int oldId = removed.Id;
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", removed.DisplayName),
                () =>
                {
                    try
                    {
                        decimal fromPayments = removedDeposits.Sum(d => d.Amount);
                        loanBackup.AmountPaid = Math.Max(0m, loanBackup.AmountPaid - fromPayments);   // money paid before payments were tracked stays
                        var restored = _loans.Add(loanBackup);
                        foreach (var payment in removedDeposits)
                        {
                            payment.LoanId = restored.Id;
                            _deposits.Add(payment);
                        }
                        CollateralManager.Instance.MoveToLoan(oldId, restored.Id);
                    }
                    catch (Exception ex)
                    {
                        AppDialog.Show(Window.GetWindow(this), T("CouldntRemove", ex.Message), Loc.Get("Str_Nav_Loans"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    RefreshAll();
                },
                () =>
                {
                    // Not undone: the collateral (and photos) go too. The loan is already gone, so a
                    // failure here only leaves an orphaned record - not worth blocking on.
                    try { CollateralManager.Instance.DeleteForLoan(removed); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[LoansView] Couldn't remove collateral: {ex.Message}"); }
                });
        }

        // ================================================================ find

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbStatusFilter.SelectedIndex = 0;
            CmbPriorityFilter.SelectedIndex = 0;
            TxtSearch.Focus();
        }

        private void BtnToggleFind_Click(object sender, RoutedEventArgs e)
            => UiMotion.FadeVisibility(FindSidebar, FindSidebar.Visibility != Visibility.Visible);

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
            => _loans.BuildExport(DataGridLoans.Items.OfType<Loan>().ToList(), key => Loc.Get(key));
    }

    /// <summary>
    /// Shows an enum value in the current language: looks up
    /// <c>{ConverterParameter}{value}</c> (e.g. Str_Loan_Status_Paid).
    /// </summary>
    public sealed class EnumTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value == null ? string.Empty : Loc.Get((parameter as string ?? string.Empty) + value);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
