using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Controllers;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for PersonalReport.xaml
    ///
    /// Read-only dashboard over expenses, savings and money coming in from
    /// loans. All numbers come from <see cref="ReportCalculator.BuildPersonal"/>
    /// (unit-tested, no WPF); this file only loads the data and fills in the
    /// page. It recalculates every time the page is shown.
    /// </summary>
    public partial class PersonalReport : UserControl
    {
        private readonly ExpenseManager _expenses = ExpenseManager.Instance;
        private readonly SavingsManager _savings = SavingsManager.Instance;
        private readonly DepositManager _deposits = DepositManager.Instance;
        private ReportCalculator.PersonalReport _last;   // what the page is showing; exported as-is

        public PersonalReport()
        {
            InitializeComponent();

            ChartMonthly.SeriesAName = "Spent";
            ChartMonthly.SeriesBName = "Saved";

            Loaded += (s, e) => Refresh();
        }

        private ReportPeriod SelectedPeriod
            => CmbPeriod.SelectedIndex >= 0 ? (ReportPeriod)CmbPeriod.SelectedIndex : ReportPeriod.ThisMonth;

        private void CmbPeriod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded) Refresh();
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e) => Refresh();

        private void Refresh()
        {
            string loadError = null;
            try { _expenses.EnsureLoaded(); } catch (Exception ex) { loadError = ex.Message; }
            try { _savings.EnsureLoaded(); } catch (Exception ex) { loadError = ex.Message; }
            try { _deposits.EnsureLoaded(); } catch (Exception ex) { loadError = ex.Message; }

            var today = DateTime.Today;
            try { IncomeManager.Instance.EnsureLoaded(); } catch (Exception ex) { loadError = ex.Message; }
            var r = ReportCalculator.BuildPersonal(_expenses.Expenses, _savings.Entries, _savings.Goals, _deposits.Deposits, SelectedPeriod, today,
                                                   IncomeManager.Instance.Incomes);
            _last = r;

            // ---- period
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? "ALL TIME" : $"IN {r.Range.Label.ToUpperInvariant()}";
            TxtRangeInfo.Text = loadError != null
                ? $"Couldn't load all data: {loadError}"
                : r.Range.From.HasValue
                    ? $"{r.Range.From.ToDateText()} - {((r.Range.To > today ? today : r.Range.To)).ToDateText()}"
                    : "Everything recorded so far";

            TxtSpent.Text = r.SpentInPeriod.ToMoney();
            TxtSpentSub.Text = r.BillsPaidInPeriod == 1 ? "1 bill paid" : $"{r.BillsPaidInPeriod} bills paid";

            TxtSaved.Text = r.SavedInPeriod.ToSignedMoney();
            TxtSavedSub.Text = r.SavedInPeriod < 0m ? "More withdrawn than added" : "Put into savings goals";

            TxtCollected.Text = (r.IncomeInPeriod + r.CollectedInPeriod).ToMoney();
            TxtCollectedSub.Text = r.IncomeInPeriod > 0m
                ? $"{r.IncomeInPeriod.ToMoney()} income + {r.CollectedInPeriod.ToMoney()} loan payments"
                : "Loan payments received - add income on the Income page";

            TxtLeftOver.Text = r.LeftOver.ToSignedMoney();
            TxtLeftOverSub.Text = "Money in - spent - saved";

            // ---- right now
            TxtOverdue.Text = r.OverdueAmount.ToMoney();
            TxtOverdueSub.Text = r.OverdueBills == 0 ? "Nothing overdue" : r.OverdueBills == 1 ? "1 bill past due" : $"{r.OverdueBills} bills past due";

            int dueSoonCount = r.UpcomingBills.Count(b => b.Status != ExpenseStatus.Overdue);
            TxtDueSoon.Text = r.DueNext30Days.ToMoney();
            TxtDueSoonSub.Text = dueSoonCount == 0 ? "Nothing coming up" : dueSoonCount == 1 ? "1 bill coming up" : $"{dueSoonCount} bills coming up";

            TxtTotalSaved.Text = r.TotalSaved.ToMoney();
            TxtTotalSavedSub.Text = r.TotalTarget > 0m
                ? $"{Math.Min(100m, r.TotalSaved / r.TotalTarget * 100m):0.#}% of {r.TotalTarget.ToMoney()} in targets"
                : "No savings goals yet";

            TxtGoalsReached.Text = $"{r.GoalsReached} of {r.GoalCount}";
            TxtGoalsReachedSub.Text = r.GoalCount == 0 ? "Add one on the Savings page" : "Savings goals at their target";

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = $"Last 12 months: {(r.Monthly.Sum(m => m.A)).ToMoney()} spent, {(r.Monthly.Sum(m => m.B)).ToMoney()} saved. Hover a month for exact amounts.";

            ListCategories.SetData(r.ByCategory);
            TxtCategorySub.Text = r.SpentInPeriod > 0m ? $"{r.SpentInPeriod.ToMoney()} paid in this period." : "Paid in this period.";

            ListBills.ItemsSource = r.UpcomingBills;
            TxtBillsEmpty.Visibility = r.UpcomingBills.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            ListGoals.ItemsSource = r.Goals;
            TxtGoalsEmpty.Visibility = r.Goals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e)
            => ExportHelper.ShowMenu((Button)sender, BuildExport);

        /// <summary>The report for the selected period: headline numbers, then each list as a table.</summary>
        private ExportDocument BuildExport()
        {
            if (_last == null) Refresh();
            var r = _last;
            var document = new ExportDocument
            {
                Title = "Personal Report",
                Subtitle = $"{r.Range.Label}  ·  {TxtRangeInfo.Text}"
            };

            document.AddSection(r.Range.Label)   // "September 2026", "2026", "Last 12 months", "All time"
                .AddFact("Spent on bills", r.SpentInPeriod.ToMoney())
                .AddFact("Saved", r.SavedInPeriod.ToSignedMoney())
                .AddFact("Income", r.IncomeInPeriod.ToMoney())
                .AddFact("Loan payments in", r.CollectedInPeriod.ToMoney())
                .AddFact("Left over", r.LeftOver.ToSignedMoney());

            document.AddSection("Right now")
                .AddFact("Overdue bills", r.OverdueAmount.ToMoney())
                .AddFact("Due in 30 days", r.DueNext30Days.ToMoney())
                .AddFact("Total saved", r.TotalSaved.ToMoney())
                .AddFact("Goals reached", $"{r.GoalsReached} of {r.GoalCount}");

            var monthly = document.AddSection("Last 12 months");
            monthly.AddColumn("Month", ExportKind.Text, 1.4).AddColumn("Spent", ExportKind.Money).AddColumn("Saved", ExportKind.Money);
            foreach (var m in r.Monthly) monthly.AddRow(m.LongLabel, m.A, m.B);
            monthly.Totals = new object[] { "Total", r.Monthly.Sum(m => m.A), r.Monthly.Sum(m => m.B) };

            var categories = document.AddSection("Spending by category");
            categories.AddColumn("Category", ExportKind.Text, 1.6).AddColumn("Details", ExportKind.Text, 1.4).AddColumn("Spent", ExportKind.Money).AddColumn("Share", ExportKind.Percent);
            foreach (var c in r.ByCategory) categories.AddRow(c.Label, c.Sub, c.Amount, c.Percent);
            categories.Totals = new object[] { "Total", null, r.ByCategory.Sum(c => c.Amount), null };

            var bills = document.AddSection("Bills coming up");
            bills.AddColumn("Bill", ExportKind.Text, 1.6).AddColumn("Category", ExportKind.Text, 1.1).AddColumn("Amount", ExportKind.Money)
                 .AddColumn("Due", ExportKind.Date).AddColumn("Status", ExportKind.Text, 0.9);
            foreach (var b in r.UpcomingBills) bills.AddRow(b.Name, b.CategoryLabel, b.Amount, b.DueDate, b.StatusLabel);
            bills.Totals = new object[] { "Total", null, r.UpcomingBills.Sum(b => b.Amount), null, null };

            var goals = document.AddSection("Savings goals");
            goals.AddColumn("Goal", ExportKind.Text, 1.6).AddColumn("Target", ExportKind.Money).AddColumn("Saved", ExportKind.Money)
                 .AddColumn("Progress", ExportKind.Percent, 0.8).AddColumn("Status", ExportKind.Text, 0.9);
            foreach (var g in r.Goals) goals.AddRow(g.Name, g.TargetAmount, g.Saved, g.Percent, g.StatusLabel);

            return document;
        }
    }
}
