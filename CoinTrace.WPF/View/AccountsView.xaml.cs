using System;
using System.Collections.Generic;
using System.ComponentModel;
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
    /// Interaction logic for AccountsView.xaml
    ///
    /// Top grid: every account with its balance (and the savings goal or debt it is
    /// connected to). Bottom grid: the selected account's history - income, bills
    /// paid, loans given and received, savings, debt payments and transfers - newest
    /// first, with the running balance. Balances are worked out by FinanceLedger (via
    /// Finance.Refresh), never typed in, so they're always consistent with the rest of
    /// the app. Transfers and "add / take out" corrections are created here. All data
    /// work goes through <see cref="AccountManager"/>; this file only drives the UI.
    /// </summary>
    public partial class AccountsView : UserControl
    {
        private static string T(string key) => Loc.Get("Str_Account_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Account_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private readonly AccountManager _accounts = AccountManager.Instance;
        private readonly ListCollectionView _accountsView;

        private Account _editingAccount;
        private AccountTransfer _editingTransfer;
        private object _pendingDelete;   // an Account or an AccountTransfer
        private bool _pendingIsArchive;  // the account has history: "remove" closes it instead
        private bool _settingMode;

        public AccountsView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridAccounts, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditAccount),
                GridMenu.FromButton(T("Transfer"), "SwapHorizontal", BtnTransfer),
                GridMenu.FromButton(T("Adjust"), "CashPlus", BtnAdjust),
                GridMenu.Divider(),
                GridMenu.FromButton(TxtDeleteAccountLabel.Text, "DeleteOutline", BtnDeleteAccount)
            });
            GridMenu.Attach(DataGridHistory, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditEntry),
                GridMenu.FromButton(T("RemoveEntry"), "DeleteOutline", BtnDeleteEntry)
            });

            _accountsView = new ListCollectionView(_accounts.Accounts) { Filter = item => AccountManager.Matches(item as Account, CurrentFilter()) };
            _accountsView.SortDescriptions.Add(new SortDescription(nameof(Account.IsArchived), ListSortDirection.Ascending));
            _accountsView.SortDescriptions.Add(new SortDescription(nameof(Account.Type), ListSortDirection.Ascending));
            _accountsView.SortDescriptions.Add(new SortDescription(nameof(Account.Name), ListSortDirection.Ascending));
            DataGridAccounts.ItemsSource = _accountsView;

            CmbAccType.ItemsSource = AccountTypes.All;

            Loaded += AccountsView_Loaded;
            Unloaded += AccountsView_Unloaded;

            _viewConstructed = true;
        }

        private Account Selected => DataGridAccounts.SelectedItem as Account;
        private AccountMovement SelectedMove => DataGridHistory.SelectedItem as AccountMovement;

        // ================================================================ load

        private void AccountsView_Loaded(object sender, RoutedEventArgs e)
        {
            _accounts.Accounts.CollectionChanged -= Data_CollectionChanged;
            _accounts.Accounts.CollectionChanged += Data_CollectionChanged;
            _accounts.Transfers.CollectionChanged -= Data_CollectionChanged;
            _accounts.Transfers.CollectionChanged += Data_CollectionChanged;

            Reload();
        }

        private void AccountsView_Unloaded(object sender, RoutedEventArgs e)
        {
            _accounts.Accounts.CollectionChanged -= Data_CollectionChanged;
            _accounts.Transfers.CollectionChanged -= Data_CollectionChanged;
        }

        private void Data_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (IsLoaded) Reload();
        }

        /// <summary>Re-works every balance from the other pages' records, then redraws.</summary>
        private void Reload(Account select = null)
        {
            Finance.Refresh();
            RefreshAll(select);
            if (Finance.LastErrors.Count > 0)
                TxtHeaderHint.Text = T("LoadErrors", string.Join("; ", Finance.LastErrors));
        }

        // ================================================================ filter + summary

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private AccountFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return AccountFilter.None;

            AccountType? type = Enum.TryParse((CmbTypeFilter.SelectedItem as ComboBoxItem)?.Tag as string, out AccountType t) ? t : (AccountType?)null;
            Enum.TryParse((CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as string, out AccountStatusFilter status);
            AccountLinkKind? link = Enum.TryParse((CmbLinkFilter.SelectedItem as ComboBoxItem)?.Tag as string, out AccountLinkKind l) ? l : (AccountLinkKind?)null;
            return new AccountFilter(TxtSearch.Text, type, status, link);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed || !IsLoaded) return;
            RefreshAll();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbTypeFilter.SelectedIndex = 0;
            CmbStatusFilter.SelectedIndex = 0;
            CmbLinkFilter.SelectedIndex = 0;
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

        private void RefreshAll(Account select = null)
        {
            var selected = select ?? DataGridAccounts.SelectedItem;

            _accountsView.Refresh();   // re-sorts too (balances and status change as money moves)

            if (selected != null && _accountsView.Contains(selected))
                DataGridAccounts.SelectedItem = selected;
            else if (DataGridAccounts.SelectedItem == null && _accountsView.Count > 0 && !_accounts.Accounts.Contains(selected))
                DataGridAccounts.SelectedIndex = 0;

            var visible = _accountsView.Cast<Account>().ToList();
            var summary = _accounts.Summarize(visible);
            int total = summary.Total;

            SetText(TxtAccountCount, summary.Shown == total ? total.ToString() : T("CountOf", summary.Shown, total));
            SetText(TxtListBalance, summary.Balance.ToMoney());
            TxtSummaryScope.Text = summary.Shown == total ? T("SummaryAll") : T("SummaryFiltered", summary.Shown, total);
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumBalance, summary.Balance.ToMoney());
            SetText(TxtSumSavings, summary.SavingsLinked.ToMoney());
            SetText(TxtSumDebt, summary.DebtLinked.ToMoney());
            SetText(TxtSumClosed, summary.Closed.ToString());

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

            RefreshHistory();
            UpdateSelectionState();
        }

        private void RefreshHistory()
        {
            var account = Selected;
            if (account == null)
            {
                DataGridHistory.ItemsSource = null;
                TxtHistoryTitle.Text = T("HistorySelect");
                TxtHistoryEmpty.Visibility = Visibility.Collapsed;
                return;
            }

            var history = FinanceLedger.History(account, _accounts.Movements);
            DataGridHistory.ItemsSource = history;
            TxtHistoryTitle.Text = history.Count == 0 ? T("HistoryNone", account.Name)
                : history.Count == 1 ? T("HistoryOne", account.Name, account.Balance.ToMoney())
                : T("HistoryMany", account.Name, history.Count, account.Balance.ToMoney());

            TxtHistoryEmpty.Text = T("HistoryEmpty");
            UiMotion.FadeVisibility(TxtHistoryEmpty, history.Count == 0);
        }

        // ================================================================ grids

        private void DataGridAccounts_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_viewConstructed) return;
            RefreshHistory();
            UpdateSelectionState();
        }

        private void DataGridHistory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_viewConstructed) return;
            UpdateSelectionState();
        }

        private void DataGridAccounts_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RowItem(DataGridAccounts, e) is Account account) OpenAccount(account);
        }

        private void DataGridHistory_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(RowItem(DataGridHistory, e) is AccountMovement move)) return;

            if (move.Record is AccountTransfer transfer)
                OpenTransfer(transfer, null);
            else
                TxtHeaderHint.Text = T("EditElsewhere", move.Description, move.SourceLabel.ToLowerInvariant(), T("Where_" + move.Source));
        }

        private static object RowItem(DataGrid grid, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            return source != null && ItemsControl.ContainerFromElement(grid, source) is DataGridRow row ? row.Item : null;
        }

        private void UpdateSelectionState()
        {
            var account = Selected;
            bool has = account != null;

            BtnEditAccount.IsEnabled = has;
            BtnDeleteAccount.IsEnabled = has;
            BtnTransfer.IsEnabled = _accounts.Active.Count() >= 2;
            BtnAdjust.IsEnabled = _accounts.Active.Any();

            bool editable = SelectedMove?.Record is AccountTransfer;
            BtnEditEntry.IsEnabled = editable;
            BtnDeleteEntry.IsEnabled = editable;

            TxtDeleteAccountLabel.Text = !has || account.MovementCount == 0 ? T("Remove") : account.IsArchived ? T("Reopen") : T("Close");

            TxtHeaderHint.Text = has
                ? T("HintSelected", account.Name, account.Balance.ToMoney(), account.MovementCount)
                : T("HeaderHintDefault");
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => AccountEditorCard.Visibility == Visibility.Visible
            || TransferEditorCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            AccountEditorCard.Visibility = card == AccountEditorCard ? Visibility.Visible : Visibility.Collapsed;
            TransferEditorCard.Visibility = card == TransferEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
            AccountEditorCard.Visibility = Visibility.Collapsed;
            TransferEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingAccount = null;
            _editingTransfer = null;
            _pendingDelete = null;
            DataGridAccounts.Focus();
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void AccountsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete)
                {
                    if (DataGridHistory.IsKeyboardFocusWithin && SelectedMove?.Record is AccountTransfer transfer)
                    {
                        OpenDeleteTransfer(transfer);
                        e.Handled = true;
                    }
                    else if (DataGridAccounts.IsKeyboardFocusWithin && Selected != null)
                    {
                        OpenDeleteAccount(Selected);
                        e.Handled = true;
                    }
                }
                return;
            }

            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }

            // Enter confirms - except in the multi-line notes, open dropdowns, date boxes or on a
            // focused button. The delete card is left out: Enter presses the focused button (Cancel).
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (AccountEditorCard.Visibility == Visibility.Visible && BtnAccConfirm.IsEnabled
                && !TxtAccNotes.IsKeyboardFocusWithin && !CmbAccType.IsDropDownOpen && !CmbAccLink.IsDropDownOpen && !DpAccOpening.IsKeyboardFocusWithin)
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

        // ================================================================ helpers

        private static bool TryAmount(string text, bool allowNegative, out decimal value)
        {
            var raw = (text ?? string.Empty).Trim();
            value = 0m;
            if (raw.Length == 0) return true;
            bool ok = decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                   || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
            return ok && (allowNegative || value >= 0m);
        }

        private static string FormatInput(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);

        /// <summary>Message line under a form; the colour is a theme token so it follows Light/Dark.</summary>
        private static void SetMessage(TextBlock target, string message, string brushKey = null)
        {
            target.Text = message;
            target.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "SidebarTextMuted");
        }

        private static string IssueText(AccountIssue issue)
        {
            switch (issue.Error)
            {
                case AccountError.NameTooLong:
                case AccountError.NameTaken:
                    return T("Err_" + issue.Error, issue.Arg);
                default:
                    return T("Err_" + issue.Error);
            }
        }

        private static string IssueText(TransferIssue issue)
        {
            return issue.Error == TransferError.NoteTooLong
                ? T("TrErr_" + issue.Error, issue.Arg)
                : T("TrErr_" + issue.Error);
        }

        // ================================================================ account editor

        private void BtnAddAccount_Click(object sender, RoutedEventArgs e) => OpenAccount(null);

        private void BtnEditAccount_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenAccount(Selected);
        }

        private sealed class LinkChoice
        {
            public int? GoalId { get; set; }
            public int? DebtId { get; set; }
            public string Label { get; set; } = string.Empty;
            public override string ToString() => Label;
        }

        private void FillLinkChoices(Account account)
        {
            try { SavingsManager.Instance.EnsureLoaded(); } catch { /* shown on the Savings page */ }
            try { DebtManager.Instance.EnsureLoaded(); } catch { /* shown on the Debts page */ }

            var choices = new List<LinkChoice> { new LinkChoice { Label = T("LinkNone") } };
            choices.AddRange(SavingsManager.Instance.Goals.OrderBy(g => g.Name)
                .Select(g => new LinkChoice { GoalId = g.Id, Label = T("LinkSavings", g.Name) }));
            choices.AddRange(DebtManager.Instance.Debts.OrderBy(d => d.Name)
                .Select(d => new LinkChoice { DebtId = d.Id, Label = T("LinkDebt", d.Name) }));

            CmbAccLink.ItemsSource = choices;
            CmbAccLink.SelectedItem = choices.FirstOrDefault(c => account != null
                && ((c.GoalId.HasValue && c.GoalId == account.LinkedGoalId) || (c.DebtId.HasValue && c.DebtId == account.LinkedDebtId))) ?? choices[0];
        }

        private void OpenAccount(Account account)
        {
            _editingAccount = account;
            bool isEdit = account != null;
            TxtAccTitle.Text = isEdit ? T("EditTitle") : T("NewTitle");
            TxtAccSubtitle.Text = isEdit ? T("EditSubtitle", account.DisplayId, account.Balance.ToMoney()) : T("NewSubtitle");
            BtnAccConfirm.Content = isEdit ? Loc.Get("Str_Common_Save") : Loc.Get("Str_Common_Add");

            TxtAccName.Text = account?.Name ?? string.Empty;
            CmbAccType.SelectedItem = AccountTypes.For(account?.Type ?? AccountType.Cash);
            TxtAccOpening.Text = isEdit ? FormatInput(account.OpeningBalance) : string.Empty;
            DpAccOpening.SelectedDate = account?.OpeningDate ?? DateTime.Today;
            TxtAccNotes.Text = account?.Notes ?? string.Empty;
            FillLinkChoices(account);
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
                SetMessage(TxtAccValidation, T("ValBalanceNumber"), "SidebarErrorFg");
                return null;
            }
            var details = new Account
            {
                Name = TxtAccName.Text,
                Type = (CmbAccType.SelectedItem as AccountTypes.Info)?.Type ?? AccountType.Other,
                OpeningBalance = opening,
                OpeningDate = DpAccOpening.SelectedDate ?? default,
                Notes = TxtAccNotes.Text,
                IsArchived = ChkAccClosed.IsChecked == true,
                LinkedGoalId = (CmbAccLink.SelectedItem as LinkChoice)?.GoalId,
                LinkedDebtId = (CmbAccLink.SelectedItem as LinkChoice)?.DebtId
            };

            var issue = _accounts.CheckAccount(details, _editingAccount);
            if (issue.Error != AccountError.None)
            {
                // An empty name is just "not filled in yet" - no red.
                SetMessage(TxtAccValidation, IssueText(issue), issue.Error == AccountError.NameRequired ? null : "SidebarErrorFg");
                return null;
            }

            if (_editingAccount != null && opening != _editingAccount.OpeningBalance)
                SetMessage(TxtAccValidation, T("ValBalanceBecomes", (_editingAccount.Balance - _editingAccount.OpeningBalance + opening).ToMoney()));
            else
                SetMessage(TxtAccValidation, string.Empty);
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
                SetMessage(TxtAccValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }
            CloseOverlay();
            // A closed account would vanish from the default "Open" view - show all so it stays put.
            if (saved.IsArchived && (CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as string == "Open")
                CmbStatusFilter.SelectedIndex = 2;
            Reload(saved);
        }

        // ================================================================ remove / close

        private void BtnDeleteAccount_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenDeleteAccount(Selected);
        }

        private void OpenDeleteAccount(Account account)
        {
            if (account.IsArchived && account.MovementCount > 0)
            {
                // "Reopen"
                try { _accounts.SetArchived(account, false); }
                catch (Exception ex) { TxtHeaderHint.Text = T("CouldntReopen", ex.Message); return; }
                Reload(account);
                return;
            }

            _pendingDelete = account;
            _pendingIsArchive = account.MovementCount > 0;
            TxtDeleteTitle.Text = _pendingIsArchive ? T("CloseTitle", account.Name) : T("DeleteTitle", account.Name);
            TxtDeleteMessage.Text = _pendingIsArchive ? T("CloseMsg", account.Name, account.MovementCount) : T("DeleteMsg", account.Name);
            BtnConfirmDelete.Content = _pendingIsArchive ? T("Close") : T("Remove");
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnTrDelete_Click(object sender, RoutedEventArgs e)
        {
            var transfer = _editingTransfer;
            if (transfer != null) OpenDeleteTransfer(transfer);
        }

        private void OpenDeleteTransfer(AccountTransfer transfer)
        {
            _pendingDelete = transfer;
            _pendingIsArchive = false;
            TxtDeleteTitle.Text = T("DeleteEntryTitle");
            TxtDeleteMessage.Text = T("DeleteEntryMsg", transfer.KindLabel, transfer.Amount.ToMoney(), transfer.Date.ToDateText());
            BtnConfirmDelete.Content = T("Remove");
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var target = _pendingDelete;
            Account accountBackup = !_pendingIsArchive ? (target as Account)?.Clone() : null;   // closing (archiving) is not a delete: Reopen undoes it
            AccountTransfer transferBackup = (target as AccountTransfer)?.Clone();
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
                // Developer-facing text from the manager, shown as-is (it says why it is blocked).
                TxtDeleteError.Text = ex.Message;
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Reload();

            // Undo for a removed account (only possible while it has no history) and for a removed movement.
            if (accountBackup != null || transferBackup != null)
            {
                string what = accountBackup?.Name ?? Loc.Get("Str_Nav_Accounts");
                UndoService.Offer(Loc.Format("Str_Undo_Deleted", what), () =>
                {
                    try
                    {
                        if (accountBackup != null) _accounts.AddAccount(accountBackup);
                        else _accounts.AddTransfer(transferBackup);
                    }
                    catch (Exception ex)
                    {
                        AppDialog.Show(Window.GetWindow(this), ex.Message, Loc.Get("Str_Nav_Accounts"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    Reload();
                });
            }
        }

        // ================================================================ history buttons

        private void BtnEditEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedMove?.Record is AccountTransfer transfer) OpenTransfer(transfer, null);
        }

        private void BtnDeleteEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedMove?.Record is AccountTransfer transfer) OpenDeleteTransfer(transfer);
        }

        // ================================================================ transfers / add / take out

        private void BtnTransfer_Click(object sender, RoutedEventArgs e) => OpenTransfer(null, "transfer");
        private void BtnAdjust_Click(object sender, RoutedEventArgs e) => OpenTransfer(null, "add");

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
            AccountPicker.Fill(CmbFrom, isEdit ? transfer.FromAccountId : selected, T("PickAccount"));
            AccountPicker.Fill(CmbTo, isEdit ? transfer.ToAccountId : (mode == "transfer" ? null : selected), T("PickAccount"));
            TxtTrAmount.Text = isEdit ? FormatInput(transfer.Amount) : string.Empty;
            TxtTrFee.Text = isEdit && transfer.Fee > 0m ? FormatInput(transfer.Fee) : string.Empty;
            DpTrDate.SelectedDate = transfer?.Date ?? DateTime.Today;
            TxtTrNote.Text = transfer?.Note ?? string.Empty;
            BtnTrDelete.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;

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
            string kind = mode == "transfer" ? "Transfer" : mode == "add" ? "Add" : "Out";
            TxtTrTitle.Text = T((_editingTransfer != null ? "TrEdit" : "TrTitle") + kind);
            TxtTrSubtitle.Text = T("TrSub" + kind);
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
                SetMessage(TxtTrValidation, T("ValAmounts"), "SidebarErrorFg");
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
                SetMessage(TxtTrValidation, T("ValPickBoth"));
                return null;
            }
            if (amount <= 0m)
            {
                SetMessage(TxtTrValidation, T("ValEnterAmount"));
                return null;
            }
            var issue = _accounts.CheckTransfer(details);
            if (issue.Error != TransferError.None)
            {
                SetMessage(TxtTrValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            var from = _accounts.Find(details.FromAccountId);
            var to = _accounts.Find(details.ToAccountId);
            string msg = mode == "transfer" ? T("PreviewTransfer", from.Name, (amount + details.Fee).ToMoney(), to.Name, amount.ToMoney())
                : mode == "add" ? T("PreviewAdd", to.Name, amount.ToMoney())
                : T("PreviewOut", from.Name, (amount + details.Fee).ToMoney());
            SetMessage(TxtTrValidation, msg);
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
                SetMessage(TxtTrValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }
            CloseOverlay();
            Reload();
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var rows = _accountsView.Cast<Account>().ToList();
            var scope = rows.Count == _accounts.Accounts.Count ? T("SummaryAll") : T("SummaryFiltered", rows.Count, _accounts.Accounts.Count);
            return _accounts.BuildExport(rows, Selected, scope + "  ·  " + DateTime.Today.ToDateText(), Loc.Get);
        }
    }
}
