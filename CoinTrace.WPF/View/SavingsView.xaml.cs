using System;
using System.Collections.Generic;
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
    /// Interaction logic for SavingsView.xaml
    ///
    /// Savings goals (top grid) and the history of the selected goal (bottom
    /// grid). All data work goes through <see cref="SavingsManager"/>, which
    /// recomputes each goal's Saved from its history. This file only drives
    /// the UI: filters, summary, and three dialogs (goal, add/withdraw money,
    /// remove) sharing one scrim - click outside or Esc to close.
    /// </summary>
    public partial class SavingsView : UserControl
    {
        private static string T(string key) => Loc.Get("Str_Savings_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Savings_" + key, args);

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private readonly SavingsManager _savings = SavingsManager.Instance;
        private readonly ListCollectionView _goalsView;
        private readonly ListCollectionView _entriesView;

        private SavingsGoal _editingGoal;        // goal dialog: null = New Goal
        private SavingsEntry _editingEntry;      // money dialog: null = new entry
        private SavingsGoal _pendingDeleteGoal;
        private SavingsEntry _pendingDeleteEntry;

        // Goal name follows the type ("Travel", "Car"...) until the user types their own.
        private string _autoName = string.Empty;
        private bool _settingName;

        public SavingsView()
        {
            InitializeComponent();

            GridMenu.Attach(DataGridGoals, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditGoal),
                GridMenu.FromButton(T("AddMoney"), "CashPlus", BtnAddMoney),
                GridMenu.FromButton(T("Withdraw"), "CashMinus", BtnWithdraw),
                GridMenu.Divider(),
                GridMenu.FromButton(T("Remove"), "DeleteOutline", BtnDeleteGoal)
            });
            GridMenu.Attach(DataGridEntries, _ => new Control[]
            {
                GridMenu.FromButton(Loc.Get("Str_Common_Edit"), "PencilOutline", BtnEditEntry),
                GridMenu.FromButton(Loc.Get("Str_Common_Delete"), "DeleteOutline", BtnDeleteEntry)
            });

            _goalsView = new ListCollectionView(_savings.Goals) { Filter = item => SavingsManager.Matches(item as SavingsGoal, CurrentFilter()) };
            // Still saving first (closest to done on top), reached goals last.
            _goalsView.SortDescriptions.Add(new SortDescription(nameof(SavingsGoal.IsReached), ListSortDirection.Ascending));
            _goalsView.SortDescriptions.Add(new SortDescription(nameof(SavingsGoal.Percent), ListSortDirection.Descending));
            DataGridGoals.ItemsSource = _goalsView;

            _entriesView = new ListCollectionView(_savings.Entries) { Filter = FilterEntry };
            _entriesView.SortDescriptions.Add(new SortDescription(nameof(SavingsEntry.Date), ListSortDirection.Descending));
            _entriesView.SortDescriptions.Add(new SortDescription(nameof(SavingsEntry.Id), ListSortDirection.Descending));
            DataGridEntries.ItemsSource = _entriesView;

            CmbGoalType.ItemsSource = SavingsGoalTypes.All;
            CmbMoneyGoal.ItemsSource = _savings.Goals;

            Loaded += SavingsView_Loaded;
            Unloaded += SavingsView_Unloaded;

            _viewConstructed = true;
        }

        private SavingsGoal SelectedGoal => DataGridGoals.SelectedItem as SavingsGoal;
        private SavingsEntry SelectedEntry => DataGridEntries.SelectedItem as SavingsEntry;

        // ================================================================ load

        private void SavingsView_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _savings.EnsureLoaded();
            }
            catch (Exception ex)
            {
                AppDialog.Show(T("LoadFailed", ex.Message), T("Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _savings.Goals.CollectionChanged -= Data_CollectionChanged;
            _savings.Goals.CollectionChanged += Data_CollectionChanged;
            _savings.Entries.CollectionChanged -= Data_CollectionChanged;
            _savings.Entries.CollectionChanged += Data_CollectionChanged;

            RefreshAll();
        }

        private void SavingsView_Unloaded(object sender, RoutedEventArgs e)
        {
            _savings.Goals.CollectionChanged -= Data_CollectionChanged;
            _savings.Entries.CollectionChanged -= Data_CollectionChanged;
        }

        private void Data_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshAll();

        // ================================================================ filter + summary

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private SavingsFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return SavingsFilter.None;

            Enum.TryParse((CmbStatusFilter.SelectedItem as ComboBoxItem)?.Tag as string, out SavingsStatusFilter status);
            return new SavingsFilter(TxtSearch.Text, status);
        }

        private bool FilterEntry(object item)
            => item is SavingsEntry entry && SelectedGoal != null && entry.GoalId == SelectedGoal.Id;

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed || !IsLoaded) return;
            RefreshAll();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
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

        private void RefreshAll()
        {
            var selected = DataGridGoals.SelectedItem;

            _goalsView.Refresh();   // re-sorts too (Percent / Reached change as money moves)

            if (selected != null && _goalsView.Contains(selected))
                DataGridGoals.SelectedItem = selected;

            var visible = _goalsView.Cast<SavingsGoal>().ToList();
            var summary = _savings.Summarize(visible);
            int total = summary.Total;

            SetText(TxtGoalCount, summary.Shown == total ? total.ToString() : T("CountOf", summary.Shown, total));
            SetText(TxtListSaved, summary.Saved.ToMoney());
            TxtSummaryScope.Text = summary.Shown == total ? T("SummaryAll") : T("SummaryFiltered", summary.Shown, total);
            SetText(TxtSumCount, summary.Shown.ToString());
            SetText(TxtSumTarget, summary.Target.ToMoney());
            SetText(TxtSumSaved, summary.Saved.ToMoney());
            SetText(TxtSumLeft, summary.Left.ToMoney());
            SetText(TxtSumReached, T("SumReachedOf", summary.Reached, summary.Shown));

            BarOverall.Value = summary.OverallPercent;
            TxtOverallPercent.Text = T("OverallPercent", summary.OverallPercent.ToString("0.#"));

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
            var selectedEntry = DataGridEntries.SelectedItem;
            _entriesView.Refresh();
            if (selectedEntry != null && _entriesView.Contains(selectedEntry))
                DataGridEntries.SelectedItem = selectedEntry;

            var goal = SelectedGoal;
            if (goal == null)
            {
                TxtHistoryTitle.Text = T("HistorySelect");
            }
            else
            {
                int count = _entriesView.Count;
                TxtHistoryTitle.Text = count == 0
                    ? T("HistoryNone", goal.Name)
                    : count == 1 ? T("HistoryOne", goal.Name, goal.Saved.ToMoney())
                    : T("HistoryMany", goal.Name, count, goal.Saved.ToMoney());
            }
        }

        // ================================================================ grids

        private void DataGridGoals_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshHistory();
            UpdateSelectionState();
        }

        private void DataGridEntries_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateSelectionState();

        private void DataGridGoals_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RowItem(DataGridGoals, e) is SavingsGoal goal) OpenGoalEditor(goal);
        }

        private void DataGridEntries_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RowItem(DataGridEntries, e) is SavingsEntry entry) OpenMoney(entry.Goal, entry.Kind, entry);
        }

        private static object RowItem(DataGrid grid, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            return source != null && ItemsControl.ContainerFromElement(grid, source) is DataGridRow row ? row.Item : null;
        }

        private void UpdateSelectionState()
        {
            var goal = SelectedGoal;
            bool hasGoal = goal != null;

            BtnEditGoal.IsEnabled = hasGoal;
            BtnDeleteGoal.IsEnabled = hasGoal;
            BtnAddMoney.IsEnabled = hasGoal;
            BtnWithdraw.IsEnabled = hasGoal && goal.Saved > 0m;

            bool hasEntry = SelectedEntry != null;
            BtnEditEntry.IsEnabled = hasEntry;
            BtnDeleteEntry.IsEnabled = hasEntry;

            if (!hasGoal)
                TxtHeaderHint.Text = T("HeaderHintDefault");
            else if (goal.IsReached)
                TxtHeaderHint.Text = T("HintReached", goal.Name, goal.Saved.ToMoney(), goal.TargetAmount.ToMoney());
            else
                TxtHeaderHint.Text = T("HintProgress", goal.Name, goal.Saved.ToMoney(), goal.TargetAmount.ToMoney(), goal.Percent.ToString("0.#"), goal.PaceText.ToLowerInvariant());
        }

        private void SelectGoal(SavingsGoal goal)
        {
            if (goal == null || !_goalsView.Contains(goal)) return;
            DataGridGoals.SelectedItem = goal;
            DataGridGoals.ScrollIntoView(goal);
        }

        // ================================================================ header buttons

        private void BtnAddGoal_Click(object sender, RoutedEventArgs e) => OpenGoalEditor(null);

        private void BtnEditGoal_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedGoal != null) OpenGoalEditor(SelectedGoal);
        }

        private void BtnDeleteGoal_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedGoal != null) OpenDeleteGoal(SelectedGoal);
        }

        private void BtnAddMoney_Click(object sender, RoutedEventArgs e) => OpenMoney(SelectedGoal, SavingsEntryKind.Deposit, null);

        private void BtnWithdraw_Click(object sender, RoutedEventArgs e) => OpenMoney(SelectedGoal, SavingsEntryKind.Withdrawal, null);

        private void BtnEditEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null) OpenMoney(SelectedEntry.Goal, SelectedEntry.Kind, SelectedEntry);
        }

        private void BtnDeleteEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null) OpenDeleteEntry(SelectedEntry);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => GoalEditorCard.Visibility == Visibility.Visible
            || MoneyCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            GoalEditorCard.Visibility = card == GoalEditorCard ? Visibility.Visible : Visibility.Collapsed;
            MoneyCard.Visibility = card == MoneyCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
            GoalEditorCard.Visibility = Visibility.Collapsed;
            MoneyCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            _editingGoal = null;
            _editingEntry = null;
            _pendingDeleteGoal = null;
            _pendingDeleteEntry = null;
            DataGridGoals.Focus();
        }

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void SavingsView_PreviewKeyDown(object sender, KeyEventArgs e)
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
                    else if (DataGridGoals.IsKeyboardFocusWithin && SelectedGoal != null)
                    {
                        OpenDeleteGoal(SelectedGoal);
                        e.Handled = true;
                    }
                }
                return;
            }

            if (e.Key == Key.Escape)
            {
                CloseOverlay();
                e.Handled = true;
                return;
            }

            // Enter confirms - except in multi-line notes, open dropdowns, date boxes or on a
            // focused button. The delete card is left out: Enter presses the focused button (Cancel).
            if (e.Key != Key.Enter || Keyboard.FocusedElement is Button) return;

            if (GoalEditorCard.Visibility == Visibility.Visible
                && BtnConfirmGoal.IsEnabled
                && !TxtGoalNotes.IsKeyboardFocusWithin
                && !CmbGoalType.IsDropDownOpen
                && !DpGoalDate.IsKeyboardFocusWithin)
            {
                SaveGoal();
                e.Handled = true;
            }
            else if (MoneyCard.Visibility == Visibility.Visible
                     && BtnConfirmMoney.IsEnabled
                     && !TxtMoneyNote.IsKeyboardFocusWithin
                     && !CmbMoneyGoal.IsDropDownOpen
                     && !CmbMoneyAccount.IsDropDownOpen
                     && !DpMoneyDate.IsKeyboardFocusWithin)
            {
                SaveMoney();
                e.Handled = true;
            }
        }

        // ================================================================ helpers

        private static bool TryParseAmount(string text, bool emptyIsZero, out decimal value)
        {
            var cleaned = (text ?? string.Empty).Trim();
            value = 0m;
            if (cleaned.Length == 0) return emptyIsZero;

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

        /// <summary>The translated text for a problem found by the manager's Check methods.</summary>
        private static string IssueText(SavingsIssue i)
        {
            switch (i.Error)
            {
                case SavingsError.NameTooLong:
                case SavingsError.NotesTooLong:
                case SavingsError.NoteTooLong:
                case SavingsError.MoveBelowZero:
                case SavingsError.NothingToWithdraw:
                    return T("Err_" + i.Error, i.Arg1);
                case SavingsError.WithdrawAtMost:
                    return T("Err_WithdrawAtMost", ((decimal)i.Arg1).ToMoney(), i.Arg2);
                default:
                    return T("Err_" + i.Error);
            }
        }

        // ================================================================ goal dialog

        private void OpenGoalEditor(SavingsGoal goal)
        {
            _editingGoal = goal;
            bool isEdit = goal != null;

            TxtGoalTitle.Text = isEdit ? T("GoalEditTitle") : T("GoalNewTitle");
            TxtGoalSubtitle.Text = isEdit
                ? T("GoalEditSubtitle", goal.DisplayId, goal.CreatedAt.ToDateText(), goal.Saved.ToMoney())
                : T("GoalNewSubtitle");
            BtnConfirmGoal.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Create");

            var type = goal?.Type ?? SavingsGoalType.EmergencyFund;
            CmbGoalType.SelectedItem = SavingsGoalTypes.For(type);

            _autoName = isEdit ? string.Empty : SavingsGoalTypes.For(type).Label;
            SetGoalName(isEdit ? goal.Name : _autoName);

            TxtGoalTarget.Text = isEdit ? FormatInput(goal.TargetAmount) : string.Empty;
            DpGoalDate.SelectedDate = isEdit ? goal.TargetDate : DateTime.Today.AddMonths(12);
            TxtGoalStart.Text = string.Empty;
            PanelGoalStart.Visibility = isEdit ? Visibility.Collapsed : Visibility.Visible;
            TxtGoalNotes.Text = goal?.Notes ?? string.Empty;

            ValidateGoal();
            ShowOverlay(GoalEditorCard);
            FocusLater(isEdit ? (IInputElement)TxtGoalTarget : TxtGoalName);
        }

        private void SetGoalName(string text)
        {
            _settingName = true;
            TxtGoalName.Text = text;
            _settingName = false;
        }

        private void CmbGoalType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (CmbGoalType.SelectedItem is SavingsGoalTypes.Info info
                && (TxtGoalName.Text.Trim().Length == 0 || TxtGoalName.Text == _autoName))
            {
                _autoName = info.Label;
                SetGoalName(info.Label);
            }
            ValidateGoal();
        }

        private void TxtGoalName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (!_settingName) _autoName = string.Empty;
            ValidateGoal();
        }

        private void GoalEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded) ValidateGoal();
        }

        private void GoalEditor_DateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ValidateGoal();
        }

        private void BtnGoalTerm_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is FrameworkElement element) || !int.TryParse(element.Tag?.ToString(), out var months)) return;
            DpGoalDate.SelectedDate = months > 0 ? DateTime.Today.AddMonths(months) : (DateTime?)null;
        }

        /// <summary>Reads the goal form; returns (goal details, starting amount) or null.</summary>
        private Tuple<SavingsGoal, decimal> ValidateGoal()
        {
            BtnConfirmGoal.IsEnabled = false;

            if (string.IsNullOrWhiteSpace(TxtGoalTarget.Text))
            {
                SetMessage(TxtGoalValidation, T("ValTargetSet"));
                return null;
            }
            if (!TryParseAmount(TxtGoalTarget.Text, false, out var target))
            {
                SetMessage(TxtGoalValidation, T("ValTargetInvalid"), "SidebarErrorFg");
                return null;
            }
            if (!TryParseAmount(TxtGoalStart.Text, true, out var start) || start < 0m)
            {
                SetMessage(TxtGoalValidation, T("ValStartInvalid"), "SidebarErrorFg");
                return null;
            }

            var details = new SavingsGoal
            {
                Name = TxtGoalName.Text,
                Type = (CmbGoalType.SelectedItem as SavingsGoalTypes.Info)?.Type ?? SavingsGoalType.Other,
                TargetAmount = target,
                TargetDate = DpGoalDate.SelectedDate,
                Notes = TxtGoalNotes.Text
            };

            var issue = _savings.CheckGoal(details, _editingGoal);
            if (issue.Error != SavingsError.None)
            {
                SetMessage(TxtGoalValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            // Preview the pace the way the grid will show it.
            decimal alreadySaved = _editingGoal?.Saved ?? start;
            var preview = new SavingsGoal
            {
                TargetAmount = target,
                TargetDate = details.TargetDate,
                CreatedAt = _editingGoal?.CreatedAt ?? DateTime.Today,
                Saved = alreadySaved
            };

            string message;
            if (preview.IsReached)
                message = T("ValAlready", alreadySaved.ToMoney());
            else if (!details.TargetDate.HasValue)
                message = T("ValNoDate", preview.Remaining.ToMoney());
            else
                message = T("ValPace", preview.NeededPerMonth.ToMoney(), target.ToMoney(), details.TargetDate.ToDateText());
            SetMessage(TxtGoalValidation, message);

            BtnConfirmGoal.IsEnabled = true;
            return Tuple.Create(details, start);
        }

        private void BtnConfirmGoal_Click(object sender, RoutedEventArgs e) => SaveGoal();

        private void SaveGoal()
        {
            var result = ValidateGoal();
            if (result == null) return;

            SavingsGoal saved;
            try
            {
                if (_editingGoal == null)
                {
                    saved = _savings.AddGoal(result.Item1);
                    _editingGoal = saved;   // a failed starting entry below then re-saves instead of duplicating
                    if (result.Item2 > 0m)
                        _savings.AddEntry(new SavingsEntry { GoalId = saved.Id, Amount = result.Item2, Date = DateTime.Today, Note = T("StartNote") });
                }
                else
                {
                    _savings.UpdateGoal(_editingGoal, result.Item1);
                    saved = _editingGoal;
                }
            }
            catch (Exception ex)
            {
                SetMessage(TxtGoalValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectGoal(saved);
        }

        // ================================================================ money dialog

        private SavingsEntryKind MoneyKind => RbWithdraw.IsChecked == true ? SavingsEntryKind.Withdrawal : SavingsEntryKind.Deposit;

        private void OpenMoney(SavingsGoal goal, SavingsEntryKind kind, SavingsEntry entry)
        {
            _editingEntry = entry;
            bool isEdit = entry != null;

            (kind == SavingsEntryKind.Withdrawal ? RbWithdraw : RbDeposit).IsChecked = true;
            CmbMoneyGoal.SelectedItem = goal;
            TxtMoneyAmount.Text = isEdit ? FormatInput(entry.Amount) : string.Empty;
            DpMoneyDate.SelectedDate = entry?.Date ?? DateTime.Today;
            TxtMoneyNote.Text = entry?.Note ?? string.Empty;
            var lastAccount = _savings.Entries.Where(x => x.AccountId.HasValue).OrderByDescending(x => x.Id).FirstOrDefault()?.AccountId;
            Finance.Refresh();
            var linked = goal == null ? null : AccountManager.Instance.ForGoal(goal.Id);
            AccountPicker.Fill(CmbMoneyAccount, isEdit ? entry.AccountId : (linked != null && !linked.IsArchived ? linked.Id : lastAccount));

            UpdateMoneyTexts();
            ValidateMoney();
            ShowOverlay(MoneyCard);
            FocusLater(CmbMoneyGoal.SelectedItem == null ? (IInputElement)CmbMoneyGoal : TxtMoneyAmount);
        }

        private void UpdateMoneyTexts()
        {
            bool withdraw = MoneyKind == SavingsEntryKind.Withdrawal;
            bool isEdit = _editingEntry != null;

            TxtMoneyTitle.Text = isEdit ? (withdraw ? T("MoneyEditWithdrawal") : T("MoneyEditDeposit")) : (withdraw ? T("MoneyWithdrawTitle") : T("MoneyAdd"));
            LblMoneyAccount.Text = withdraw ? T("MoneyBackToAccount") : T("MoneyFromAccount");
            TxtMoneySubtitle.Text = isEdit
                ? T("MoneySubEdit", _editingEntry.DisplayId, _editingEntry.Date.ToDateText())
                : withdraw ? T("MoneySubWithdraw") : T("MoneySubAdd");
            BtnConfirmMoney.Content = isEdit ? Loc.Get("Str_Common_Save") : withdraw ? T("MoneyBtnWithdraw") : T("MoneyBtnAdd");
            BtnMoneyFill.Content = withdraw ? T("FillAll") : T("FillRest");
            BtnMoneyFill.ToolTip = withdraw ? T("FillAllTip") : T("FillRestTip");
        }

        private void MoneyKind_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            UpdateMoneyTexts();
            ValidateMoney();
        }

        private void MoneyEditor_Changed(object sender, EventArgs e)
        {
            if (IsLoaded) ValidateMoney();
        }

        private void MoneyEditor_DateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) ValidateMoney();
        }

        private void BtnMoneyFill_Click(object sender, RoutedEventArgs e)
        {
            if (!(CmbMoneyGoal.SelectedItem is SavingsGoal goal)) return;

            decimal savedWithoutThis = _savings.SavedExcluding(goal, _editingEntry);
            decimal amount = MoneyKind == SavingsEntryKind.Withdrawal
                ? savedWithoutThis
                : Math.Max(0m, goal.TargetAmount - savedWithoutThis);

            TxtMoneyAmount.Text = FormatInput(amount);
            TxtMoneyAmount.Focus();
            TxtMoneyAmount.SelectAll();
        }

        private SavingsEntry ValidateMoney()
        {
            BtnConfirmMoney.IsEnabled = false;

            var goal = CmbMoneyGoal.SelectedItem as SavingsGoal;
            PanelGoalStats.Visibility = goal == null ? Visibility.Collapsed : Visibility.Visible;

            decimal savedWithoutThis = _savings.SavedExcluding(goal, _editingEntry);
            if (goal != null)
            {
                TxtMoneyTarget.Text = goal.TargetAmount.ToMoney();
                TxtMoneySaved.Text = savedWithoutThis.ToMoney();
                TxtMoneyLeft.Text = Math.Max(0m, goal.TargetAmount - savedWithoutThis).ToMoney();
            }

            if (_savings.Goals.Count == 0)
            {
                SetMessage(TxtMoneyValidation, T("ValCreateGoalFirst"), "SidebarErrorFg");
                return null;
            }
            if (goal == null)
            {
                SetMessage(TxtMoneyValidation, T("ValPickGoal"));
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtMoneyAmount.Text))
            {
                SetMessage(TxtMoneyValidation, T("ValEnterAmount"));
                return null;
            }
            if (!TryParseAmount(TxtMoneyAmount.Text, false, out var amount))
            {
                SetMessage(TxtMoneyValidation, T("ValAmountInvalid"), "SidebarErrorFg");
                return null;
            }
            if (DpMoneyDate.SelectedDate == null)
            {
                SetMessage(TxtMoneyValidation, T("ValPickDate"), "SidebarErrorFg");
                return null;
            }

            var details = new SavingsEntry
            {
                GoalId = goal.Id,
                Kind = MoneyKind,
                Amount = amount,
                Date = DpMoneyDate.SelectedDate.Value,
                Note = TxtMoneyNote.Text,
                AccountId = AccountPicker.SelectedId(CmbMoneyAccount)
            };

            var issue = _savings.CheckEntry(details, _editingEntry);
            if (issue.Error != SavingsError.None)
            {
                SetMessage(TxtMoneyValidation, IssueText(issue), "SidebarErrorFg");
                return null;
            }

            decimal after = savedWithoutThis + details.SignedAmount;
            if (details.Kind == SavingsEntryKind.Deposit && after >= goal.TargetAmount && savedWithoutThis < goal.TargetAmount)
                SetMessage(TxtMoneyValidation, T("ValReaches", goal.TargetAmount.ToMoney()), "SidebarSuccessFg");
            else
                SetMessage(TxtMoneyValidation, T("ValWillHave", goal.Name, after.ToMoney(), (goal.TargetAmount <= 0m ? 0m : Math.Min(100m, after / goal.TargetAmount * 100m)).ToString("0.#")));

            BtnConfirmMoney.IsEnabled = true;
            return details;
        }

        private void BtnConfirmMoney_Click(object sender, RoutedEventArgs e) => SaveMoney();

        private void SaveMoney()
        {
            var details = ValidateMoney();
            if (details == null) return;

            try
            {
                if (_editingEntry == null)
                    _savings.AddEntry(details);
                else
                    _savings.UpdateEntry(_editingEntry, details);
            }
            catch (Exception ex)
            {
                SetMessage(TxtMoneyValidation, T("CouldntSave", ex.Message), "SidebarErrorFg");
                return;
            }

            var goal = _savings.FindGoal(details.GoalId);
            CloseOverlay();
            RefreshAll();   // Saved / Percent / Status and the sort order all change
            SelectGoal(goal);
        }

        // ================================================================ delete

        private void OpenDeleteGoal(SavingsGoal goal)
        {
            _pendingDeleteGoal = goal;
            _pendingDeleteEntry = null;

            int entries = _savings.EntriesFor(goal).Count();
            TxtDeleteTitle.Text = T("DeleteGoalTitle");
            TxtDeleteMessage.Text = T("DeleteGoalMsg", goal.Name, goal.DisplayId)
                + (entries == 0 ? "." : entries == 1 ? T("DeleteGoalWithHistoryOne", goal.Saved.ToMoney()) : T("DeleteGoalWithHistoryMany", entries, goal.Saved.ToMoney()));
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void OpenDeleteEntry(SavingsEntry entry)
        {
            _pendingDeleteEntry = entry;
            _pendingDeleteGoal = null;

            TxtDeleteTitle.Text = T("DeleteEntryTitle");
            TxtDeleteMessage.Text = T("DeleteEntryMsg", entry.KindLabel, entry.Amount.ToMoney(), entry.Date.ToDateText(), entry.DisplayId,
                entry.Goal?.Name ?? T("TheGoal"), entry.Kind == SavingsEntryKind.Deposit ? T("GoesDown") : T("GoesUp"));
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var goalToKeepSelected = _pendingDeleteEntry?.Goal;

            // What is needed to put it back (copies, taken before the delete).
            var goalBackup = _pendingDeleteGoal?.Clone();
            var goalEntries = _pendingDeleteGoal == null
                ? null
                : _savings.Entries.Where(en => en.GoalId == _pendingDeleteGoal.Id).Select(en => en.Clone()).OrderBy(en => en.Date).ThenBy(en => en.Id).ToList();
            var entryBackup = _pendingDeleteEntry?.Clone();
            string removedName = _pendingDeleteGoal?.Name ?? _pendingDeleteEntry?.Goal?.Name ?? string.Empty;

            try
            {
                if (_pendingDeleteGoal != null)
                    _savings.DeleteGoal(_pendingDeleteGoal);
                else if (_pendingDeleteEntry != null)
                    _savings.DeleteEntry(_pendingDeleteEntry);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectGoal(goalToKeepSelected);

            // Undo: a deleted goal comes back as a new goal with all its entries; a deleted entry is added again to its goal.
            UndoService.Offer(Loc.Format("Str_Undo_Deleted", removedName), () =>
            {
                SavingsGoal restoredGoal = null;
                try
                {
                    if (goalBackup != null)
                    {
                        restoredGoal = _savings.AddGoal(goalBackup);
                        foreach (var entry in goalEntries)
                        {
                            entry.GoalId = restoredGoal.Id;
                            _savings.AddEntry(entry);
                        }
                    }
                    else if (entryBackup != null)
                    {
                        _savings.AddEntry(entryBackup);
                        restoredGoal = _savings.Goals.FirstOrDefault(g => g.Id == entryBackup.GoalId);
                    }
                }
                catch (Exception ex)
                {
                    AppDialog.Show(Window.GetWindow(this), T("CouldntRemove", ex.Message), T("Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                RefreshAll();
                SelectGoal(restoredGoal);
            });
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
            => _savings.BuildExport(DataGridGoals.Items.OfType<SavingsGoal>().ToList(), key => Loc.Get(key));
    }
}
