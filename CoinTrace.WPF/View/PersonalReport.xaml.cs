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
        private ReportCalculator.PersonalReport _last;   // what the page is showing; exported as-is

        public PersonalReport()
        {
            InitializeComponent();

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

            ChartMonthly.SeriesAName = Loc.Get("Str_PerReport_Spent");
            ChartMonthly.SeriesBName = Loc.Get("Str_PerReport_Saved");

            var today = DateTime.Today;
            try { IncomeManager.Instance.EnsureLoaded(); } catch (Exception ex) { loadError = ex.Message; }
            var r = ReportCalculator.BuildPersonal(_expenses.Expenses, _savings.Entries, _savings.Goals, _deposits.Deposits, SelectedPeriod, today,
                                                   IncomeManager.Instance.Incomes);
            _last = r;

            // ---- period
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? Loc.Get("Str_PerReport_HeadingAll") : Loc.Format("Str_PerReport_HeadingIn", r.Range.Label.ToUpperInvariant());
            TxtRangeInfo.Text = loadError != null
                ? Loc.Format("Str_PerReport_LoadFailed", loadError)
                : r.Range.From.HasValue
                    ? $"{r.Range.From.ToDateText()} - {((r.Range.To > today ? today : r.Range.To)).ToDateText()}"
                    : Loc.Get("Str_PerReport_RangeAll");

            TxtSpent.Text = r.SpentInPeriod.ToMoney();
            TxtSpentSub.Text = r.BillsPaidInPeriod == 1 ? Loc.Get("Str_PerReport_BillPaidOne") : Loc.Format("Str_PerReport_BillsPaidMany", r.BillsPaidInPeriod);

            TxtSaved.Text = r.SavedInPeriod.ToSignedMoney();
            TxtSavedSub.Text = r.SavedInPeriod < 0m ? Loc.Get("Str_PerReport_MoreWithdrawn") : Loc.Get("Str_PerReport_PutIntoGoals");

            TxtCollected.Text = (r.IncomeInPeriod + r.CollectedInPeriod).ToMoney();
            TxtCollectedSub.Text = r.IncomeInPeriod > 0m
                ? Loc.Format("Str_PerReport_IncomePlusLoans", r.IncomeInPeriod.ToMoney(), r.CollectedInPeriod.ToMoney())
                : Loc.Get("Str_PerReport_LoansOnly");

            TxtLeftOver.Text = r.LeftOver.ToSignedMoney();
            TxtLeftOverSub.Text = Loc.Get("Str_PerReport_LeftOverFormula");

            // ---- right now
            TxtOverdue.Text = r.OverdueAmount.ToMoney();
            TxtOverdueSub.Text = r.OverdueBills == 0 ? Loc.Get("Str_PerReport_NothingOverdue") : r.OverdueBills == 1 ? Loc.Get("Str_PerReport_PastDueOne") : Loc.Format("Str_PerReport_PastDueMany", r.OverdueBills);

            int dueSoonCount = r.UpcomingBills.Count(b => b.Status != ExpenseStatus.Overdue);
            TxtDueSoon.Text = r.DueNext30Days.ToMoney();
            TxtDueSoonSub.Text = dueSoonCount == 0 ? Loc.Get("Str_PerReport_NothingComing") : dueSoonCount == 1 ? Loc.Get("Str_PerReport_ComingOne") : Loc.Format("Str_PerReport_ComingMany", dueSoonCount);

            TxtTotalSaved.Text = r.TotalSaved.ToMoney();
            TxtTotalSavedSub.Text = r.TotalTarget > 0m
                ? Loc.Format("Str_PerReport_PercentOfTargets", Math.Min(100m, r.TotalSaved / r.TotalTarget * 100m).ToString("0.#"), r.TotalTarget.ToMoney())
                : Loc.Get("Str_PerReport_NoGoalsShort");

            TxtGoalsReached.Text = Loc.Format("Str_PerReport_XofY", r.GoalsReached, r.GoalCount);
            TxtGoalsReachedSub.Text = r.GoalCount == 0 ? Loc.Get("Str_PerReport_AddOneOnSavings") : Loc.Get("Str_PerReport_GoalsAtTarget");

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = Loc.Format("Str_PerReport_ChartSub", (r.Monthly.Sum(m => m.A)).ToMoney(), (r.Monthly.Sum(m => m.B)).ToMoney());

            ListCategories.EmptyText = Loc.Get("Str_PersonalReport_NothingPaid");
            ListCategories.SetData(r.ByCategory);
            TxtCategorySub.Text = r.SpentInPeriod > 0m ? Loc.Format("Str_PerReport_PaidAmount", r.SpentInPeriod.ToMoney()) : Loc.Get("Str_PerReport_PaidInThisPeriod");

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
                Title = Loc.Get("Str_PerReport_PersonalReport"),
                Subtitle = $"{r.Range.Label}  ·  {TxtRangeInfo.Text}"
            };

            document.AddSection(r.Range.Label)
                .AddFact(Loc.Get("Str_PerReport_ExpSpentOnBills"), r.SpentInPeriod.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_Saved"), r.SavedInPeriod.ToSignedMoney())
                .AddFact(Loc.Get("Str_PerReport_ExpIncome"), r.IncomeInPeriod.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_ExpLoanPaymentsIn"), r.CollectedInPeriod.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_LeftOver"), r.LeftOver.ToSignedMoney());

            document.AddSection(Loc.Get("Str_PerReport_ExpRightNow"))
                .AddFact(Loc.Get("Str_PerReport_OverdueBills"), r.OverdueAmount.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_ExpDueIn30"), r.DueNext30Days.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_TotalSaved"), r.TotalSaved.ToMoney())
                .AddFact(Loc.Get("Str_PerReport_GoalsReached"), Loc.Format("Str_PerReport_XofY", r.GoalsReached, r.GoalCount));

            var monthly = document.AddSection(Loc.Get("Str_PerReport_Last12Months"));
            monthly.AddColumn(Loc.Get("Str_PerReport_ExpMonth"), ExportKind.Text, 1.4).AddColumn(Loc.Get("Str_PerReport_Spent"), ExportKind.Money).AddColumn(Loc.Get("Str_PerReport_Saved"), ExportKind.Money);
            foreach (var m in r.Monthly) monthly.AddRow(m.LongLabel, m.A, m.B);
            monthly.Totals = new object[] { Loc.Get("Str_PerReport_ExpTotal"), r.Monthly.Sum(m => m.A), r.Monthly.Sum(m => m.B) };

            var categories = document.AddSection(Loc.Get("Str_PerReport_SpendingByCategory"));
            categories.AddColumn(Loc.Get("Str_PerReport_ExpCategory"), ExportKind.Text, 1.6).AddColumn(Loc.Get("Str_PerReport_ExpDetails"), ExportKind.Text, 1.4).AddColumn(Loc.Get("Str_PerReport_Spent"), ExportKind.Money).AddColumn(Loc.Get("Str_PerReport_ExpShare"), ExportKind.Percent);
            foreach (var c in r.ByCategory) categories.AddRow(c.Label, c.Sub, c.Amount, c.Percent);
            categories.Totals = new object[] { Loc.Get("Str_PerReport_ExpTotal"), null, r.ByCategory.Sum(c => c.Amount), null };

            var bills = document.AddSection(Loc.Get("Str_PerReport_ExpBillsComing"));
            bills.AddColumn(Loc.Get("Str_PerReport_ExpBill"), ExportKind.Text, 1.6).AddColumn(Loc.Get("Str_PerReport_ExpCategory"), ExportKind.Text, 1.1).AddColumn(Loc.Get("Str_PerReport_ExpAmount"), ExportKind.Money)
                 .AddColumn(Loc.Get("Str_PerReport_ExpDue"), ExportKind.Date).AddColumn(Loc.Get("Str_PerReport_ExpStatus"), ExportKind.Text, 0.9);
            foreach (var b in r.UpcomingBills) bills.AddRow(b.Name, b.CategoryLabel, b.Amount, b.DueDate, b.StatusLabel);
            bills.Totals = new object[] { Loc.Get("Str_PerReport_ExpTotal"), null, r.UpcomingBills.Sum(b => b.Amount), null, null };

            var goals = document.AddSection(Loc.Get("Str_PerReport_SavingsGoals"));
            goals.AddColumn(Loc.Get("Str_PerReport_ExpGoal"), ExportKind.Text, 1.6).AddColumn(Loc.Get("Str_PerReport_ExpTarget"), ExportKind.Money).AddColumn(Loc.Get("Str_PerReport_Saved"), ExportKind.Money)
                 .AddColumn(Loc.Get("Str_PerReport_ExpProgress"), ExportKind.Percent, 0.8).AddColumn(Loc.Get("Str_PerReport_ExpStatus"), ExportKind.Text, 0.9);
            foreach (var g in r.Goals) goals.AddRow(g.Name, g.TargetAmount, g.Saved, g.Percent, g.StatusLabel);

            return document;
        }
    }
}
