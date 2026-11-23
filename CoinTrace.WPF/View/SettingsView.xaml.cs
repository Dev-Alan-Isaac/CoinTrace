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


        /// <summary>One entry of a ComboBox: the stored value and what the user sees.</summary>
        private sealed class Choice
        {
            public Choice(string value, string label) { Value = value; Label = label; }
            public string Value { get; }
            public string Label { get; }
            public override string ToString() => Label;
        }

        private const string CustomCurrency = "\u0001custom";

        private Choice[] _currencyChoices;

        private static readonly string[] DatePatterns =
        {
            AppSettingsStore.DateFormatSystem, "MM/dd/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "dd MMM yyyy", "MMM d, yyyy"
        };

        private static readonly int[] AutoLockChoices = { 0, 1, 5, 10, 15, 30, 60 };
        private static readonly int[] KeepChoices = { 7, 14, 30, 60, 90 };

        public SettingsView()
        {
            InitializeComponent();

            FillChoices();
            CmbKeep.ItemsSource = KeepChoices.Select(n => new Choice(n.ToString(), n.ToString())).ToList();

            Loaded += SettingsView_Loaded;
            Unloaded += SettingsView_Unloaded;
        }

        /// <summary>The dropdown entries that carry translated text (rebuilt when the language changes).</summary>
        private void FillChoices()
        {
            _currencyChoices = new[]
            {
                new Choice("₱", Loc.Get("Str_Settings_CurPHP")),
                new Choice("$", Loc.Get("Str_Settings_CurUSD")),
                new Choice("€", Loc.Get("Str_Settings_CurEUR")),
                new Choice("£", Loc.Get("Str_Settings_CurGBP")),
                new Choice("¥", Loc.Get("Str_Settings_CurJPY")),
                new Choice("₹", Loc.Get("Str_Settings_CurINR")),
                new Choice("", Loc.Get("Str_Settings_CurNone")),
                new Choice(CustomCurrency, Loc.Get("Str_Settings_CurOther"))
            };
            CmbCurrency.ItemsSource = _currencyChoices;
            CmbAutoLock.ItemsSource = AutoLockChoices
                .Select(m => new Choice(m.ToString(), m == 0 ? Loc.Get("Str_Settings_LockNever") : m == 1 ? Loc.Get("Str_Settings_LockAfter1") : m == 60 ? Loc.Get("Str_Settings_LockAfter60") : Loc.Format("Str_Settings_LockAfterN", m)))
                .ToList();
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

        // The section shown last stays selected when you come back to the page.
        private static string _lastSection = "Appearance";

        private const double SidebarExpandedWidth = 280;
        private const double SidebarCollapsedWidth = 56;
        private bool _optionsCollapsed;

        /// <summary>Shrinks the section list to icons only (and back), like the option sidebars in Smart Tools.</summary>
        private void BtnCollapseOptions_Click(object sender, RoutedEventArgs e)
        {
            _optionsCollapsed = !_optionsCollapsed;
            var visibility = _optionsCollapsed ? Visibility.Collapsed : Visibility.Visible;
            TxtOptionsHeaderLabel.Visibility = visibility;
            SepHeader.Visibility = visibility;
            LblNavAppearance.Visibility = visibility;
            LblNavLanguage.Visibility = visibility;
            LblNavSecurity.Visibility = visibility;
            LblNavBackup.Visibility = visibility;
            SidebarContent.Margin = _optionsCollapsed ? new Thickness(4, 4, 4, 16) : new Thickness(12, 4, 12, 16);

            var padding = _optionsCollapsed ? new Thickness(0, 10, 0, 10) : new Thickness(14, 10, 14, 10);
            var alignment = _optionsCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            foreach (var nav in new[] { BtnNavAppearance, BtnNavLanguage, BtnNavSecurity, BtnNavBackup })
            {
                nav.Padding = padding;
                nav.HorizontalContentAlignment = alignment;
            }
            OptionsColumn.Width = new GridLength(_optionsCollapsed ? SidebarCollapsedWidth : SidebarExpandedWidth);
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton { Tag: string section })
                ShowSection(section, animate: true);
        }

        private void ShowSection(string section, bool animate)
        {
            _lastSection = section;
            foreach (var (name, panel) in new (string, FrameworkElement)[]
            {
                ("Appearance", PanelAppearance), ("Language", PanelLanguage), ("Security", PanelSecurity), ("Backup", PanelBackup)
            })
            {
                bool show = name == section;
                panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show && animate) UiMotion.FadeIn(panel, risePx: 8);
            }
            ContentScroller.ScrollToTop();
        }

        private void LoadLanguage()
        {
            _loading = true;
            try
            {
                string language = AppSettingsStore.NormalizeLanguage(AppSettingsStore.Language);
                foreach (var radio in LanguageChoices.Children.OfType<RadioButton>())
                    radio.IsChecked = (string)radio.Tag == language;
            }
            finally
            {
                _loading = false;
            }
        }

        private void RadioLanguage_Click(object sender, RoutedEventArgs e)
        {
            if (_loading || !(sender is RadioButton { Tag: string code })) return;

            AppSettingsStore.Language = code;
            LanguageManager.Apply(AppSettingsStore.Language);
            FillChoices();
            LoadAll();
            bool saved = SaveSettings(this);
            ShowStatus(TxtLanguageMessage, saved ? Loc.Get("Str_Settings_LanguageSaved") : string.Empty, ok: true);
        }

        private void LoadAll()
        {
            LoadLanguage();
            foreach (var nav in new[] { BtnNavAppearance, BtnNavLanguage, BtnNavSecurity, BtnNavBackup })
                nav.IsChecked = (string)nav.Tag == _lastSection;
            ShowSection(_lastSection, animate: false);
            LoadTheme();
            LoadFormats();
            LoadSecurity();
            LoadBackups();
            LoadData();
        }

        private static bool SaveSettings(FrameworkElement owner)
        {
            if (AppSettingsStore.Save()) return true;
            AppDialog.Show(Window.GetWindow(owner),
                Loc.Format("Str_Settings_SaveFailed", AppSettingsStore.FilePath),
                Loc.Get("Str_Settings_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private static void ShowStatus(TextBlock target, string text, bool ok)
        {
            target.Text = text;
            target.SetResourceReference(TextBlock.ForegroundProperty, ok ? "StatusSuccessFg" : "StatusErrorFg");
            target.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ================================================================ appearance

        private void LoadTheme()
        {
            _loading = true;
            var theme = AppSettingsStore.Theme;
            RbThemeLight.IsChecked = theme == AppSettingsStore.ThemeLight;
            RbThemeDark.IsChecked = theme == AppSettingsStore.ThemeDark;
            RbThemeGlass.IsChecked = theme == AppSettingsStore.ThemeGlass;
            RbThemeSystem.IsChecked = theme != AppSettingsStore.ThemeLight && theme != AppSettingsStore.ThemeDark && theme != AppSettingsStore.ThemeGlass;
            _loading = false;
        }

        private void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;

            string theme = sender == RbThemeLight ? AppSettingsStore.ThemeLight
                         : sender == RbThemeDark ? AppSettingsStore.ThemeDark
                         : sender == RbThemeGlass ? AppSettingsStore.ThemeGlass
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
            var preset = _currencyChoices.FirstOrDefault(c => c.Value == symbol && c.Value != CustomCurrency);
            CmbCurrency.SelectedItem = preset ?? _currencyChoices.Last();
            TxtCustomCurrency.Text = preset == null ? symbol : string.Empty;
            TxtCustomCurrency.Visibility = preset == null ? Visibility.Visible : Visibility.Collapsed;

            // Date format: each option shows today's date in that format.
            var today = DateTime.Today;
            var dateChoices = DatePatterns
                .Select(p => p == AppSettingsStore.DateFormatSystem
                    ? new Choice(p, Loc.Format("Str_Settings_DateWindows", today.ToString("d")))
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

            TxtPinStatus.Text = on ? Loc.Get("Str_Settings_PinOn") : Loc.Get("Str_Settings_PinOff");
            // Theme tokens, so the badge follows Light/Dark switches.
            TxtPinStatus.SetResourceReference(TextBlock.ForegroundProperty, on ? "StatusSuccessFg" : "TextSecondary");
            PinStatusBadge.SetResourceReference(Border.BackgroundProperty, on ? "StatusSuccessBg" : "RowBg");

            BtnSetPin.Content = on ? Loc.Get("Str_Settings_PinChange") : Loc.Get("Str_Settings_PinSetUp");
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

            TxtPinTitle.Text = mode == PinMode.Set ? Loc.Get("Str_Settings_PinTitleSet") : mode == PinMode.Change ? Loc.Get("Str_Settings_PinTitleChange") : Loc.Get("Str_Settings_PinTitleRemove");
            TxtPinSubtitle.Text = mode == PinMode.Set
                ? Loc.Get("Str_Settings_PinSubSet")
                : mode == PinMode.Change
                    ? Loc.Get("Str_Settings_PinSubChange")
                    : Loc.Get("Str_Settings_PinSubRemove");

            PanelCurrentPin.Visibility = mode == PinMode.Set ? Visibility.Collapsed : Visibility.Visible;
            PanelNewPin.Visibility = mode == PinMode.Remove ? Visibility.Collapsed : Visibility.Visible;

            BtnConfirmPin.Content = mode == PinMode.Set ? Loc.Get("Str_Settings_PinTurnOn") : mode == PinMode.Change ? Loc.Get("Str_Settings_PinBtnChange") : Loc.Get("Str_Settings_PinTurnOff");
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
                    ShowPinError(Loc.Format("Str_Settings_PinTooMany", wait));
                    return;
                }
                if (!_pin.Verify(PbCurrentPin.Password))
                {
                    int left = PinService.FreeAttempts - _pin.FailedAttempts;
                    ShowPinError(left > 0
                        ? (left == 1 ? Loc.Get("Str_Settings_PinWrongOne") : Loc.Format("Str_Settings_PinWrongMany", left))
                        : Loc.Format("Str_Settings_PinWrongWait", _pin.SecondsUntilRetry()));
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
                    ShowStatus(TxtPinMessage, Loc.Get("Str_Settings_PinMsgOff"), ok: true);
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
                    ShowPinError(Loc.Get("Str_Settings_PinMismatch"));
                    PbConfirmPin.Clear();
                    PbConfirmPin.Focus();
                    return;
                }

                _pin.SetPin(newPin);
                var mode = _pinMode;
                CloseOverlay();
                ShowStatus(TxtPinMessage, mode == PinMode.Set
                    ? Loc.Get("Str_Settings_PinMsgOn")
                    : Loc.Get("Str_Settings_PinMsgChanged"), ok: true);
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
            ChkReminders.IsChecked = AppSettingsStore.RemindersEnabled;
            CmbUiScale.ItemsSource = AppSettingsStore.UiScaleSteps.Select(p => p + "%").ToList();
            CmbUiScale.SelectedIndex = Array.IndexOf(AppSettingsStore.UiScaleSteps, AppSettingsStore.UiScalePercent);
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
                ? Loc.Format("Str_Settings_LastAuto", (last.Value.Date == DateTime.Today ? Loc.Get("Str_Settings_LastAutoToday") : Fmt.Date(last.Value)))
                : Loc.Get("Str_Settings_LastAutoNone");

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
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_BackupFolderUnreadable", ex.Message), ok: false);
            }

            ListBackups.ItemsSource = list;
            TxtNoBackups.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TxtBackupCount.Text = list.Count == 0 ? string.Empty
                : list.Count == 1 ? Loc.Get("Str_Settings_BackupsOne")
                : Loc.Format("Str_Settings_BackupsMany", list.Count);
        }

        private void BtnBackupNow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                var path = _backups.CreateBackup(BackupService.BackupKind.Manual);
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_BackedUpTo", Path.GetFileName(path)), ok: true);
            }
            catch (Exception ex)
            {
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_BackupFailed", ex.Message), ok: false);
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
                Title = Loc.Get("Str_Settings_SaveCopyTitle"),
                FileName = $"CoinTrace-backup-{DateTime.Now:yyyyMMdd-HHmmss}",
                DefaultExt = ".zip",
                Filter = Loc.Get("Str_Settings_ZipFilter"),
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                _backups.SaveCopyTo(dialog.FileName);
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_SavedCopyTo", dialog.FileName), ok: true);
            }
            catch (Exception ex)
            {
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_CopyFailed", ex.Message), ok: false);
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
                Title = Loc.Get("Str_Settings_RestorePickTitle"),
                Filter = Loc.Get("Str_Settings_ZipFilter"),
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
                title: Loc.Get("Str_Settings_DeleteConfirmTitle"),
                message: Loc.Format("Str_Settings_DeleteConfirmMsg", backup.KindLabel, backup.CreatedText, backup.SizeText),
                icon: PackIconKind.DeleteOutline,
                fgKey: "SidebarErrorFg",
                bgKey: "SidebarErrorBg",
                confirmText: Loc.Get("Str_Settings_DeleteConfirmBtn"),
                confirmStyle: "DangerButtonStyle",
                action: () =>
                {
                    _backups.Delete(backup);
                    CloseOverlay();
                    ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_Deleted", backup.FileName), ok: true);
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

            string when = info != null ? Loc.Format("Str_Settings_RestoreWhenKind", info.KindLabel.ToLowerInvariant(), info.CreatedText) : Path.GetFileName(path);
            int photos = files.Count(BackupService.IsPhotoEntry);
            string contents = string.Join(", ", files.Where(f => !BackupService.IsPhotoEntry(f))
                                                    .Select(f => Path.GetFileNameWithoutExtension(f).Replace('-', ' ')))
                              + (photos == 0 ? string.Empty : photos == 1 ? Loc.Get("Str_Settings_PhotoOne") : Loc.Format("Str_Settings_PhotosMany", photos));

            ShowConfirm(
                title: Loc.Get("Str_Settings_RestoreConfirmTitle"),
                message: Loc.Format("Str_Settings_RestoreConfirmMsg", when, contents),
                icon: PackIconKind.BackupRestore,
                fgKey: "SidebarWarningFg",
                bgKey: "SidebarWarningBg",
                confirmText: Loc.Get("Str_Settings_RestoreConfirmBtn"),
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
                AppDialog.Show(Window.GetWindow(this),
                    Loc.Format("Str_Settings_RestartFailed", ex.Message),
                    Loc.Get("Str_Settings_RestoreTitleShort"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Application.Current.Shutdown();
        }

        /// <summary>Shows a sample notification right now (same look as the daily reminder) so the icon and text can be checked.</summary>
        private void BtnTestToast_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Smart_Tools.WPF.Controllers.ToastNotificationManager.ShowToast(
                    Loc.Get("Str_Remind_Title"), Loc.Get("Str_Settings_TestToastBody"));
                TxtTestToast.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                TxtTestToast.Text = Loc.Format("Str_Settings_TestToastFailed", ex.Message);
                TxtTestToast.Visibility = Visibility.Visible;
            }
        }

        private void CmbUiScale_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || CmbUiScale.SelectedIndex < 0) return;
            AppSettingsStore.UiScalePercent = AppSettingsStore.UiScaleSteps[CmbUiScale.SelectedIndex];
            SaveSettings(this);
        }

        private void ChkReminders_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            AppSettingsStore.RemindersEnabled = ChkReminders.IsChecked == true;
            SaveSettings(this);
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
                ShowStatus(TxtBackupMessage, removed == 1 ? Loc.Get("Str_Settings_RemovedOne") : Loc.Format("Str_Settings_RemovedMany", removed), ok: true);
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
                ShowStatus(TxtBackupMessage, Loc.Format("Str_Settings_FolderCant", ex.Message), ok: false);
                return;
            }

            AppSettingsStore.BackupFolder = folder;
            if (SaveSettings(this))
                ShowStatus(TxtBackupMessage, Loc.Get("Str_Settings_FolderChanged"), ok: true);
            LoadBackups();
        }

        private void BtnDefaultBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            AppSettingsStore.BackupFolder = string.Empty;
            SaveSettings(this);
            ShowStatus(TxtBackupMessage, Loc.Get("Str_Settings_FolderDefault"), ok: true);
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
                Title = Loc.Get("Str_Settings_PickFolderTitle"),
                InitialDirectory = Directory.Exists(start) ? start : string.Empty
            };
            return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FolderName : null;
