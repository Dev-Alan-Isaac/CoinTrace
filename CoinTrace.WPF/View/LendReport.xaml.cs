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

        private static string T(string key) => Loc.Get("Str_LendReport_" + key);
        private static string T(string key, params object[] args) => Loc.Format("Str_LendReport_" + key, args);
        private ReportCalculator.LendingReport _last;   // what the page is showing; exported as-is

        public LendReport()
        {
            InitializeComponent();

            Loaded += (s, e) => Refresh();
        }

        private ReportPeriod SelectedPeriod
            => Enum.TryParse((CmbPeriod.SelectedItem as ComboBoxItem)?.Tag as string, out ReportPeriod period) ? period : ReportPeriod.ThisMonth;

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
                TxtRangeInfo.Text = T("LoadFailed", ex.Message);
            }

            // Set here (not in the constructor) so they follow the current language.
            ChartMonthly.SeriesAName = T("SeriesLent");
            ChartMonthly.SeriesBName = T("SeriesCollected");

            _deposits.RefreshIfDayChanged();
            var today = DateTime.Today;
            var r = ReportCalculator.BuildLending(_loans.Loans, _deposits.Deposits, SelectedPeriod, today);
            _last = r;

            // ---- period
            string periodName = r.Range.Label;
            TxtPeriodHeading.Text = SelectedPeriod == ReportPeriod.AllTime ? T("HeadingAll") : T("HeadingIn", periodName.ToUpperInvariant());
            TxtRangeInfo.Text = r.Range.From.HasValue
                ? $"{r.Range.From.ToDateText()} - {((r.Range.To > today ? today : r.Range.To)).ToDateText()}"
                : T("RangeAll");

            SetText(TxtLent, r.LentInPeriod.ToMoney());
            TxtLentSub.Text = r.LoansStartedInPeriod == 1 ? T("NewLoanOne") : T("NewLoanMany", r.LoansStartedInPeriod);

            SetText(TxtCollected, r.CollectedInPeriod.ToMoney());
            TxtCollectedSub.Text = r.DepositsInPeriod == 1 ? T("DepositOne") : T("DepositMany", r.DepositsInPeriod);

            SetText(TxtInterest, r.InterestEarnedInPeriod.ToMoney());
            TxtInterestSub.Text = r.CollectedInPeriod > 0m
                ? T("InterestShare", (r.InterestEarnedInPeriod / r.CollectedInPeriod * 100m).ToString("0.#"))
                : T("NothingCollected");

            decimal net = r.CollectedInPeriod - r.LentInPeriod;
            SetText(TxtNetFlow, net.ToSignedMoney());
            TxtNetFlowSub.Text = net > 0m ? T("NetPositive")
                : net < 0m ? T("NetNegative")
                : T("NetEven");

            // ---- right now
            SetText(TxtOutstanding, r.Outstanding.ToMoney());
            TxtOutstandingSub.Text = r.ActiveLoans == 1 ? T("ActiveOne") : T("ActiveMany", r.ActiveLoans);

            SetText(TxtOverdue, r.OverdueAmount.ToMoney());
            TxtOverdueSub.Text = r.OverdueLoans == 0 ? T("OverdueNone")
                : r.OverdueLoans == 1 ? T("OverdueOne") : T("OverdueMany", r.OverdueLoans);

            SetText(TxtCollectedAll, $"{r.CollectionRate:0.#}%");
            TxtCollectedAllSub.Text = T("CollectedOf", r.TotalCollected.ToMoney(), r.TotalExpected.ToMoney());

            SetText(TxtBorrowersOwing, r.BorrowersOwing.ToString());
            TxtBorrowersOwingSub.Text = r.BorrowersOwing == 0 ? T("OwingNone") : T("OwingSome");

            // ---- chart + lists
            ChartMonthly.SetData(r.Monthly);
            TxtChartSub.Text = T("ChartSub", r.Monthly.Sum(m => m.A).ToMoney(), r.Monthly.Sum(m => m.B).ToMoney());

            ListStatus.ItemsSource = r.ByStatus;
            TxtStatusSub.Text = _loans.Loans.Count == 1 ? T("StatusSubOne") : T("StatusSubMany", _loans.Loans.Count);

            ListTopBorrowers.EmptyText = Loc.Get("Str_LendReport_NobodyOwes");
            ListTopBorrowers.SetData(r.TopBorrowers);

            ListAttention.ItemsSource = r.NeedsAttention;
            TxtAttentionEmpty.Visibility = r.NeedsAttention.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // Content refreshed: the whole dashboard fades in once per refresh.
            UiMotion.FadeIn(DashboardRoot, risePx: 6, durationMs: 200);
        }

        /// <summary>Sets a headline number and gives it a small pop when the value really changed.</summary>
        private void SetText(TextBlock label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            if (IsLoaded && label.IsLoaded)
                UiMotion.Pop(label);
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
                Title = T("ExportTitle"),
                Subtitle = $"{r.Range.Label}  ·  {TxtRangeInfo.Text}"
            };

            document.AddSection(r.Range.Label)   // "September 2026", "2026", "Last 12 months", "All time"
                .AddFact(T("Lent"), r.LentInPeriod.ToMoney())
                .AddFact(T("Collected"), r.CollectedInPeriod.ToMoney())
                .AddFact(T("ExpInterest"), r.InterestEarnedInPeriod.ToMoney())
                .AddFact(T("Net"), (r.CollectedInPeriod - r.LentInPeriod).ToSignedMoney());

            document.AddSection(T("RightNow"))
                .AddFact(T("ExpStillOwed"), r.Outstanding.ToMoney())
                .AddFact(T("Overdue"), r.OverdueAmount.ToMoney())
                .AddFact(T("ExpCollectedSoFar"), $"{r.CollectionRate:0.#}%")
                .AddFact(T("Owing"), r.BorrowersOwing.ToString());

            var monthly = document.AddSection(Loc.Get("Str_Report_PeriodLast12"));
            monthly.AddColumn(T("ExpMonth"), ExportKind.Text, 1.4).AddColumn(T("Lent"), ExportKind.Money).AddColumn(T("Collected"), ExportKind.Money);
            foreach (var m in r.Monthly) monthly.AddRow(m.LongLabel, m.A, m.B);
            monthly.Totals = new object[] { T("ExpTotal"), r.Monthly.Sum(m => m.A), r.Monthly.Sum(m => m.B) };

            var status = document.AddSection(T("StatusTitle"));
            status.AddColumn(T("ExpStatus"), ExportKind.Text, 1.4).AddColumn(T("ExpLoans"), ExportKind.Number).AddColumn(T("ExpLeft"), ExportKind.Money).AddColumn(T("ExpShare"), ExportKind.Percent);
            foreach (var st in r.ByStatus) status.AddRow(st.Label, st.Count, st.Remaining, st.Percent);

            var top = document.AddSection(T("ExpTop"));
            top.AddColumn(T("ExpBorrower"), ExportKind.Text, 1.6).AddColumn(T("ExpDetails"), ExportKind.Text, 1.4).AddColumn(T("ExpOwes"), ExportKind.Money).AddColumn(T("ExpShare"), ExportKind.Percent);
            foreach (var t in r.TopBorrowers) top.AddRow(t.Label, t.Sub, t.Amount, t.Percent);

            var attention = document.AddSection(T("AttentionTitle"));
            attention.AddColumn(T("ExpLoan"), ExportKind.Text, 1.6).AddColumn(T("ExpBorrower"), ExportKind.Text, 1.4).AddColumn(T("ExpNext"), ExportKind.Money)
                     .AddColumn(T("ExpDueOn"), ExportKind.Date).AddColumn(T("ExpWhen"), ExportKind.Text, 1.2);
            foreach (var l in r.NeedsAttention) attention.AddRow(l.DisplayName, l.Borrower?.Name ?? string.Empty, l.NextAmountDue, l.NextDueDate, l.DueText);

            return document;
        }
    }
}
