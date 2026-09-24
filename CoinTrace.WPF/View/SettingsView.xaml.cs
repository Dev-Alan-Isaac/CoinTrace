using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoinTrace.WPF.Controllers;
using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;
using Microsoft.Win32;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for SettingsView.xaml
    ///
    /// Four cards:
    ///   - Appearance: theme, currency symbol, date format (saved and applied at once;
    ///     Fmt.FormatChanged tells the other pages to redraw their amounts and dates).
    ///   - PIN lock: set / change / turn off (PinService), idle auto-lock, lock now.
    ///   - Backup &amp; restore: back up now, save a copy anywhere, daily automatic
    ///     backups, the list of saved backups, restore (restarts the app).
    ///   - Your data: where the files are and how many records they hold.
    ///
    /// Dialogs follow the other pages: one scrim, Esc or a click outside closes,
    /// Enter confirms the PIN dialog, confirmations open with focus on Cancel.
    /// </summary>
    public partial class SettingsView : UserControl
    {
        private readonly BackupService _backups = BackupService.Instance;
        private readonly PinService _pin = PinService.Instance;

        // True while the controls are being filled from the settings, so their
        // change handlers don't write the same values straight back.
        private bool _loading;

        private enum PinMode { Set, Change, Remove }
        private PinMode _pinMode;

        // What the confirmation card's main button does (restore or delete a backup).
        private Action _confirmAction;

        private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));

        /// <summary>One entry of a ComboBox: the stored value and what the user sees.</summary>
        private sealed class Choice
        {
            public Choice(string value, string label) { Value = value; Label = label; }
            public string Value { get; }
            public string Label { get; }
            public override string ToString() => Label;
        }

        private const string CustomCurrency = "\u0001custom";

        private static readonly Choice[] CurrencyChoices =
        {
            new Choice("₱", "₱   Philippine peso"),
            new Choice("$", "$   Dollar"),
            new Choice("€", "€   Euro"),
            new Choice("£", "£   British pound"),
            new Choice("¥", "¥   Yen / Yuan"),
            new Choice("₹", "₹   Indian rupee"),
            new Choice("", "No symbol (just the number)"),
            new Choice(CustomCurrency, "Other...")
        };

        private static readonly string[] DatePatterns =
        {
            AppSettingsStore.DateFormatSystem, "MM/dd/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "dd MMM yyyy", "MMM d, yyyy"
        };

        private static readonly int[] AutoLockChoices = { 0, 1, 5, 10, 15, 30, 60 };
        private static readonly int[] KeepChoices = { 7, 14, 30, 60, 90 };

        static SettingsView()
        {
            OkBrush.Freeze();
            ErrorBrush.Freeze();
        }

        public SettingsView()
        {
            InitializeComponent();

            CmbCurrency.ItemsSource = CurrencyChoices;
            CmbAutoLock.ItemsSource = AutoLockChoices
                .Select(m => new Choice(m.ToString(), m == 0 ? "Never" : m == 1 ? "After 1 minute" : m == 60 ? "After 1 hour" : $"After {m} minutes"))
                .ToList();
            CmbKeep.ItemsSource = KeepChoices.Select(n => new Choice(n.ToString(), n.ToString())).ToList();

            Loaded += SettingsView_Loaded;
            Unloaded += SettingsView_Unloaded;
        }

        private void SettingsView_Loaded(object sender, RoutedEventArgs e)
        {
            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            _pin.PinChanged += Pin_PinChanged;
            LoadAll();
        }

        private void SettingsView_Unloaded(object sender, RoutedEventArgs e)
        {
            ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
            _pin.PinChanged -= Pin_PinChanged;
            CloseOverlay();
        }

        // Theme flipped with the sidebar button while this page is open - keep the radios in step.
        private void ThemeManager_ThemeChanged(object sender, EventArgs e)
            => Dispatcher.BeginInvoke(new Action(LoadTheme));

        private void Pin_PinChanged(object sender, EventArgs e) => LoadSecurity();

        private void LoadAll()
        {
            LoadTheme();
            LoadFormats();
            LoadSecurity();
            LoadBackups();
            LoadData();
        }

        private static bool SaveSettings(FrameworkElement owner)
        {
            if (AppSettingsStore.Save()) return true;
            MessageBox.Show(Window.GetWindow(owner),
                $"Couldn't save your settings to:\n{AppSettingsStore.FilePath}\n\nThe change works until Coin Trace closes.",
                "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private static void ShowStatus(TextBlock target, string text, bool ok)
        {
            target.Text = text;
            target.Foreground = ok ? OkBrush : ErrorBrush;
            target.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ================================================================ appearance

        private void LoadTheme()
        {
            _loading = true;
            var theme = AppSettingsStore.Theme;
            RbThemeLight.IsChecked = theme == AppSettingsStore.ThemeLight;
            RbThemeDark.IsChecked = theme == AppSettingsStore.ThemeDark;
            RbThemeSystem.IsChecked = theme != AppSettingsStore.ThemeLight && theme != AppSettingsStore.ThemeDark;
            _loading = false;
        }

        private void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;

            string theme = sender == RbThemeLight ? AppSettingsStore.ThemeLight
                         : sender == RbThemeDark ? AppSettingsStore.ThemeDark
                         : AppSettingsStore.ThemeSystem;
            if (theme == AppSettingsStore.Theme) return;

            AppSettingsStore.Theme = theme;
            SaveSettings(this);
            ThemeManager.Apply(theme);
        }

        private void LoadFormats()
        {
            _loading = true;

            // Currency: a preset, or "Other..." with the symbol in the box next to it.
            var symbol = AppSettingsStore.CurrencySymbol ?? string.Empty;
            var preset = CurrencyChoices.FirstOrDefault(c => c.Value == symbol && c.Value != CustomCurrency);
            CmbCurrency.SelectedItem = preset ?? CurrencyChoices.Last();
            TxtCustomCurrency.Text = preset == null ? symbol : string.Empty;
            TxtCustomCurrency.Visibility = preset == null ? Visibility.Visible : Visibility.Collapsed;

            // Date format: each option shows today's date in that format.
            var today = DateTime.Today;
            var dateChoices = DatePatterns
                .Select(p => p == AppSettingsStore.DateFormatSystem
                    ? new Choice(p, $"Windows setting  ({today:d})")
                    : new Choice(p, $"{today.ToString(p)}   ({p})"))
                .ToList();
            var current = AppSettingsStore.DateFormat;
            if (!DatePatterns.Contains(current))   // a pattern typed into settings.json by hand
                dateChoices.Add(new Choice(current, $"{Fmt.Date(today)}   ({current})"));
            CmbDateFormat.ItemsSource = dateChoices;
            CmbDateFormat.SelectedItem = dateChoices.First(c => c.Value == current);

            _loading = false;
            UpdatePreview();
        }

        private void CmbCurrency_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(CmbCurrency.SelectedItem is Choice choice)) return;

            if (choice.Value == CustomCurrency)
            {
                TxtCustomCurrency.Visibility = Visibility.Visible;
                TxtCustomCurrency.Focus();
                ApplyCurrency(TxtCustomCurrency.Text);
            }
            else
            {
                TxtCustomCurrency.Visibility = Visibility.Collapsed;
                ApplyCurrency(choice.Value);
            }
        }

        private void TxtCustomCurrency_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loading || TxtCustomCurrency.Visibility != Visibility.Visible) return;
            ApplyCurrency(TxtCustomCurrency.Text);
        }

        private void ApplyCurrency(string symbol)
        {
            symbol = (symbol ?? string.Empty).Trim();
            if (symbol == AppSettingsStore.CurrencySymbol) return;

            AppSettingsStore.CurrencySymbol = symbol;
            SaveSettings(this);
            UpdatePreview();
            Fmt.NotifyFormatChanged();
        }

        private void CmbDateFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(CmbDateFormat.SelectedItem is Choice choice)) return;
            if (choice.Value == AppSettingsStore.DateFormat) return;

            AppSettingsStore.DateFormat = choice.Value;
            SaveSettings(this);
            UpdatePreview();
            Fmt.NotifyFormatChanged();
        }

        private void UpdatePreview()
        {
            TxtFormatPreview.Text = $"{Fmt.Money(15000m)}      {Fmt.SignedMoney(-699.5m)}      {Fmt.Date(DateTime.Today)}";
        }

        // ================================================================ PIN lock

        private void LoadSecurity()
        {
            bool on = _pin.HasPin;

            TxtPinStatus.Text = on ? "On" : "Off";
            if (on) TxtPinStatus.Foreground = OkBrush;
            else TxtPinStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");   // follows theme changes
            PinStatusBadge.Background = on
                ? new SolidColorBrush(Color.FromArgb(0x26, 0x16, 0xA3, 0x4A))
                : new SolidColorBrush(Color.FromArgb(0x26, 0x64, 0x74, 0x8B));

            BtnSetPin.Content = on ? "Change PIN" : "Set up a PIN";
            BtnRemovePin.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            BtnLockNow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            PanelAutoLock.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

            _loading = true;
            int minutes = AppSettingsStore.AutoLockMinutes;
            var items = (List<Choice>)CmbAutoLock.ItemsSource;
            CmbAutoLock.SelectedItem = items.FirstOrDefault(c => c.Value == minutes.ToString())
                                       ?? items.OrderBy(c => Math.Abs(int.Parse(c.Value) - minutes)).First();
            _loading = false;
        }

        private void CmbAutoLock_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(CmbAutoLock.SelectedItem is Choice choice)) return;
            AppSettingsStore.AutoLockMinutes = int.Parse(choice.Value);
            SaveSettings(this);
        }

        private void BtnSetPin_Click(object sender, RoutedEventArgs e)
            => OpenPinDialog(_pin.HasPin ? PinMode.Change : PinMode.Set);

        private void BtnRemovePin_Click(object sender, RoutedEventArgs e) => OpenPinDialog(PinMode.Remove);

        private void BtnLockNow_Click(object sender, RoutedEventArgs e) => _pin.RequestLock();

        private void OpenPinDialog(PinMode mode)
        {
            _pinMode = mode;

            TxtPinTitle.Text = mode == PinMode.Set ? "Set up a PIN" : mode == PinMode.Change ? "Change your PIN" : "Turn off the PIN lock?";
            TxtPinSubtitle.Text = mode == PinMode.Set
                ? "Coin Trace will ask for it every time it opens."
                : mode == PinMode.Change
                    ? "Enter your current PIN, then the new one."
                    : "Enter your PIN to confirm. Coin Trace will open without asking from now on.";

            PanelCurrentPin.Visibility = mode == PinMode.Set ? Visibility.Collapsed : Visibility.Visible;
            PanelNewPin.Visibility = mode == PinMode.Remove ? Visibility.Collapsed : Visibility.Visible;

            BtnConfirmPin.Content = mode == PinMode.Set ? "Turn on" : mode == PinMode.Change ? "Change" : "Turn off";
            BtnConfirmPin.Style = (Style)FindResource(mode == PinMode.Remove ? "DangerButtonStyle" : "PrimaryButtonStyle");

            PbCurrentPin.Clear();
            PbNewPin.Clear();
            PbConfirmPin.Clear();
            ShowPinError(null);

            ShowOverlay(PinCard);
            FocusLater(mode == PinMode.Set ? PbNewPin : PbCurrentPin);
        }

        private void ShowPinError(string message)
        {
            TxtPinError.Text = message ?? string.Empty;
            TxtPinError.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PinBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // Digits only (pasted text is checked by ValidateNewPin anyway).
            e.Handled = !e.Text.All(char.IsDigit);
        }

        private void BtnConfirmPin_Click(object sender, RoutedEventArgs e) => ConfirmPin();

        private void ConfirmPin()
        {
            // 1. The current PIN, when changing or removing one. Wrong tries count
            //    toward the same throttle as the lock screen.
            if (_pinMode != PinMode.Set)
            {
                int wait = _pin.SecondsUntilRetry();
                if (wait > 0)
                {
                    ShowPinError($"Too many wrong tries. Try again in {wait} seconds.");
                    return;
                }
                if (!_pin.Verify(PbCurrentPin.Password))
                {
                    int left = PinService.FreeAttempts - _pin.FailedAttempts;
                    ShowPinError(left > 0
                        ? $"That's not your current PIN. {left} {(left == 1 ? "try" : "tries")} left before a short wait."
                        : $"That's not your current PIN. Try again in {_pin.SecondsUntilRetry()} seconds.");
                    PbCurrentPin.Clear();
                    PbCurrentPin.Focus();
                    return;
                }
            }

            try
            {
                if (_pinMode == PinMode.Remove)
                {
                    _pin.RemovePin();
                    CloseOverlay();
                    ShowStatus(TxtPinMessage, "PIN lock turned off.", ok: true);
                    return;
                }

                // 2. The new PIN, typed twice.
                var newPin = PbNewPin.Password;
                var error = PinService.ValidateNewPin(newPin);
                if (error != null)
                {
                    ShowPinError(error);
                    PbNewPin.Focus();
                    return;
                }
                if (newPin != PbConfirmPin.Password)
                {
                    ShowPinError("The two PINs don't match.");
                    PbConfirmPin.Clear();
                    PbConfirmPin.Focus();
                    return;
                }

                _pin.SetPin(newPin);
                var mode = _pinMode;
                CloseOverlay();
                ShowStatus(TxtPinMessage, mode == PinMode.Set
                    ? "PIN lock is on. Coin Trace will ask for it the next time it opens."
                    : "PIN changed.", ok: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                ShowPinError(ex.Message);
            }
        }

        // ================================================================ backups

        private void LoadBackups()
        {
            _loading = true;
            ChkAutoBackup.IsChecked = AppSettingsStore.AutoBackup;
            PanelKeep.IsEnabled = AppSettingsStore.AutoBackup;

            var keepItems = (List<Choice>)CmbKeep.ItemsSource;
            int keep = AppSettingsStore.BackupKeepCount;
            if (!keepItems.Any(c => c.Value == keep.ToString()))
            {
                keepItems = keepItems.Concat(new[] { new Choice(keep.ToString(), keep.ToString()) })
                                     .OrderBy(c => int.Parse(c.Value)).ToList();
                CmbKeep.ItemsSource = keepItems;
            }
            CmbKeep.SelectedItem = keepItems.First(c => c.Value == keep.ToString());
            _loading = false;

            var last = AppSettingsStore.LastAutoBackup;
            TxtLastAuto.Text = last.HasValue
                ? $"daily backups  ·  last one {(last.Value.Date == DateTime.Today ? "today" : Fmt.Date(last.Value))}"
                : "daily backups  ·  none made yet";

            bool custom = !string.IsNullOrWhiteSpace(AppSettingsStore.BackupFolder);
            TxtBackupFolder.Text = _backups.BackupFolder;
            BtnDefaultBackupFolder.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;

            RefreshBackupList();
        }

        private void RefreshBackupList()
        {
            List<BackupService.BackupInfo> list;
            try
            {
                list = _backups.ListBackups();
            }
            catch (Exception ex)
            {
                list = new List<BackupService.BackupInfo>();
                ShowStatus(TxtBackupMessage, $"Couldn't read the backup folder: {ex.Message}", ok: false);
            }

            ListBackups.ItemsSource = list;
            TxtNoBackups.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TxtBackupCount.Text = list.Count == 0 ? string.Empty
                : list.Count == 1 ? "1 backup"
                : $"{list.Count} backups";
        }

        private void BtnBackupNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                var path = _backups.CreateBackup(BackupService.BackupKind.Manual);
                ShowStatus(TxtBackupMessage, $"Backed up to {Path.GetFileName(path)}.", ok: true);
            }
            catch (Exception ex)
            {
                ShowStatus(TxtBackupMessage, $"Backup failed: {ex.Message}", ok: false);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            RefreshBackupList();
        }

        private void BtnSaveCopy_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save a Coin Trace backup",
                FileName = $"CoinTrace-backup-{DateTime.Now:yyyyMMdd-HHmmss}",
                DefaultExt = ".zip",
                Filter = "Coin Trace backup (*.zip)|*.zip",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                _backups.SaveCopyTo(dialog.FileName);
                ShowStatus(TxtBackupMessage, $"Saved a copy to {dialog.FileName}.", ok: true);
            }
            catch (Exception ex)
            {
                ShowStatus(TxtBackupMessage, $"Couldn't save the copy: {ex.Message}", ok: false);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            RefreshBackupList();   // in case it was saved into the backup folder
        }

        private void BtnRestoreFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Pick a Coin Trace backup to restore",
                Filter = "Coin Trace backup (*.zip)|*.zip",
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(_backups.BackupFolder) ? _backups.BackupFolder : string.Empty
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            ConfirmRestore(dialog.FileName, null);
        }

        private void BtnRestoreRow_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is BackupService.BackupInfo backup)
                ConfirmRestore(backup.Path, backup);
        }

        private void BtnDeleteRow_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is BackupService.BackupInfo backup)) return;

            ShowConfirm(
                title: "Delete this backup?",
                message: $"{backup.KindLabel} backup from {backup.CreatedText} ({backup.SizeText}). The file is deleted for good - your current data isn't touched.",
                icon: PackIconKind.DeleteOutline,
                color: Color.FromRgb(0xEF, 0x44, 0x44),
                confirmText: "Delete",
                confirmStyle: "DangerButtonStyle",
                action: () =>
                {
                    _backups.Delete(backup);
                    CloseOverlay();
                    ShowStatus(TxtBackupMessage, $"Deleted {backup.FileName}.", ok: true);
                    RefreshBackupList();
                });
        }

        private void ConfirmRestore(string path, BackupService.BackupInfo info)
        {
            List<string> files;
            try
            {
                files = _backups.Inspect(path);
            }
            catch (InvalidDataException ex)
            {
                ShowStatus(TxtBackupMessage, ex.Message, ok: false);
                return;
            }

            string when = info != null ? $"the {info.KindLabel.ToLowerInvariant()} backup from {info.CreatedText}" : Path.GetFileName(path);
            int photos = files.Count(BackupService.IsPhotoEntry);
            string contents = string.Join(", ", files.Where(f => !BackupService.IsPhotoEntry(f))
                                                    .Select(f => Path.GetFileNameWithoutExtension(f).Replace('-', ' ')))
                              + (photos == 0 ? string.Empty : photos == 1 ? ", 1 photo" : $", {photos} photos");

            ShowConfirm(
                title: "Restore this backup?",
                message: $"Your current data will be replaced with {when} ({contents}).\n\n"
                       + "A copy of your current data is saved first (\"Before restore\" in the list), so you can undo this. "
                       + "Coin Trace will restart to load the restored data. Settings and the PIN stay as they are.",
                icon: PackIconKind.BackupRestore,
                color: Color.FromRgb(0xF5, 0x9E, 0x0B),
                confirmText: "Restore and restart",
                confirmStyle: "WarningButtonStyle",
                action: () =>
                {
                    Mouse.OverrideCursor = Cursors.Wait;
                    try
                    {
                        _backups.Restore(path);
                    }
                    finally
                    {
                        Mouse.OverrideCursor = null;
                    }
                    RestartApp();
                });
        }

        /// <summary>Starts a fresh copy of the app and closes this one, so every page loads the restored files.</summary>
        private void RestartApp()
        {
            try
            {
                var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe))
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(Window.GetWindow(this),
                    $"Your data was restored, but Coin Trace couldn't restart itself ({ex.Message}).\n\nPlease open it again.",
                    "Restore", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Application.Current.Shutdown();
        }

        private void ChkAutoBackup_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            AppSettingsStore.AutoBackup = ChkAutoBackup.IsChecked == true;
            PanelKeep.IsEnabled = AppSettingsStore.AutoBackup;
            SaveSettings(this);
        }

        private void CmbKeep_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !(CmbKeep.SelectedItem is Choice choice)) return;
            AppSettingsStore.BackupKeepCount = int.Parse(choice.Value);
            if (!SaveSettings(this)) return;

            int removed = _backups.PruneAutoBackups(AppSettingsStore.BackupKeepCount);
            if (removed > 0)
                ShowStatus(TxtBackupMessage, removed == 1 ? "Removed 1 older automatic backup." : $"Removed {removed} older automatic backups.", ok: true);
            RefreshBackupList();
        }

        private void BtnChangeBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            var folder = PickFolder(_backups.BackupFolder);
            if (folder == null) return;

            try
            {
                Directory.CreateDirectory(folder);
                // Make sure we can actually write there before switching to it.
                var probe = Path.Combine(folder, ".cointrace-write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                ShowStatus(TxtBackupMessage, $"Can't save backups in that folder: {ex.Message}", ok: false);
                return;
            }

            AppSettingsStore.BackupFolder = folder;
            if (SaveSettings(this))
                ShowStatus(TxtBackupMessage, "Backups will be saved in the new folder. Earlier backups stay where they were.", ok: true);
            LoadBackups();
        }

        private void BtnDefaultBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            AppSettingsStore.BackupFolder = string.Empty;
            SaveSettings(this);
            ShowStatus(TxtBackupMessage, "Backups go to the default folder again.", ok: true);
            LoadBackups();
        }

        private void BtnOpenBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Directory.CreateDirectory(_backups.BackupFolder); } catch { /* opening will report it */ }
            ExportHelper.OpenWithShell(_backups.BackupFolder, Window.GetWindow(this));
        }

        /// <summary>A folder picker: the real one on .NET 8+, the "save a file here" trick before that.</summary>
        private string PickFolder(string start)
        {
#if NET8_0_OR_GREATER
            var dialog = new OpenFolderDialog
            {
                Title = "Pick a folder for backups",
                InitialDirectory = Directory.Exists(start) ? start : string.Empty
            };
            return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FolderName : null;
#else
            var dialog = new SaveFileDialog
            {
                Title = "Open the folder for backups, then click Save",
                FileName = "Backups go here",
                Filter = "Folder|*.folder",
                CheckPathExists = true,
                OverwritePrompt = false,
                InitialDirectory = Directory.Exists(start) ? start : string.Empty
            };
            return dialog.ShowDialog(Window.GetWindow(this)) == true ? Path.GetDirectoryName(dialog.FileName) : null;
#endif
        }

        // ================================================================ data

        private void LoadData()
        {
            TxtDataFolder.Text = _backups.DataFolder;
            TxtSettingsFile.Text = AppSettingsStore.FilePath;

            string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n:N0} {many}";
            var parts = new List<string>();
            try
            {
                DepositManager.Instance.EnsureLoaded();   // also loads borrowers and loans
                parts.Add(Count(BorrowerManager.Instance.Borrowers.Count, "borrower", "borrowers"));
                parts.Add(Count(LoanManager.Instance.Loans.Count, "loan", "loans"));
                parts.Add(Count(DepositManager.Instance.Deposits.Count, "deposit", "deposits"));
            }
            catch (Exception ex) { parts.Add($"Lending data couldn't be read ({ex.Message})"); }
            try
            {
                ExpenseManager.Instance.EnsureLoaded();
                parts.Add(Count(ExpenseManager.Instance.Expenses.Count, "bill", "bills"));
            }
            catch (Exception ex) { parts.Add($"Expenses couldn't be read ({ex.Message})"); }
            try
            {
                SavingsManager.Instance.EnsureLoaded();
                parts.Add(Count(SavingsManager.Instance.Goals.Count, "savings goal", "savings goals"));
                parts.Add(Count(SavingsManager.Instance.Entries.Count, "savings entry", "savings entries"));
            }
            catch (Exception ex) { parts.Add($"Savings couldn't be read ({ex.Message})"); }
            try
            {
                CollateralManager.Instance.EnsureLoaded();
                int items = CollateralManager.Instance.Items.Count;
                if (items > 0) parts.Add(Count(items, "collateral item", "collateral items"));
            }
            catch (Exception ex) { parts.Add($"Collateral couldn't be read ({ex.Message})"); }
            try
            {
                IncomeManager.Instance.EnsureLoaded();
                AccountManager.Instance.EnsureLoaded();
                DebtManager.Instance.EnsureLoaded();
                parts.Add(Count(IncomeManager.Instance.Incomes.Count, "income record", "income records"));
                parts.Add(Count(AccountManager.Instance.Accounts.Count, "account", "accounts"));
                parts.Add(Count(DebtManager.Instance.Debts.Count, "debt", "debts"));
            }
            catch (Exception ex) { parts.Add($"Income / accounts / debts couldn't be read ({ex.Message})"); }
            try
            {
                ProjectManager.Instance.EnsureLoaded();
                int projects = ProjectManager.Instance.Projects.Count;
                if (projects > 0) parts.Add(Count(projects, "project estimate", "project estimates"));
            }
            catch (Exception ex) { parts.Add($"Projects couldn't be read ({ex.Message})"); }

            long bytes = 0;
            try
            {
                bytes = BackupService.DataFiles
                    .Select(f => new FileInfo(Path.Combine(_backups.DataFolder, f)))
                    .Where(f => f.Exists)
                    .Sum(f => f.Length);
                var photos = new DirectoryInfo(CollateralManager.Instance.PhotosFolder);
                if (photos.Exists) bytes += photos.GetFiles().Sum(f => f.Length);
            }
            catch (IOException) { }

            TxtRecordCounts.Text = string.Join("  ·  ", parts)
                + $"\n{(bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1024.0 / 1024.0:0.#} MB")} on disk";
        }

        private void BtnOpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Directory.CreateDirectory(_backups.DataFolder); } catch { /* opening will report it */ }
            ExportHelper.OpenWithShell(_backups.DataFolder, Window.GetWindow(this));
        }

        // ================================================================ overlays

        private bool IsOverlayOpen => OverlayScrim.Visibility == Visibility.Visible;

        private void ShowOverlay(Border card)
        {
            PinCard.Visibility = card == PinCard ? Visibility.Visible : Visibility.Collapsed;
            ConfirmCard.Visibility = card == ConfirmCard ? Visibility.Visible : Visibility.Collapsed;
            OverlayScrim.Visibility = Visibility.Visible;
        }

        private void ShowConfirm(string title, string message, PackIconKind icon, Color color,
                                 string confirmText, string confirmStyle, Action action)
        {
            TxtConfirmTitle.Text = title;
            TxtConfirmMessage.Text = message;
            ConfirmIcon.Kind = icon;
            ConfirmIcon.Foreground = new SolidColorBrush(color);
            ConfirmIconBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, color.R, color.G, color.B));
            BtnConfirm.Content = confirmText;
            BtnConfirm.Style = (Style)FindResource(confirmStyle);
            TxtConfirmError.Visibility = Visibility.Collapsed;
            _confirmAction = action;

            ShowOverlay(ConfirmCard);
            FocusLater(BtnCancelConfirm);   // a stray Enter cancels rather than restoring/deleting
        }

        private void BtnConfirm_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _confirmAction?.Invoke();
            }
            catch (Exception ex)
            {
                TxtConfirmError.Text = ex.Message;
                TxtConfirmError.Visibility = Visibility.Visible;
            }
        }

        private void CloseOverlay()
        {
            OverlayScrim.Visibility = Visibility.Collapsed;
            PinCard.Visibility = Visibility.Collapsed;
            ConfirmCard.Visibility = Visibility.Collapsed;
            _confirmAction = null;
            PbCurrentPin.Clear();
            PbNewPin.Clear();
            PbConfirmPin.Clear();
        }

        private void FocusLater(IInputElement element)
            => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));

        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => CloseOverlay();

        private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CloseOverlay();

        private void SettingsView_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!IsOverlayOpen) return;

            if (e.Key == Key.Escape)
            {
                CloseOverlay();
                e.Handled = true;
                return;
            }

            // Enter confirms the PIN dialog. The confirmation card is left out:
            // Enter presses the focused button (Cancel, unless the user tabbed away).
            if (e.Key == Key.Enter && PinCard.Visibility == Visibility.Visible && !(Keyboard.FocusedElement is Button))
            {
                ConfirmPin();
                e.Handled = true;
            }
        }
    }
}
