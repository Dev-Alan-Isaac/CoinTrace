using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;
using Microsoft.Win32;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for LoanDetailsPanel.xaml
    ///
    /// Shows one loan in full (<see cref="ShowLoan"/>). The host page puts it over
    /// its scrim and listens for <see cref="CloseRequested"/> and
    /// <see cref="EditRequested"/>, and passes key presses to <see cref="HandleKey"/>
    /// so Esc/Enter work for the inner dialogs too.
    /// </summary>
    public partial class LoanDetailsPanel : UserControl
    {
        private readonly DepositManager _deposits = DepositManager.Instance;
        private readonly LoanManager _loans = LoanManager.Instance;
        private readonly CollateralManager _collateral = CollateralManager.Instance;

        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));
        private static readonly Brush OkBrush = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A));

        private Loan _loan;

        // Collateral editor state
        private Collateral _editingCollateral;       // null = adding a new item
        private string _pendingPhoto;                // prepared (resized) copy of a newly chosen photo
        private string _pendingPhotoOriginal;
        private bool _removePhoto;
        private Collateral _pendingRemove;

        public event EventHandler CloseRequested;
        public event EventHandler<LoanEventArgs> EditRequested;
        public event EventHandler<LoanEventArgs> PaymentRequested;

        public Loan Loan => _loan;

        public LoanDetailsPanel()
        {
            InitializeComponent();

            CmbColStatus.ItemsSource = new[]
            {
                new KeyValuePairItem(CollateralStatus.Held, "Held - I still have it"),
                new KeyValuePairItem(CollateralStatus.Returned, "Returned to the borrower"),
                new KeyValuePairItem(CollateralStatus.Kept, "Kept (loan not paid)")
            };

            Reminder.CloseRequested += (s, e) => CloseInner();
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>A ComboBox item for the collateral status.</summary>
        private sealed class KeyValuePairItem
        {
            public KeyValuePairItem(CollateralStatus status, string label) { Status = status; Label = label; }
            public CollateralStatus Status { get; }
            public string Label { get; }
            public override string ToString() => Label;
        }

        // ================================================================ show

        /// <summary>Fills the panel for <paramref name="loan"/>; <paramref name="tab"/>: 0 schedule, 1 payments, 2 collateral.</summary>
        public void ShowLoan(Loan loan, int tab = 0)
        {
            _loan = loan ?? throw new ArgumentNullException(nameof(loan));
            try { _collateral.EnsureLoaded(); }
            catch (Exception ex) { ShowActionMessage($"Couldn't load collateral: {ex.Message}", ok: false); }

            CloseInner();
            ShowActionMessage(null, true);
            Refresh();

            (tab == 1 ? RbTabPayments : tab == 2 ? RbTabCollateral : RbTabSchedule).IsChecked = true;
            UpdateTabs();
        }

        /// <summary>Re-reads everything about the loan (after a payment, an edit, a collateral change...).</summary>
        public void Refresh()
        {
            var loan = _loan;
            if (loan == null) return;
            _deposits.RefreshIfDayChanged();

            var borrower = loan.Borrower;
            TxtLoanTitle.Text = $"{loan.DisplayName}  ·  {loan.DisplayId}";
            TxtLoanSubtitle.Text = (borrower?.Name ?? "(unknown borrower)")
                + (string.IsNullOrWhiteSpace(borrower?.Contact) ? string.Empty : $" · {borrower.Contact.Trim()}")
                + $" · started {loan.StartDate.ToDateText()}"
                + (loan.InterestRate > 0m ? $" · {loan.Principal.ToMoney()} at {loan.InterestRate:0.##}%" : $" · {loan.Principal.ToMoney()}");
            TxtPlan.Text = loan.PlanText
                + (loan.LateFee > 0m ? $"  ·  late fee {loan.LateFee.ToMoney()} after {loan.LateFeeGraceDays} day{(loan.LateFeeGraceDays == 1 ? "" : "s")}" : string.Empty);

            SetStatusBadge(loan.Status);

            // Figures
            TxtOwed.Text = loan.TotalOwed.ToMoney();
            TxtOwedSub.Text = loan.LateFees > 0m ? $"incl. {loan.LateFees.ToMoney()} late fees" : $"{loan.InterestAmount.ToMoney()} interest";
            TxtPaid.Text = loan.AmountPaid.ToMoney();
            TxtPaidSub.Text = $"{loan.PaidPercent:0.#}% · last {loan.LastPaymentDate.ToDateText()}";
            TxtLeft.Text = loan.Remaining.ToMoney();
            TxtLeftSub.Text = loan.LateAmount > 0m ? $"{loan.LateAmount.ToMoney()} overdue" : loan.Remaining > 0m ? "nothing overdue" : "fully paid";
            TxtLeftSub.Foreground = loan.LateAmount > 0m ? ErrorBrush : (Brush)FindResource("SidebarTextMuted");

            var next = loan.NextInstallment;
            if (loan.Remaining <= 0m || next == null)
            {
                TxtNext.Text = "-";
                TxtNextSub.Text = "Nothing left to pay";
            }
            else
            {
                TxtNext.Text = next.Left.ToMoney();
                TxtNextSub.Text = (loan.HasInstallments ? $"#{next.Number} · " : string.Empty)
                    + (next.DueDate.HasValue ? $"{next.DueDate.ToDateText()} · {next.StateLabel.ToLowerInvariant()}" : "no due date");
            }

            var reliability = borrower?.Reliability ?? BorrowerReliability.None;
            TxtReliability.Text = reliability.Label;
            TxtReliability.Foreground = reliability.Rating == ReliabilityRating.OnTime ? OkBrush
                : reliability.Rating == ReliabilityRating.OftenLate ? ErrorBrush
                : reliability.Rating == ReliabilityRating.SometimesLate ? Frozen(Color.FromRgb(0xD9, 0x77, 0x06))
                : (Brush)FindResource("SidebarText");
            TxtReliabilitySub.Text = reliability.DueCount == 0 ? "Nothing due yet" : $"{reliability.OnTimeCount} of {reliability.DueCount} on time";
            TxtReliabilitySub.ToolTip = reliability.Summary;

            BtnReminder.IsEnabled = loan.Remaining > 0m;

            // Schedule
            ListSchedule.ItemsSource = loan.Schedule ?? LoanSchedule.PlanFor(loan, DateTime.Today);
            TxtScheduleNote.Text = loan.HasInstallments
                ? "Payments fill the oldest unpaid instalment first; anything extra goes to the next one."
                  + (loan.LateFee > 0m ? $" A late fee of {loan.LateFee.ToMoney()} is added once to an instalment still unpaid {loan.LateFeeGraceDays} day{(loan.LateFeeGraceDays == 1 ? "" : "s")} after it's due." : string.Empty)
                : "One payment for the whole loan. Edit the loan to split it into instalments.";

            // Payments
            var payments = _deposits.ForLoan(loan).OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).ToList();
            ListPayments.ItemsSource = payments;
            TxtTabPayments.Text = payments.Count == 0 ? "Payments" : $"Payments ({payments.Count})";
            decimal untracked = loan.AmountPaid - payments.Sum(d => d.Amount);
            TxtPaymentsNote.Text = (untracked > 0m ? $"Plus {untracked.ToMoney()} paid before payments were recorded. " : string.Empty)
                + "Use Record payment to add a new one.";

            // Collateral
            var items = _collateral.ForLoan(loan).OrderBy(c => c.Status).ThenBy(c => c.ReceivedDate).ToList();
            ListCollateral.ItemsSource = items;
            TxtTabCollateral.Text = items.Count == 0 ? "Collateral" : $"Collateral ({items.Count})";
            int toReturn = items.Count(c => c.Status == CollateralStatus.Held);
            TxtCollateralNote.Visibility = loan.Status == LoanStatus.Paid && toReturn > 0 ? Visibility.Visible : Visibility.Collapsed;
            TxtCollateralNote.Text = toReturn == 1
                ? "This loan is fully paid - the item below can be returned."
                : $"This loan is fully paid - the {toReturn} items below can be returned.";

            UpdateTabs();
        }

        private void SetStatusBadge(LoanStatus status)
        {
            Color color;
            string text;
            switch (status)
            {
                case LoanStatus.Paid: color = Color.FromRgb(0x16, 0xA3, 0x4A); text = "Paid"; break;
                case LoanStatus.Overdue: color = Color.FromRgb(0xEF, 0x44, 0x44); text = "Overdue"; break;
                case LoanStatus.Partial: color = Color.FromRgb(0x39, 0x87, 0xE5); text = "Partly paid"; break;
                default: color = Color.FromRgb(0x64, 0x74, 0x8B); text = "Unpaid"; break;
            }
            TxtStatus.Text = text;
            TxtStatus.Foreground = Frozen(color);
            StatusBadge.Background = Frozen(Color.FromArgb(0x26, color.R, color.G, color.B));
        }

        private void ShowActionMessage(string text, bool ok)
        {
            TxtActionMessage.Text = text ?? string.Empty;
            TxtActionMessage.Foreground = ok ? OkBrush : ErrorBrush;
        }

        // ================================================================ tabs

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized || PanelSchedule == null) return;
            UpdateTabs();
        }

        private void UpdateTabs()
        {
            if (PanelSchedule == null || _loan == null) return;

            bool schedule = RbTabSchedule.IsChecked == true;
            bool payments = RbTabPayments.IsChecked == true;
            bool collateral = RbTabCollateral.IsChecked == true;

            PanelSchedule.Visibility = schedule ? Visibility.Visible : Visibility.Collapsed;
            PanelPayments.Visibility = payments ? Visibility.Visible : Visibility.Collapsed;
            PanelCollateral.Visibility = collateral ? Visibility.Visible : Visibility.Collapsed;

            string empty = null;
            if (payments && ListPayments.Items.Count == 0)
                empty = _loan.AmountPaid > 0m
                    ? "No payments recorded one by one - the amount paid was entered with the loan."
                    : "No payments yet.\nUse Record payment to add one.";
            if (collateral && ListCollateral.Items.Count == 0)
                empty = "Nothing held as security for this loan.\nClick Add item to record something (with a photo).";

            TxtEmptyTab.Text = empty ?? string.Empty;
            TxtEmptyTab.Visibility = empty == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // ================================================================ actions

        private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

        private void BtnPay_Click(object sender, RoutedEventArgs e)
        {
            if (_loan != null) PaymentRequested?.Invoke(this, new LoanEventArgs(_loan));
        }

        private void BtnEdit_Click(object sender, RoutedEventArgs e)
        {
            if (_loan != null) EditRequested?.Invoke(this, new LoanEventArgs(_loan));
        }

        private void BtnReminder_Click(object sender, RoutedEventArgs e)
        {
            if (_loan == null) return;
            if (!Reminder.ShowFor(_loan))
            {
                ShowActionMessage("This loan is fully paid - nothing to remind about.", ok: true);
                return;
            }
            ShowInner(Reminder);
        }

        private void BtnStatement_Click(object sender, RoutedEventArgs e)
        {
            var borrower = _loan?.Borrower;
            if (borrower == null)
            {
                ShowActionMessage("This loan isn't linked to a borrower.", ok: false);
                return;
            }
            var doc = LoanDocuments.Statement(borrower, _loans.Loans, _deposits.Deposits, _collateral.Items, DateTime.Today);
            ExportHelper.SavePdf((FrameworkElement)sender, doc);
        }

        private void BtnReceipt_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Deposit deposit)) return;
            try
            {
                var doc = LoanDocuments.Receipt(deposit, _deposits.Deposits);
                ExportHelper.SavePdf((FrameworkElement)sender, doc);
            }
            catch (Exception ex)
            {
                ShowActionMessage($"Couldn't make the receipt: {ex.Message}", ok: false);
            }
        }

        // ================================================================ inner dialogs

        private bool IsInnerOpen => InnerScrim.Visibility == Visibility.Visible;

        private void ShowInner(FrameworkElement card)
        {
            Reminder.Visibility = card == Reminder ? Visibility.Visible : Visibility.Collapsed;
            CollateralEditorCard.Visibility = card == CollateralEditorCard ? Visibility.Visible : Visibility.Collapsed;
            RemoveCollateralCard.Visibility = card == RemoveCollateralCard ? Visibility.Visible : Visibility.Collapsed;
            InnerScrim.Visibility = Visibility.Visible;
        }

        private void CloseInner()
        {
            InnerScrim.Visibility = Visibility.Collapsed;
            Reminder.Visibility = Visibility.Collapsed;
            CollateralEditorCard.Visibility = Visibility.Collapsed;
            RemoveCollateralCard.Visibility = Visibility.Collapsed;
            _editingCollateral = null;
            _pendingRemove = null;
            DiscardPendingPhoto();
        }

        private void InnerScrim_MouseDown(object sender, MouseButtonEventArgs e)
        {
            CloseInner();
            e.Handled = true;   // don't let the click reach the page's scrim (that would close everything)
        }

        private void BtnCloseInner_Click(object sender, RoutedEventArgs e) => CloseInner();

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        /// <summary>
        /// Keys from the host page. Esc closes the inner dialog first, then the panel.
        /// Enter saves the collateral editor (except in Notes, dropdowns, date boxes or on a button).
        /// Returns true when the key was used.
        /// </summary>
        public bool HandleKey(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (IsInnerOpen) CloseInner();
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }

            if (e.Key == Key.Enter
                && CollateralEditorCard.Visibility == Visibility.Visible
                && BtnSaveCollateral.IsEnabled
                && !(Keyboard.FocusedElement is Button)
                && !TxtColNotes.IsKeyboardFocusWithin
                && !CmbColStatus.IsDropDownOpen
                && !DpColReceived.IsKeyboardFocusWithin
                && !DpColReturned.IsKeyboardFocusWithin)
            {
                SaveCollateral();
                return true;
            }
            return false;
        }

        // ================================================================ collateral

        private void BtnAddCollateral_Click(object sender, RoutedEventArgs e) => OpenCollateralEditor(null);

        private void BtnEditCollateral_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Collateral item) OpenCollateralEditor(item);
        }

        private void BtnOpenPhoto_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Collateral item)) return;
            if (!string.IsNullOrEmpty(item.PhotoPath))
                ExportHelper.OpenWithShell(item.PhotoPath, Window.GetWindow(this));
            else
                OpenCollateralEditor(item);   // no photo yet - go add one
        }

        private void BtnCollateralReturned_Click(object sender, RoutedEventArgs e)
            => SetCollateralStatus(sender, CollateralStatus.Returned);

        private void BtnCollateralKept_Click(object sender, RoutedEventArgs e)
            => SetCollateralStatus(sender, CollateralStatus.Kept);

        private void SetCollateralStatus(object sender, CollateralStatus status)
        {
            if (!((sender as FrameworkElement)?.DataContext is Collateral item)) return;
            try
            {
                _collateral.SetStatus(item, status);
                ShowActionMessage(status == CollateralStatus.Returned ? $"Marked \"{item.Description}\" as returned." : $"Marked \"{item.Description}\" as kept.", ok: true);
            }
            catch (Exception ex)
            {
                ShowActionMessage($"Couldn't save: {ex.Message}", ok: false);
            }
            Refresh();
        }

        private void BtnRemoveCollateral_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Collateral item)) return;
            _pendingRemove = item;
            TxtRemoveCollateral.Text = $"\"{item.Description}\" will be removed from this loan"
                + (item.HasPhoto ? ", together with its photo." : ".");
            TxtRemoveCollateralError.Visibility = Visibility.Collapsed;
            ShowInner(RemoveCollateralCard);
            FocusLater(BtnCancelRemoveCollateral);
        }

        private void BtnConfirmRemoveCollateral_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingRemove == null) { CloseInner(); return; }
            try
            {
                _collateral.Delete(_pendingRemove);
            }
            catch (Exception ex)
            {
                TxtRemoveCollateralError.Text = $"Couldn't remove: {ex.Message}";
                TxtRemoveCollateralError.Visibility = Visibility.Visible;
                return;
            }
            CloseInner();
            Refresh();
        }

        private void OpenCollateralEditor(Collateral item)
        {
            if (_loan == null) return;
            DiscardPendingPhoto();
            _editingCollateral = item;
            _removePhoto = false;

            TxtCollateralTitle.Text = item == null ? "Add collateral" : "Edit collateral";
            TxtCollateralSubtitle.Text = $"Security for {_loan.DisplayName} · {_loan.Borrower?.Name}";
            BtnSaveCollateral.Content = item == null ? "Add" : "Save";

            TxtColDescription.Text = item?.Description ?? string.Empty;
            TxtColValue.Text = item == null || item.EstimatedValue == 0m ? string.Empty : item.EstimatedValue.ToString("0.##", CultureInfo.CurrentCulture);
            DpColReceived.SelectedDate = item?.ReceivedDate ?? (_loan.StartDate > DateTime.Today ? DateTime.Today : _loan.StartDate);
            var status = item?.Status ?? CollateralStatus.Held;
            CmbColStatus.SelectedItem = ((KeyValuePairItem[])CmbColStatus.ItemsSource).First(i => i.Status == status);
            DpColReturned.SelectedDate = item?.ReturnedDate ?? DateTime.Today;
            TxtColNotes.Text = item?.Notes ?? string.Empty;
            ShowPhotoPreview(item?.PhotoPath);

            ValidateCollateral();
            ShowInner(CollateralEditorCard);
            FocusLater(TxtColDescription);
        }

        private void ShowPhotoPreview(string path)
        {
            ImgColPhoto.Source = PhotoHelper.Load(path, 240);
            BtnRemovePhoto.Visibility = ImgColPhoto.Source != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnChoosePhoto_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a photo of the item",
                Filter = PhotoHelper.OpenFilter,
                CheckFileExists = true,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            DiscardPendingPhoto();
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                _pendingPhotoOriginal = dialog.FileName;
                _pendingPhoto = PhotoHelper.PrepareForImport(dialog.FileName);   // shrinks big phone photos
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            _removePhoto = false;
            ShowPhotoPreview(_pendingPhoto);
            if (ImgColPhoto.Source == null)
            {
                DiscardPendingPhoto();
                TxtColValidation.Text = "That file couldn't be opened as a picture.";
                TxtColValidation.Foreground = ErrorBrush;
            }
        }

        private void BtnRemovePhoto_Click(object sender, RoutedEventArgs e)
        {
            DiscardPendingPhoto();
            _removePhoto = true;
            ShowPhotoPreview(null);
        }

        private void DiscardPendingPhoto()
        {
            PhotoHelper.CleanUp(_pendingPhoto, _pendingPhotoOriginal);
            _pendingPhoto = null;
            _pendingPhotoOriginal = null;
        }

        private void CollateralEditor_Changed(object sender, EventArgs e)
        {
            if (!IsLoaded || CollateralEditorCard.Visibility != Visibility.Visible) return;
            ValidateCollateral();
        }

        private Collateral ValidateCollateral()
        {
            BtnSaveCollateral.IsEnabled = false;

            var status = (CmbColStatus.SelectedItem as KeyValuePairItem)?.Status ?? CollateralStatus.Held;
            PanelColReturned.Visibility = status == CollateralStatus.Held ? Visibility.Hidden : Visibility.Visible;
            LblColReturned.Text = status == CollateralStatus.Kept ? "Kept since" : "Returned on";

            if (string.IsNullOrWhiteSpace(TxtColDescription.Text))
            {
                SetColMessage("Describe the item, e.g. \"Phone, iPhone 13 blue\".", error: false);
                return null;
            }

            decimal value = 0m;
            var raw = (TxtColValue.Text ?? string.Empty).Trim();
            if (raw.Length > 0
                && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                && !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
            {
                SetColMessage("\"Worth about\" isn't a valid number.", error: true);
                return null;
            }
            if (DpColReceived.SelectedDate == null)
            {
                SetColMessage("Pick the date you received it.", error: true);
                return null;
            }

            var details = new Collateral
            {
                LoanId = _loan.Id,
                Description = TxtColDescription.Text,
                EstimatedValue = value,
                ReceivedDate = DpColReceived.SelectedDate.Value,
                Status = status,
                ReturnedDate = status == CollateralStatus.Held ? (DateTime?)null : DpColReturned.SelectedDate ?? DateTime.Today,
                Notes = TxtColNotes.Text
            };

            var error = _collateral.Validate(details);
            if (error != null)
            {
                SetColMessage(error, error: true);
                return null;
            }

            SetColMessage(string.Empty, error: false);
            BtnSaveCollateral.IsEnabled = true;
            return details;
        }

        private void SetColMessage(string text, bool error)
        {
            TxtColValidation.Text = text;
            if (error) TxtColValidation.Foreground = ErrorBrush;
            else TxtColValidation.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        private void BtnSaveCollateral_Click(object sender, RoutedEventArgs e) => SaveCollateral();

        private void SaveCollateral()
        {
            var details = ValidateCollateral();
            if (details == null) return;

            try
            {
                if (_editingCollateral == null)
                    _collateral.Add(details, _pendingPhoto);
                else
                    _collateral.Update(_editingCollateral, details, _pendingPhoto, _removePhoto);
            }
            catch (Exception ex)
            {
                SetColMessage($"Couldn't save: {ex.Message}", error: true);
                return;
            }

            CloseInner();   // also deletes the temporary resized photo (the manager made its own copy)
            RbTabCollateral.IsChecked = true;
            Refresh();
        }
    }

    /// <summary>Event data carrying a loan (e.g. "edit this loan").</summary>
    public class LoanEventArgs : EventArgs
    {
        public LoanEventArgs(Loan loan) { Loan = loan; }
        public Loan Loan { get; }
    }
}
