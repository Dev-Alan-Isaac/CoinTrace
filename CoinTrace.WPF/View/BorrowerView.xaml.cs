using System;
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
    /// Interaction logic for BorrowerView.xaml
    ///
    /// All data work goes through <see cref="BorrowerManager"/>; this file
    /// only drives the UI: the grid, the Add/Edit dialog, and the delete
    /// confirmation. Both dialogs share one scrim (OverlayScrim), which
    /// closes on click-outside or Esc.
    /// </summary>
    public partial class BorrowerView : UserControl
    {
        // Shared with LoansView, so both pages always show the same borrowers.
        private readonly BorrowerManager _manager = BorrowerManager.Instance;
        private readonly LoanManager _loans = LoanManager.Instance;

        // Borrower being edited; null while the editor is in "Register" (add) mode.
        private Borrower _editing;

        // Borrower waiting on the delete confirmation.
        private Borrower _pendingDelete;

        private readonly ListCollectionView _view;   // the grid: filtered by the Find sidebar

        // Filter handlers can fire during InitializeComponent, before later controls exist.
        private bool _viewConstructed;

        private static string T(string key) => Loc.Get("Str_Borrower_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_Borrower_" + key, args);

        public BorrowerView()
        {
            InitializeComponent();

            CmbBorrowerStatus.ItemsSource = Enum.GetValues(typeof(BorrowerStatus));
            CmbBorrowerStatus.ItemTemplate = BuildStatusTemplate();
            _view = new ListCollectionView(_manager.Borrowers) { Filter = item => BorrowerManager.Matches(item as Borrower, CurrentFilter()) };
            DataGridBorrowers.ItemsSource = _view;

            Loaded += BorrowerView_Loaded;
            Unloaded += BorrowerView_Unloaded;
            BorrowerReminder.CloseRequested += (s, e) => CloseOverlay();

            _viewConstructed = true;
        }

        /// <summary>Status dropdown items: the translated name instead of the enum name.</summary>
        private static DataTemplate BuildStatusTemplate()
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new BorrowerStatusTextConverter() });
            return new DataTemplate { VisualTree = text };
        }

        private void Borrowers_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            => RefreshSummary();

        // ================================================================ load

        private void BorrowerView_Loaded(object sender, RoutedEventArgs e)
        {
            // Loads borrowers AND loans (for the Loans / Balance columns). Both
            // managers only read from disk the first time; later page visits are free.
            try
            {
                _manager.EnsureLoaded();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    T("LoadFailedBorrowers", _manager.FilePath, ex.Message),
                    T("Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            try
            {
                _loans.EnsureLoaded();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    T("LoadFailedLoans", _loans.FilePath, ex.Message),
                    T("Title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            // Singletons outlive this page - only listen while it's on screen.
            _manager.Borrowers.CollectionChanged -= Borrowers_CollectionChanged;
            _manager.Borrowers.CollectionChanged += Borrowers_CollectionChanged;

            DepositManager.Instance.RefreshIfDayChanged();   // reliability and balances as of today

            RefreshSummary();
            UpdateSelectionState();
        }

        private void BorrowerView_Unloaded(object sender, RoutedEventArgs e)
            => _manager.Borrowers.CollectionChanged -= Borrowers_CollectionChanged;

        // ================================================================ statement + reminder

        private void BtnStatement_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataGridBorrowers.SelectedItem is Borrower borrower)) return;
            try
            {
                var deposits = DepositManager.Instance;
                deposits.EnsureLoaded();
                CollateralManager.Instance.EnsureLoaded();
                var doc = LoanDocuments.Statement(borrower, _loans.Loans, deposits.Deposits, CollateralManager.Instance.Items, DateTime.Today);
                ExportHelper.SavePdf((FrameworkElement)sender, doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), T("StatementFailed", ex.Message), T("Statement"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnReminder_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataGridBorrowers.SelectedItem is Borrower borrower)) return;

            // The loan that needs a reminder most: one with a late payment (the oldest
            // first), otherwise the one whose next payment is due soonest.
            var loan = _loans.Loans
                .Where(l => l.BorrowerId == borrower.Id && l.Remaining > 0m)
                .OrderByDescending(l => l.LateInstallmentCount > 0)
                .ThenBy(l => l.NextDueDate ?? DateTime.MaxValue)
                .FirstOrDefault();

            if (loan == null || !BorrowerReminder.ShowFor(loan))
            {
                TxtHeaderHint.Text = T("NothingToRemind", borrower.Name);
                return;
            }
            ShowOverlay(BorrowerReminder);
        }

        // ================================================================ header buttons

        private void BtnAddBorrower_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

        private void BtnEditBorrower_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridBorrowers.SelectedItem is Borrower borrower)
                OpenEditor(borrower);
        }

        private void BtnDeleteBorrower_Click(object sender, RoutedEventArgs e)
        {
            if (DataGridBorrowers.SelectedItem is Borrower borrower)
                OpenDeleteConfirm(borrower);
        }

        // ================================================================ grid

        private void DataGridBorrowers_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateSelectionState();

        private void DataGridBorrowers_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Only react to double-clicks on an actual row, not the header or empty space.
            var source = e.OriginalSource as DependencyObject;
            if (source == null) return;

            if (ItemsControl.ContainerFromElement(DataGridBorrowers, source) is DataGridRow row
                && row.Item is Borrower borrower)
            {
                OpenEditor(borrower);
            }
        }

        private void UpdateSelectionState()
        {
            var selected = DataGridBorrowers.SelectedItem as Borrower;
            bool hasSelection = selected != null;

            BtnEditBorrower.IsEnabled = hasSelection;
            BtnDeleteBorrower.IsEnabled = hasSelection;
            BtnStatement.IsEnabled = hasSelection && selected.LoanCount > 0;
            BtnReminder.IsEnabled = hasSelection && selected.Balance > 0m;

            TxtHeaderHint.Text = hasSelection
                ? T("HeaderHintSelected", selected.Name, selected.DisplayId)
                  + (selected.LoanCount > 0 ? T("HeaderHintOwed", selected.Balance.ToMoney(), selected.Reliability.Label.ToLowerInvariant()) : string.Empty)
                  + (selected.Reliability.DueCount > 0 ? $" ({selected.Reliability.Summary})" : string.Empty)
                : T("HeaderHintDefault");
        }

        private void RefreshSummary()
        {
            _view.Refresh();   // statuses, balances and the Find sidebar may have changed

            int shown = _view.Cast<object>().Count();
            var summary = _manager.Summarize(shown);

            SetCount(TxtBorrowerCount, summary.Shown == summary.Total ? summary.Total.ToString() : T("CountOf", summary.Shown, summary.Total));
            SetCount(TxtCountTotal, summary.Total.ToString());
            SetCount(TxtCountActive, summary.Active.ToString());
            SetCount(TxtCountOverdue, summary.Overdue.ToString());
            SetCount(TxtCountSettled, summary.Settled.ToString());
            SetCount(TxtCountInactive, summary.Inactive.ToString());
            SetCount(TxtSummaryOwed, summary.TotalOwed.ToMoney());
            SetCount(TxtListOwed, summary.TotalOwed.ToMoney());

            UiMotion.FadeVisibility(EmptyState, shown == 0);
            if (summary.Total == 0)
            {
                TxtEmptyTitle.Text = T("EmptyNoneTitle");
                TxtEmptyHint.Text = T("EmptyNoneHint");
                BtnEmptyRegister.Visibility = Visibility.Visible;
            }
            else
            {
                TxtEmptyTitle.Text = T("EmptyNoMatchTitle");
                TxtEmptyHint.Text = T("EmptyNoMatchHint");
                BtnEmptyRegister.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>Sets a count pill's text and gives it a small pop when the value really changed.</summary>
        private static void SetCount(TextBlock label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            if (label.IsLoaded)
                UiMotion.Pop(label.Parent is Border pill ? pill : label);
        }

        private void SelectAndReveal(Borrower borrower)
        {
            DataGridBorrowers.SelectedItem = borrower;
            DataGridBorrowers.ScrollIntoView(borrower);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => BorrowerEditorCard.Visibility == Visibility.Visible
            || DeleteConfirmCard.Visibility == Visibility.Visible
            || BorrowerReminder.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            BorrowerEditorCard.Visibility = card == BorrowerEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            BorrowerReminder.Visibility = card == BorrowerReminder ? Visibility.Visible : Visibility.Collapsed;
            UiMotion.FadeVisibility(OverlayScrim, true);
            GlassBackdrop.Show(OverlayScrim);
            UiMotion.FadeIn(card, risePx: 10);
        }

        private void CloseOverlay()
        {
            UiMotion.FadeVisibility(OverlayScrim, false);
            GlassBackdrop.Hide(OverlayScrim);
            BorrowerEditorCard.Visibility = Visibility.Collapsed;
            DeleteConfirmCard.Visibility = Visibility.Collapsed;
            BorrowerReminder.Visibility = Visibility.Collapsed;
            _editing = null;
            _pendingDelete = null;
            DataGridBorrowers.Focus();
        }

        /// <summary>Focus after the card has been laid out - Focus() on a just-made-visible element can be ignored.</summary>
        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void BorrowerView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen)
            {
                // Del on the grid = remove the selected borrower (with confirmation).
                if (e.Key == Key.Delete
                    && DataGridBorrowers.IsKeyboardFocusWithin
                    && DataGridBorrowers.SelectedItem is Borrower selected)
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

            if (e.Key != Key.Enter) return;

            // In the editor, Enter confirms - except inside Notes (new line), on an open
            // Status dropdown (picks the item) or on a focused button (clicks that button).
            // The delete card is deliberately left out: Enter there just presses whichever
            // button has focus, which starts on Cancel.
            if (BorrowerEditorCard.Visibility == Visibility.Visible
                && BtnConfirmBorrower.IsEnabled
                && !TxtBorrowerNotes.IsKeyboardFocusWithin
                && !CmbBorrowerStatus.IsDropDownOpen
                && !(Keyboard.FocusedElement is Button))
            {
                SaveBorrower();
                e.Handled = true;
            }
        }

        // ================================================================ add / edit dialog

        private void OpenEditor(Borrower borrower)
        {
            _editing = borrower;
            bool isEdit = borrower != null;

            TxtEditorTitle.Text = isEdit ? T("EditorEditTitle") : T("EditorRegisterTitle");
            TxtEditorSubtitle.Text = isEdit
                ? T("EditorEditSubtitle", borrower.DisplayId)
                : T("EditorRegisterSubtitle");
            BtnConfirmBorrower.Content = isEdit ? Loc.Get("Str_Common_Save") : T("Register");

            TxtBorrowerName.Text = borrower?.Name ?? string.Empty;
            TxtBorrowerAddress.Text = borrower?.Address ?? string.Empty;
            TxtBorrowerContact.Text = borrower?.Contact ?? string.Empty;
            TxtBorrowerNotes.Text = borrower?.Notes ?? string.Empty;
            CmbBorrowerStatus.SelectedItem = borrower?.Status ?? BorrowerStatus.Active;

            ValidateEditor();
            ShowOverlay(BorrowerEditorCard);

            TxtBorrowerName.SelectAll();
            FocusLater(TxtBorrowerName);
        }

        private void TxtBorrowerName_TextChanged(object sender, TextChangedEventArgs e) => ValidateEditor();

        /// <summary>Enables the confirm button only when the input is valid, and explains why not.</summary>
        private void ValidateEditor()
        {
            var error = BorrowerManager.ValidateName(TxtBorrowerName.Text);

            if (error != BorrowerNameError.None)
            {
                BtnConfirmBorrower.IsEnabled = false;
                // Blank name on a fresh dialog is a prompt, not an error - keep it muted.
                if (error == BorrowerNameError.Required && string.IsNullOrWhiteSpace(TxtBorrowerName.Text))
                    SetValidation(T("ValidationEnterName"), ValidationLevel.Info);
                else
                    SetValidation(error == BorrowerNameError.Required
                        ? T("ValidationRequired")
                        : T("ValidationTooLong", BorrowerManager.MaxNameLength), ValidationLevel.Error);
                return;
            }

            BtnConfirmBorrower.IsEnabled = true;

            if (_manager.HasDuplicateName(TxtBorrowerName.Text, _editing))
                SetValidation(T("ValidationDuplicate"), ValidationLevel.Warning);
            else
                SetValidation(_editing == null ? T("ValidationReadyRegister") : T("ValidationReadySave"), ValidationLevel.Info);
        }

        private enum ValidationLevel { Info, Warning, Error }

        private void SetValidation(string message, ValidationLevel level)
        {
            TxtBorrowerValidation.Text = message;

            // Theme tokens via SetResourceReference so the colour follows Light/Dark switches.
            TxtBorrowerValidation.SetResourceReference(TextBlock.ForegroundProperty,
                level == ValidationLevel.Error ? "SidebarErrorFg"
                : level == ValidationLevel.Warning ? "SidebarWarningFg"
                : "SidebarTextMuted");
        }

        private void BtnConfirmBorrower_Click(object sender, RoutedEventArgs e) => SaveBorrower();

        private void SaveBorrower()
        {
            var details = new Borrower
            {
                Name = TxtBorrowerName.Text,
                Address = TxtBorrowerAddress.Text,
                Contact = TxtBorrowerContact.Text,
                Notes = TxtBorrowerNotes.Text,
                Status = CmbBorrowerStatus.SelectedItem is BorrowerStatus status ? status : BorrowerStatus.Active
            };

            Borrower saved;
            try
            {
                if (_editing == null)
                {
                    saved = _manager.Add(details);
                }
                else
                {
                    _manager.Update(_editing, details);
                    saved = _editing;
                }
            }
            catch (Exception ex)
            {
                // Keep the dialog open so nothing the user typed is lost.
                SetValidation(T("CouldntSave", ex.Message), ValidationLevel.Error);
                return;
            }

            CloseOverlay();
            RefreshSummary();          // status counts change on edit, not just add/remove
            SelectAndReveal(saved);
            UpdateSelectionState();
        }

        // ================================================================ delete confirmation

        private void OpenDeleteConfirm(Borrower borrower)
        {
            _pendingDelete = borrower;

            TxtDeleteMessage.Text = T("DeleteMessage", borrower.Name, borrower.DisplayId);

            // A borrower with loans can't be removed - the loans would be left
            // pointing at nobody. Explain why and disable the Remove button.
            int loanCount = _manager.DeleteBlockers(borrower, _loans);
            if (loanCount > 0)
            {
                TxtDeleteError.Text = loanCount == 1 ? T("DeleteBlockedOne") : T("DeleteBlockedMany", loanCount);
                TxtDeleteError.Visibility = Visibility.Visible;
                BtnConfirmDelete.IsEnabled = false;
            }
            else
            {
                TxtDeleteError.Visibility = Visibility.Collapsed;
                BtnConfirmDelete.IsEnabled = true;
            }

            ShowOverlay(DeleteConfirmCard);

            // Default focus on Cancel - a stray Enter shouldn't be what deletes someone.
            FocusLater(BtnCancelDelete);
        }

        private void BtnConfirmDelete_Click(object sender, RoutedEventArgs e) => ConfirmDelete();

        private void ConfirmDelete()
        {
            if (_pendingDelete == null)
            {
                CloseOverlay();
                return;
            }

            // Re-check at click time, in case a loan was added since the dialog opened.
            int blockers = _manager.DeleteBlockers(_pendingDelete, _loans);
            if (blockers > 0)
            {
                TxtDeleteError.Text = blockers == 1 ? T("DeleteBlockedOne") : T("DeleteBlockedMany", blockers);
                TxtDeleteError.Visibility = Visibility.Visible;
                BtnConfirmDelete.IsEnabled = false;
                return;
            }

            try
            {
                _manager.Delete(_pendingDelete);
            }
            catch (Exception ex)
            {
                TxtDeleteError.Text = T("CouldntRemove", ex.Message);
                TxtDeleteError.Visibility = Visibility.Visible;
                return;
            }

            CloseOverlay();
            UpdateSelectionState();
        }

        // ================================================================ row menu

        /// <summary>Right-click selects the row under the pointer first, so the menu acts on what was clicked.</summary>
        private void DataGridBorrowers_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (source != null
                && ItemsControl.ContainerFromElement(DataGridBorrowers, source) is DataGridRow row)
            {
                row.IsSelected = true;
                row.Focus();
            }
        }

        private void DataGridBorrowers_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (!(DataGridBorrowers.SelectedItem is Borrower borrower))
            {
                e.Handled = true;   // right-click on empty space: no menu
                return;
            }

            var menu = new ContextMenu();

            menu.Items.Add(MenuEntry(Loc.Get("Str_Common_Edit"), "PencilOutline", () => OpenEditor(borrower)));
            menu.Items.Add(MenuEntry(T("Remove"), "DeleteOutline", () => OpenDeleteConfirm(borrower)));
            menu.Items.Add(new Separator());

            var status = new MenuItem { Header = T("MenuChangeStatus"), Icon = MenuIcon("TagOutline") };
            foreach (BorrowerStatus value in Enum.GetValues(typeof(BorrowerStatus)))
            {
                var target = value;
                var item = MenuEntry(T("Status_" + target), target == borrower.Status ? "Check" : null, () => ChangeStatus(borrower, target));
                item.IsEnabled = target != borrower.Status;
                status.Items.Add(item);
            }
            menu.Items.Add(status);
            menu.Items.Add(new Separator());

            var statement = MenuEntry(T("MenuStatement"), "FileAccountOutline", () => BtnStatement_Click(BtnStatement, new RoutedEventArgs()));
            statement.IsEnabled = BtnStatement.IsEnabled;
            menu.Items.Add(statement);

            var reminder = MenuEntry(T("MenuReminder"), "MessageTextOutline", () => BtnReminder_Click(BtnReminder, new RoutedEventArgs()));
            reminder.IsEnabled = BtnReminder.IsEnabled;
            menu.Items.Add(reminder);

            DataGridBorrowers.ContextMenu = menu;
        }

        private static MenuItem MenuEntry(string header, string icon, Action action)
        {
            var item = new MenuItem { Header = header, Icon = icon == null ? null : MenuIcon(icon) };
            item.Click += (s, e) => action();
            return item;
        }

        private static FrameworkElement MenuIcon(string kind)
            => new MaterialDesignThemes.Wpf.PackIcon
            {
                Kind = (MaterialDesignThemes.Wpf.PackIconKind)Enum.Parse(typeof(MaterialDesignThemes.Wpf.PackIconKind), kind),
                Width = 16,
                Height = 16
            };

        private void ChangeStatus(Borrower borrower, BorrowerStatus status)
        {
            if (borrower.Status == status) return;

            var details = borrower.Clone();
            details.Status = status;
            try
            {
                _manager.Update(borrower, details);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this), T("StatusChangeFailed", ex.Message), T("Title"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            RefreshSummary();
            SelectAndReveal(borrower);
            UpdateSelectionState();
        }

        // ================================================================ find

        /// <summary>The Find sidebar choices, read from each item's Tag (not its position).</summary>
        private BorrowerFilter CurrentFilter()
        {
            // Called by the grid's filter, which can run before the sidebar controls exist.
            if (!_viewConstructed) return BorrowerFilter.None;

            static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

            Enum.TryParse(TagOf(CmbSearchIn), out BorrowerSearchField field);
            Enum.TryParse(TagOf(CmbBalanceFilter), out BorrowerBalanceFilter balance);
            BorrowerStatus? status = Enum.TryParse(TagOf(CmbStatusFilter), out BorrowerStatus parsed) ? parsed : null;

            return new BorrowerFilter(TxtSearch.Text, field, status, balance);
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (!_viewConstructed) return;
            RefreshSummary();
            UpdateSelectionState();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = string.Empty;
            CmbSearchIn.SelectedIndex = 0;
            CmbStatusFilter.SelectedIndex = 0;
            CmbBalanceFilter.SelectedIndex = 0;
            TxtSearch.Focus();
        }

        private void BtnToggleFind_Click(object sender, RoutedEventArgs e)
            => UiMotion.FadeVisibility(FindSidebar, FindSidebar.Visibility != Visibility.Visible);

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
            => _manager.BuildExport(DataGridBorrowers.Items.OfType<Borrower>().ToList(), T);
    }

    /// <summary>Shows a <see cref="BorrowerStatus"/> in the current language (the badge in the grid).</summary>
    public sealed class BorrowerStatusTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value is BorrowerStatus status ? Loc.Get("Str_Borrower_Status_" + status) : string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
