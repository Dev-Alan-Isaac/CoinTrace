using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
            Loaded += (s, e) => Reload(record: true);
        }

        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        private void Reload(bool record)
        {
            _now = Finance.Refresh();
            ChartTrend.SeriesAName = Loc.Get("Str_NetWorth_YouOwn");
            ChartTrend.SeriesBName = Loc.Get("Str_NetWorth_YouOwe");
            var history = NetWorthHistory.Instance;
            try { history.EnsureLoaded(); } catch (Exception ex) { TxtHeaderHint.Text = Loc.Format("Str_NetWorth_ReadHistoryFailed", ex.Message); }

            bool anything = AccountManager.Instance.Accounts.Count > 0 || DebtManager.Instance.Debts.Count > 0
                            || SavingsManager.Instance.Goals.Count > 0 || LoanManager.Instance.Loans.Count > 0;
            if (record && anything && Finance.LastErrors.Count == 0)
                history.Record(_now, DateTime.Now);
            if (Finance.LastErrors.Count > 0)
                TxtHeaderHint.Text = Loc.Format("Str_NetWorth_SomeDataNotLoaded", string.Join("; ", Finance.LastErrors));

            // ---- now
            TxtNetWorth.Text = _now.NetWorth.ToMoney();
            TxtNetWorth.Foreground = _now.NetWorth < 0m ? Down : (Brush)FindResource("SidebarText");
            TxtAsOf.Text = Loc.Format("Str_NetWorth_AsOf", DateTime.Today.ToDateText());

            var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var previous = history.Snapshots.Where(s => s.Month < thisMonth).OrderByDescending(s => s.Month).FirstOrDefault();
            if (previous == null)
            {
                TxtChange.Text = Loc.Get("Str_NetWorth_ComeBack");
                TxtChange.SetResourceReference(TextBlock.ForegroundProperty, "SidebarTextMuted");
            }
            else
            {
                var change = _now.NetWorth - previous.NetWorth;
                TxtChange.Text = Loc.Format("Str_NetWorth_ChangeSince", change.ToSignedMoney(), previous.Month.ToString("MMMM"));
                TxtChange.Foreground = change < 0m ? Down : Up;
            }

            TxtOwnAccounts.Text = _now.Accounts.ToMoney();
            TxtOwnSavings.Text = _now.Savings.ToMoney();
            TxtOwnLent.Text = _now.LentOut.ToMoney();
            TxtLentNote.Text = _now.LentOutOverdue > 0m ? Loc.Format("Str_NetWorth_LentOverdue", _now.LentOutOverdue.ToMoney()) : string.Empty;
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
                LongLabel = Loc.Format("Str_NetWorth_MonthNetWorth", s.Month.ToString("MMMM yyyy"), s.NetWorth.ToMoney()),
                A = Math.Max(0m, s.Assets),
                B = Math.Max(0m, s.Liabilities)
            }).ToList());
            TxtTrendSub.Text = recent.Count <= 1
                ? Loc.Get("Str_NetWorth_ChartFills")
                : Loc.Format("Str_NetWorth_TrendRange", recent.First().Month.ToString("MMM yyyy"), recent.Last().Month.ToString("MMM yyyy"), (recent.Last().NetWorth - recent.First().NetWorth).ToSignedMoney());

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

            TxtEmptyTitle.Text = Loc.Get("Str_NetWorth_NothingYet");
            TxtEmptyHint.Text = Loc.Get("Str_NetWorth_NothingYetHint");
            EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BtnSnapshot_Click(object sender, RoutedEventArgs e)
        {
            Reload(record: false);
            if (NetWorthHistory.Instance.Record(_now, DateTime.Now))
            {
                Reload(record: false);
                TxtHeaderHint.Text = Loc.Format("Str_NetWorth_SnapshotSaved", _now.NetWorth.ToMoney(), DateTime.Today.ToString("MMMM"));
            }
            else
            {
                TxtHeaderHint.Text = Loc.Get("Str_NetWorth_SnapshotFailed");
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
            var doc = new ExportDocument { Title = Loc.Get("Str_NetWorth_NetWorth"), Subtitle = Loc.Format("Str_NetWorth_AsOf", DateTime.Today.ToDateText()) };
            doc.AddSection(Loc.Get("Str_NetWorth_ExpNow"))
               .AddFact(Loc.Get("Str_NetWorth_NetWorth3"), b.NetWorth.ToMoney())
               .AddFact(Loc.Get("Str_NetWorth_YouOwn"), b.Assets.ToMoney())
               .AddFact(Loc.Get("Str_NetWorth_YouOwe"), b.Liabilities.ToMoney());

            var own = doc.AddSection(Loc.Get("Str_NetWorth_ExpBreakdown"));
            own.AddColumn(Loc.Get("Str_NetWorth_ExpItem"), ExportKind.Text, 2).AddColumn(Loc.Get("Str_NetWorth_ExpAmount"), ExportKind.Money, 1);
            own.AddRow(Loc.Get("Str_NetWorth_Accounts"), b.Accounts);
            own.AddRow(Loc.Get("Str_NetWorth_SavingsGoals"), b.Savings);
            own.AddRow(Loc.Get("Str_NetWorth_MoneyLentOut"), b.LentOut);
            own.AddRow(Loc.Get("Str_NetWorth_ExpDebtsOwed"), -b.Debts);
            own.AddRow(Loc.Get("Str_NetWorth_ExpOverdrawnOwed"), -b.NegativeAccounts);
            own.Totals = new object[] { Loc.Get("Str_NetWorth_NetWorth3"), b.NetWorth };

            var h = doc.AddSection(Loc.Get("Str_NetWorth_MonthByMonth"));
            h.AddColumn(Loc.Get("Str_NetWorth_Month"), ExportKind.Text, 1.2).AddColumn(Loc.Get("Str_NetWorth_YouOwn"), ExportKind.Money, 1).AddColumn(Loc.Get("Str_NetWorth_YouOwe"), ExportKind.Money, 1).AddColumn(Loc.Get("Str_NetWorth_NetWorth3"), ExportKind.Money, 1);
            foreach (var s in NetWorthHistory.Instance.Snapshots.OrderByDescending(s => s.Month))
                h.AddRow(s.Month.ToString("MMMM yyyy"), s.Assets, s.Liabilities, s.NetWorth);
            return doc;
        }
    }
}
