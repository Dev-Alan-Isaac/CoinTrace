using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>The time window a report's period figures cover.</summary>
    public enum ReportPeriod
    {
        ThisMonth,
        LastMonth,
        ThisYear,
        Last12Months,
        AllTime
    }

    /// <summary>
    /// Pure calculations behind the Lending and Personal reports - no WPF, no
    /// files - so every number the reports show can be unit-tested. The report
    /// pages just pass in the managers' lists and display what comes back.
    /// </summary>
    public static class ReportCalculator
    {
        // ================================================================ shared shapes

        public sealed class DateRange
        {
            public DateTime? From { get; set; }   // inclusive; null = no lower bound
            public DateTime? To { get; set; }     // inclusive; null = no upper bound
            public string Label { get; set; } = string.Empty;

            public bool Contains(DateTime date)
                => (!From.HasValue || date.Date >= From.Value) && (!To.HasValue || date.Date <= To.Value);
        }

        /// <summary>One month in a two-series bar chart.</summary>
        public sealed class MonthPoint
        {
            public DateTime Month { get; set; }       // first day of the month
            public string Label { get; set; }         // "Sep"
            public string LongLabel { get; set; }     // "September 2026"
            public decimal A { get; set; }
            public decimal B { get; set; }
        }

        /// <summary>One row of a "ranked" list (top borrowers, spending by category...).</summary>
        public sealed class RankedRow
        {
            public string Label { get; set; } = string.Empty;
            public string Sub { get; set; } = string.Empty;
            public decimal Amount { get; set; }
            public double Percent { get; set; }       // share of the list's total, 0-100
            public string Icon { get; set; } = "Circle";
            public string Color { get; set; } = "#64748B";
        }

        public static DateRange RangeFor(ReportPeriod period, DateTime today)
        {
            today = today.Date;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            switch (period)
            {
                case ReportPeriod.ThisMonth:
                    return new DateRange { From = monthStart, To = monthStart.AddMonths(1).AddDays(-1), Label = today.ToString("MMMM yyyy", CultureInfo.CurrentCulture) };
                case ReportPeriod.LastMonth:
                    var last = monthStart.AddMonths(-1);
                    return new DateRange { From = last, To = monthStart.AddDays(-1), Label = last.ToString("MMMM yyyy", CultureInfo.CurrentCulture) };
                case ReportPeriod.ThisYear:
                    return new DateRange { From = new DateTime(today.Year, 1, 1), To = new DateTime(today.Year, 12, 31), Label = today.Year.ToString(CultureInfo.CurrentCulture) };
                case ReportPeriod.Last12Months:
                    return new DateRange { From = monthStart.AddMonths(-11), To = today, Label = Loc.Get("Str_Report_PeriodLast12") };
                default:
                    return new DateRange { Label = Loc.Get("Str_Report_PeriodAll") };
            }
        }

        /// <summary>The first day of each of the last 12 months, oldest first, ending with this month.</summary>
        public static List<DateTime> Last12Months(DateTime today)
        {
            var thisMonth = new DateTime(today.Year, today.Month, 1);
            return Enumerable.Range(0, 12).Select(i => thisMonth.AddMonths(i - 11)).ToList();
        }

        private static DateTime MonthOf(DateTime date) => new DateTime(date.Year, date.Month, 1);

        private static List<MonthPoint> MonthlySeries(DateTime today,
            Func<DateTime, decimal> seriesA, Func<DateTime, decimal> seriesB)
            => Last12Months(today).Select(m => new MonthPoint
            {
                Month = m,
                Label = m.ToString("MMM", CultureInfo.CurrentCulture),
                LongLabel = m.ToString("MMMM yyyy", CultureInfo.CurrentCulture),
                A = seriesA(m),
                B = seriesB(m)
            }).ToList();

        private static void FillPercents(List<RankedRow> rows)
        {
            var total = rows.Sum(r => r.Amount);
            foreach (var row in rows)
                row.Percent = total <= 0m ? 0 : (double)(row.Amount / total * 100m);
        }

        /// <summary>The interest part of a payment, in proportion to the loan's interest share of its total.</summary>
        public static decimal InterestPartOf(decimal payment, Loan loan)
            => loan == null || loan.TotalDue <= 0m ? 0m : Math.Round(payment * loan.InterestAmount / loan.TotalDue, 2);

        // ================================================================ lending

        public sealed class StatusRow
        {
            public LoanStatus Status { get; set; }
            public string Label { get; set; } = string.Empty;
            public int Count { get; set; }
            public decimal Remaining { get; set; }
            public double Percent { get; set; }       // share of all loans (by count)
        }

        public sealed class LendingReport
        {
            public DateRange Range { get; set; }

            // --- in the selected period
            public decimal LentInPeriod { get; set; }
            public int LoansStartedInPeriod { get; set; }
            public decimal CollectedInPeriod { get; set; }
            public int DepositsInPeriod { get; set; }
            public decimal InterestEarnedInPeriod { get; set; }

            // --- right now (all loans)
            public decimal Outstanding { get; set; }
            public decimal TotalExpected { get; set; }
            public decimal TotalCollected { get; set; }
            public double CollectionRate { get; set; }   // collected / expected, 0-100
            public int ActiveLoans { get; set; }
            public int OverdueLoans { get; set; }
            public decimal OverdueAmount { get; set; }
            public int BorrowersOwing { get; set; }

            public List<MonthPoint> Monthly { get; set; } = new List<MonthPoint>();   // A = lent, B = collected
            public List<RankedRow> TopBorrowers { get; set; } = new List<RankedRow>();
            public List<StatusRow> ByStatus { get; set; } = new List<StatusRow>();
            public List<Loan> NeedsAttention { get; set; } = new List<Loan>();          // overdue, then due within 14 days
        }

        public const int AttentionWindowDays = 14;

        public static LendingReport BuildLending(IEnumerable<Loan> loanSource, IEnumerable<Deposit> depositSource,
            ReportPeriod period, DateTime today)
        {
            var loans = loanSource.ToList();
            var deposits = depositSource.ToList();
            var range = RangeFor(period, today);

            var periodLoans = loans.Where(l => range.Contains(l.StartDate)).ToList();
            var periodDeposits = deposits.Where(d => range.Contains(d.Date)).ToList();

            decimal expected = loans.Sum(l => l.TotalOwed);   // includes late fees charged
            decimal collected = loans.Sum(l => Math.Min(l.AmountPaid, l.TotalOwed));
            var overdue = loans.Where(l => l.Status == LoanStatus.Overdue).ToList();

            var report = new LendingReport
            {
                Range = range,
                LentInPeriod = periodLoans.Sum(l => l.Principal),
                LoansStartedInPeriod = periodLoans.Count,
                CollectedInPeriod = periodDeposits.Sum(d => d.Amount),
                DepositsInPeriod = periodDeposits.Count,
                InterestEarnedInPeriod = periodDeposits.Sum(d => InterestPartOf(d.Amount, d.Loan)),

                Outstanding = loans.Sum(l => l.Remaining),
                TotalExpected = expected,
                TotalCollected = collected,
                CollectionRate = expected <= 0m ? 0 : (double)Math.Round(collected / expected * 100m, 1),
                ActiveLoans = loans.Count(l => l.Remaining > 0m),
                OverdueLoans = overdue.Count,
                OverdueAmount = overdue.Sum(l => l.LateAmount),   // only the late instalments, not the whole balance
                BorrowersOwing = loans.Where(l => l.Remaining > 0m).Select(l => l.BorrowerId).Distinct().Count()
            };

            report.Monthly = MonthlySeries(today,
                m => loans.Where(l => MonthOf(l.StartDate) == m).Sum(l => l.Principal),
                m => deposits.Where(d => MonthOf(d.Date) == m).Sum(d => d.Amount));

            report.TopBorrowers = loans
                .Where(l => l.Remaining > 0m)
                .GroupBy(l => l.BorrowerId)
                .Select(g =>
                {
                    var borrower = g.First().Borrower;
                    int count = g.Count();
                    return new RankedRow
                    {
                        Label = borrower?.Name ?? Loc.Get("Str_Loan_UnknownBorrower"),
                        Sub = Loc.Format("Str_Report_BorrowerSub", borrower?.DisplayId, count),
                        Amount = g.Sum(l => l.Remaining),
                        Icon = "AccountOutline",
                        Color = "#3987E5"
                    };
                })
                .OrderByDescending(r => r.Amount)
                .Take(5)
                .ToList();
            FillPercents(report.TopBorrowers);

            int loanCount = loans.Count;
            report.ByStatus = new[] { LoanStatus.Overdue, LoanStatus.Unpaid, LoanStatus.Partial, LoanStatus.Paid }
                .Select(s =>
                {
                    var inStatus = loans.Where(l => l.Status == s).ToList();
                    return new StatusRow
                    {
                        Status = s,
                        Label = Loc.Get("Str_Loan_Status_" + s),
                        Count = inStatus.Count,
                        Remaining = inStatus.Sum(l => l.Remaining),
                        Percent = loanCount == 0 ? 0 : inStatus.Count * 100.0 / loanCount
                    };
                })
                .ToList();

            report.NeedsAttention = loans
                .Where(l => l.Remaining > 0m && l.NextDueDate.HasValue && l.NextDueDate.Value <= today.AddDays(AttentionWindowDays))
                .OrderBy(l => l.NextDueDate)   // most overdue first, then soonest due
                .ThenByDescending(l => l.Priority)
                .ToList();

            return report;
        }

        // ================================================================ personal

        public sealed class PersonalReport
        {
            public DateRange Range { get; set; }

            // --- in the selected period
            public decimal SpentInPeriod { get; set; }        // expenses paid (by paid date)
            public int BillsPaidInPeriod { get; set; }
            public decimal DueInPeriod { get; set; }          // bills due in the period, paid or not
            public decimal UnpaidDueInPeriod { get; set; }    // of those, still unpaid
            public decimal SavedInPeriod { get; set; }        // net added to savings
            public decimal CollectedInPeriod { get; set; }    // loan payments received
            public decimal IncomeInPeriod { get; set; }       // salary, side jobs, sales... (Income page)
            public decimal LeftOver { get; set; }             // income + collected - spent - saved

            // --- right now
            public int OverdueBills { get; set; }
            public decimal OverdueAmount { get; set; }
            public decimal DueNext30Days { get; set; }
            public decimal TotalSaved { get; set; }
            public decimal TotalTarget { get; set; }
            public int GoalsReached { get; set; }
            public int GoalCount { get; set; }

            public List<MonthPoint> Monthly { get; set; } = new List<MonthPoint>();   // A = spent, B = saved (net, never below 0 on the chart)
            public List<RankedRow> ByCategory { get; set; } = new List<RankedRow>();
            public List<Expense> UpcomingBills { get; set; } = new List<Expense>();   // unpaid, overdue or due within 30 days
            public List<SavingsGoal> Goals { get; set; } = new List<SavingsGoal>();
        }

        public const int UpcomingWindowDays = 30;

        public static PersonalReport BuildPersonal(IEnumerable<Expense> expenseSource, IEnumerable<SavingsEntry> entrySource,
            IEnumerable<SavingsGoal> goalSource, IEnumerable<Deposit> depositSource, ReportPeriod period, DateTime today,
            IEnumerable<Income> incomeSource = null)
        {
            var expenses = expenseSource.ToList();
            var entries = entrySource.ToList();
            var goals = goalSource.ToList();
            var deposits = depositSource.ToList();
            var range = RangeFor(period, today);

            var paidInPeriod = expenses.Where(e => e.PaidDate.HasValue && range.Contains(e.PaidDate.Value)).ToList();
            var dueInPeriod = expenses.Where(e => range.Contains(e.DueDate)).ToList();
            var overdue = expenses.Where(e => e.Status == ExpenseStatus.Overdue).ToList();

            decimal spent = paidInPeriod.Sum(e => e.Amount);
            decimal saved = entries.Where(e => range.Contains(e.Date)).Sum(e => e.SignedAmount);
            decimal collected = deposits.Where(d => range.Contains(d.Date)).Sum(d => d.Amount);
            var incomes = (incomeSource ?? Enumerable.Empty<Income>()).ToList();
            decimal earned = incomes.Where(i => range.Contains(i.Date)).Sum(i => i.Amount);

            var report = new PersonalReport
            {
                Range = range,
                SpentInPeriod = spent,
                BillsPaidInPeriod = paidInPeriod.Count,
                DueInPeriod = dueInPeriod.Sum(e => e.Amount),
                UnpaidDueInPeriod = dueInPeriod.Where(e => !e.IsPaid).Sum(e => e.Amount),
                SavedInPeriod = saved,
                CollectedInPeriod = collected,
                IncomeInPeriod = earned,
                LeftOver = earned + collected - spent - saved,

                OverdueBills = overdue.Count,
                OverdueAmount = overdue.Sum(e => e.Amount),
                DueNext30Days = expenses.Where(e => !e.IsPaid && e.DueDate >= today && e.DueDate <= today.AddDays(UpcomingWindowDays)).Sum(e => e.Amount),
                TotalSaved = goals.Sum(g => g.Saved),
                TotalTarget = goals.Sum(g => g.TargetAmount),
                GoalsReached = goals.Count(g => g.IsReached),
                GoalCount = goals.Count
            };

            report.Monthly = MonthlySeries(today,
                m => expenses.Where(e => e.PaidDate.HasValue && MonthOf(e.PaidDate.Value) == m).Sum(e => e.Amount),
                m => Math.Max(0m, entries.Where(e => MonthOf(e.Date) == m).Sum(e => e.SignedAmount)));

            report.ByCategory = paidInPeriod
                .GroupBy(e => e.Category)
                .Select(g =>
                {
                    var info = ExpenseCategories.For(g.Key);
                    int count = g.Count();
                    return new RankedRow
                    {
                        Label = info.Label,
                        Sub = Loc.Format("Str_Report_PaymentsSub", count),
                        Amount = g.Sum(e => e.Amount),
                        Icon = info.Icon,
                        Color = info.Color
                    };
                })
                .OrderByDescending(r => r.Amount)
                .ToList();
            FillPercents(report.ByCategory);

            report.UpcomingBills = expenses
                .Where(e => !e.IsPaid && e.DueDate <= today.AddDays(UpcomingWindowDays))
                .OrderBy(e => e.DueDate)
                .ThenByDescending(e => e.Amount)
                .ToList();

            report.Goals = goals
                .OrderBy(g => g.IsReached)
                .ThenByDescending(g => g.Percent)
                .ToList();

            return report;
        }
    }
}
