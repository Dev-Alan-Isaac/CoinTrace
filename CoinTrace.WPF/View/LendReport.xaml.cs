using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Controllers;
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
        private ReportCalculator.LendingReport _last;   // what the page is showing; exported as-is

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

            _deposits.RefreshIfDayChanged();
            var today = DateTime.Today;
            var r = ReportCalculator.BuildLending(_loans.Loans, _deposits.Deposits, SelectedPeriod, today);
            _last = r;

            // ---- period
            string periodName = r.Range.Label;
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? "ALL TIME" : $"IN {periodName.ToUpperInvariant()}";
            TxtRangeInfo.Text = r.Range.From.HasValue
                ? $"{r.Range.From.ToDateText()} - {((r.Range.To > today ? today : r.Range.To)).ToDateText()}"
                : "Everything recorded so far";

            TxtLent.Text = r.LentInPeriod.ToMoney();
            TxtLentSub.Text = r.LoansStartedInPeriod == 1 ? "1 new loan" : $"{r.LoansStartedInPeriod} new loans";

            TxtCollected.Text = r.CollectedInPeriod.ToMoney();
            TxtCollectedSub.Text = r.DepositsInPeriod == 1 ? "1 deposit" : $"{r.DepositsInPeriod} deposits";

            TxtInterest.Text = r.InterestEarnedInPeriod.ToMoney();
            TxtInterestSub.Text = r.CollectedInPeriod > 0m
                ? $"{r.InterestEarnedInPeriod / r.CollectedInPeriod * 100m:0.#}% of what was collected"
                : "Nothing collected in this period";

            decimal net = r.CollectedInPeriod - r.LentInPeriod;
            TxtNetFlow.Text = net.ToSignedMoney();
            TxtNetFlowSub.Text = net > 0m ? "More came back than went out"
                : net < 0m ? "More went out than came back"
                : "Even";

            // ---- right now
            TxtOutstanding.Text = r.Outstanding.ToMoney();
            TxtOutstandingSub.Text = r.ActiveLoans == 1 ? "Across 1 active loan" : $"Across {r.ActiveLoans} active loans";

            TxtOverdue.Text = r.OverdueAmount.ToMoney();
            TxtOverdueSub.Text = r.OverdueLoans == 0 ? "No loans past their end date"
                : r.OverdueLoans == 1 ? "1 loan past its end date" : $"{r.OverdueLoans} loans past their end date";

            TxtCollectedAll.Text = $"{r.CollectionRate:0.#}%";
            TxtCollectedAllSub.Text = $"{r.TotalCollected.ToMoney()} of {r.TotalExpected.ToMoney()}";

            TxtBorrowersOwing.Text = r.BorrowersOwing.ToString();
            TxtBorrowersOwingSub.Text = r.BorrowersOwing == 0 ? "Nobody owes you money" : "Still owe you money";

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = $"Last 12 months: {(r.Monthly.Sum(m => m.A)).ToMoney()} lent, {(r.Monthly.Sum(m => m.B)).ToMoney()} collected. Hover a month for exact amounts.";

            ListStatus.ItemsSource = r.ByStatus;
            TxtStatusSub.Text = _loans.Loans.Count == 1 ? "1 loan, right now." : $"{_loans.Loans.Count} loans, right now.";

            ListTopBorrowers.SetData(r.TopBorrowers);

            ListAttention.ItemsSource = r.NeedsAttention;
            TxtAttentionEmpty.Visibility = r.NeedsAttention.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
                Title = "Lending Report",
                Subtitle = $"{r.Range.Label}  ·  {TxtRangeInfo.Text}"
            };

            document.AddSection(r.Range.Label)   // "September 2026", "2026", "Last 12 months", "All time"
                .AddFact("Lent", r.LentInPeriod.ToMoney())
                .AddFact("Collected", r.CollectedInPeriod.ToMoney())
                .AddFact("Interest earned", r.InterestEarnedInPeriod.ToMoney())
                .AddFact("Net cash flow", (r.CollectedInPeriod - r.LentInPeriod).ToSignedMoney());

            document.AddSection("Right now")
                .AddFact("Still owed to you", r.Outstanding.ToMoney())
                .AddFact("Overdue", r.OverdueAmount.ToMoney())
                .AddFact("Collected so far", $"{r.CollectionRate:0.#}%")
                .AddFact("Borrowers owing", r.BorrowersOwing.ToString());

            var monthly = document.AddSection("Last 12 months");
            monthly.AddColumn("Month", ExportKind.Text, 1.4).AddColumn("Lent", ExportKind.Money).AddColumn("Collected", ExportKind.Money);
            foreach (var m in r.Monthly) monthly.AddRow(m.LongLabel, m.A, m.B);
            monthly.Totals = new object[] { "Total", r.Monthly.Sum(m => m.A), r.Monthly.Sum(m => m.B) };

            var status = document.AddSection("Loans by status");
            status.AddColumn("Status", ExportKind.Text, 1.4).AddColumn("Loans", ExportKind.Number).AddColumn("Left to collect", ExportKind.Money).AddColumn("Share", ExportKind.Percent);
            foreach (var s in r.ByStatus) status.AddRow(s.Label, s.Count, s.Remaining, s.Percent);

            var top = document.AddSection("Who owes the most");
            top.AddColumn("Borrower", ExportKind.Text, 1.6).AddColumn("Details", ExportKind.Text, 1.4).AddColumn("Owes", ExportKind.Money).AddColumn("Share", ExportKind.Percent);
            foreach (var t in r.TopBorrowers) top.AddRow(t.Label, t.Sub, t.Amount, t.Percent);

            var attention = document.AddSection("Needs attention");
            attention.AddColumn("Loan", ExportKind.Text, 1.6).AddColumn("Borrower", ExportKind.Text, 1.4).AddColumn("Next payment", ExportKind.Money)
                     .AddColumn("Due on", ExportKind.Date).AddColumn("When", ExportKind.Text, 1.2);
            foreach (var l in r.NeedsAttention) attention.AddRow(l.DisplayName, l.Borrower?.Name ?? string.Empty, l.NextAmountDue, l.NextDueDate, l.DueText);

            return document;
        }
    }
}
