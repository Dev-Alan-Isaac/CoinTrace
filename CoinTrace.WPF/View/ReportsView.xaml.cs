using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The monthly reports: Personal, Net worth and Lent, as cards and charts on screen; Print / PDF gives the detailed tables.</summary>
public partial class ReportsView : UserControl
{
    private bool _loading;

    public ReportsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Watch(true);
            Reload();
        };
        Unloaded += (_, _) => Watch(false);
    }

    private void Watch(bool on)
    {
        if (on)
        {
            LoanStore.Instance.Changed += OnChanged;   // also raised for deposits and borrowers
            ExpenseStore.Instance.Changed += OnChanged;
            BudgetStore.Instance.Changed += OnChanged;
            AccountStore.Instance.Changed += OnChanged;
            DebtStore.Instance.Changed += OnChanged;
            GoalStore.Instance.Changed += OnChanged;
            CategoryStore.Instance.Changed += OnChanged;
            Preferences.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            ThemeManager.ThemeChanged += OnChanged;   // the chart colours are picked for the theme
        }
        else
        {
            LoanStore.Instance.Changed -= OnChanged;
            ExpenseStore.Instance.Changed -= OnChanged;
            BudgetStore.Instance.Changed -= OnChanged;
            AccountStore.Instance.Changed -= OnChanged;
            DebtStore.Instance.Changed -= OnChanged;
            GoalStore.Instance.Changed -= OnChanged;
            CategoryStore.Instance.Changed -= OnChanged;
            Preferences.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
            ThemeManager.ThemeChanged -= OnChanged;
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Reload);

    private static ReportData Data() => new(
        BorrowerStore.Instance.All, LoanStore.Instance.All, DepositStore.Instance.All, ExpenseStore.Instance.All, BudgetStore.Instance.All,
        AccountStore.Instance.All, AccountStore.Instance.Movements, DebtStore.Instance.All, GoalStore.Instance.All);

    /// <summary>A report made from a file that cannot be read would be missing things, so it says so (also on paper).</summary>
    private static string? Notice()
        => LoanStore.Instance.LoadError != null || DepositStore.Instance.LoadError != null || ExpenseStore.Instance.LoadError != null
            || BudgetStore.Instance.LoadError != null || AccountStore.Instance.LoadError != null || DebtStore.Instance.LoadError != null
            || GoalStore.Instance.LoadError != null
                ? Loc.T("Str_Report_Incomplete")
                : null;

    private DateOnly SelectedMonth => (CmbMonth.SelectedItem as ComboBoxItem)?.Tag as DateOnly? ?? DateOnly.FromDateTime(DateTime.Today);

    private void Reload()
    {
        _loading = true;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var chosen = CmbMonth.Items.Count == 0 ? new DateOnly(today.Year, today.Month, 1) : SelectedMonth;
        var months = ReportBuilder.Months(Data(), today).ToList();
        CmbMonth.Items.Clear();
        foreach (var m in months) CmbMonth.Items.Add(new ComboBoxItem { Tag = m, Content = m.ToString("MMMM yyyy", CultureInfo.CurrentUICulture) });
        CmbMonth.SelectedIndex = Math.Max(0, months.IndexOf(chosen));
        _loading = false;
        Show();
    }

    private Report Make()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return TabLent.IsChecked == true ? ReportBuilder.Lent(Data(), SelectedMonth, today)
            : TabWorth.IsChecked == true ? ReportBuilder.NetWorth(Data(), SelectedMonth, today)
            : ReportBuilder.Personal(Data(), SelectedMonth, today);
    }

    private void Show()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var month = SelectedMonth;
        var data = Data();
        var last = new DateOnly(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
        Board.Content = TabLent.IsChecked == true ? DashboardPanels.Lent(Dashboard.ForLent(data, month, today), month)
            : TabWorth.IsChecked == true ? DashboardPanels.NetWorth(Dashboard.WorthOverTime(data, month, Preferences.Currency), last < today ? last : today)
            : DashboardPanels.Personal(Dashboard.ForPersonal(data, month, today, Preferences.Currency), month, today, CategoryStore.Instance.Items());

        var notice = Notice();
        if (notice == null && data.Accounts.Any(a => a.Currency != Preferences.Currency))
            notice = Loc.F("Str_Dash_OtherCurrencies", Preferences.Currency);
        TxtNotice.Text = notice ?? "";
        TxtNotice.Visibility = notice == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_loading) Show();
    }

    private void CmbMonth_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_loading) Show();
    }

    private void BtnPdf_Click(object sender, RoutedEventArgs e)
    {
        var report = Make();
        if (!ReportPdf.AskAndSave($"Coin Trace - {report.Title} - {report.Period}", path => ReportPdf.Save(report, path, Notice())))
            Tell("Str_Report_Pdf", "Str_Report_PdfFailed");
    }

    private static void Tell(string titleKey, string textKey)
        => ((MainWindow)Application.Current.MainWindow).ShowModalCard(close
            => new ConfirmDialogView(Loc.T(titleKey), Loc.T(textKey), Loc.T("Str_Common_Ok"), danger: false, () => { }, close));

    private void BtnPrint_Click(object sender, RoutedEventArgs e)
    {
        var report = Make();
        try
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true) return;
            var doc = ReportDocument.Build(report, forPrint: true, Notice());
            doc.PageWidth = dialog.PrintableAreaWidth;
            doc.PageHeight = dialog.PrintableAreaHeight;
            doc.PagePadding = new Thickness(48);
            doc.ColumnWidth = dialog.PrintableAreaWidth;   // one column
            dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, $"Coin Trace - {report.Title} - {report.Period}");
        }
        catch (Exception ex) when (ex is PrintSystemException or System.IO.IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Tell("Str_Report_Print", "Str_Report_PrintFailed");
        }
    }
}
