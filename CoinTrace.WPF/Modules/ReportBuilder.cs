using System.Globalization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>A number with its name, shown at the top of a section.</summary>
public sealed record ReportStat(string Label, string Value);

/// <param name="Numeric">Which columns are amounts (aligned to the right).</param>
public sealed record ReportTable(string Title, string[] Headers, bool[] Numeric, IReadOnlyList<string[]> Rows);

public sealed record ReportSection(string Title, IReadOnlyList<ReportStat> Stats, IReadOnlyList<ReportTable> Tables, ReportChart? Chart = null);

public enum ChartKind
{
    /// <summary>Upright bars side by side for each category.</summary>
    Columns,

    /// <summary>One lying bar per series.</summary>
    Bars,
}

/// <summary>Which colour a series takes: the first two are plain series, the others say good or bad.</summary>
public enum ChartColor
{
    First,
    Second,
    Good,
    Bad,
}

/// <param name="Labels">The values as text, in the same order.</param>
public sealed record ReportSeries(string Name, ChartColor Color, IReadOnlyList<decimal> Values, IReadOnlyList<string> Labels);

/// <param name="Max">The value of a full-length bar.</param>
public sealed record ReportChart(ChartKind Kind, IReadOnlyList<string> Categories, IReadOnlyList<ReportSeries> Series, decimal Max,
    string AxisTop = "", string AxisMiddle = "", string AxisZero = "");

/// <summary>A report as plain text, so the screen and the printed page always say the same.</summary>
public sealed record Report(string Title, string Period, IReadOnlyList<ReportSection> Sections);

/// <summary>Everything the reports are made from.</summary>
public sealed record ReportData(
    IReadOnlyList<Borrower> Borrowers, IReadOnlyList<Loan> Loans, IReadOnlyList<Deposit> Deposits, IReadOnlyList<Expense> Expenses,
    IReadOnlyList<Budget> Budgets, IReadOnlyList<Account> Accounts, IReadOnlyList<AccountMovement> Movements,
    IReadOnlyList<Debt> Debts, IReadOnlyList<Goal> Goals);

/// <summary>
/// The monthly reports. Amounts at "the end of the month" are worked out from dated records, so past months show what was true then.
/// What has no date (the amount paid before the deposits of a loan, or before the payments of a debt) counts in every month.
/// </summary>
public static class ReportBuilder
{
    private sealed record Month(DateOnly First, DateOnly Last, DateOnly AsOf, DateOnly Today)
    {
        public bool Has(DateOnly d) => d >= First && d <= Last;
        public bool IsCurrent => Has(Today);
    }

