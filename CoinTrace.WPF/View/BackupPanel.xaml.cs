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
        LoadSheet();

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
    //  Spreadsheet in the cloud
    // =================================================================

    private void LoadSheet()
    {
        string? path = Backups.SheetPath;
        TxtSheetFile.Text = path ?? Loc.T("Str_Sheet_None");
        TxtSheetUpdated.Text = Backups.SheetUpdated is { } t ? Loc.F("Str_Sheet_Updated", When(t)) : "";
        TxtSheetUpdated.Visibility = path != null && Backups.SheetUpdated != null ? Visibility.Visible : Visibility.Collapsed;
        BtnSheetUpdate.Visibility = BtnSheetRestore.Visibility = BtnSheetStop.Visibility = ChkSheetAuto.Visibility = path != null ? Visibility.Visible : Visibility.Collapsed;
        ChkSheetAuto.IsChecked = Backups.SheetAuto;
        if (path != null && Backups.SheetProblem is { } problem) ShowSheetResult(Loc.T(problem), ok: false);
    }

    private void ShowSheetResult(string text, bool ok)
    {
        TxtSheetResult.Text = text;
        TxtSheetResult.SetResourceReference(TextBlock.ForegroundProperty, ok ? "StatusSuccessFg" : "StatusErrorFg");
        TxtSheetResult.Visibility = Visibility.Visible;
    }

    /// <summary>Off the screen's thread: a file that is only in the cloud is downloaded first, which can take a while.</summary>
    private async Task<T> OnSheet<T>(Func<T> work)
    {
        SheetButtons.IsEnabled = false;
        try { return await Task.Run(work); }
        finally { SheetButtons.IsEnabled = true; }
    }

    private void ChkSheetAuto_Click(object sender, RoutedEventArgs e) => Backups.SheetAuto = ChkSheetAuto.IsChecked == true;

    private async void BtnSheetChoose_Click(object sender, RoutedEventArgs e)
    {
        string? current = Backups.SheetPath;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Str_Sheet_Choose"),
            Filter = "Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = current != null ? Path.GetFileName(current) : "CoinTrace.xlsx",
            InitialDirectory = current != null ? Path.GetDirectoryName(current) : Environment.GetEnvironmentVariable("OneDrive") ?? "",
            OverwritePrompt = false,   // choosing a file replaces nothing; "Update now" asks when it would
        };
        if (dialog.ShowDialog(Window) != true) return;
        var content = await OnSheet(() => Backups.ConnectSheet(dialog.FileName));
        LoadSheet();
        switch (content)
        {
            case SheetContent.Nothing: await UpdateSheet(replaceOther: false); break;
            case SheetContent.OtherBackup: ShowSheetResult(Loc.T("Str_Sheet_HasBackup"), ok: true); break;
            case SheetContent.Foreign: ShowSheetResult(Loc.T("Str_Sheet_HasOther"), ok: false); break;
            default: ShowSheetResult(Loc.T("Str_Sheet_InUse"), ok: false); break;
        }
    }

    private async void BtnSheetUpdate_Click(object sender, RoutedEventArgs e)
    {
        var content = await OnSheet(Backups.InspectSheet);
        if (content is SheetContent.OtherBackup or SheetContent.Foreign)
            Window.ShowModalCard(close => new ConfirmDialogView(
                Loc.T("Str_Sheet_ReplaceTitle"),
                Loc.T(content == SheetContent.Foreign ? "Str_Sheet_ReplaceOther" : "Str_Sheet_ReplaceBackup"),
                Loc.T("Str_Sheet_Replace"), danger: true, async () => await UpdateSheet(replaceOther: true), close));
        else
            await UpdateSheet(replaceOther: false);
    }

    private async Task UpdateSheet(bool replaceOther)
    {
        string? problem = await OnSheet(() => Backups.UpdateSheet(replaceOther));
        ShowSheetResult(Loc.T(problem ?? "Str_Sheet_Done"), ok: problem == null);
    }

    private async void BtnSheetRestore_Click(object sender, RoutedEventArgs e)
    {
        if (await OnSheet(Backups.ReadSheet) is not { } info)
        {
            ShowSheetResult(Loc.T("Str_Sheet_NoBackup"), ok: false);
            return;
        }
        Window.ShowModalCard(close => new ConfirmDialogView(
            Loc.T("Str_Backup_RestoreTitle"),
            Loc.F("Str_Backup_RestoreText", When(info.Created), info.Summary),
            Loc.T("Str_Backup_Restore"), danger: true,
            () =>
            {
                string? problem = Backups.RestoreSheet();
                LoadSheet();
                ShowSheetResult(Loc.T(problem ?? "Str_Backup_Restored"), ok: problem == null);
            }, close));
    }

    private void BtnSheetStop_Click(object sender, RoutedEventArgs e)
    {
        Backups.DisconnectSheet();
        LoadSheet();
        ShowSheetResult(Loc.T("Str_Sheet_Stopped"), ok: true);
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
