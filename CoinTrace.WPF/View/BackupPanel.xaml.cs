using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;
using static CoinTrace.WPF.Modules.BackupService;

namespace CoinTrace.WPF.View;

/// <summary>Settings > Backup. The work is in <see cref="BackupService"/>; this only shows it.</summary>
public partial class BackupPanel : UserControl
{
    private bool _loading;
    private static BackupService Backups => BackupService.Instance;

    private sealed record Row(BackupInfo Info, string When, string Kind, string Size, string Summary);

    public BackupPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Backups.Changed += OnBackupsChanged;
            ThemeManager.LanguageChanged += OnLanguageChanged;
            Load();
        };
        Unloaded += (_, _) =>
        {
            Backups.Changed -= OnBackupsChanged;
            ThemeManager.LanguageChanged -= OnLanguageChanged;
        };
    }

    // backups are also made by the watcher on another thread
    private void OnBackupsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Load);

    private void OnLanguageChanged(object? sender, EventArgs e) => Load();

    private void Load()
    {
        _loading = true;
        ChkAuto.IsChecked = Backups.AutoOnChange;
        ChkDaily.IsChecked = Backups.OncePerDay;

        CmbKeepCount.Items.Clear();
        foreach (int n in KeepCountChoices) CmbKeepCount.Items.Add(new ComboBoxItem { Tag = n, Content = Loc.F("Str_Backup_Newest", n) });
        CmbKeepCount.SelectedIndex = Math.Max(0, Array.IndexOf(KeepCountChoices, Backups.KeepCount));

        CmbKeepDays.Items.Clear();
        foreach (int d in KeepDaysChoices) CmbKeepDays.Items.Add(new ComboBoxItem { Tag = d, Content = d == 0 ? Loc.T("Str_Backup_Forever") : Loc.F("Str_Backup_Days", d) });
        CmbKeepDays.SelectedIndex = Math.Max(0, Array.IndexOf(KeepDaysChoices, Backups.KeepDays));
        _loading = false;

        var backups = Backups.GetBackups();
        List.ItemsSource = backups.Select(b => new Row(b, When(b.Created), KindText(b.Kind), SizeText(b.SizeBytes), b.Summary)).ToList();
        TxtEmpty.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtLast.Text = backups.Count == 0 ? Loc.T("Str_Backup_NoneYet") : Loc.F("Str_Backup_Last", When(backups[0].Created), backups.Count);
    }

    private static string When(DateTime t) => t.ToString("g", CultureInfo.CurrentUICulture);

    private static string KindText(BackupKind k) => Loc.T(k switch
    {
        BackupKind.Auto => "Str_Backup_KindAuto",
        BackupKind.BeforeRestore => "Str_Backup_KindBefore",
        _ => "Str_Backup_KindManual",
    });

    private static string SizeText(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1024.0 / 1024.0:0.#} MB";

    private void ShowResult(string text, bool ok)
    {
        TxtResult.Text = text;
        TxtResult.SetResourceReference(TextBlock.ForegroundProperty, ok ? "StatusSuccessFg" : "StatusErrorFg");
        TxtResult.Visibility = Visibility.Visible;
    }

    // =================================================================
    //  Options
    // =================================================================

    private void ChkAuto_Click(object sender, RoutedEventArgs e) => Backups.AutoOnChange = ChkAuto.IsChecked == true;

    private void ChkDaily_Click(object sender, RoutedEventArgs e) => Backups.OncePerDay = ChkDaily.IsChecked == true;

    private void CmbKeepCount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbKeepCount.SelectedItem is not ComboBoxItem { Tag: int n }) return;
        Backups.KeepCount = n;
    }

    private void CmbKeepDays_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CmbKeepDays.SelectedItem is not ComboBoxItem { Tag: int d }) return;
        Backups.KeepDays = d;
    }

    // =================================================================
    //  Buttons
    // =================================================================

    private void BtnBackupNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Backups.CreateBackup(BackupKind.Manual);
            ShowResult(Loc.T("Str_Backup_Done"), ok: true);
        }
        catch (InvalidOperationException)
        {
            ShowResult(Loc.T("Str_Backup_NoData"), ok: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowResult(Loc.T("Str_Backup_Failed"), ok: false);
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Backups.BackupFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Backups.BackupFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowResult(Loc.T("Str_Backup_Failed"), ok: false);
        }
    }

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not BackupInfo info) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Backup_RestoreTitle"),
            Loc.F("Str_Backup_RestoreText", When(info.Created), info.Summary),
            Loc.T("Str_Backup_Restore"), danger: true,
            () =>
            {
                string? problem = Backups.Restore(info);
                ShowResult(problem == null ? Loc.T("Str_Backup_Restored") : Loc.T(problem), ok: problem == null);
            }, close));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not BackupInfo info) return;
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Backup_DeleteTitle"),
            Loc.F("Str_Backup_DeleteText", When(info.Created)),
            Loc.T("Str_Backup_Delete"), danger: true,
            () =>
            {
                try { Backups.Delete(info); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowResult(Loc.T("Str_Backup_Failed"), ok: false); }
            }, close));
    }
}
