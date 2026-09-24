using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Controllers;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for AccountsView.xaml
    ///
    /// Left: every account with its balance. Right: the selected account's history
    /// - income, bills paid, loans given and received, savings, debt payments and
    /// transfers - newest first, with the running balance. Balances are worked out
    /// by FinanceLedger (via Finance.Refresh), never typed in, so they're always
    /// consistent with the rest of the app. Transfers and "add / take out"
    /// corrections are created here.
    /// </summary>
    public partial class AccountsView : UserControl
    {
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));
        private static readonly Brush RedBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));

        private readonly AccountManager _accounts = AccountManager.Instance;
        private Account _editingAccount;
        private AccountTransfer _editingTransfer;
        private object _pendingDelete;   // an Account or an AccountTransfer
        private bool _pendingIsArchive;  // the account has history: "remove" closes it instead

        public AccountsView()
        {
            InitializeComponent();
            CmbAccType.ItemsSource = AccountTypes.All;
            Loaded += (s, e) => Reload();
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        // ================================================================ load

        private void Reload(Account select = null)
        {
            Finance.Refresh();
            if (Finance.LastErrors.Count > 0)
                TxtHeaderHint.Text = "Some data couldn't be loaded: " + string.Join("; ", Finance.LastErrors);

            var previous = select ?? ListAccounts.SelectedItem as Account;
            bool showClosed = ChkShowClosed.IsChecked == true;
            var list = _accounts.Accounts
                .Where(a => showClosed || !a.IsArchived || ReferenceEquals(a, previous))
                .OrderBy(a => a.IsArchived).ThenBy(a => a.Type).ThenBy(a => a.Name).ToList();
            ListAccounts.ItemsSource = list;
            ListAccounts.SelectedItem = list.Contains(previous) ? previous : list.FirstOrDefault();
            TxtNoAccounts.Visibility = _accounts.Accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var open = _accounts.Accounts.Where(a => !a.IsArchived).ToList();
            decimal total = open.Sum(a => a.Balance);
            TxtTotal.Text = total.ToMoney();
            TxtTotal.Foreground = total < 0m ? RedBrush : (Brush)FindResource("SidebarText");
            int closed = _accounts.Accounts.Count - open.Count;
            TxtTotalSub.Text = open.Count == 0 ? "Add an account to start."
                : $"Across {open.Count} account{(open.Count == 1 ? "" : "s")}" + (closed > 0 ? $" ({closed} closed not counted)" : string.Empty);

            ShowSelected();
        }

        private void ChkShowClosed_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) Reload();
        }

        private void ListAccounts_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

        private Account Selected => ListAccounts.SelectedItem as Account;

        private void ShowSelected()
        {
            var account = Selected;
            bool has = account != null;
            BtnEditAccount.IsEnabled = has;
            BtnDeleteAccount.IsEnabled = has;
            BtnTransfer.IsEnabled = _accounts.Active.Count() >= 2;
            BtnAdjust.IsEnabled = _accounts.Active.Any();

            if (!has)
            {
                TxtAccountTitle.Text = "History";
                TxtAccountSub.Text = string.Empty;
                TxtAccountBalance.Text = "-";
                TxtMoveCount.Text = "0";
                DataGridHistory.ItemsSource = null;
                TxtEmptyTitle.Text = _accounts.Accounts.Count == 0 ? "No accounts yet" : "Pick an account";
                TxtEmptyHint.Text = _accounts.Accounts.Count == 0
                    ? "Add your wallet, bank account and e-wallets with what's in them today. After that, pick an account when you record income, bills, loans or savings, and balances update by themselves."
                    : "Choose an account on the left to see its history.";
                EmptyState.Visibility = Visibility.Visible;
                return;
            }

            var history = FinanceLedger.History(account, _accounts.Movements);
            DataGridHistory.ItemsSource = history;
            TxtAccountTitle.Text = account.Name;
            TxtMoveCount.Text = history.Count.ToString();
            TxtAccountSub.Text = $"{account.TypeLabel} · started with {account.OpeningBalance.ToMoney()} on {account.OpeningDate.ToDateText()}"
                + (account.IsArchived ? " · closed" : string.Empty)
                + (string.IsNullOrWhiteSpace(account.Notes) ? string.Empty : $" · {account.Notes}");
            TxtAccountBalance.Text = account.Balance.ToMoney();
            TxtAccountBalance.Foreground = account.Balance < 0m ? RedBrush : (Brush)FindResource("TextPrimary");
            BtnDeleteAccount.Content = account.MovementCount > 0 ? (account.IsArchived ? "Reopen" : "Close") : "Remove";

            TxtEmptyTitle.Text = "Nothing linked to this account yet";
            TxtEmptyHint.Text = "Pick it as the account when you add income, pay a bill, record a loan payment or add to savings - or use Transfer / Add / out here.";
            EmptyState.Visibility = history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void DataGridHistory_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(e.OriginalSource is DependencyObject source)
                || !(ItemsControl.ContainerFromElement(DataGridHistory, source) is DataGridRow row)
                || !(row.Item is AccountMovement move)) return;

            if (move.Record is AccountTransfer transfer)
                OpenTransfer(transfer, null);
            else
                TxtHeaderHint.Text = $"\"{move.Description}\" is a {move.SourceLabel.ToLowerInvariant()} - change it where it was recorded "
                    + $"({WhereToEdit(move.Source)}). The balance here follows automatically.";
        }

        private static string WhereToEdit(MovementSource source)
        {
            switch (source)
            {
                case MovementSource.Income: return "Income page";
                case MovementSource.Bill: return "Expenses page";
                case MovementSource.LoanOut: return "Loans page";
                case MovementSource.LoanPayment: return "Deposits page";
                case MovementSource.ToSavings:
                case MovementSource.FromSavings: return "Savings page";
                case MovementSource.DebtPayment:
                case MovementSource.DebtBorrowed: return "Debts page";
                default: return "here";
            }
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            AccountEditorCard.Visibility = card == AccountEditorCard ? Visibility.Visible : Visibility.Collapsed;
            TransferEditorCard.Visibility = card == TransferEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            AccountEditorCard.Visibility = Visibility.Collapsed;
            TransferEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingAccount = null;
            _editingTransfer = null;
            _pendingDelete = null;
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void AccountsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen) return;
            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (AccountEditorCard.Visibility == Visibility.Visible && BtnAccConfirm.IsEnabled
                && !TxtAccNotes.IsKeyboardFocusWithin && !CmbAccType.IsDropDownOpen && !DpAccOpening.IsKeyboardFocusWithin)
            {
                SaveAccount();
                e.Handled = true;
            }
            else if (TransferEditorCard.Visibility == Visibility.Visible && BtnTrConfirm.IsEnabled
                && !CmbFrom.IsDropDownOpen && !CmbTo.IsDropDownOpen && !DpTrDate.IsKeyboardFocusWithin)
            {
                SaveTransfer();
                e.Handled = true;
            }
        }

        private static bool TryAmount(string text, bool allowNegative, out decimal value)
        {
            var raw = (text ?? string.Empty).Trim();
            value = 0m;
            if (raw.Length == 0) return true;
            bool ok = decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                   || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
            return ok && (allowNegative || value >= 0m);
        }

        private static void SetMessage(TextBlock target, string text, bool error)
        {
            target.Text = text;
            if (error) target.Foreground = ErrorBrush;
            else target.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        // ================================================================ account editor

        private void BtnAddAccount_Click(object sender, RoutedEventArgs e) => OpenAccount(null);

        private void BtnEditAccount_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenAccount(Selected);
        }

        private void OpenAccount(Account account)
        {
            _editingAccount = account;
            bool isEdit = account != null;
            TxtAccTitle.Text = isEdit ? "Edit Account" : "New Account";
            TxtAccSubtitle.Text = isEdit
                ? $"{account.DisplayId} · balance now {account.Balance.ToMoney()}"
                : "A wallet, bank account or e-wallet. Enter what's in it today.";
            BtnAccConfirm.Content = isEdit ? "Save" : "Add";

            TxtAccName.Text = account?.Name ?? string.Empty;
            CmbAccType.SelectedItem = AccountTypes.For(account?.Type ?? AccountType.Cash);
            TxtAccOpening.Text = isEdit ? account.OpeningBalance.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            DpAccOpening.SelectedDate = account?.OpeningDate ?? DateTime.Today;
            TxtAccNotes.Text = account?.Notes ?? string.Empty;
            ChkAccClosed.IsChecked = account?.IsArchived == true;
            ChkAccClosed.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;

            ValidateAccount();
            ShowOverlay(AccountEditorCard);
            FocusLater(TxtAccName);
        }

        private void AccountEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && AccountEditorCard.Visibility == Visibility.Visible) ValidateAccount();
        }

        private Account ValidateAccount()
        {
            BtnAccConfirm.IsEnabled = false;
            if (!TryAmount(TxtAccOpening.Text, allowNegative: true, out var opening))
            {
                SetMessage(TxtAccValidation, "The balance isn't a valid number.", true);
                return null;
            }
            var details = new Account
            {
                Name = TxtAccName.Text,
                Type = (CmbAccType.SelectedItem as AccountTypes.Info)?.Type ?? AccountType.Other,
                OpeningBalance = opening,
                OpeningDate = DpAccOpening.SelectedDate ?? default,
                Notes = TxtAccNotes.Text,
                IsArchived = ChkAccClosed.IsChecked == true
            };
            var error = _accounts.ValidateAccount(details, _editingAccount);
            if (error != null)
            {
                SetMessage(TxtAccValidation, error, string.IsNullOrWhiteSpace(TxtAccName.Text) ? false : true);
                return null;
            }
            if (_editingAccount != null && opening != _editingAccount.OpeningBalance)
                SetMessage(TxtAccValidation, $"The balance will become {(_editingAccount.Balance - _editingAccount.OpeningBalance + opening).ToMoney()}.", false);
            else
                SetMessage(TxtAccValidation, string.Empty, false);
            BtnAccConfirm.IsEnabled = true;
            return details;
        }

        private void BtnAccConfirm_Click(object sender, RoutedEventArgs e) => SaveAccount();

        private void SaveAccount()
        {
            var details = ValidateAccount();
            if (details == null) return;
            Account saved;
            try
            {
                if (_editingAccount == null) saved = _accounts.AddAccount(details);
                else { _accounts.UpdateAccount(_editingAccount, details); saved = _editingAccount; }
            }
            catch (Exception ex)
            {
                SetMessage(TxtAccValidation, $"Couldn't save: {ex.Message}", true);
                return;
            }
            CloseOverlay();
            if (saved.IsArchived) ChkShowClosed.IsChecked = true;
            Reload(saved);
        }

        // ================================================================ remove / close

        private void BtnDeleteAccount_Click(object sender, RoutedEventArgs e)
        {
            var account = Selected;
            if (account == null) return;

            if (account.IsArchived && account.MovementCount > 0)
            {
                // "Reopen"
                try { _accounts.SetArchived(account, false); }
                catch (Exception ex) { TxtHeaderHint.Text = $"Couldn't reopen: {ex.Message}"; return; }
                Reload(account);
                return;
            }

            _pendingDelete = account;
            _pendingIsArchive = account.MovementCount > 0;
            TxtDeleteTitle.Text = _pendingIsArchive ? $"Close {account.Name}?" : $"Remove {account.Name}?";
            TxtDeleteMessage.Text = _pendingIsArchive
                ? $"{account.Name} has {account.MovementCount} linked record(s), so it can't be deleted without losing history. Closing hides it from pickers and the total; you can reopen it any time."
                : $"{account.Name} has nothing linked to it and will be removed.";
            BtnConfirmDelete.Content = _pendingIsArchive ? "Close" : "Remove";
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnTrDelete_Click(object sender, RoutedEventArgs e)
        {
            var transfer = _editingTransfer;
            if (transfer == null) return;
            _pendingDelete = transfer;
            _pendingIsArchive = false;
            TxtDeleteTitle.Text = "Remove this entry?";
            TxtDeleteMessage.Text = $"{transfer.KindLabel} of {transfer.Amount.ToMoney()} on {transfer.Date.ToDateText()} will be removed and the balances put back.";
            BtnConfirmDelete.Content = "Remove";
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var target = _pendingDelete;
            try
            {
                if (target is Account account)
                {
                    if (_pendingIsArchive) _accounts.SetArchived(account, true);
                    else _accounts.DeleteAccount(account);
                }
                else if (target is AccountTransfer transfer)
                {
                    _accounts.DeleteTransfer(transfer);
                }
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = ex.Message;
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Reload();
        }

        // ================================================================ transfers / add / take out

        private void BtnTransfer_Click(object sender, RoutedEventArgs e) => OpenTransfer(null, "transfer");
        private void BtnAdjust_Click(object sender, RoutedEventArgs e) => OpenTransfer(null, "add");

        private bool _settingMode;

        private void OpenTransfer(AccountTransfer transfer, string mode)
        {
            _editingTransfer = transfer;
            bool isEdit = transfer != null;
            if (isEdit) mode = transfer.IsTransfer ? "transfer" : transfer.ToAccountId.HasValue ? "add" : "out";

            _settingMode = true;
            RbModeTransfer.IsChecked = mode == "transfer";
            RbModeAdd.IsChecked = mode == "add";
            RbModeOut.IsChecked = mode == "out";
            _settingMode = false;

            var selected = Selected?.IsArchived == false ? Selected.Id : (int?)null;
            AccountPicker.Fill(CmbFrom, isEdit ? transfer.FromAccountId : selected, "Pick an account");
            AccountPicker.Fill(CmbTo, isEdit ? transfer.ToAccountId : (mode == "transfer" ? null : selected), "Pick an account");
            TxtTrAmount.Text = isEdit ? transfer.Amount.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            TxtTrFee.Text = isEdit && transfer.Fee > 0m ? transfer.Fee.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            DpTrDate.SelectedDate = transfer?.Date ?? DateTime.Today;
            TxtTrNote.Text = transfer?.Note ?? string.Empty;
            BtnTrDelete.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;
            BtnTrConfirm.Content = isEdit ? "Save" : "Save";

            UpdateTransferMode();
            ValidateTransfer();
            ShowOverlay(TransferEditorCard);
            FocusLater(TxtTrAmount);
        }

        private string Mode => RbModeAdd.IsChecked == true ? "add" : RbModeOut.IsChecked == true ? "out" : "transfer";

        private void TransferMode_Checked(object sender, RoutedEventArgs e)
        {
            if (_settingMode || !IsLoaded || TransferEditorCard.Visibility != Visibility.Visible) return;
            UpdateTransferMode();
            ValidateTransfer();
        }

        private void UpdateTransferMode()
        {
            var mode = Mode;
            PanelFrom.Visibility = mode == "add" ? Visibility.Collapsed : Visibility.Visible;
            PanelTo.Visibility = mode == "out" ? Visibility.Collapsed : Visibility.Visible;
            LblTrFee.Visibility = TxtTrFee.Visibility = mode == "add" ? Visibility.Hidden : Visibility.Visible;
            TxtTrTitle.Text = _editingTransfer != null ? "Edit " + (mode == "transfer" ? "transfer" : mode == "add" ? "money added" : "money taken out")
                : mode == "transfer" ? "Transfer" : mode == "add" ? "Add money" : "Take money out";
            TxtTrSubtitle.Text = mode == "transfer" ? "Move money between two of your accounts."
                : mode == "add" ? "Money that isn't income - a correction, cash you found, a refund you don't track as income."
                : "Money that isn't a bill - a correction, cash spent you won't track as an expense.";
        }

        private void TransferEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && TransferEditorCard.Visibility == Visibility.Visible) ValidateTransfer();
        }

        private AccountTransfer ValidateTransfer()
        {
            BtnTrConfirm.IsEnabled = false;
            var mode = Mode;
            if (!TryAmount(TxtTrAmount.Text, false, out var amount) || !TryAmount(TxtTrFee.Text, false, out var fee))
            {
                SetMessage(TxtTrValidation, "Amounts must be valid numbers (0 or more).", true);
                return null;
            }
            var details = new AccountTransfer
            {
                FromAccountId = mode == "add" ? null : AccountPicker.SelectedId(CmbFrom),
                ToAccountId = mode == "out" ? null : AccountPicker.SelectedId(CmbTo),
                Amount = amount,
                Fee = mode == "add" ? 0m : fee,
                Date = DpTrDate.SelectedDate ?? default,
                Note = TxtTrNote.Text
            };
            if (mode == "transfer" && (!details.FromAccountId.HasValue || !details.ToAccountId.HasValue))
            {
                SetMessage(TxtTrValidation, "Pick both accounts.", false);
                return null;
            }
            if (amount <= 0m)
            {
                SetMessage(TxtTrValidation, "Enter the amount.", false);
                return null;
            }
            var error = _accounts.ValidateTransfer(details);
            if (error != null)
            {
                SetMessage(TxtTrValidation, error, true);
                return null;
            }

            var from = _accounts.Find(details.FromAccountId);
            var to = _accounts.Find(details.ToAccountId);
            string msg = mode == "transfer" ? $"{from.Name} -{(amount + details.Fee).ToMoney()} · {to.Name} +{amount.ToMoney()}"
                : mode == "add" ? $"{to.Name} +{amount.ToMoney()}"
                : $"{from.Name} -{(amount + details.Fee).ToMoney()}";
            SetMessage(TxtTrValidation, msg, false);
            BtnTrConfirm.IsEnabled = true;
            return details;
        }

        private void BtnTrConfirm_Click(object sender, RoutedEventArgs e) => SaveTransfer();

        private void SaveTransfer()
        {
            var details = ValidateTransfer();
            if (details == null) return;
            try
            {
                if (_editingTransfer == null) _accounts.AddTransfer(details);
                else _accounts.UpdateTransfer(_editingTransfer, details);
            }
            catch (Exception ex)
            {
                SetMessage(TxtTrValidation, $"Couldn't save: {ex.Message}", true);
                return;
            }
            CloseOverlay();
            Reload();
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var doc = new ExportDocument { Title = "Accounts", Subtitle = $"Balances as of {DateTime.Today.ToDateText()}" };
            var t = doc.AddSection("Accounts");
            t.AddColumn("Account", ExportKind.Text, 1.5).AddColumn("Type", ExportKind.Text, 1).AddColumn("Started with", ExportKind.Money, 1)
             .AddColumn("Balance", ExportKind.Money, 1).AddColumn("Records", ExportKind.Number, 0.7).AddColumn("Status", ExportKind.Text, 0.7);
            var all = _accounts.Accounts.OrderBy(a => a.IsArchived).ThenBy(a => a.Name).ToList();
            foreach (var a in all)
                t.AddRow(a.Name, a.TypeLabel, a.OpeningBalance, a.Balance, a.MovementCount, a.IsArchived ? "Closed" : "Open");
            t.Totals = new object[] { "Total (open)", null, null, all.Where(a => !a.IsArchived).Sum(a => a.Balance), null, null };

            if (Selected != null)
            {
                var h = doc.AddSection($"{Selected.Name} - history");
                h.AddColumn("Date", ExportKind.Date, 0.9).AddColumn("What", ExportKind.Text, 2).AddColumn("Detail", ExportKind.Text, 1.3)
                 .AddColumn("Type", ExportKind.Text, 1).AddColumn("Amount", ExportKind.Money, 1).AddColumn("Balance", ExportKind.Money, 1);
                foreach (var m in FinanceLedger.History(Selected, _accounts.Movements))
                    h.AddRow(m.Date, m.Description, m.Detail, m.SourceLabel, m.Amount, m.BalanceAfter);
            }
            return doc;
        }
    }
}
