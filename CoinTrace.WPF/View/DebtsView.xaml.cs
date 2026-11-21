using System;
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
    /// Interaction logic for DebtsView.xaml
    ///
    /// Debts you owe (the reverse of lending): each has a starting balance, and
    /// payments / new charges / interest move it. A payment can come out of an
    /// account. The sidebar's payoff planner compares paying the smallest balance
    /// first (snowball) with the highest interest first (avalanche) - see DebtPlanner.
    /// All data work goes through <see cref="DebtManager"/>; this file only drives the UI.
    /// </summary>
    public partial class DebtsView : UserControl
    {
        private static string T(string key) => Loc.Get("Str_Debt_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Debt_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private readonly DebtManager _debts = DebtManager.Instance;
        private readonly ListCollectionView _debtsView;
        private readonly ListCollectionView _entriesView;

        private Debt _editingDebt;
        private DebtEntry _editingEntry;
        private object _pendingDelete;   // Debt or DebtEntry
        private bool _settingKind;

        public DebtsView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridDebts, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditDebt),
                GridMenu.FromButton(T("Pay"), "CashMinus", BtnPay),
                GridMenu.FromButton(T("Charge"), "CashPlus", BtnCharge),
                GridMenu.Divider(),
                GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteDebt)
            });
            GridMenu.Attach(DataGridEntries, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditEntry),
                GridMenu.FromButton(T("RemoveEntry"), "DeleteOutline", BtnDeleteEntry)
            });

            _debtsView = new ListCollectionView(_debts.Debts) { Filter = item => DebtManager.Matches(item as Debt, CurrentFilter()) };
            // Still owed first (biggest on top), paid-off debts last.
            _debtsView.SortDescriptions.Add(new SortDescription(nameof(Debt.IsPaidOff), ListSortDirection.Ascending));
            _debtsView.SortDescriptions.Add(new SortDescription(nameof(Debt.Balance), ListSortDirection.Descending));
            DataGridDebts.ItemsSource = _debtsView;

            _entriesView = new ListCollectionView(_debts.Entries) { Filter = FilterEntry };
            _entriesView.SortDescriptions.Add(new SortDescription(nameof(DebtEntry.Date), ListSortDirection.Descending));
            _entriesView.SortDescriptions.Add(new SortDescription(nameof(DebtEntry.Id), ListSortDirection.Descending));
            DataGridEntries.ItemsSource = _entriesView;

            CmbDebtKind.ItemsSource = DebtKinds.All;

            Loaded += (s, e) => Reload();

            _viewConstructed = true;
        }

        private Debt Selected => DataGridDebts.SelectedItem as Debt;
        private DebtEntry SelectedEntry => DataGridEntries.SelectedItem as DebtEntry;

        // ================================================================ load

        /// <summary>Re-works every balance, then redraws.</summary>
        private void Reload(Debt select = null)
        {
            Finance.Refresh();
            RefreshAll(select);
            if (Finance.LastErrors.Count > 0)
                TxtHeaderHint.Text = T("LoadErrors", string.Join("; ", Finance.LastErrors));
        }

        // ================================================================ filter + summary

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private DebtFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return DebtFilter.None;

            DebtKind? kind = Enum.TryParse((CmbKindFilter.SelectedItem as ComboBoxItem)?.Tag as string, out DebtKind k) ? k : (DebtKind?)null;
            Enum.TryParse((CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as string, out DebtStatusFilter status);
            return new DebtFilter(TxtSearch.Text, kind, status);
        }

        private bool FilterEntry(object item)
            => item is DebtEntry entry && Selected != null && entry.DebtId == Selected.Id;

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed || !IsLoaded) return;
            RefreshAll();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbKindFilter.SelectedIndex = 0;
            CmbStatusFilter.SelectedIndex = 0;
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

        private void RefreshAll(Debt select = null)
        {
            var selected = select ?? DataGridDebts.SelectedItem;

            _debtsView.Refresh();   // re-sorts too (balances and status change as money moves)

            if (selected != null && _debtsView.Contains(selected))
                DataGridDebts.SelectedItem = selected;
            else if (DataGridDebts.SelectedItem == null && _debtsView.Count > 0)
                DataGridDebts.SelectedIndex = 0;

            var visible = _debtsView.Cast<Debt>().ToList();
            var summary = _debts.Summarize(visible);
            int total = summary.Total;

            SetText(TxtDebtCount, summary.Shown == total ? total.ToString() : T("CountOf", summary.Shown, total));
            SetText(TxtListOwed, summary.Owed.ToMoney());
            TxtSummaryScope.Text = summary.Shown == total ? T("SummaryAll") : T("SummaryFiltered", summary.Shown, total);
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumOwed, summary.Owed.ToMoney());
            SetText(TxtSumMinimum, summary.Minimums.ToMoney());
            SetText(TxtSumPaidMonth, summary.PaidThisMonth.ToMoney());
            SetText(TxtSumOpen, T("SumOpenOf", summary.StillOwed, summary.Shown));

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
            UpdatePlan();
        }

        private void RefreshHistory()
        {
            var selectedEntry = DataGridEntries.SelectedItem;
            _entriesView.Refresh();
            if (selectedEntry != null && _entriesView.Contains(selectedEntry))
                DataGridEntries.SelectedItem = selectedEntry;

            var debt = Selected;
            if (debt == null)
            {
                TxtEntriesTitle.Text = T("HistorySelect");
                return;
            }

            int count = _entriesView.Count;
            TxtEntriesTitle.Text = count == 0 ? T("HistoryNone", debt.Name, debt.OpeningBalance.ToMoney(), debt.StartDate.ToDateText())
                : count == 1 ? T("HistoryOne", debt.Name)
                : T("HistoryMany", debt.Name, count);
        }

        // ================================================================ grids

        private void DataGridDebts_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_viewConstructed) return;
            RefreshHistory();
            UpdateSelectionState();
        }

        private void DataGridEntries_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_viewConstructed) return;
            UpdateSelectionState();
        }

        private void DataGridDebts_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RowItem(DataGridDebts, e) is Debt debt) OpenDebt(debt);
        }

        private void DataGridEntries_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RowItem(DataGridEntries, e) is DebtEntry entry) OpenEntry(entry, entry.Kind);
        }

        private static object RowItem(DataGrid grid, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            return source != null && ItemsControl.ContainerFromElement(grid, source) is DataGridRow row ? row.Item : null;
        }

        private void UpdateSelectionState()
        {
            var debt = Selected;
            bool has = debt != null;
            BtnPay.IsEnabled = has && !debt.IsPaidOff;
            BtnCharge.IsEnabled = has;
            BtnEditDebt.IsEnabled = has;
            BtnDeleteDebt.IsEnabled = has;

            bool hasEntry = SelectedEntry != null;
            BtnEditEntry.IsEnabled = hasEntry;
            BtnDeleteEntry.IsEnabled = hasEntry;

            if (!has)
            {
                TxtHeaderHint.Text = T("HeaderHintDefault");
                return;
            }

            TxtHeaderHint.Text = debt.IsPaidOff
                ? T("HintPaidOff", debt.Name, debt.Paid.ToMoney())
                : T("HintOwed", debt.Name, debt.Balance.ToMoney())
                  + (debt.NextDueDate.HasValue ? T("HintNextDue", debt.NextDueDate.ToDateText()) : string.Empty)
                  + (debt.MinimumPayment > 0m ? T("HintMinimum", debt.MinimumPayment.ToMoney()) : string.Empty)
                  + (debt.LastPaymentDate.HasValue ? T("HintLastPaid", debt.LastPaymentDate.ToDateText()) : string.Empty);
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

        private static string ProblemText(DebtPlanner.Plan plan)
        {
            switch (plan.Problem)
            {
                case PlanProblem.NoBudget: return T("Problem_NoBudget");
                case PlanProblem.InterestOnly: return T("Problem_InterestOnly", plan.MonthlyBudget.ToMoney());
                case PlanProblem.TooLong: return T("Problem_TooLong", plan.MonthlyBudget.ToMoney(), DebtPlanner.MaxMonths / 12);
                default: return string.Empty;
            }
        }

        private void UpdatePlan()
        {
            if (!TryAmount(TxtExtra.Text, out var extra)) extra = 0m;
            var open = _debts.Open.ToList();
            if (open.Count == 0)
            {
                TxtSnowDate.Text = TxtAvalDate.Text = "-";
                TxtSnowDetail.Text = TxtAvalDetail.Text = string.Empty;
                TxtPlanAdvice.Text = _debts.Debts.Count == 0 ? string.Empty : T("AdviceFree");
                ListPlanOrder.ItemsSource = null;
                return;
            }

            var today = DateTime.Today;
            var snow = DebtPlanner.Simulate(open, extra, PayoffStrategy.Snowball, today);
            var aval = DebtPlanner.Simulate(open, extra, PayoffStrategy.Avalanche, today);
            Show(snow, TxtSnowDate, TxtSnowDetail);
            Show(aval, TxtAvalDate, TxtAvalDetail);

            if (!snow.Finishes || !aval.Finishes)
                TxtPlanAdvice.Text = ProblemText(snow.Problem != PlanProblem.None ? snow : aval);
            else if (open.Count == 1)
                TxtPlanAdvice.Text = T("AdviceOne", snow.MonthlyBudget.ToMoney(), DebtPlanner.Duration(snow.Months));
            else
            {
                decimal saved = snow.TotalInterest - aval.TotalInterest;
                TxtPlanAdvice.Text = saved > 0.5m ? T("AdviceAval", saved.ToMoney()) : T("AdviceSame");
            }

            var chosen = RbOrderSnow.IsChecked == true ? snow : aval;
            ListPlanOrder.ItemsSource = chosen.Debts;
        }

        private static void Show(DebtPlanner.Plan plan, TextBlock date, TextBlock detail)
        {
            if (!plan.Finishes)
            {
                date.Text = T("PlanNever");
                detail.Text = T("PlanDetailNever", plan.MonthlyBudget.ToMoney());
                return;
            }
            date.Text = plan.DebtFreeDate?.ToString("MMMM yyyy") ?? "-";
            detail.Text = T("PlanDetail", DebtPlanner.Duration(plan.Months), plan.TotalInterest.ToMoney(), plan.MonthlyBudget.ToMoney());
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => DebtEditorCard.Visibility == Visibility.Visible
            || EntryEditorCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            DebtEditorCard.Visibility = card == DebtEditorCard ? Visibility.Visible : Visibility.Collapsed;
            EntryEditorCard.Visibility = card == EntryEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
            DebtEditorCard.Visibility = Visibility.Collapsed;
            EntryEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingDebt = null;
            _editingEntry = null;
            _pendingDelete = null;
            DataGridDebts.Focus();
        }

        private void FocusLater(IInputElement element) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();
        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void DebtsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                if (e.Key == Key.Delete)
                {
                    if (DataGridEntries.IsKeyboardFocusWithin && SelectedEntry != null)
                    {
                        OpenDeleteEntry(SelectedEntry);
                        e.Handled = true;
                    }
                    else if (DataGridDebts.IsKeyboardFocusWithin && Selected != null)
                    {
                        OpenDeleteDebt(Selected);
                        e.Handled = true;
                    }
                }
                return;
            }

            if (e.Key == Key.Escape) { CloseOverlay(); e.Handled = true; return; }

            // Enter confirms - except in multi-line notes, open dropdowns, date boxes or on a
            // focused button. The delete card is left out: Enter presses the focused button (Cancel).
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

        // ================================================================ helpers

        private static bool TryAmount(string text, out decimal value)
        {
            var raw = (text ?? string.Empty).Trim();
            value = 0m;
            if (raw.Length == 0) return true;
            return (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                    || decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) && value >= 0m;
        }

        private static string FormatInput(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);

        /// <summary>Message line under a form; the colour is a theme token so it follows Light/Dark.</summary>
        private static void SetMessage(TextBlock target, string message, string brushKey = null)
        {
            target.Text = message;
            target.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "SidebarTextMuted");
        }

        private static string IssueText(DebtIssue issue)
        {
            return issue.Error == DebtError.NameTooLong
                ? T("Err_" + issue.Error, issue.Arg)
                : T("Err_" + issue.Error);
        }

        private static string IssueText(DebtEntryIssue issue)
        {
            switch (issue.Error)
            {
                case DebtEntryError.DateBeforeStart: return T("EntryErr_DateBeforeStart", ((DateTime)issue.Arg).ToDateText());
                case DebtEntryError.AlreadyPaid:
                case DebtEntryError.NoteTooLong: return T("EntryErr_" + issue.Error, issue.Arg);
                case DebtEntryError.AmountTooHigh: return T("EntryErr_AmountTooHigh", ((decimal)issue.Arg).ToMoney(), issue.Arg2);
                default: return T("EntryErr_" + issue.Error);
            }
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
            TxtDebtTitle.Text = isEdit ? T("EditTitle") : T("NewTitle");
            TxtDebtSubtitle.Text = isEdit ? T("EditSubtitle", debt.DisplayId, debt.Balance.ToMoney()) : T("NewSubtitle");
            BtnDebtConfirm.Content = isEdit ? Loc.Get("Str_Common_Save") : Loc.Get("Str_Common_Add");

            TxtDebtName.Text = debt?.Name ?? string.Empty;
            CmbDebtKind.SelectedItem = DebtKinds.For(debt?.Kind ?? DebtKind.CreditCard);
            TxtDebtLender.Text = debt?.Lender ?? string.Empty;
            TxtDebtBalance.Text = isEdit ? FormatInput(debt.OpeningBalance) : string.Empty;
            DpDebtStart.SelectedDate = debt?.StartDate ?? DateTime.Today;
            TxtDebtRate.Text = isEdit && debt.InterestRate > 0m ? FormatInput(debt.InterestRate) : string.Empty;
            TxtDebtMinimum.Text = isEdit && debt.MinimumPayment > 0m ? FormatInput(debt.MinimumPayment) : string.Empty;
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
                SetMessage(TxtDebtValidation, T("ValAmounts"), "SidebarErrorFg");
                return null;
            }
            int dueDay = 0;
            var dueText = (TxtDebtDueDay.Text ?? string.Empty).Trim();
            if (dueText.Length > 0 && (!int.TryParse(dueText, out dueDay) || dueDay < 1 || dueDay > 31))
            {
                SetMessage(TxtDebtValidation, T("ValDueDay"), "SidebarErrorFg");
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtDebtBalance.Text) && _editingDebt == null)
            {
                SetMessage(TxtDebtValidation, string.IsNullOrWhiteSpace(TxtDebtName.Text) ? T("ValPrompt") : T("ValEnterBalance"));
                return null;
            }

            var details = new Debt
            {
                Name = TxtDebtName.Text,
                Kind = (CmbDebtKind.SelectedItem as DebtKinds.Info)?.Kind ?? DebtKind.Other,
                Lender = TxtDebtLender.Text,
                OpeningBalance = balance,
                StartDate = DpDebtStart.SelectedDate ?? default,
                InterestRate = rate,
                MinimumPayment = minimum,
                DueDay = dueDay,
                Notes = TxtDebtNotes.Text
            };
            var issue = _debts.CheckDebt(details);
            if (issue.Error != DebtError.None)
            {
                // An empty name is just "not filled in yet" - no red.
                SetMessage(TxtDebtValidation, IssueText(issue), issue.Error == DebtError.NameRequired ? null : "SidebarErrorFg");
                return null;
            }

            string hint = rate > 0m ? T("HintRate", rate.ToString("0.##"), (balance * rate / 100m / 12m).ToMoney(), balance.ToMoney()) : T("HintNoInterest");
            if (minimum > 0m && rate > 0m && minimum <= balance * rate / 100m / 12m)
                hint += T("HintMinTooLow");
            SetMessage(TxtDebtValidation, hint);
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
                SetMessage(TxtDebtValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }
            CloseOverlay();
            Reload(saved);
        }

        // ================================================================ entries

        private void BtnPay_Click(object sender, RoutedEventArgs e) => OpenEntry(null, DebtEntryKind.Payment);
        private void BtnCharge_Click(object sender, RoutedEventArgs e) => OpenEntry(null, DebtEntryKind.Charge);

        private void BtnEditEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null) OpenEntry(SelectedEntry, SelectedEntry.Kind);
        }

        private void BtnDeleteEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null) OpenDeleteEntry(SelectedEntry);
        }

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
            TxtEntryAmount.Text = isEdit ? FormatInput(entry.Amount)
                : kind == DebtEntryKind.Payment && debt != null && debt.MinimumPayment > 0m ? FormatInput(Math.Min(debt.MinimumPayment, debt.Balance))
                : string.Empty;
            DpEntryDate.SelectedDate = entry?.Date ?? DateTime.Today;
            var lastAccount = _debts.Entries.Where(x => x.Kind == DebtEntryKind.Payment && x.AccountId.HasValue).OrderByDescending(x => x.Id).FirstOrDefault()?.AccountId;
            var linked = debt == null ? null : AccountManager.Instance.ForDebt(debt.Id);
            AccountPicker.Fill(CmbEntryAccount, isEdit ? entry.AccountId
                : linked != null && !linked.IsArchived ? linked.Id
                : kind == DebtEntryKind.Payment ? lastAccount : null);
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
            string name = kind == DebtEntryKind.Payment ? "Pay" : kind == DebtEntryKind.Charge ? "Charge" : "Interest";
            TxtEntryTitle.Text = T((_editingEntry != null ? "EntryEdit" : "EntryTitle") + name);
            TxtEntrySubtitle.Text = T("EntrySub" + name);
            PanelEntryAccount.Visibility = kind == DebtEntryKind.Interest ? Visibility.Collapsed : Visibility.Visible;
            LblEntryAccount.Text = T(kind == DebtEntryKind.Payment ? "FieldAccountPay" : "FieldAccountCharge");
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
            if (debt == null) { SetMessage(TxtEntryValidation, T("ValPickDebt")); return null; }
            if (!TryAmount(TxtEntryAmount.Text, out var amount)) { SetMessage(TxtEntryValidation, T("ValAmountInvalid"), "SidebarErrorFg"); return null; }
            if (amount <= 0m) { SetMessage(TxtEntryValidation, T("ValEnterAmount")); return null; }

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
            var issue = _debts.CheckEntry(details, _editingEntry);
            if (issue.Error != DebtEntryError.None) { SetMessage(TxtEntryValidation, IssueText(issue), "SidebarErrorFg"); return null; }

            var before = _debts.BalanceExcluding(debt, _editingEntry);
            var after = before + details.SignedAmount;
            var account = AccountManager.Instance.Find(details.AccountId);
            SetMessage(TxtEntryValidation, T("PreviewLine", debt.Name, before.ToMoney(), after.ToMoney())
                + (after <= 0m ? T("PreviewPaidOff") : string.Empty)
                + (account != null ? T(kind == DebtEntryKind.Payment ? "PreviewFrom" : "PreviewInto", account.Name) : string.Empty));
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
                SetMessage(TxtEntryValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }
            CloseOverlay();
            Reload(debt);
        }

        // ================================================================ remove

        private void BtnDeleteDebt_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) OpenDeleteDebt(Selected);
        }

        private void OpenDeleteDebt(Debt debt)
        {
            _pendingDelete = debt;
            int count = _debts.EntriesFor(debt).Count();
            TxtDeleteTitle.Text = T("DeleteTitle", debt.Name);
            TxtDeleteMessage.Text = (debt.IsPaidOff ? T("DeleteMsgPaid", debt.Name) : T("DeleteMsgOwed", debt.Name, debt.Balance.ToMoney()))
                + (count > 0 ? T("DeleteMsgEntries", count) : string.Empty);
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnEntryDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_editingEntry != null) OpenDeleteEntry(_editingEntry);
        }

        private void OpenDeleteEntry(DebtEntry entry)
        {
            _pendingDelete = entry;
            TxtDeleteTitle.Text = T("DeleteEntryTitle");
            TxtDeleteMessage.Text = T("DeleteEntryMsg", entry.KindLabel, entry.Amount.ToMoney(), entry.Date.ToDateText());
            TxtDeleteError.Visibility = Visibility.Collapsed;
            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var target = _pendingDelete;
            Debt keep = null;

            // Copies to put it back with (taken before the delete).
            Debt debtBackup = (target as Debt)?.Clone();
            var debtEntries = target is Debt d0
                ? _debts.Entries.Where(en => en.DebtId == d0.Id).Select(en => en.Clone()).OrderBy(en => en.Date).ThenBy(en => en.Id).ToList()
                : null;
            DebtEntry entryBackup = (target as DebtEntry)?.Clone();
            string removedName = (target as Debt)?.Name ?? (target as DebtEntry)?.Debt?.Name ?? string.Empty;

            try
            {
                if (target is Debt debt) _debts.DeleteDebt(debt);
                else if (target is DebtEntry entry) { keep = entry.Debt; _debts.DeleteEntry(entry); }
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }
            CloseOverlay();
            Reload(keep);

            // Undo: a deleted debt comes back as a new debt with its whole history; a deleted entry is added again.
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", removedName), () =>
            {
                Debt restored = null;
                try
                {
                    if (debtBackup != null)
                    {
                        restored = _debts.AddDebt(debtBackup);
                        foreach (var entry in debtEntries)
                        {
                            entry.DebtId = restored.Id;
                            _debts.AddEntry(entry);
                        }
                    }
                    else if (entryBackup != null)
                    {
                        _debts.AddEntry(entryBackup);
                        restored = _debts.Debts.FirstOrDefault(x => x.Id == entryBackup.DebtId);
                    }
                }
                catch (Exception ex)
                {
                    AppDialog.Show(Window.GetWindow(this), T("CouldntRemove", ex.Message), T("Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                Reload(restored);
            });
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var rows = _debtsView.Cast<Debt>().ToList();
            var scope = (rows.Count == _debts.Debts.Count ? T("SummaryAll") : T("SummaryFiltered", rows.Count, _debts.Debts.Count))
                + "  ·  " + DateTime.Today.ToDateText();
            if (!TryAmount(TxtExtra.Text, out var extra)) extra = 0m;
            return _debts.BuildExport(rows, extra, scope, Loc.Get);
        }
    }
}
