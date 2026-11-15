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
        private static string T(string key) => Loc.Get("Str_Deposit_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Deposit_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private readonly DepositManager _deposits = DepositManager.Instance;
        private readonly LoanManager _loans = LoanManager.Instance;

        private readonly ListCollectionView _view;        // the grid: filtered, newest first
        private readonly ListCollectionView _loanPicker;  // the dialog's loan list: only loans with money left

        private Deposit _editing;        // null while the dialog is in "New Deposit" mode
        private Deposit _pendingDelete;  // deposit waiting on the delete confirmation

        public DepositsView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridDeposits, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditDeposit),
                GridMenu.FromButton(T("Receipt"), "FileDocumentOutline", BtnReceipt),
                GridMenu.Divider(),
                GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteDeposit, "Del")
            });

            _view = new ListCollectionView(_deposits.Deposits) { Filter = item => DepositManager.Matches(item as Deposit, CurrentFilter()) };
            _view.SortDescriptions.Add(new SortDescription(nameof(Deposit.Date), ListSortDirection.Descending));
            _view.SortDescriptions.Add(new SortDescription(nameof(Deposit.Id), ListSortDirection.Descending));
            DataGridDeposits.ItemsSource = _view;

            _loanPicker = new ListCollectionView(_loans.Loans) { Filter = IsPickableLoan };
            _loanPicker.SortDescriptions.Add(new SortDescription("Borrower.Name", ListSortDirection.Ascending));
            _loanPicker.SortDescriptions.Add(new SortDescription(nameof(Loan.Id), ListSortDirection.Ascending));
            CmbDepositLoan.ItemsSource = _loanPicker;

            Loaded += DepositsView_Loaded;
            Unloaded += DepositsView_Unloaded;

            _viewConstructed = true;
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
                    T("LoadFailed", _deposits.FilePath, ex.Message),
                    T("Title"),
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

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private DepositFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return DepositFilter.None;

            var tag = (CmbPeriodFilter.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
            Enum.TryParse(tag, out DepositPeriod period);
            return new DepositFilter(TxtSearch.Text, period);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed) return;
            RefreshAll();
        }

        /// <summary>Sets a number's text and gives it a small pop when the value really changed.</summary>
        private void SetText(TextBlock label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            if (IsLoaded && label.IsLoaded)
                UiMotion.Pop(label);
        }

        /// <summary>Re-applies the filter and recomputes the counts, summary and empty state.</summary>
        private void RefreshAll()
        {
            var selected = DataGridDeposits.SelectedItem;

            _view.Refresh();

            if (selected != null && _view.Contains(selected))
                DataGridDeposits.SelectedItem = selected;

            var visible = _view.Cast<Deposit>().ToList();
            var summary = _deposits.Summarize(visible);

            SetText(TxtDepositCount, summary.Shown == summary.Total ? summary.Total.ToString() : T("CountOf", summary.Shown, summary.Total));
            TxtSummaryScope.Text = summary.Shown == summary.Total ? T("SummaryAll") : T("SummaryFiltered", summary.Shown, summary.Total);
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumTotal, summary.Sum.ToMoney());
            SetText(TxtListTotal, summary.Sum.ToMoney());
            SetText(TxtSumAverage, summary.Average.ToMoney());
            SetText(TxtSumOwed, summary.StillOwed.ToMoney());

            if (summary.Total == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoneTitle");
                TxtEmptyHint.Text = _loans.Loans.Any(l => l.Remaining > 0m) ? T("EmptyNoneHint") : T("EmptyNoneNoLoans");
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

            ShowHistory(deposit?.Loan);

            if (!hasSelection)
            {
                TxtHeaderHint.Text = T("HeaderHintDefault");
            }
            else
            {
                var loan = deposit.Loan;
                TxtHeaderHint.Text = loan == null
                    ? T("HeaderHintPlain", deposit.DisplayId, deposit.Amount.ToMoney(), deposit.Date.ToDateText())
                    : T("HeaderHintLoan", deposit.DisplayId, deposit.Amount.ToMoney(), loan.Borrower?.Name, loan.DisplayName)
                      + (loan.Remaining > 0m ? T("HeaderHintLeft", loan.Remaining.ToMoney()) : T("HeaderHintPaid"));
            }
        }

        /// <summary>Fills the payment-history card for a loan (every payment, the last one, the totals); hides it without a loan.</summary>
        private void ShowHistory(Loan loan)
        {
            var history = _deposits.HistoryFor(loan);
            if (history == null)
            {
                HistoryCard.Visibility = Visibility.Collapsed;
                GridHistory.ItemsSource = null;
                return;
            }

            bool wasHidden = HistoryCard.Visibility != Visibility.Visible;
            HistoryCard.Visibility = Visibility.Visible;

            TxtHistoryLoan.Text = $"{loan.DisplayId} · {loan.DisplayName} · {loan.Borrower?.Name}";
            SetText(TxtHistoryCount, history.Rows.Count.ToString());
            SetText(TxtHistoryTotal, history.TotalPaid.ToMoney());
            SetText(TxtHistoryLeft, history.Left.ToMoney());

            if (history.Last == null)
            {
                SetText(TxtHistoryLastAmount, "-");
                TxtHistoryLastDate.Text = string.Empty;
            }
            else
            {
                SetText(TxtHistoryLastAmount, history.Last.Amount.ToMoney());
                int days = (int)(DateTime.Today - history.Last.Date.Date).TotalDays;
                string ago = days <= 0 ? T("HistToday") : days == 1 ? T("HistYesterday") : T("HistDaysAgo", days);
                TxtHistoryLastDate.Text = $"{history.Last.Date.ToDateText()} · {ago}"
                    + (history.PaidBeforeTracking > 0m ? "  ·  " + T("HistBefore", history.PaidBeforeTracking.ToMoney()) : string.Empty);
            }

            GridHistory.ItemsSource = history.Rows;
            if (wasHidden && IsLoaded) UiMotion.FadeIn(HistoryCard, risePx: 6);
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

        private bool IsOverlayOpen => DepositEditorCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            DepositEditorCard.Visibility = card == DepositEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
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

        /// <summary>Message line under a form; the colour is a theme token so it follows Light/Dark.</summary>
        private static void SetMessage(TextBlock target, string message, string brushKey = null)
        {
            target.Text = message;
            target.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "SidebarTextMuted");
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

            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorNewTitle");
            TxtEditorSubtitle.Text = isEdit
                ? T("EditorEditSubtitle", deposit.DisplayId, deposit.Date.ToDateText())
                : T("EditorNewSubtitle");
            BtnConfirmDeposit.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Deposit");

            CmbDepositLoan.SelectedItem = deposit?.Loan;
            if (!isEdit && _loanPicker.Count == 1)
                CmbDepositLoan.SelectedIndex = 0;   // only one choice - save a click

            TxtDepositAmount.Text = isEdit ? FormatInput(deposit.Amount) : string.Empty;
            DpDepositDate.SelectedDate = deposit?.Date ?? DateTime.Today;
            TxtDepositNote.Text = deposit?.Note ?? string.Empty;

            // New payments start as physical; a transfer suggests the account used last time.
            var lastAccount = _deposits.Deposits.Where(d => d.AccountId.HasValue).OrderByDescending(d => d.Id).FirstOrDefault()?.AccountId;
            Finance.Refresh();
            AccountPicker.Fill(CmbDepositAccount, isEdit ? deposit.AccountId : lastAccount, T("PickAccount"));
            (isEdit && deposit.IsTransfer ? RbPayTransfer : RbPayPhysical).IsChecked = true;
            PanelDepositAccount.Visibility = RbPayTransfer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            ValidateEditor();
            ShowOverlay(DepositEditorCard);

            FocusLater(CmbDepositLoan.SelectedItem == null ? (IInputElement)CmbDepositLoan : TxtDepositAmount);
        }

        private void PayMethod_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            PanelDepositAccount.Visibility = RbPayTransfer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ValidateEditor();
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
                ? T("UnknownBorrower")
                : $"{loan.Borrower.Name}  ·  {loan.Borrower.DisplayId}";

            // While editing, this deposit's own amount isn't "paid" yet from the form's point of view.
            decimal ownAmount = _editing != null && _editing.LoanId == loan.Id ? _editing.Amount : 0m;
            TxtLoanTotal.Text = loan.TotalOwed.ToMoney();   // includes late fees charged
            TxtLoanTotal.ToolTip = loan.LateFees > 0m
                ? T("LoanTotalTip", loan.TotalDue.ToMoney(), loan.LateFees.ToMoney())
                : null;
            TxtLoanPerson.ToolTip = loan.NextInstallment != null && loan.Remaining > 0m
                ? T("LoanNextTip", loan.NextAmountDue.ToMoney(), loan.DueText.ToLowerInvariant())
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
                SetMessage(TxtDepositValidation, T("ValNoLoans"), "SidebarErrorFg");
                return null;
            }

            // Untouched form - a neutral prompt, not red errors.
            if (loan == null && string.IsNullOrWhiteSpace(TxtDepositAmount.Text))
            {
                SetMessage(TxtDepositValidation, T("ValidationPrompt"));
                return null;
            }
            if (loan == null)
            {
                SetMessage(TxtDepositValidation, T("ValPickLoan"));
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtDepositAmount.Text))
            {
                SetMessage(TxtDepositValidation, T("ValEnterAmount"));
                return null;
            }
            if (!TryParseAmount(TxtDepositAmount.Text, out var amount))
            {
                SetMessage(TxtDepositValidation, T("ValAmountInvalid"), "SidebarErrorFg");
                return null;
            }
            if (DpDepositDate.SelectedDate == null)
            {
                SetMessage(TxtDepositValidation, T("ValDateMissing", DateTime.Today.ToString("d")), "SidebarErrorFg");
                return null;
            }

            var details = new Deposit
            {
                LoanId = loan.Id,
                Amount = amount,
                Date = DpDepositDate.SelectedDate.Value,
                Note = TxtDepositNote.Text,
                AccountId = RbPayTransfer.IsChecked == true ? AccountPicker.SelectedId(CmbDepositAccount) : null
            };

            if (RbPayTransfer.IsChecked == true && !details.AccountId.HasValue)
            {
                SetMessage(TxtDepositValidation, T("ValPickAccount"));
                return null;
            }

            var issue = _deposits.Check(details, _editing);
            if (issue.Error != DepositError.None)
            {
                SetMessage(TxtDepositValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            var leftAfter = _deposits.AvailableFor(loan, _editing) - amount;
            if (leftAfter <= 0m)
                SetMessage(TxtDepositValidation, T("ValPaysOff"), "SidebarSuccessFg");
            else
                SetMessage(TxtDepositValidation, T("ValLeftAfter", leftAfter.ToMoney(), loan.DisplayName));

            BtnConfirmDeposit.IsEnabled = true;
            return details;
        }

        /// <summary>The translated text for a problem found by <see cref="DepositManager.Check"/>.</summary>
        private static string IssueText(DepositIssue issue)
        {
            switch (issue.Error)
            {
                case DepositError.AmountTooHigh: return T("Err_AmountTooHigh", ((decimal)issue.Arg).ToMoney());
                case DepositError.DateBeforeLoan: return T("Err_DateBeforeLoan", ((DateTime)issue.Arg).ToDateText());
                case DepositError.AlreadyPaid:
                case DepositError.NoteTooLong: return T("Err_" + issue.Error, issue.Arg);
                default: return T("Err_" + issue.Error);
            }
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
                SetMessage(TxtDepositValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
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
                ? T("DeletePlain", deposit.DisplayId, deposit.Amount.ToMoney(), deposit.Date.ToDateText())
                : T("DeleteLoan", deposit.DisplayId, deposit.Amount.ToMoney(), loan.Borrower?.Name ?? T("UnknownShort"),
                    loan.DisplayName, deposit.Date.ToDateText(), (loan.Remaining + deposit.Amount).ToMoney());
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

            var removed = _pendingDelete;
            try
            {
                _deposits.Delete(removed);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", $"{removed.DisplayId} ({removed.Amount.ToMoney()})"), () =>
            {
                _deposits.Add(removed.Clone());   // adds the amount back onto the loan
                RefreshAll();
            });
        }

        // ================================================================ sidebar

        private void BtnToggleFind_Click(object sender, RoutedEventArgs e)
            => UiMotion.FadeVisibility(FindSidebar, FindSidebar.Visibility != Visibility.Visible);

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbPeriodFilter.SelectedIndex = 0;
            TxtSearch.Focus();
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
            => _deposits.BuildExport(DataGridDeposits.Items.OfType<Deposit>().ToList(), key => Loc.Get(key));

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
                MessageBox.Show(Window.GetWindow(this), T("ReceiptFailed", ex.Message), T("Receipt"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