#else
            var dialog = new SaveFileDialog
            {
                Title = Loc.Get("Str_Settings_PickFolderTitle"),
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

            string Count(int n, string key) => n == 1 ? Loc.Get($"Str_Settings_Cnt{key}One") : Loc.Format($"Str_Settings_Cnt{key}Many", n.ToString("N0"));
            var parts = new List<string>();
            try
            {
                DepositManager.Instance.EnsureLoaded();   // also loads borrowers and loans
                parts.Add(Count(BorrowerManager.Instance.Borrowers.Count, "Borrower"));
                parts.Add(Count(LoanManager.Instance.Loans.Count, "Loan"));
                parts.Add(Count(DepositManager.Instance.Deposits.Count, "Deposit"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadLending", ex.Message)); }
            try
            {
                ExpenseManager.Instance.EnsureLoaded();
                parts.Add(Count(ExpenseManager.Instance.Expenses.Count, "Bill"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadExpenses", ex.Message)); }
            try
            {
                SavingsManager.Instance.EnsureLoaded();
                parts.Add(Count(SavingsManager.Instance.Goals.Count, "Goal"));
                parts.Add(Count(SavingsManager.Instance.Entries.Count, "Entry"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadSavings", ex.Message)); }
            try
            {
                CollateralManager.Instance.EnsureLoaded();
                int items = CollateralManager.Instance.Items.Count;
                if (items > 0) parts.Add(Count(items, "Collateral"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadCollateral", ex.Message)); }
            try
            {
                IncomeManager.Instance.EnsureLoaded();
                AccountManager.Instance.EnsureLoaded();
                DebtManager.Instance.EnsureLoaded();
                parts.Add(Count(IncomeManager.Instance.Incomes.Count, "Income"));
                parts.Add(Count(AccountManager.Instance.Accounts.Count, "Account"));
                parts.Add(Count(DebtManager.Instance.Debts.Count, "Debt"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadIncome", ex.Message)); }
            try
            {
                ProjectManager.Instance.EnsureLoaded();
                int projects = ProjectManager.Instance.Projects.Count;
                if (projects > 0) parts.Add(Count(projects, "Project"));
            }
            catch (Exception ex) { parts.Add(Loc.Format("Str_Settings_ReadProjects", ex.Message)); }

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
                + "\n" + Loc.Format("Str_Settings_OnDisk", (bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1024.0 / 1024.0:0.#} MB"));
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
            GlassBackdrop.Show(OverlayScrim);
        }

        private void ShowConfirm(string title, string message, PackIconKind icon, string fgKey, string bgKey,
                                 string confirmText, string confirmStyle, Action action)
        {
            TxtConfirmTitle.Text = title;
            TxtConfirmMessage.Text = message;
            ConfirmIcon.Kind = icon;
            ConfirmIcon.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            ConfirmIconBadge.SetResourceReference(Border.BackgroundProperty, bgKey);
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
            GlassBackdrop.Hide(OverlayScrim);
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
