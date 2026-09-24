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
using CoinTrace.WPF.Controllers;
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
        private const double ExpandedSidebarWidth = 300;
        private const double CollapsedSidebarWidth = 56;

        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
        private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));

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

        private bool _sidebarCollapsed;

        public SavingsView()
        {
            InitializeComponent();

            _goalsView = new ListCollectionView(_savings.Goals) { Filter = FilterGoal };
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
        }

        private static Brush Freeze(Brush brush)
        {
            brush.Freeze();
            return brush;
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
                MessageBox.Show($"Couldn't load your savings:\n\n{ex.Message}", "Savings", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        private bool FilterGoal(object item)
        {
            if (!(item is SavingsGoal goal)) return false;

            // 0 All, 1 Still saving, 2 On track, 3 Behind, 4 Missed, 5 No deadline, 6 Reached
            switch (CmbStatusFilter?.SelectedIndex ?? 0)
            {
                case 1 when goal.IsReached: return false;
                case 2 when goal.Status != SavingsGoalStatus.OnTrack: return false;
                case 3 when goal.Status != SavingsGoalStatus.Behind: return false;
                case 4 when goal.Status != SavingsGoalStatus.Missed: return false;
                case 5 when goal.Status != SavingsGoalStatus.NoDeadline: return false;
                case 6 when !goal.IsReached: return false;
            }

            var search = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            return Contains(goal.Name, search) || Contains(goal.TypeLabel, search)
                || Contains(goal.Notes, search) || Contains(goal.DisplayId, search);
        }

        private bool FilterEntry(object item)
            => item is SavingsEntry entry && SelectedGoal != null && entry.GoalId == SelectedGoal.Id;

        private static bool Contains(string text, string search)
            => text != null && text.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (_goalsView == null || !IsLoaded) return;
            RefreshAll();
        }

        private void RefreshAll()
        {
            var selected = DataGridGoals.SelectedItem;

            _goalsView.Refresh();   // re-sorts too (Percent / Reached change as money moves)

            if (selected != null && _goalsView.Contains(selected))
                DataGridGoals.SelectedItem = selected;

            var visible = _goalsView.Cast<SavingsGoal>().ToList();
            int total = _savings.Goals.Count;

            decimal target = visible.Sum(g => g.TargetAmount);
            decimal saved = visible.Sum(g => g.Saved);

            TxtGoalCount.Text = visible.Count == total ? total.ToString() : $"{visible.Count} of {total}";
            TxtSummaryScope.Text = visible.Count == total ? "All goals" : $"Filtered: {visible.Count} of {total} goals";
            TxtSumCount.Text = visible.Count.ToString();
            TxtSumTarget.Text = target.ToMoney();
            TxtSumSaved.Text = saved.ToMoney();
            TxtSumLeft.Text = visible.Sum(g => g.Remaining).ToMoney();
            TxtSumReached.Text = $"{visible.Count(g => g.IsReached)} of {visible.Count}";

            double overall = target <= 0m ? 0 : (double)Math.Min(100m, saved / target * 100m);
            BarOverall.Value = overall;
            TxtOverallPercent.Text = $"{overall:0.#}% of all targets saved";

            if (total == 0)
            {
                TxtEmptyTitle.Text = "No savings goals yet";
                TxtEmptyHint.Text = "Click New Goal - an emergency fund is a great first one.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else if (visible.Count == 0)
            {
                TxtEmptyTitle.Text = "No goals match the filter";
                TxtEmptyHint.Text = "Try a different search or status.";
                EmptyState.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyState.Visibility = Visibility.Collapsed;
            }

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
                TxtHistoryTitle.Text = "Select a goal to see its history.";
            }
            else
            {
                int count = _entriesView.Count;
                TxtHistoryTitle.Text = count == 0
                    ? $"{goal.Name} - nothing added yet."
                    : $"{goal.Name} · {count} entr{(count == 1 ? "y" : "ies")} · {goal.Saved.ToMoney()} saved";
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
                TxtHeaderHint.Text = "Select a goal to add money, withdraw, edit or remove it.";
            else if (goal.IsReached)
                TxtHeaderHint.Text = $"{goal.Name}: {goal.Saved.ToMoney()} saved - target of {goal.TargetAmount.ToMoney()} reached!";
            else
                TxtHeaderHint.Text = $"{goal.Name}: {goal.Saved.ToMoney()} of {goal.TargetAmount.ToMoney()} ({goal.Percent:0.#}%) · {goal.PaceText.ToLowerInvariant()}.";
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

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            GoalEditorCard.Visibility = card == GoalEditorCard ? Visibility.Visible : Visibility.Collapsed;
            MoneyCard.Visibility = card == MoneyCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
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

        private static void SetMessage(TextBlock target, string message, Brush brush = null)
        {
            target.Text = message;
            if (brush != null)
                target.Foreground = brush;
            else
                target.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
        }

        // ================================================================ goal dialog

        private void OpenGoalEditor(SavingsGoal goal)
        {
            _editingGoal = goal;
            bool isEdit = goal != null;

            TxtGoalTitle.Text = isEdit ? "Edit Goal" : "New Goal";
            TxtGoalSubtitle.Text = isEdit
                ? $"{goal.DisplayId} · started {goal.CreatedAt.ToDateText()} · {goal.Saved.ToMoney()} saved so far"
                : "What are you saving for?";
            BtnConfirmGoal.Content = isEdit ? "Save" : "Create";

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
                SetMessage(TxtGoalValidation, "Set a target amount.");
                return null;
            }
            if (!TryParseAmount(TxtGoalTarget.Text, false, out var target))
            {
                SetMessage(TxtGoalValidation, "The target isn't a valid number.", ErrorBrush);
                return null;
            }
            if (!TryParseAmount(TxtGoalStart.Text, true, out var start) || start < 0m)
            {
                SetMessage(TxtGoalValidation, "\"Already saved\" isn't a valid amount.", ErrorBrush);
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

            var error = _savings.ValidateGoal(details, _editingGoal);
            if (error != null)
            {
                SetMessage(TxtGoalValidation, error, ErrorBrush);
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
                message = $"You already have {alreadySaved.ToMoney()} - that meets the target.";
            else if (!details.TargetDate.HasValue)
                message = $"{preview.Remaining.ToMoney()} to go. Add a target date to see how much to save each month.";
            else
                message = $"Save about {preview.NeededPerMonth.ToMoney()} a month to reach {target.ToMoney()} by {details.TargetDate.ToDateText()}.";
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
                        _savings.AddEntry(new SavingsEntry { GoalId = saved.Id, Amount = result.Item2, Date = DateTime.Today, Note = "Starting amount" });
                }
                else
                {
                    _savings.UpdateGoal(_editingGoal, result.Item1);
                    saved = _editingGoal;
                }
            }
            catch (Exception ex)
            {
                SetMessage(TxtGoalValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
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
            AccountPicker.Fill(CmbMoneyAccount, isEdit ? entry.AccountId : lastAccount);

            UpdateMoneyTexts();
            ValidateMoney();
            ShowOverlay(MoneyCard);
            FocusLater(CmbMoneyGoal.SelectedItem == null ? (IInputElement)CmbMoneyGoal : TxtMoneyAmount);
        }

        private void UpdateMoneyTexts()
        {
            bool withdraw = MoneyKind == SavingsEntryKind.Withdrawal;
            bool isEdit = _editingEntry != null;

            TxtMoneyTitle.Text = isEdit ? (withdraw ? "Edit Withdrawal" : "Edit Deposit") : (withdraw ? "Withdraw" : "Add Money");
            LblMoneyAccount.Text = withdraw ? "Put back into account" : "From account";
            TxtMoneySubtitle.Text = isEdit
                ? $"{_editingEntry.DisplayId} · {_editingEntry.Date.ToDateText()}"
                : withdraw ? "Take money out of a goal." : "Put money into a goal.";
            BtnConfirmMoney.Content = isEdit ? "Save" : withdraw ? "Withdraw" : "Add";
            BtnMoneyFill.Content = withdraw ? "All of it" : "Rest of target";
            BtnMoneyFill.ToolTip = withdraw ? "Withdraw everything saved in this goal" : "Fill in what's left to reach the target";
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
                SetMessage(TxtMoneyValidation, "Create a goal first.", ErrorBrush);
                return null;
            }
            if (goal == null)
            {
                SetMessage(TxtMoneyValidation, "Pick a goal.");
                return null;
            }
            if (string.IsNullOrWhiteSpace(TxtMoneyAmount.Text))
            {
                SetMessage(TxtMoneyValidation, "Enter the amount.");
                return null;
            }
            if (!TryParseAmount(TxtMoneyAmount.Text, false, out var amount))
            {
                SetMessage(TxtMoneyValidation, "The amount isn't a valid number.", ErrorBrush);
                return null;
            }
            if (DpMoneyDate.SelectedDate == null)
            {
                SetMessage(TxtMoneyValidation, "Pick the date.", ErrorBrush);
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

            var error = _savings.ValidateEntry(details, _editingEntry);
            if (error != null)
            {
                SetMessage(TxtMoneyValidation, error, ErrorBrush);
                return null;
            }

            decimal after = savedWithoutThis + details.SignedAmount;
            if (details.Kind == SavingsEntryKind.Deposit && after >= goal.TargetAmount && savedWithoutThis < goal.TargetAmount)
                SetMessage(TxtMoneyValidation, $"This reaches your {goal.TargetAmount.ToMoney()} target!", SuccessBrush);
            else
                SetMessage(TxtMoneyValidation, $"{goal.Name} will have {after.ToMoney()} saved ({(goal.TargetAmount <= 0m ? 0m : Math.Min(100m, after / goal.TargetAmount * 100m)):0.#}% of the target).");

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
                SetMessage(TxtMoneyValidation, $"Couldn't save: {ex.Message}", ErrorBrush);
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
            TxtDeleteTitle.Text = "Remove Goal?";
            TxtDeleteMessage.Text = $"\"{goal.Name}\" ({goal.DisplayId}) will be permanently removed"
                + (entries == 0 ? "." : $", together with its {entries} history entr{(entries == 1 ? "y" : "ies")} ({goal.Saved.ToMoney()} saved).");
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void OpenDeleteEntry(SavingsEntry entry)
        {
            _pendingDeleteEntry = entry;
            _pendingDeleteGoal = null;

            TxtDeleteTitle.Text = "Remove Entry?";
            TxtDeleteMessage.Text = $"{entry.KindLabel} {entry.Amount.ToMoney()} on {entry.Date.ToDateText()} ({entry.DisplayId}) will be removed. "
                + $"{entry.Goal?.Name ?? "The goal"} goes {(entry.Kind == SavingsEntryKind.Deposit ? "down" : "up")} by {entry.Amount.ToMoney()}.";
            TxtDeleteError.Visibility = Visibility.Collapsed;

            ShowOverlay(DeleteConfirmCard);
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
        {
            var goalToKeepSelected = _pendingDeleteEntry?.Goal;

            try
            {
                if (_pendingDeleteGoal != null)
                    _savings.DeleteGoal(_pendingDeleteGoal);
                else if (_pendingDeleteEntry != null)
                    _savings.DeleteEntry(_pendingDeleteEntry);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            RefreshAll();
            SelectGoal(goalToKeepSelected);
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

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
        {
            var goals = DataGridGoals.Items.OfType<SavingsGoal>().ToList();
            var document = new ExportDocument
            {
                Title = "Savings",
                Subtitle = ExportHelper.ShownText(goals.Count, _savings.Goals.Count, "goal")
            };

            var table = document.AddSection("Goals");
            table.AddColumn("Goal", ExportKind.Text, 1.6)
                 .AddColumn("Type", ExportKind.Text, 1)
                 .AddColumn("Target", ExportKind.Money, 1.1)
                 .AddColumn("Saved", ExportKind.Money, 1.1)
                 .AddColumn("Left", ExportKind.Money, 1.1)
                 .AddColumn("Progress", ExportKind.Percent, 0.8)
                 .AddColumn("Target date", ExportKind.Date, 0.9)
                 .AddColumn("Status", ExportKind.Text, 0.9);
            foreach (var g in goals)
                table.AddRow(g.Name, g.TypeLabel, g.TargetAmount, g.Saved, g.Remaining, g.Percent, g.TargetDate, g.StatusLabel);
            table.Totals = new object[]
            {
                "Total", null, goals.Sum(g => g.TargetAmount), goals.Sum(g => g.Saved), goals.Sum(g => g.Remaining), null, null, null
            };

            // Every deposit / withdrawal for the goals above, newest first.
            var goalIds = new HashSet<int>(goals.Select(g => g.Id));
            var entries = _savings.Entries.Where(en => goalIds.Contains(en.GoalId))
                                          .OrderByDescending(en => en.Date).ThenByDescending(en => en.Id).ToList();
            var history = document.AddSection("Money in and out");
            history.AddColumn("ID", ExportKind.Text, 0.6)
                   .AddColumn("Date", ExportKind.Date, 0.9)
                   .AddColumn("Goal", ExportKind.Text, 1.6)
                   .AddColumn("Type", ExportKind.Text, 0.8)
                   .AddColumn("Amount", ExportKind.Money, 1.1)
                   .AddColumn("Note", ExportKind.Text, 2.4);
            foreach (var en in entries)
                history.AddRow(en.DisplayId, en.Date, en.Goal?.Name ?? string.Empty, en.KindLabel, en.SignedAmount, en.Note);
            history.Totals = new object[] { null, null, "Net", null, entries.Sum(en => en.SignedAmount), null };
            return document;
        }
    }
}
