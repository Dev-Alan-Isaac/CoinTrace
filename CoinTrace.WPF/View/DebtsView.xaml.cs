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
    /// Interaction logic for DebtsView.xaml
    ///
    /// Debts you owe (the reverse of lending): each has a starting balance, and
    /// payments / new charges / interest move it. A payment can come out of an
    /// account. The sidebar's payoff planner compares paying the smallest balance
    /// first (snowball) with the highest interest first (avalanche) - see DebtPlanner.
    /// </summary>
    public partial class DebtsView : UserControl
    {
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));

        private readonly DebtManager _debts = DebtManager.Instance;
        private Debt _editingDebt;
        private DebtEntry _editingEntry;
        private object _pendingDelete;   // Debt or DebtEntry
        private bool _settingKind;

        private sealed class KindChoice
        {
            public KindChoice(DebtKind kind) { Kind = kind; }
            public DebtKind Kind { get; }
            public override string ToString() => DebtKinds.LabelFor(Kind);
        }

        private static readonly KindChoice[] Kinds = Enum.GetValues(typeof(DebtKind)).Cast<DebtKind>().Select(k => new KindChoice(k)).ToArray();

        public DebtsView()
        {
            InitializeComponent();
            CmbDebtKind.ItemsSource = Kinds;
            Loaded += (s, e) => Reload();
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        // ================================================================ load

        private Debt Selected => DataGridDebts.SelectedItem as Debt;

        private void Reload(Debt select = null)
        {
            Finance.Refresh();
            var previous = select ?? Selected;
            var list = _debts.Debts.OrderBy(d => d.IsPaidOff).ThenByDescending(d => d.Balance).ToList();
            DataGridDebts.ItemsSource = list;
            DataGridDebts.SelectedItem = list.Contains(previous) ? previous : list.FirstOrDefault();
            TxtDebtCount.Text = list.Count(d => !d.IsPaidOff).ToString();

            var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            TxtSumOwed.Text = _debts.TotalOwed.ToMoney();
            TxtSumMinimum.Text = _debts.Open.Sum(d => d.MinimumPayment).ToMoney();
            TxtSumPaidMonth.Text = _debts.Entries.Where(e => e.Kind == DebtEntryKind.Payment && e.Date >= monthStart).Sum(e => e.Amount).ToMoney();
            TxtSumOpen.Text = $"{_debts.Open.Count()} of {_debts.Debts.Count}";

            if (list.Count == 0)
            {
                TxtEmptyTitle.Text = "No debts - nice!";
                TxtEmptyHint.Text = "If you owe on a credit card or a loan, click New Debt to track it and plan how to pay it off.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else EmptyState.Visibility = Visibility.Collapsed;

            ShowSelected();
            UpdatePlan();
        }

        private void DataGridDebts_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

        private void ShowSelected()
        {
            var debt = Selected;
            bool has = debt != null;
            BtnPay.IsEnabled = has && !debt.IsPaidOff;
            BtnCharge.IsEnabled = has;
            BtnEditDebt.IsEnabled = has;
            BtnDeleteDebt.IsEnabled = has;

            if (!has)
            {
                TxtEntriesTitle.Text = "History";
                TxtEntryCount.Text = "0";
                DataGridEntries.ItemsSource = null;
                TxtNoEntries.Text = string.Empty;
                TxtHeaderHint.Text = "Select a debt to record a payment, add a charge, or see its history.";
                return;
            }

            var entries = _debts.EntriesFor(debt).OrderByDescending(e => e.Date).ThenByDescending(e => e.Id).ToList();
            DataGridEntries.ItemsSource = entries;
            TxtEntriesTitle.Text = $"{debt.Name} - history";
            TxtEntryCount.Text = entries.Count.ToString();
            TxtNoEntries.Text = entries.Count == 0 ? $"Started at {debt.OpeningBalance.ToMoney()} on {debt.StartDate.ToDateText()}. No payments or charges yet." : string.Empty;
            TxtHeaderHint.Text = debt.IsPaidOff
                ? $"{debt.Name} is paid off. {debt.Paid.ToMoney()} paid in total."
                : $"{debt.Name}: {debt.Balance.ToMoney()} owed"
                  + (debt.NextDueDate.HasValue ? $" · next due {debt.NextDueDate.ToDateText()}" : string.Empty)
                  + (debt.MinimumPayment > 0m ? $" · minimum {debt.MinimumPayment.ToMoney()}" : string.Empty)
                  + (debt.LastPaymentDate.HasValue ? $" · last paid {debt.LastPaymentDate.ToDateText()}" : string.Empty) + ".";
        }

        private void DataGridDebts_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(DataGridDebts, source) is DataGridRow row
                && row.Item is Debt debt)
                OpenDebt(debt);
        }

        private void DataGridEntries_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(DataGridEntries, source) is DataGridRow row
                && row.Item is DebtEntry entry)
                OpenEntry(entry, entry.Kind);
        }

        // ================================================================ planner

        private void TxtExtra_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) UpdatePlan();
        }

        private void PlanOrder_Checked(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) UpdatePlan();
        }

        private void UpdatePlan()
        {
            if (!TryAmount(TxtExtra.Text, out var extra)) extra = 0m;
            var open = _debts.Open.ToList();
            if (open.Count == 0)
            {
                TxtSnowDate.Text = TxtAvalDate.Text = "-";
                TxtSnowDetail.Text = TxtAvalDetail.Text = string.Empty;
                TxtPlanAdvice.Text = _debts.Debts.Count == 0 ? string.Empty : "You're debt-free!";
                ListPlanOrder.ItemsSource = null;
                return;
            }

            var today = DateTime.Today;
            var snow = DebtPlanner.Simulate(open, extra, PayoffStrategy.Snowball, today);
            var aval = DebtPlanner.Simulate(open, extra, PayoffStrategy.Avalanche, today);
            Show(snow, TxtSnowDate, TxtSnowDetail);
            Show(aval, TxtAvalDate, TxtAvalDetail);

            if (!snow.Finishes || !aval.Finishes)
                TxtPlanAdvice.Text = snow.Problem ?? aval.Problem;
            else if (open.Count == 1)
                TxtPlanAdvice.Text = $"Paying {snow.MonthlyBudget.ToMoney()} a month clears it in {DebtPlanner.Duration(snow.Months)}.";
            else
            {
                decimal saved = snow.TotalInterest - aval.TotalInterest;
                TxtPlanAdvice.Text = saved > 0.5m
                    ? $"Avalanche saves {saved.ToMoney()} in interest. Snowball clears your first debt sooner, which can keep you motivated."
                    : "Both orders cost about the same - snowball gives you quicker wins.";
            }

            var chosen = RbOrderSnow.IsChecked == true ? snow : aval;
            ListPlanOrder.ItemsSource = chosen.Debts;
        }

        private static void Show(DebtPlanner.Plan plan, TextBlock date, TextBlock detail)
        {
            if (!plan.Finishes)
            {
                date.Text = "Never at this rate";
                detail.Text = $"Paying {plan.MonthlyBudget.ToMoney()} a month.";
                return;
            }
            date.Text = plan.DebtFreeDate?.ToString("MMMM yyyy") ?? "-";
            detail.Text = $"Debt-free in {DebtPlanner.Duration(plan.Months)} · {plan.TotalInterest.ToMoney()} interest · {plan.MonthlyBudget.ToMoney()} a month";
        }

        private static bool TryAmount(string text, out decimal value)
        {
            var raw = (text ?? string.Empty).Trim();
            value = 0m;
            if (raw.Length == 0) return true;
            return (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                    || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) && value >= 0m;
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            DebtEditorCard.Visibility = card == DebtEditorCard ? Visibility.Visible : Visibility.Collapsed;
            EntryEditorCard.Visibility = card == EntryEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            DebtEditorCard.Visibility = Visibility.Collapsed;
            EntryEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingDebt = null;
            _editingEntry = null;
            _pendingDelete = null;
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void DebtsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen) return;
            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (DebtEditorCard.Visibility == Visibility.Visible && BtnDebtConfirm.IsEnabled
                && !TxtDebtNotes.IsKeyboardFocusWithin && !CmbDebtKind.IsDropDownOpen && !DpDebtStart.IsKeyboardFocusWithin)
            {
                SaveDebt();
                e.Handled = true;
            }
            else if (EntryEditorCard.Visibility == Visibility.Visible && BtnEntryConfirm.IsEnabled
                && !CmbEntryDebt.IsDropDownOpen && !CmbEntryAccount.IsDropDownOpen && !DpEntryDate.IsKeyboardFocusWithin)
            {
                SaveEntry();
                e.Handled = true;
            }
        }

        private static void SetMessage(TextBlock target, string text, bool error)
        {
            target.Text = text;
            if (error) target.Foreground = ErrorBrush;
            else target.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        // ================================================================ debt editor

        private void BtnAddDebt_Click(object sender, RoutedEventArgs e) => OpenDebt(null);

        private void BtnEditDebt_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenDebt(Selected);
        }

        private void OpenDebt(Debt debt)
        {
            _editingDebt = debt;
            bool isEdit = debt != null;
            TxtDebtTitle.Text = isEdit ? "Edit Debt" : "New Debt";
            TxtDebtSubtitle.Text = isEdit
                ? $"{debt.DisplayId} · owed now {debt.Balance.ToMoney()}"
                : "A credit card, a loan you took, money borrowed from family... Enter what you owe today.";
            BtnDebtConfirm.Content = isEdit ? "Save" : "Add";

            TxtDebtName.Text = debt?.Name ?? string.Empty;
            CmbDebtKind.SelectedItem = Kinds.First(k => k.Kind == (debt?.Kind ?? DebtKind.CreditCard));
            TxtDebtLender.Text = debt?.Lender ?? string.Empty;
            TxtDebtBalance.Text = isEdit ? debt.OpeningBalance.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            DpDebtStart.SelectedDate = debt?.StartDate ?? DateTime.Today;
            TxtDebtRate.Text = isEdit && debt.InterestRate > 0m ? debt.InterestRate.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            TxtDebtMinimum.Text = isEdit && debt.MinimumPayment > 0m ? debt.MinimumPayment.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
            TxtDebtDueDay.Text = isEdit && debt.DueDay > 0 ? debt.DueDay.ToString(CultureInfo.CurrentCulture) : string.Empty;
            TxtDebtNotes.Text = debt?.Notes ?? string.Empty;

            ValidateDebt();
            ShowOverlay(DebtEditorCard);
            FocusLater(TxtDebtName);
        }

        private void DebtEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && DebtEditorCard.Visibility == Visibility.Visible) ValidateDebt();
        }

        private Debt ValidateDebt()
        {
            BtnDebtConfirm.IsEnabled = false;
            if (!TryAmount(TxtDebtBalance.Text, out var balance) || !TryAmount(TxtDebtRate.Text, out var rate) || !TryAmount(TxtDebtMinimum.Text, out var minimum))
            {
                SetMessage(TxtDebtValidation, "Amounts must be valid numbers (0 or more).", true);
                return null;
            }
            int dueDay = 0;
            var dueText = (TxtDebtDueDay.Text ?? string.Empty).Trim();
            if (dueText.Length > 0 && (!int.TryParse(dueText, out dueDay) || dueDay < 1 || dueDay > 31))
            {
                SetMessage(TxtDebtValidation, "Due day must be a number from 1 to 31.", true);
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtDebtBalance.Text) && _editingDebt == null)
            {
                SetMessage(TxtDebtValidation, string.IsNullOrWhiteSpace(TxtDebtName.Text) ? "Give it a name and enter what you owe." : "Enter what you owe today.", false);
                return null;
            }

            var details = new Debt
            {
                Name = TxtDebtName.Text,
                Kind = (CmbDebtKind.SelectedItem as KindChoice)?.Kind ?? DebtKind.Other,
                Lender = TxtDebtLender.Text,
                OpeningBalance = balance,
                StartDate = DpDebtStart.SelectedDate ?? default,
                InterestRate = rate,
                MinimumPayment = minimum,
                DueDay = dueDay,
                Notes = TxtDebtNotes.Text
            };
            var error = _debts.ValidateDebt(details);
            if (error != null)
            {
                SetMessage(TxtDebtValidation, error, !string.IsNullOrWhiteSpace(TxtDebtName.Text));
                return null;
            }

            string hint = rate > 0m ? $"{rate:0.##}% a year is about {(balance * rate / 100m / 12m).ToMoney()} interest a month on {balance.ToMoney()}." : "No interest.";
            if (minimum > 0m && rate > 0m && minimum <= balance * rate / 100m / 12m)
                hint += " The minimum doesn't even cover the interest - the balance will grow.";
            SetMessage(TxtDebtValidation, hint, false);
            BtnDebtConfirm.IsEnabled = true;
            return details;
        }

        private void BtnDebtConfirm_Click(object sender, RoutedEventArgs e) => SaveDebt();

        private void SaveDebt()
        {
            var details = ValidateDebt();
            if (details == null) return;
            Debt saved;
            try
            {
                if (_editingDebt == null) saved = _debts.AddDebt(details);
                else { _debts.UpdateDebt(_editingDebt, details); saved = _editingDebt; }
            }
            catch (Exception ex)
            {
                SetMessage(TxtDebtValidation, $"Couldn't save: {ex.Message}", true);
                return;
            }
            CloseOverlay();
            Reload(saved);
        }

        // ================================================================ entries

        private void BtnPay_Click(object sender, RoutedEventArgs e) => OpenEntry(null, DebtEntryKind.Payment);
        private void BtnCharge_Click(object sender, RoutedEventArgs e) => OpenEntry(null, DebtEntryKind.Charge);

        private DebtEntryKind EntryKind => RbEntryCharge.IsChecked == true ? DebtEntryKind.Charge
            : RbEntryInterest.IsChecked == true ? DebtEntryKind.Interest : DebtEntryKind.Payment;

        private void OpenEntry(DebtEntry entry, DebtEntryKind kind)
        {
            _editingEntry = entry;
            bool isEdit = entry != null;

            _settingKind = true;
            RbEntryPayment.IsChecked = kind == DebtEntryKind.Payment;
            RbEntryCharge.IsChecked = kind == DebtEntryKind.Charge;
            RbEntryInterest.IsChecked = kind == DebtEntryKind.Interest;
            _settingKind = false;

            CmbEntryDebt.ItemsSource = _debts.Debts.OrderBy(d => d.Name).ToList();
            CmbEntryDebt.SelectedItem = isEdit ? entry.Debt : Selected;
            var debt = CmbEntryDebt.SelectedItem as Debt;
            TxtEntryAmount.Text = isEdit ? entry.Amount.ToString("0.##", CultureInfo.CurrentCulture)
                : kind == DebtEntryKind.Payment && debt != null && debt.MinimumPayment > 0m ? Math.Min(debt.MinimumPayment, debt.Balance).ToString("0.##", CultureInfo.CurrentCulture)
                : string.Empty;
            DpEntryDate.SelectedDate = entry?.Date ?? DateTime.Today;
            var lastAccount = _debts.Entries.Where(x => x.Kind == DebtEntryKind.Payment && x.AccountId.HasValue).OrderByDescending(x => x.Id).FirstOrDefault()?.AccountId;
            AccountPicker.Fill(CmbEntryAccount, isEdit ? entry.AccountId : kind == DebtEntryKind.Payment ? lastAccount : null);
            TxtEntryNote.Text = entry?.Note ?? string.Empty;
            BtnEntryDelete.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;

            UpdateEntryKind();
            ValidateEntry();
            ShowOverlay(EntryEditorCard);
            FocusLater(TxtEntryAmount);
        }

        private void EntryKind_Checked(object sender, RoutedEventArgs e)
        {
            if (_settingKind || !IsLoaded || EntryEditorCard.Visibility != Visibility.Visible) return;
            UpdateEntryKind();
            ValidateEntry();
        }

        private void UpdateEntryKind()
        {
            var kind = EntryKind;
            bool isEdit = _editingEntry != null;
            TxtEntryTitle.Text = (isEdit ? "Edit " : string.Empty) + (kind == DebtEntryKind.Payment ? (isEdit ? "payment" : "Record a payment")
                : kind == DebtEntryKind.Charge ? (isEdit ? "charge" : "Add a charge") : (isEdit ? "interest / fee" : "Add interest or a fee"));
            TxtEntrySubtitle.Text = kind == DebtEntryKind.Payment ? "Lowers what you owe."
                : kind == DebtEntryKind.Charge ? "A new purchase on the card, or more money borrowed - raises what you owe."
                : "Interest or a fee the lender added - raises what you owe.";
            PanelEntryAccount.Visibility = kind == DebtEntryKind.Interest ? Visibility.Collapsed : Visibility.Visible;
            LblEntryAccount.Text = kind == DebtEntryKind.Payment ? "Paid from account" : "Cash received into account (leave empty for card purchases)";
            BtnEntryConfirm.Style = (Style)FindResource(kind == DebtEntryKind.Payment ? "SuccessButtonStyle" : "PrimaryButtonStyle");
        }

        private void EntryEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded && EntryEditorCard.Visibility == Visibility.Visible) ValidateEntry();
        }

        private DebtEntry ValidateEntry()
        {
            BtnEntryConfirm.IsEnabled = false;
            var debt = CmbEntryDebt.SelectedItem as Debt;
            if (debt == null) { SetMessage(TxtEntryValidation, "Pick the debt.", false); return null; }
            if (!TryAmount(TxtEntryAmount.Text, out var amount)) { SetMessage(TxtEntryValidation, "The amount isn't a valid number.", true); return null; }
            if (amount <= 0m) { SetMessage(TxtEntryValidation, "Enter the amount.", false); return null; }

            var kind = EntryKind;
            var details = new DebtEntry
            {
                DebtId = debt.Id,
                Kind = kind,
                Amount = amount,
                Date = DpEntryDate.SelectedDate ?? default,
                AccountId = kind == DebtEntryKind.Interest ? null : AccountPicker.SelectedId(CmbEntryAccount),
                Note = TxtEntryNote.Text
            };
            var error = _debts.ValidateEntry(details, _editingEntry);
            if (error != null) { SetMessage(TxtEntryValidation, error, true); return null; }

            var before = _debts.BalanceExcluding(debt, _editingEntry);
            var after = before + details.SignedAmount;
            var account = AccountManager.Instance.Find(details.AccountId);
            SetMessage(TxtEntryValidation, $"{debt.Name}: {before.ToMoney()} -> {after.ToMoney()}"
                + (after <= 0m ? " - paid off!" : string.Empty)
                + (account != null ? (kind == DebtEntryKind.Payment ? $" · from {account.Name}" : $" · into {account.Name}") : string.Empty), false);
            BtnEntryConfirm.IsEnabled = true;
            return details;
        }

        private void BtnEntryConfirm_Click(object sender, RoutedEventArgs e) => SaveEntry();

        private void SaveEntry()
        {
            var details = ValidateEntry();
            if (details == null) return;
            var debt = _debts.Find(details.DebtId);
            try
            {
                if (_editingEntry == null) _debts.AddEntry(details);
                else _debts.UpdateEntry(_editingEntry, details);
            }
            catch (Exception ex)
            {
                SetMessage(TxtEntryValidation, $"Couldn't save: {ex.Message}", true);
                return;
            }
            CloseOverlay();
            Reload(debt);
        }

        // ================================================================ remove

        private void BtnDeleteDebt_Click(object sender, RoutedEventArgs e)
        {
            var debt = Selected;
            if (debt == null) return;
            _pendingDelete = debt;
            int count = _debts.EntriesFor(debt).Count();
            TxtDeleteTitle.Text = $"Remove {debt.Name}?";
            TxtDeleteMessage.Text = (debt.IsPaidOff ? $"{debt.Name} is paid off." : $"{debt.Name} still has {debt.Balance.ToMoney()} owed.")
                + (count > 0 ? $" Its {count} payment(s) and charge(s) will be removed too - and taken off any linked account's history." : string.Empty);
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnEntryDelete_Click(object sender, RoutedEventArgs e)
        {
            var entry = _editingEntry;
            if (entry == null) return;
            _pendingDelete = entry;
            TxtDeleteTitle.Text = "Remove this entry?";
            TxtDeleteMessage.Text = $"{entry.KindLabel} of {entry.Amount.ToMoney()} on {entry.Date.ToDateText()} will be removed.";
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var target = _pendingDelete;
            Debt keep = null;
            try
            {
                if (target is Debt debt) _debts.DeleteDebt(debt);
                else if (target is DebtEntry entry) { keep = entry.Debt; _debts.DeleteEntry(entry); }
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Reload(keep);
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var doc = new ExportDocument { Title = "Debts", Subtitle = $"As of {DateTime.Today.ToDateText()}" };
            var t = doc.AddSection("Debts");
            t.AddColumn("Debt", ExportKind.Text, 1.5).AddColumn("Type", ExportKind.Text, 1).AddColumn("Lender", ExportKind.Text, 1.1)
             .AddColumn("Balance", ExportKind.Money, 1).AddColumn("Interest %", ExportKind.Percent, 0.7).AddColumn("Minimum", ExportKind.Money, 0.9)
             .AddColumn("Next due", ExportKind.Date, 0.9).AddColumn("Paid so far", ExportKind.Money, 1);
            var list = DataGridDebts.Items.OfType<Debt>().ToList();
            foreach (var d in list)
                t.AddRow(d.Name, d.KindLabel, d.Lender, d.Balance, d.InterestRate, d.MinimumPayment, d.NextDueDate, d.Paid);
            t.Totals = new object[] { "Total", null, null, list.Sum(d => Math.Max(0m, d.Balance)), null, list.Where(d => !d.IsPaidOff).Sum(d => d.MinimumPayment), null, list.Sum(d => d.Paid) };

            if (!TryAmount(TxtExtra.Text, out var extra)) extra = 0m;
            var open = _debts.Open.ToList();
            if (open.Count > 0)
            {
                foreach (var strategy in new[] { PayoffStrategy.Avalanche, PayoffStrategy.Snowball })
                {
                    var plan = DebtPlanner.Simulate(open, extra, strategy, DateTime.Today);
                    var s = doc.AddSection(strategy == PayoffStrategy.Avalanche
                        ? $"Payoff plan: highest interest first ({plan.MonthlyBudget.ToMoney()} a month)"
                        : $"Payoff plan: smallest balance first ({plan.MonthlyBudget.ToMoney()} a month)");
                    s.AddColumn("#", ExportKind.Number, 0.4).AddColumn("Debt", ExportKind.Text, 1.6).AddColumn("Paid off", ExportKind.Text, 1)
                     .AddColumn("Interest paid", ExportKind.Money, 1);
                    foreach (var r in plan.Debts)
                        s.AddRow(r.Order, r.Debt.Name, r.PaidOffDate?.ToString("MMM yyyy") ?? "-", r.InterestPaid);
                    s.Totals = new object[] { null, plan.Finishes ? $"Debt-free {plan.DebtFreeDate:MMMM yyyy}" : "Doesn't finish", null, plan.TotalInterest };
                }
            }
            return doc;
        }
    }
}
