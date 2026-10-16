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
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));

        // Shared with LoansView, so both pages always show the same borrowers.
        private readonly BorrowerManager _manager = BorrowerManager.Instance;
        private readonly LoanManager _loans = LoanManager.Instance;

        // Borrower being edited; null while the editor is in "Register" (add) mode.
        private Borrower _editing;

        // Borrower waiting on the delete confirmation.
        private Borrower _pendingDelete;

        private readonly ListCollectionView _view;   // the grid: filtered by the Find card

        public BorrowerView()
        {
            InitializeComponent();

            CmbBorrowerStatus.ItemsSource = Enum.GetValues(typeof(BorrowerStatus));
            _view = new ListCollectionView(_manager.Borrowers) { Filter = FilterBorrower };
            DataGridBorrowers.ItemsSource = _view;

            Loaded += BorrowerView_Loaded;
            Unloaded += BorrowerView_Unloaded;
            BorrowerReminder.CloseRequested += (s, e) => CloseOverlay();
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
                    $"Couldn't load borrowers from:\n{_manager.FilePath}\n\n{ex.Message}",
                    "Borrowers",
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
                    $"Couldn't load loans from:\n{_loans.FilePath}\n\n{ex.Message}",
                    "Borrowers",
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
                MessageBox.Show(Window.GetWindow(this), $"Couldn't make the statement:\n\n{ex.Message}", "Statement",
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
                TxtHeaderHint.Text = $"{borrower.Name} doesn't owe anything right now - nothing to remind about.";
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
                ? $"Selected: {selected.Name} ({selected.DisplayId})"
                  + (selected.LoanCount > 0 ? $" · {selected.Balance.ToMoney()} owed · {selected.Reliability.Label.ToLowerInvariant()}" : string.Empty)
                  + (selected.Reliability.DueCount > 0 ? $" ({selected.Reliability.Summary})" : string.Empty)
                : "Select a borrower to edit or remove them, print a statement or copy a payment reminder.";
        }

        private void RefreshSummary()
        {
            int total = _manager.Borrowers.Count;
            _view.Refresh();   // statuses, balances and the Find card may have changed

            int shown = _view.Cast<object>().Count();
            TxtBorrowerCount.Text = shown == total ? total.ToString() : $"{shown} of {total}";
            TxtCountTotal.Text = total.ToString();
            TxtCountActive.Text = _manager.CountByStatus(BorrowerStatus.Active).ToString();
            TxtCountOverdue.Text = _manager.CountByStatus(BorrowerStatus.Overdue).ToString();
            TxtCountSettled.Text = _manager.CountByStatus(BorrowerStatus.Settled).ToString();
            TxtCountInactive.Text = _manager.CountByStatus(BorrowerStatus.Inactive).ToString();

            EmptyState.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (total == 0)
            {
                TxtEmptyTitle.Text = "No borrowers yet";
                TxtEmptyHint.Text = "Register your first borrower to start tracking loans.";
                BtnEmptyRegister.Visibility = Visibility.Visible;
            }
            else
            {
                TxtEmptyTitle.Text = "No borrower matches";
                TxtEmptyHint.Text = "Change the search or press Clear to see everyone.";
                BtnEmptyRegister.Visibility = Visibility.Collapsed;
            }
        }

        private void SelectAndReveal(Borrower borrower)
        {
            DataGridBorrowers.SelectedItem = borrower;
            DataGridBorrowers.ScrollIntoView(borrower);
        }

        // ================================================================ overlay plumbing

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(FrameworkElement card)
        {
            BorrowerEditorCard.Visibility = card == BorrowerEditorCard ? Visibility.Visible : Visibility.Collapsed;
            DeleteConfirmCard.Visibility = card == DeleteConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            BorrowerReminder.Visibility = card == BorrowerReminder ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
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

            TxtEditorTitle.Text = isEdit ? "Edit Borrower" : "Register Borrower";
            TxtEditorSubtitle.Text = isEdit
                ? $"Update the details for {borrower.DisplayId}."
                : "Add a new borrower to your records.";
            BtnConfirmBorrower.Content = isEdit ? "Save" : "Register";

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

            if (error != null)
            {
                BtnConfirmBorrower.IsEnabled = false;
                // Blank name on a fresh dialog is a prompt, not an error - keep it muted.
                if (string.IsNullOrWhiteSpace(TxtBorrowerName.Text))
                    SetValidation("Enter a name above.", isError: false);
                else
                    SetValidation(error, isError: true);
                return;
            }

            BtnConfirmBorrower.IsEnabled = true;

            if (_manager.HasDuplicateName(TxtBorrowerName.Text, _editing))
                SetValidation("Another borrower already has this name - you can still save.", isError: false, isWarning: true);
            else
                SetValidation(_editing == null ? "Ready to register." : "Ready to save.", isError: false);
        }

        private void SetValidation(string message, bool isError, bool isWarning = false)
        {
            TxtBorrowerValidation.Text = message;

            if (isError)
                TxtBorrowerValidation.Foreground = ErrorBrush;
            else if (isWarning)
                TxtBorrowerValidation.Foreground = WarningBrush;
            else
                TxtBorrowerValidation.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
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
                SetValidation($"Couldn't save: {ex.Message}", isError: true);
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

            TxtDeleteMessage.Text =
                $"\"{borrower.Name}\" ({borrower.DisplayId}) will be permanently removed. This can't be undone.";

            // A borrower with loans can't be removed - the loans would be left
            // pointing at nobody. Explain why and disable the Remove button.
            int loanCount = _loans.CountForBorrower(borrower);
            if (loanCount > 0)
            {
                TxtDeleteError.Text = loanCount == 1
                    ? "This borrower has 1 loan. Remove it on the Loans page first."
                    : $"This borrower has {loanCount} loans. Remove them on the Loans page first.";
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
            if (_loans.CountForBorrower(_pendingDelete) > 0)
            {
                TxtDeleteError.Text = "This borrower has loans. Remove them on the Loans page first.";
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
                TxtDeleteError.Text = $"Couldn't remove: {ex.Message}";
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

            menu.Items.Add(MenuEntry("Edit", "PencilOutline", () => OpenEditor(borrower)));
            menu.Items.Add(MenuEntry("Remove", "DeleteOutline", () => OpenDeleteConfirm(borrower)));
            menu.Items.Add(new Separator());

            var status = new MenuItem { Header = "Change status", Icon = MenuIcon("TagOutline") };
            foreach (BorrowerStatus value in Enum.GetValues(typeof(BorrowerStatus)))
            {
                var target = value;
                var item = MenuEntry(target.ToString(), target == borrower.Status ? "Check" : null, () => ChangeStatus(borrower, target));
                item.IsEnabled = target != borrower.Status;
                status.Items.Add(item);
            }
            menu.Items.Add(status);
            menu.Items.Add(new Separator());

            var statement = MenuEntry("Statement (PDF)", "FileAccountOutline", () => BtnStatement_Click(BtnStatement, new RoutedEventArgs()));
            statement.IsEnabled = BtnStatement.IsEnabled;
            menu.Items.Add(statement);

            var reminder = MenuEntry("Payment reminder", "MessageTextOutline", () => BtnReminder_Click(BtnReminder, new RoutedEventArgs()));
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
                MessageBox.Show(Window.GetWindow(this), $"Couldn't change the status:{Environment.NewLine}{Environment.NewLine}{ex.Message}", "Borrowers",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            RefreshSummary();
            SelectAndReveal(borrower);
            UpdateSelectionState();
        }

        // ================================================================ find

        /// <summary>Search text + Search in / Status / Balance dropdowns from the Find card.</summary>
        private bool FilterBorrower(object item)
        {
            if (!(item is Borrower b)) return false;

            // Status: 0 All, 1 Active, 2 Overdue, 3 Settled, 4 Inactive
            switch (CmbStatusFilter?.SelectedIndex ?? 0)
            {
                case 1: if (b.Status != BorrowerStatus.Active) return false; break;
                case 2: if (b.Status != BorrowerStatus.Overdue) return false; break;
                case 3: if (b.Status != BorrowerStatus.Settled) return false; break;
                case 4: if (b.Status != BorrowerStatus.Inactive) return false; break;
            }

            // Balance: 0 Any, 1 Owes money, 2 Owes nothing, 3 Has loans, 4 No loans
            switch (CmbBalanceFilter?.SelectedIndex ?? 0)
            {
                case 1: if (b.Balance <= 0m) return false; break;
                case 2: if (b.Balance > 0m) return false; break;
                case 3: if (b.LoanCount <= 0) return false; break;
                case 4: if (b.LoanCount > 0) return false; break;
            }

            var text = TxtSearch?.Text?.Trim();
            if (string.IsNullOrEmpty(text)) return true;

            bool Has(string field) => field != null && field.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0;

            // Search in: 0 Everything, 1 Name, 2 ID, 3 Address, 4 Contact, 5 Notes
            switch (CmbSearchIn?.SelectedIndex ?? 0)
            {
                case 1: return Has(b.Name);
                case 2: return Has(b.DisplayId);
                case 3: return Has(b.Address);
                case 4: return Has(b.Contact);
                case 5: return Has(b.Notes);
                default: return Has(b.Name) || Has(b.DisplayId) || Has(b.Address) || Has(b.Contact) || Has(b.Notes);
            }
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            // TextChanged/SelectionChanged fire during InitializeComponent too.
            if (_view == null || !IsLoaded) return;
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

        private bool IsFiltering
            => !string.IsNullOrWhiteSpace(TxtSearch.Text)
               || CmbStatusFilter.SelectedIndex > 0
               || CmbBalanceFilter.SelectedIndex > 0;

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The grid as it is on screen: same filter, same sort order.</summary>
        private ExportDocument BuildExport()
        {
            var rows = DataGridBorrowers.Items.OfType<Borrower>().ToList();
            var document = new ExportDocument
            {
                Title = "Borrowers",
                Subtitle = ExportHelper.ShownText(rows.Count, _manager.Borrowers.Count, "borrower")
            };

            var table = document.AddSection();
            table.AddColumn("ID", ExportKind.Text, 0.7)
                 .AddColumn("Name", ExportKind.Text, 1.6)
                 .AddColumn("Address", ExportKind.Text, 2)
                 .AddColumn("Contact", ExportKind.Text, 1.2)
                 .AddColumn("Status", ExportKind.Text, 0.8)
                 .AddColumn("Loans", ExportKind.Number, 0.6)
                 .AddColumn("Balance", ExportKind.Money, 1.1)
                 .AddColumn("Notes", ExportKind.Text, 2);
            foreach (var b in rows)
                table.AddRow(b.DisplayId, b.Name, b.Address, b.Contact, b.Status.ToString(), b.LoanCount, b.Balance, b.Notes);
            table.Totals = new object[] { null, "Total", null, null, null, rows.Sum(b => b.LoanCount), rows.Sum(b => b.Balance), null };
            return document;
        }
    }
}