    private static Month Of(DateOnly month, DateOnly today)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        return new(first, last, last < today ? last : today, today);
    }

    private static CultureInfo Ci => CultureInfo.CurrentUICulture;
    private static string Date(DateOnly d) => d.ToString("d", Ci);
    private static string Money(decimal v, string currency) => (v < 0 ? "-" : "") + Preferences.SymbolOf(currency) + Math.Abs(v).ToString("N2", Ci);
    private static string Money(decimal v) => Money(v, Preferences.Currency);
    private static string Period(Month m) => m.First.ToString("MMMM yyyy", Ci);

    /// <summary>One total per currency; they are never added together.</summary>
    private static string Totals(IEnumerable<(string Currency, decimal Value)> values)
    {
        var parts = values.GroupBy(v => v.Currency).OrderBy(g => g.Key).Select(g => Money(g.Sum(v => v.Value), g.Key)).ToList();
        return parts.Count == 0 ? "—" : string.Join("  ·  ", parts);
    }

    private static ReportTable Table(string titleKey, IEnumerable<(string Key, bool Numeric)> columns, IEnumerable<string[]> rows)
    {
        var list = columns.ToList();
        return new(Loc.T(titleKey), list.Select(c => Loc.T(c.Key)).ToArray(), list.Select(c => c.Numeric).ToArray(), rows.ToList());
    }

    private static ReportStat Stat(string key, string value) => new(Loc.T(key), value);

    // =================================================================
    //  Personal
    // =================================================================

    public static Report Personal(ReportData data, DateOnly month, DateOnly today)
    {
        var m = Of(month, today);
        var ledger = AccountLedger.Build(data.Accounts, data.Movements, data.Loans, data.Deposits, data.Expenses, data.Debts);
        var accounts = Accounts(data, ledger, m);
        var expenses = Expenses(data, m);
        var debts = Debts(data, m);
        var goals = Goals(data, ledger, m);
        return new(Loc.T("Str_Report_Personal"), Period(m), [accounts, expenses, debts, goals]);
    }

    /// <summary>What an account had after everything dated up to <paramref name="day"/> (its opening balance always counts).</summary>
    private static decimal BalanceOn(Account a, IReadOnlyList<LedgerEntry> ledger, DateOnly day)
        => a.OpeningBalance + ledger.Where(e => e.AccountId == a.Id && e.Kind != EntryKind.Opening && e.Date <= day).Sum(e => e.Amount);

    private static ReportSection Accounts(ReportData data, IReadOnlyList<LedgerEntry> ledger, Month m)
    {
        // an account added after the month, with nothing dated in or before it, did not exist then
        var shown = data.Accounts
            .Where(a => DateOnly.FromDateTime(a.Created) <= m.Last || ledger.Any(e => e.AccountId == a.Id && e.Kind != EntryKind.Opening && e.Date <= m.Last))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var lines = shown.Select(a =>
        {
            var mine = ledger.Where(e => e.AccountId == a.Id && e.Kind != EntryKind.Opening && m.Has(e.Date)).ToList();
            return (Account: a, Start: BalanceOn(a, ledger, m.First.AddDays(-1)), In: mine.Where(e => e.Amount > 0).Sum(e => e.Amount),
                Out: -mine.Where(e => e.Amount < 0).Sum(e => e.Amount), End: BalanceOn(a, ledger, m.Last));
        }).ToList();

        // the totals leave out transfers: they only move money between your own accounts
        var currency = shown.ToDictionary(a => a.Id, a => a.Currency);
        var moved = ledger.Where(e => m.Has(e.Date) && currency.ContainsKey(e.AccountId)
            && e.Kind is not (EntryKind.Opening or EntryKind.TransferIn or EntryKind.TransferOut)).ToList();

        return new(Loc.T("Str_Nav_Accounts"),
        [
            Stat("Str_Report_BalanceEnd", Totals(lines.Select(l => (l.Account.Currency, l.End)))),
            Stat("Str_Account_SumInShown", Totals(moved.Where(e => e.Amount > 0).Select(e => (currency[e.AccountId], e.Amount)))),
            Stat("Str_Account_SumOutShown", Totals(moved.Where(e => e.Amount < 0).Select(e => (currency[e.AccountId], -e.Amount)))),
        ],
        [
            Table("Str_Report_AccountsTable",
                [("Str_Movement_Account", false), ("Str_Report_Start", true), ("Str_Account_SumInShown", true), ("Str_Account_SumOutShown", true), ("Str_Report_End", true)],
                lines.Select(l => new[]
                {
                    l.Account.Name, Money(l.Start, l.Account.Currency), Money(l.In, l.Account.Currency), Money(l.Out, l.Account.Currency), Money(l.End, l.Account.Currency),
                })),
        ]);
    }

    private static ReportSection Expenses(ReportData data, Month m)
    {
        var mine = data.Expenses.Where(e => m.Has(e.DueDate)).OrderBy(e => e.DueDate).ThenBy(e => e.Id).ToList();
        var spent = mine.GroupBy(e => e.Category.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Amount), StringComparer.CurrentCultureIgnoreCase);
        var categories = data.Budgets.Where(b => b.AppliesTo(m.First)).Select(b => b.Category.Trim()).Concat(spent.Keys)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();

        decimal budgeted = 0;
        var rows = new List<string[]>();
        foreach (string category in categories)
        {
            var budget = BudgetStore.Effective(data.Budgets, category, m.First);
            decimal used = spent.GetValueOrDefault(category);
            budgeted += budget?.Amount ?? 0;
            var state = budget == null ? BudgetState.NoBudget : Budget.StateFor(budget.Amount, used);
            rows.Add([category, budget == null ? "—" : Money(budget.Amount), Money(used), budget == null ? "—" : Money(budget.Amount - used), Loc.T($"Str_Budget_State_{state}")]);
        }

        return new(Loc.T("Str_Report_ExpensesBudgets"),
        [
            Stat("Str_Report_Budgeted", Money(budgeted)),
            Stat("Str_Expense_SumTotal", Money(mine.Sum(e => e.Amount))),
            Stat("Str_Expense_SumPaid", Money(mine.Where(e => e.Status == ExpenseStatus.Paid).Sum(e => e.Amount))),
            Stat("Str_Report_NotPaid", Money(mine.Where(e => e.Status != ExpenseStatus.Paid).Sum(e => e.Amount))),
        ],
        [
            Table("Str_Report_ByCategory",
                [("Str_Expense_Category", false), ("Str_Report_Budget", true), ("Str_Report_Spent", true), ("Str_Report_Left", true), ("Str_Expense_Status", false)], rows),
            Table("Str_Nav_Expenses",
                [("Str_Expense_Due", false), ("Str_Expense_Category", false), ("Str_Expense_Amount", true), ("Str_Expense_Status", false), ("Str_Expense_Notes", false)],
                mine.Select(e => new[]
                {
                    Date(e.DueDate), e.Category, Money(e.Amount), Loc.T($"Str_Expense_State_{e.StateOn(m.Today)}"), e.Notes.ReplaceLineEndings(" "),
                })),
        ]);
    }

    private static ReportSection Debts(ReportData data, Month m)
    {
        var lines = data.Debts
            .Where(d => DateOnly.FromDateTime(d.Created) <= m.Last || d.Payments.Any(p => p.Date <= m.Last))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(d =>
            {
                decimal paid = d.Paid + d.Payments.Where(p => p.Date <= m.Last).Sum(p => p.Amount);
                return (Debt: d, InMonth: d.Payments.Where(p => m.Has(p.Date)).Sum(p => p.Amount), Paid: paid, Owed: Math.Max(0, d.TotalToPay - paid));
            }).ToList();

        // the next due date is only known as it is now, so it is shown in the report of this month only
        List<(string, bool)> columns = [("Str_Debt_Debt", false), ("Str_Debt_SumTotal", true), ("Str_Report_PaidMonth", true), ("Str_Debt_AlreadyPaid", true), ("Str_Debt_Balance", true)];
        if (m.IsCurrent) columns.AddRange([("Str_Debt_NextDue", false), ("Str_Expense_Status", false)]);

        return new(Loc.T("Str_Nav_Debts"),
        [
            Stat("Str_Report_PaidMonth", Money(lines.Sum(l => l.InMonth))),
            Stat("Str_Report_Owed", Money(lines.Sum(l => l.Owed))),
        ],
        [
            Table("Str_Nav_Debts", columns, lines.Select(l =>
            {
                List<string> row = [l.Debt.Name, Money(l.Debt.TotalToPay), Money(l.InMonth), Money(l.Paid), Money(l.Owed)];
                if (m.IsCurrent)
                {
                    var state = l.Debt.StateOn(m.Today);
                    row.Add(state == DebtState.Paid ? "—" : Date(l.Debt.NextDue));
                    row.Add(Loc.T($"Str_Debt_State_{state}"));
                }
                return row.ToArray();
            })),
        ]);
    }

    private static ReportSection Goals(ReportData data, IReadOnlyList<LedgerEntry> ledger, Month m)
    {
        var lines = data.Goals.Where(g => g.Start <= m.Last)
            .OrderByDescending(g => g.Priority).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g =>
            {
                var account = data.Accounts.FirstOrDefault(a => a.Id == g.AccountId);
                return (Goal: g, Status: GoalProgress.Of(g, account == null ? null : BalanceOn(account, ledger, m.Last), m.AsOf));
            }).ToList();

        return new(Loc.T("Str_Nav_Goals"),
        [
            Stat("Str_Goal_Saved", Totals(lines.Select(l => (l.Goal.Currency, l.Status.Saved)))),
            Stat("Str_Goal_SumRemaining", Totals(lines.Select(l => (l.Goal.Currency, l.Status.Remaining)))),
            Stat("Str_Goal_State_Reached", lines.Count(l => l.Status.State == GoalState.Reached).ToString(Ci)),
        ],
        [
            Table("Str_Nav_Goals",
                [("Str_Goal_Name", false), ("Str_Goal_Saved", true), ("Str_Goal_Target", true), ("Str_Goal_Progress", true), ("Str_Goal_Date", false), ("Str_Expense_Status", false)],
                lines.Select(l => new[]
                {
                    l.Goal.Name, Money(l.Status.Saved, l.Goal.Currency), Money(l.Goal.Target, l.Goal.Currency), l.Status.Percent + "%",
                    l.Goal.TargetDate is { } d ? Date(d) : "—", Loc.T($"Str_Goal_State_{l.Status.State}"),
                })),
        ]);
    }

    // =================================================================
    //  Lent
    // =================================================================

    public static Report Lent(ReportData data, DateOnly month, DateOnly today)
    {
        var m = Of(month, today);
        var names = data.Borrowers.ToDictionary(b => b.Id, b => b.Name);
        var loans = data.Loans.ToDictionary(l => l.Id);
        string Who(string borrowerId) => names.GetValueOrDefault(borrowerId, borrowerId);

        var given = data.Loans.Where(l => m.Has(l.Start)).OrderBy(l => l.Start).ThenBy(l => l.Id).ToList();
        var received = data.Deposits.Where(d => m.Has(d.Date)).OrderBy(d => d.Date).ThenBy(d => d.Id).ToList();
        var owing = data.Loans.Where(l => l.Start <= m.Last)
            .Select(l =>
            {
                decimal paid = l.Paid + data.Deposits.Where(d => d.LoanId == l.Id && d.Date <= m.Last).Sum(d => d.Amount);
                return (Loan: l, Paid: paid, Owes: Math.Max(0, l.TotalToPay - paid), Overdue: l.End < m.AsOf);
            })
            .Where(x => x.Owes > 0)
            .OrderBy(x => Who(x.Loan.BorrowerId), StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Loan.End).ToList();

        var trend = LentAgainstCollected(data, m);
        var statuses = LoansByStatus(data, m);

        return new(Loc.T("Str_Report_Lent"), Period(m),
        [
            new(Loc.T("Str_Borrower_Summary"),
            [
                Stat("Str_Report_LentMonth", Money(given.Sum(l => l.Amount))),
                Stat("Str_Report_Interest", Money(given.Sum(l => l.Interest))),
                Stat("Str_Report_Collected", Money(received.Sum(d => d.Amount))),
                Stat("Str_Report_OwedToYou", Money(owing.Sum(x => x.Owes))),
                Stat("Str_Report_OverdueAmount", Money(owing.Where(x => x.Overdue).Sum(x => x.Owes))),
            ], []),
            trend,
            statuses,
            new(Loc.T("Str_Report_Given"), [],
            [
                Table("Str_Report_Given",
                    [("Str_Loan_Borrower", false), ("Str_Deposit_Loan", false), ("Str_Report_AmountLent", true), ("Str_Debt_Interest", true), ("Str_Report_ToPay", true), ("Str_Loan_End", false)],
                    given.Select(l => new[]
                    {
                        Who(l.BorrowerId), l.Name.Length > 0 ? l.Name : l.Id, Money(l.Amount), l.InterestPercent.ToString("0.##", Ci) + "%", Money(l.TotalToPay), Date(l.End),
                    })),
            ]),
            new(Loc.T("Str_Report_Received"), [],
            [
                Table("Str_Report_Received",
                    [("Str_Deposit_Date", false), ("Str_Loan_Borrower", false), ("Str_Deposit_Loan", false), ("Str_Deposit_Amount", true), ("Str_Deposit_Note", false)],
                    received.Select(d =>
                    {
                        var l = loans.GetValueOrDefault(d.LoanId);
                        return new[] { Date(d.Date), l == null ? "—" : Who(l.BorrowerId), l is { Name.Length: > 0 } ? l.Name : d.LoanId, Money(d.Amount), d.Note.ReplaceLineEndings(" ") };
                    })),
            ]),
            new(Loc.T("Str_Report_Outstanding"), [],
            [
                Table("Str_Report_Outstanding",
                    [("Str_Loan_Borrower", false), ("Str_Deposit_Loan", false), ("Str_Report_ToPay", true), ("Str_Debt_AlreadyPaid", true), ("Str_Report_Owes", true), ("Str_Loan_End", false), ("Str_Expense_Status", false)],
                    owing.Select(x => new[]
                    {
                        Who(x.Loan.BorrowerId), x.Loan.Name.Length > 0 ? x.Loan.Name : x.Loan.Id, Money(x.Loan.TotalToPay), Money(x.Paid), Money(x.Owes), Date(x.Loan.End),
                        Loc.T(x.Overdue ? "Str_Debt_State_Overdue" : "Str_Debt_State_Active"),
                    })),
            ]),
        ]);
    }

    public const int TrendMonths = 6;

    /// <summary>What was lent (by the start date of each loan) and collected (deposits) in each of the last months, ending with the month of the report.</summary>
    private static ReportSection LentAgainstCollected(ReportData data, Month m)
    {
        var months = Enumerable.Range(1 - TrendMonths, TrendMonths).Select(i => m.First.AddMonths(i)).ToList();
        static bool In(DateOnly d, DateOnly month) => d.Year == month.Year && d.Month == month.Month;
        var lent = months.Select(x => data.Loans.Where(l => In(l.Start, x)).Sum(l => l.Amount)).ToList();
        var collected = months.Select(x => data.Deposits.Where(d => In(d.Date, x)).Sum(d => d.Amount)).ToList();
        decimal max = RoundUp(lent.Concat(collected).Max());

        var chart = new ReportChart(ChartKind.Columns, months.Select(x => x.ToString("MMM yy", Ci)).ToList(),
        [
            new(Loc.T("Str_Report_LentSeries"), ChartColor.First, lent, lent.Select(v => Money(v)).ToList()),
            new(Loc.T("Str_Report_CollectedSeries"), ChartColor.Second, collected, collected.Select(v => Money(v)).ToList()),
        ], max, Money(max), Money(max / 2), Money(0));

        return new(Loc.T("Str_Report_LentVsCollected"), [],
        [
            Table("Str_Report_LentVsCollected", [("Str_Report_Month", false), ("Str_Report_LentSeries", true), ("Str_Report_CollectedSeries", true)],
                months.Select((x, i) => new[] { x.ToString("MMMM yyyy", Ci), Money(lent[i]), Money(collected[i]) })),
        ], chart);
    }

    /// <summary>The top of the value axis: the next 1, 2, 2.5 or 5 times a power of ten, so the lines fall on round amounts.</summary>
    public static decimal RoundUp(decimal value)
    {
        if (value <= 0) return 100;
        decimal step = 1;
        while (step * 10 < value) step *= 10;
        foreach (decimal f in new[] { 1m, 2m, 2.5m, 5m, 10m })
            if (step * f >= value) return step * f;
        return step * 10;
    }

    /// <summary>Every loan made up to the end of the month, as it stood then: paid off, still running, or past its finish date.</summary>
    private static ReportSection LoansByStatus(ReportData data, Month m)
    {
        var loans = data.Loans.Where(l => l.Start <= m.Last)
            .Select(l =>
            {
                decimal owes = Math.Max(0, l.TotalToPay - l.Paid - data.Deposits.Where(d => d.LoanId == l.Id && d.Date <= m.Last).Sum(d => d.Amount));
                return (Owes: owes, State: owes == 0 ? LoanState.Paid : l.End < m.AsOf ? LoanState.Overdue : LoanState.Active);
            }).ToList();

        var states = new[] { (LoanState.Active, "Str_Debt_State_Active", ChartColor.First), (LoanState.Overdue, "Str_Debt_State_Overdue", ChartColor.Bad), (LoanState.Paid, "Str_Debt_State_Paid", ChartColor.Good) }
            .Select(s => (Name: Loc.T(s.Item2), Color: s.Item3, Count: loans.Count(l => l.State == s.Item1), Owes: loans.Where(l => l.State == s.Item1).Sum(l => l.Owes)))
            .ToList();

        var chart = loans.Count == 0 ? null : new ReportChart(ChartKind.Bars, [],
            states.Select(s => new ReportSeries(s.Name, s.Color, [s.Count], [s.Count.ToString(Ci)])).ToList(), states.Max(s => s.Count));

        return new(Loc.T("Str_Report_ByStatus"), [],
        [
            Table("Str_Report_ByStatus", [("Str_Expense_Status", false), ("Str_Report_Loans", true), ("Str_Report_StillOwed", true)],
                loans.Count == 0 ? [] : states.Select(s => new[] { s.Name, s.Count.ToString(Ci), Money(s.Owes) })),
        ], chart);
    }

    // =================================================================
    //  Net worth
    // =================================================================

    public static Report NetWorth(ReportData data, DateOnly month, DateOnly today)
    {
        var m = Of(month, today);
        var months = Dashboard.WorthOverTime(data, m.First, Preferences.Currency);
        var now = months[^1];
        var own = months.Select(w => w.Own).ToList();
        var owe = months.Select(w => w.Owe).ToList();
        decimal max = RoundUp(own.Concat(owe).Max());
        var chart = new ReportChart(ChartKind.Columns, months.Select(w => w.Month.ToString("MMM yy", Ci)).ToList(),
        [
            new(Loc.T("Str_Dash_YouOwn"), ChartColor.First, own, own.Select(v => Money(v)).ToList()),
            new(Loc.T("Str_Dash_YouOwe"), ChartColor.Second, owe, owe.Select(v => Money(v)).ToList()),
        ], max, Money(max), Money(max / 2), Money(0));
        return new(Loc.T("Str_Dash_NetWorth"), Period(m),
        [
            new(Loc.T("Str_Dash_NetWorth"),
            [
                Stat("Str_Dash_TotalOwn", Money(now.Own)), Stat("Str_Dash_TotalOwe", Money(now.Owe)), Stat("Str_Dash_NetWorth", Money(now.Net)),
            ],
            [
                Table("Str_Dash_Own", [("Str_Dash_What", false), ("Str_Expense_Amount", true)],
                    [[Loc.T("Str_Nav_Accounts"), Money(now.Accounts)], [Loc.T("Str_Dash_LentOut"), Money(now.LentOut)]]),
                Table("Str_Dash_Owe", [("Str_Dash_What", false), ("Str_Expense_Amount", true)],
                    [[Loc.T("Str_Nav_Debts"), Money(now.Debts)], [Loc.T("Str_Dash_Overdrawn"), Money(now.Overdrawn)]]),
                Table("Str_Dash_MonthByMonth",
                    [("Str_Report_Month", false), ("Str_Dash_YouOwn", true), ("Str_Dash_YouOwe", true), ("Str_Dash_NetWorth", true)],
                    months.Reverse().Select(w => new[] { w.Month.ToString("MMMM yyyy", Ci), Money(w.Own), Money(w.Owe), Money(w.Net) })),
            ], chart),
        ]);
    }

    /// <summary>The months that can be picked: this one and every past month with something in it, newest first.</summary>
    public static IReadOnlyList<DateOnly> Months(ReportData data, DateOnly today)
    {
        static DateOnly First(DateOnly d) => new(d.Year, d.Month, 1);
        return data.Loans.Select(l => l.Start)
            .Concat(data.Deposits.Select(d => d.Date))
            .Concat(data.Expenses.Select(e => e.DueDate))
            .Concat(data.Movements.Select(x => x.Date))
            .Concat(data.Debts.SelectMany(d => d.Payments).Select(p => p.Date))
            .Concat(data.Accounts.Select(a => DateOnly.FromDateTime(a.Created)))
            .Append(today)
            .Select(First).Where(d => d <= First(today)).Distinct().OrderByDescending(d => d).ToList();
    }
}
