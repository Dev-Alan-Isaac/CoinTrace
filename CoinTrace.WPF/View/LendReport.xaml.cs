using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for LendReport.xaml
    ///
    /// Read-only dashboard over the lending data. All numbers come from
    /// <see cref="ReportCalculator.BuildLending"/> (unit-tested, no WPF); this
    /// file only loads the data, asks for the report and fills in the page.
    /// It recalculates every time the page is shown, so it's always current.
    /// </summary>
    public partial class LendReport : UserControl
    {
        private readonly LoanManager _loans = LoanManager.Instance;
        private readonly DepositManager _deposits = DepositManager.Instance;

        public LendReport()
        {
            InitializeComponent();

            ChartMonthly.SeriesAName = "Lent";
            ChartMonthly.SeriesBName = "Collected";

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
            try
            {
                _deposits.EnsureLoaded();   // loads borrowers + loans + deposits the first time
            }
            catch (Exception ex)
            {
                TxtRangeInfo.Text = $"Couldn't load all data: {ex.Message}";
            }

            var today = DateTime.Today;
            var r = ReportCalculator.BuildLending(_loans.Loans, _deposits.Deposits, SelectedPeriod, today);

            // ---- period
            string periodName = r.Range.Label;
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? "ALL TIME" : $"IN {periodName.ToUpperInvariant()}";
            TxtRangeInfo.Text = r.Range.From.HasValue
                ? $"{r.Range.From:d} - {(r.Range.To > today ? today : r.Range.To):d}"
                : "Everything recorded so far";

            TxtLent.Text = r.LentInPeriod.ToString("N2");
            TxtLentSub.Text = r.LoansStartedInPeriod == 1 ? "1 new loan" : $"{r.LoansStartedInPeriod} new loans";

            TxtCollected.Text = r.CollectedInPeriod.ToString("N2");
            TxtCollectedSub.Text = r.DepositsInPeriod == 1 ? "1 deposit" : $"{r.DepositsInPeriod} deposits";

            TxtInterest.Text = r.InterestEarnedInPeriod.ToString("N2");
            TxtInterestSub.Text = r.CollectedInPeriod > 0m
                ? $"{r.InterestEarnedInPeriod / r.CollectedInPeriod * 100m:0.#}% of what was collected"
                : "Nothing collected in this period";

            decimal net = r.CollectedInPeriod - r.LentInPeriod;
            TxtNetFlow.Text = net.ToString("+#,##0.00;-#,##0.00;0.00");
            TxtNetFlowSub.Text = net > 0m ? "More came back than went out"
                : net < 0m ? "More went out than came back"
                : "Even";

            // ---- right now
            TxtOutstanding.Text = r.Outstanding.ToString("N2");
            TxtOutstandingSub.Text = r.ActiveLoans == 1 ? "Across 1 active loan" : $"Across {r.ActiveLoans} active loans";

            TxtOverdue.Text = r.OverdueAmount.ToString("N2");
            TxtOverdueSub.Text = r.OverdueLoans == 0 ? "No loans past their end date"
                : r.OverdueLoans == 1 ? "1 loan past its end date" : $"{r.OverdueLoans} loans past their end date";

            TxtCollectedAll.Text = $"{r.CollectionRate:0.#}%";
            TxtCollectedAllSub.Text = $"{r.TotalCollected:N2} of {r.TotalExpected:N2}";

            TxtBorrowersOwing.Text = r.BorrowersOwing.ToString();
            TxtBorrowersOwingSub.Text = r.BorrowersOwing == 0 ? "Nobody owes you money" : "Still owe you money";

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = $"Last 12 months: {r.Monthly.Sum(m => m.A):N2} lent, {r.Monthly.Sum(m => m.B):N2} collected. Hover a month for exact amounts.";

            ListStatus.ItemsSource = r.ByStatus;
            TxtStatusSub.Text = _loans.Loans.Count == 1 ? "1 loan, right now." : $"{_loans.Loans.Count} loans, right now.";

            ListTopBorrowers.SetData(r.TopBorrowers);

            ListAttention.ItemsSource = r.NeedsAttention;
            TxtAttentionEmpty.Visibility = r.NeedsAttention.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
