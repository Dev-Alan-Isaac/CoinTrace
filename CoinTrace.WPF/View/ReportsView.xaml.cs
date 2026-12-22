using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The monthly reports: Personal (accounts, expenses and budgets, debts, goals) and Lent. What is on screen can be printed or saved as PDF.</summary>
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
        return TabLent.IsChecked == true ? ReportBuilder.Lent(Data(), SelectedMonth, today) : ReportBuilder.Personal(Data(), SelectedMonth, today);
    }

    private void Show()
    {
        var doc = ReportDocument.Build(Make(), forPrint: false, Notice());
        doc.PagePadding = new Thickness(18);
        Viewer.Document = doc;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_loading) Show();
    }

    private void CmbMonth_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_loading) Show();
    }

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
            var window = (MainWindow)Application.Current.MainWindow;
            window.ShowModalCard(close => new ConfirmDialogView(Loc.T("Str_Report_Print"), Loc.T("Str_Report_PrintFailed"), Loc.T("Str_Common_Ok"), danger: false, () => { }, close));
        }
    }
}
