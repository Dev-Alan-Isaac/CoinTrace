using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CoinTrace.WPF.Controllers;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Services;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Interaction logic for NetWorthView.xaml
    ///
    /// Net worth now (NetWorthCalculator via Finance.Refresh) and its history:
    /// one snapshot per month, saved automatically when the app starts and each
    /// time this page is shown (the latest value in a month wins), or on demand.
    /// </summary>
    public partial class NetWorthView : UserControl
    {
        private static readonly Brush Up = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A));
        private static readonly Brush Down = Frozen(Color.FromRgb(0xEF, 0x44, 0x44));

        private NetWorthBreakdown _now;

        /// <summary>One row of the month-by-month table.</summary>
        public sealed class HistoryRow
        {
            public string Month { get; set; }
            public decimal Own { get; set; }
            public decimal Owe { get; set; }
            public decimal NetWorth { get; set; }
            public string Change { get; set; }
            public bool IsDown { get; set; }
        }

        public NetWorthView()
        {
            InitializeComponent();
            ChartTrend.SeriesAName = "You own";
            ChartTrend.SeriesBName = "You owe";
            Loaded += (s, e) => Reload(record: true);
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        private void Reload(bool record)
        {
            _now = Finance.Refresh();
            var history = NetWorthHistory.Instance;
            try { history.EnsureLoaded(); } catch (Exception ex) { TxtHeaderHint.Text = $"Couldn't read the history: {ex.Message}"; }

            bool anything = AccountManager.Instance.Accounts.Count > 0 || DebtManager.Instance.Debts.Count > 0
                            || SavingsManager.Instance.Goals.Count > 0 || LoanManager.Instance.Loans.Count > 0;
            if (record && anything && Finance.LastErrors.Count == 0)
                history.Record(_now, DateTime.Now);
            if (Finance.LastErrors.Count > 0)
                TxtHeaderHint.Text = "Some data couldn't be loaded, so this month wasn't recorded: " + string.Join("; ", Finance.LastErrors);

            // ---- now
            TxtNetWorth.Text = _now.NetWorth.ToMoney();
            TxtNetWorth.Foreground = _now.NetWorth < 0m ? Down : (Brush)FindResource("SidebarText");
            TxtAsOf.Text = $"As of {DateTime.Today.ToDateText()}";

            var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var previous = history.Snapshots.Where(s => s.Month < thisMonth).OrderByDescending(s => s.Month).FirstOrDefault();
            if (previous == null)
            {
                TxtChange.Text = "Come back next month to see how it changed.";
                TxtChange.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
            }
            else
            {
                var change = _now.NetWorth - previous.NetWorth;
                TxtChange.Text = $"{change.ToSignedMoney()} since {previous.Month:MMMM}";
                TxtChange.Foreground = change < 0m ? Down : Up;
            }

            TxtOwnAccounts.Text = _now.Accounts.ToMoney();
            TxtOwnSavings.Text = _now.Savings.ToMoney();
            TxtOwnLent.Text = _now.LentOut.ToMoney();
            TxtLentNote.Text = _now.LentOutOverdue > 0m ? $"{_now.LentOutOverdue.ToMoney()} of it is overdue." : string.Empty;
            TxtLentNote.Visibility = _now.LentOutOverdue > 0m ? Visibility.Visible : Visibility.Collapsed;
            TxtOwnTotal.Text = _now.Assets.ToMoney();
            TxtOweDebts.Text = _now.Debts.ToMoney();
            TxtOweAccounts.Text = _now.NegativeAccounts.ToMoney();
            TxtOweTotal.Text = _now.Liabilities.ToMoney();

            // ---- over time (last 12 recorded months)
            var snaps = history.Snapshots.OrderBy(s => s.Month).ToList();
            var recent = snaps.Skip(Math.Max(0, snaps.Count - 12)).ToList();
            ChartTrend.SetData(recent.Select(s => new ReportCalculator.MonthPoint
            {
                Month = s.Month,
                Label = s.Month.ToString("MMM"),
                LongLabel = s.Month.ToString("MMMM yyyy") + $" · net worth {s.NetWorth.ToMoney()}",
                A = Math.Max(0m, s.Assets),
                B = Math.Max(0m, s.Liabilities)
            }).ToList());
            TxtTrendSub.Text = recent.Count <= 1
                ? "The chart fills in as the months go by - one point is saved each month."
                : $"{recent.First().Month:MMM yyyy} to {recent.Last().Month:MMM yyyy}: net worth {(recent.Last().NetWorth - recent.First().NetWorth).ToSignedMoney()}. Hover a month for exact amounts.";

            var rows = new List<HistoryRow>();
            for (int i = snaps.Count - 1; i >= 0; i--)
            {
                var s = snaps[i];
                decimal? change = i > 0 ? s.NetWorth - snaps[i - 1].NetWorth : (decimal?)null;
                rows.Add(new HistoryRow
                {
                    Month = s.Month.ToString("MMMM yyyy"),
                    Own = s.Assets,
                    Owe = s.Liabilities,
                    NetWorth = s.NetWorth,
                    Change = change.HasValue ? change.Value.ToSignedMoney() : "-",
                    IsDown = change < 0m
                });
            }
            DataGridHistory.ItemsSource = rows;

            TxtEmptyTitle.Text = "Nothing to measure yet";
            TxtEmptyHint.Text = "Add your accounts, savings, loans or debts - net worth is worked out from them.";
            EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnSnapshot_Click(object sender, RoutedEventArgs e)
        {
            Reload(record: false);
            if (NetWorthHistory.Instance.Record(_now, DateTime.Now))
            {
                Reload(record: false);
                TxtHeaderHint.Text = $"Saved {_now.NetWorth.ToMoney()} as {DateTime.Today:MMMM}'s net worth.";
            }
            else
            {
                TxtHeaderHint.Text = "Couldn't save the snapshot - check that the data folder can be written to (Settings page).";
            }
        }

        // No dialogs on this page, but the shared layout has a scrim.
        private void OverlayScrim_MouseDown(object sender, MouseButtonEventArgs e) => OverlayScrim.Visibility = Visibility.Collapsed;
        private void NetWorthView_PreviewKeyDown(object sender, KeyEventArgs e) { }

        // ================================================================ export

        private void BtnExport_Click(object sender, RoutedEventArgs e) => ExportHelper.ShowMenu((Button)sender, BuildExport);

        private ExportDocument BuildExport()
        {
            var b = _now ?? Finance.Refresh();
            var doc = new ExportDocument { Title = "Net Worth", Subtitle = $"As of {DateTime.Today.ToDateText()}" };
            doc.AddSection("Now")
               .AddFact("Net worth", b.NetWorth.ToMoney())
               .AddFact("You own", b.Assets.ToMoney())
               .AddFact("You owe", b.Liabilities.ToMoney());

            var own = doc.AddSection("Breakdown");
            own.AddColumn("Item", ExportKind.Text, 2).AddColumn("Amount", ExportKind.Money, 1);
            own.AddRow("Accounts", b.Accounts);
            own.AddRow("Savings goals", b.Savings);
            own.AddRow("Money lent out", b.LentOut);
            own.AddRow("Debts (owed)", -b.Debts);
            own.AddRow("Overdrawn accounts (owed)", -b.NegativeAccounts);
            own.Totals = new object[] { "Net worth", b.NetWorth };

            var h = doc.AddSection("Month by month");
            h.AddColumn("Month", ExportKind.Text, 1.2).AddColumn("You own", ExportKind.Money, 1).AddColumn("You owe", ExportKind.Money, 1).AddColumn("Net worth", ExportKind.Money, 1);
            foreach (var s in NetWorthHistory.Instance.Snapshots.OrderByDescending(s => s.Month))
                h.AddRow(s.Month.ToString("MMMM yyyy"), s.Assets, s.Liabilities, s.NetWorth);
            return doc;
        }
    }
}
