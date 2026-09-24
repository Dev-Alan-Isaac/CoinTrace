using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
            var r = ReportCalculator.BuildPersonal(_expenses.Expenses, _savings.Entries, _savings.Goals, _deposits.Deposits, SelectedPeriod, today);

            // ---- period
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? "ALL TIME" : $"IN {r.Range.Label.ToUpperInvariant()}";
            TxtRangeInfo.Text = loadError != null
                ? $"Couldn't load all data: {loadError}"
                : r.Range.From.HasValue
                    ? $"{r.Range.From:d} - {(r.Range.To > today ? today : r.Range.To):d}"
                    : "Everything recorded so far";

            TxtSpent.Text = r.SpentInPeriod.ToString("N2");
            TxtSpentSub.Text = r.BillsPaidInPeriod == 1 ? "1 bill paid" : $"{r.BillsPaidInPeriod} bills paid";

            TxtSaved.Text = r.SavedInPeriod.ToString("+#,##0.00;-#,##0.00;0.00");
            TxtSavedSub.Text = r.SavedInPeriod < 0m ? "More withdrawn than added" : "Put into savings goals";

            TxtCollected.Text = r.CollectedInPeriod.ToString("N2");
            TxtCollectedSub.Text = "Loan payments received";

            TxtLeftOver.Text = r.LeftOver.ToString("+#,##0.00;-#,##0.00;0.00");
            TxtLeftOverSub.Text = "Collected - spent - saved";

            // ---- right now
            TxtOverdue.Text = r.OverdueAmount.ToString("N2");
            TxtOverdueSub.Text = r.OverdueBills == 0 ? "Nothing overdue" : r.OverdueBills == 1 ? "1 bill past due" : $"{r.OverdueBills} bills past due";

            int dueSoonCount = r.UpcomingBills.Count(b => b.Status != ExpenseStatus.Overdue);
            TxtDueSoon.Text = r.DueNext30Days.ToString("N2");
            TxtDueSoonSub.Text = dueSoonCount == 0 ? "Nothing coming up" : dueSoonCount == 1 ? "1 bill coming up" : $"{dueSoonCount} bills coming up";

            TxtTotalSaved.Text = r.TotalSaved.ToString("N2");
            TxtTotalSavedSub.Text = r.TotalTarget > 0m
                ? $"{Math.Min(100m, r.TotalSaved / r.TotalTarget * 100m):0.#}% of {r.TotalTarget:N2} in targets"
                : "No savings goals yet";

            TxtGoalsReached.Text = $"{r.GoalsReached} of {r.GoalCount}";
            TxtGoalsReachedSub.Text = r.GoalCount == 0 ? "Add one on the Savings page" : "Savings goals at their target";

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = $"Last 12 months: {r.Monthly.Sum(m => m.A):N2} spent, {r.Monthly.Sum(m => m.B):N2} saved. Hover a month for exact amounts.";

            ListCategories.SetData(r.ByCategory);
            TxtCategorySub.Text = r.SpentInPeriod > 0m ? $"{r.SpentInPeriod:N2} paid in this period." : "Paid in this period.";

            ListBills.ItemsSource = r.UpcomingBills;
            TxtBillsEmpty.Visibility = r.UpcomingBills.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            ListGoals.ItemsSource = r.Goals;
            TxtGoalsEmpty.Visibility = r.Goals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
