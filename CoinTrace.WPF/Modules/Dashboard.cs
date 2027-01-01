using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The figures of the Reports screen. Money is in the app's currency only: accounts, movements and goals in another currency are left out
/// (there are no exchange rates). "Month" figures come from dated records; "now" figures are as of today.
/// </summary>
public static class Dashboard
{
    public const int Months = 12;
    public const int DueSoonDays = 30, EndingSoonDays = 14;

    public sealed record Bill(string Category, DateOnly Due, decimal Amount);
    public sealed record GoalLine(Goal Goal, GoalStatus Status);
    public sealed record Trend(DateOnly Month, decimal First, decimal Second);

    /// <param name="Category">An expense category, or null for money taken out by hand (<paramref name="IsDebt"/> false) or paid on debts.</param>
    public sealed record Spending(string? Category, bool IsDebt, decimal Amount);

    public sealed record Personal(
        decimal Spent, int BillsPaid, decimal Saved, decimal MoneyIn, decimal LeftOver,
        decimal Overdue, int OverdueCount, decimal DueSoon, int DueSoonCount, decimal TotalSaved, decimal Targets, int GoalsReached,
        IReadOnlyList<Trend> SpentAndSaved, IReadOnlyList<Spending> ByCategory, IReadOnlyList<Bill> Bills, IReadOnlyList<GoalLine> Goals);

    public sealed record Owing(Borrower? Borrower, string BorrowerId, int Loans, decimal Amount);
    public sealed record Warning(Loan Loan, string Borrower, decimal Owes, bool Overdue);

    public sealed record Lent(
        decimal LentOut, int NewLoans, decimal Collected, int Deposits, decimal InterestEarned,
        decimal Outstanding, int ActiveLoans, decimal Overdue, int OverdueLoans, decimal PaidSoFar, decimal ToPaySoFar, int BorrowersOwing,
        IReadOnlyList<Trend> LentAndCollected, int StatusOverdue, int StatusUnpaid, int StatusPartial, int StatusPaid,
        IReadOnlyList<Owing> TopBorrowers, IReadOnlyList<Warning> Attention);

    /// <summary>What you own and owe at the end of a month. <see cref="InGoals"/> is part of the accounts, not added to them.</summary>
    public sealed record Worth(DateOnly Month, decimal Accounts, decimal LentOut, decimal Debts, decimal Overdrawn, decimal InGoals)
    {
        public decimal Own => Accounts + LentOut;
        public decimal Owe => Debts + Overdrawn;
        public decimal Net => Own - Owe;
    }

    private static DateOnly FirstOf(DateOnly d) => new(d.Year, d.Month, 1);
    private static DateOnly LastOf(DateOnly d) => FirstOf(d).AddMonths(1).AddDays(-1);
    private static bool In(DateOnly d, DateOnly month) => d.Year == month.Year && d.Month == month.Month;

    private static IReadOnlyList<LedgerEntry> Ledger(ReportData data)
        => AccountLedger.Build(data.Accounts, data.Movements, data.Loans, data.Deposits, data.Expenses, data.Debts);

    private static decimal BalanceOn(Account a, IReadOnlyList<LedgerEntry> ledger, DateOnly day)
        => a.OpeningBalance + ledger.Where(e => e.AccountId == a.Id && e.Kind != EntryKind.Opening && e.Date <= day).Sum(e => e.Amount);

    // ============================================================ personal

    public static Personal ForPersonal(ReportData data, DateOnly month, DateOnly today, string currency)
    {
        month = FirstOf(month);
        var ledger = Ledger(data);
        var accounts = data.Accounts.Where(a => a.Currency == currency).ToDictionary(a => a.Id);
        var goals = data.Goals.Where(g => g.Currency == currency).ToList();
        var followed = goals.Select(g => g.AccountId).Distinct().Where(accounts.ContainsKey).Select(id => accounts[id]).ToList();

        var moves = data.Movements.Where(m => accounts.ContainsKey(m.AccountId)).ToList();
        var payments = data.Debts.SelectMany(d => d.Payments).ToList();
        DateOnly PaidDay(Expense e) => e.PaidOn ?? e.DueDate;
        var paid = data.Expenses.Where(e => e.Status == ExpenseStatus.Paid).ToList();

        decimal SpentIn(DateOnly m) => paid.Where(e => In(PaidDay(e), m)).Sum(e => e.Amount)
            + moves.Where(x => x.Kind == MovementKind.Out && In(x.Date, m)).Sum(x => x.Amount)
            + payments.Where(p => In(p.Date, m)).Sum(p => p.Amount);
        // saved: how much the accounts your goals follow grew in the month (their opening balance is not "saved" again)
        decimal SavedIn(DateOnly m) => followed.Sum(a => BalanceOn(a, ledger, LastOf(m)) - BalanceOn(a, ledger, m.AddDays(-1)));
        decimal MoneyInOf(DateOnly m) => data.Deposits.Where(d => In(d.Date, m)).Sum(d => d.Amount)
            + moves.Where(x => x.Kind == MovementKind.In && In(x.Date, m)).Sum(x => x.Amount);

        var byCategory = paid.Where(e => In(PaidDay(e), month))
            .GroupBy(e => e.Category.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new Spending(g.Key, false, g.Sum(e => e.Amount))).ToList();
        decimal taken = moves.Where(x => x.Kind == MovementKind.Out && In(x.Date, month)).Sum(x => x.Amount);
        decimal onDebts = payments.Where(p => In(p.Date, month)).Sum(p => p.Amount);
        if (taken > 0) byCategory.Add(new(null, false, taken));
        if (onDebts > 0) byCategory.Add(new(null, true, onDebts));

        var pending = data.Expenses.Where(e => e.Status != ExpenseStatus.Paid && e.DueDate <= today.AddDays(DueSoonDays))
            .OrderBy(e => e.DueDate).ThenBy(e => e.Id).ToList();
        var overdue = pending.Where(e => e.DueDate < today).ToList();

        var lines = goals.Select(g => new GoalLine(g, GoalProgress.Of(g, accounts.TryGetValue(g.AccountId, out var a) ? BalanceOn(a, ledger, today) : null, today)))
            .OrderByDescending(l => l.Status.Percent).ThenBy(l => l.Goal.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        decimal spent = SpentIn(month), saved = SavedIn(month), moneyIn = MoneyInOf(month);
        return new(spent, paid.Count(e => In(PaidDay(e), month)), saved, moneyIn, moneyIn - spent - saved,
            overdue.Sum(e => e.Amount), overdue.Count, pending.Sum(e => e.Amount) - overdue.Sum(e => e.Amount), pending.Count - overdue.Count,
            lines.Sum(l => l.Status.Saved), goals.Sum(g => g.Target), lines.Count(l => l.Status.State == GoalState.Reached),
            Enumerable.Range(1 - Months, Months).Select(i => month.AddMonths(i)).Select(m => new Trend(m, SpentIn(m), SavedIn(m))).ToList(),
            byCategory.OrderByDescending(s => s.Amount).ToList(),
            pending.Select(e => new Bill(e.Category, e.DueDate, e.Amount)).ToList(), lines);
    }

    // ============================================================ lent

    public static Lent ForLent(ReportData data, DateOnly month, DateOnly today)
    {
        month = FirstOf(month);
        var people = data.Borrowers.ToDictionary(b => b.Id);
        decimal PaidOn(Loan l) => l.Paid + data.Deposits.Where(d => d.LoanId == l.Id).Sum(d => d.Amount);
        var now = data.Loans.Select(l => (Loan: l, Paid: PaidOn(l), Owes: Math.Max(0, l.TotalToPay - PaidOn(l)))).ToList();
        var open = now.Where(x => x.Owes > 0).ToList();
        var late = open.Where(x => x.Loan.End < today).ToList();

        var given = data.Loans.Where(l => In(l.Start, month)).ToList();
        var received = data.Deposits.Where(d => In(d.Date, month)).ToList();
        // of what was collected this month, the share that is interest is the share of interest in what the loan has to pay; money paid over that total is not interest
        decimal Counted(Loan l, DateOnly until) => Math.Min(l.TotalToPay, l.Paid + data.Deposits.Where(d => d.LoanId == l.Id && d.Date <= until).Sum(d => d.Amount));
        decimal interest = data.Loans.Where(l => l.TotalToPay > 0).Sum(l => (Counted(l, LastOf(month)) - Counted(l, month.AddDays(-1))) * l.Interest / l.TotalToPay);

        return new(given.Sum(l => l.Amount), given.Count, received.Sum(d => d.Amount), received.Count, Math.Round(interest, 2),
            open.Sum(x => x.Owes), open.Count, late.Sum(x => x.Owes), late.Count,
            now.Sum(x => Math.Min(x.Paid, x.Loan.TotalToPay)), now.Sum(x => x.Loan.TotalToPay), open.Select(x => x.Loan.BorrowerId).Distinct().Count(),
            Enumerable.Range(1 - Months, Months).Select(i => month.AddMonths(i))
                .Select(m => new Trend(m, data.Loans.Where(l => In(l.Start, m)).Sum(l => l.Amount), data.Deposits.Where(d => In(d.Date, m)).Sum(d => d.Amount))).ToList(),
            late.Count, open.Count(x => x.Loan.End >= today && x.Paid <= 0), open.Count(x => x.Loan.End >= today && x.Paid > 0), now.Count - open.Count,
            open.GroupBy(x => x.Loan.BorrowerId)
                .Select(g => new Owing(people.GetValueOrDefault(g.Key), g.Key, g.Count(), g.Sum(x => x.Owes)))
                .OrderByDescending(o => o.Amount).ToList(),
            open.Where(x => x.Loan.End <= today.AddDays(EndingSoonDays)).OrderBy(x => x.Loan.End)
                .Select(x => new Warning(x.Loan, people.TryGetValue(x.Loan.BorrowerId, out var b) ? b.Name : x.Loan.BorrowerId, x.Owes, x.Loan.End < today)).ToList());
    }

    // ============================================================ net worth

    public static Worth WorthAt(ReportData data, IReadOnlyList<LedgerEntry> ledger, DateOnly month, string currency)
    {
        var last = LastOf(month);
        // an account added later, with nothing dated up to then, did not exist yet
        var balances = data.Accounts.Where(a => a.Currency == currency
                && (DateOnly.FromDateTime(a.Created) <= last || ledger.Any(e => e.AccountId == a.Id && e.Kind != EntryKind.Opening && e.Date <= last)))
            .ToDictionary(a => a.Id, a => BalanceOn(a, ledger, last));
        decimal lent = data.Loans.Where(l => l.Start <= last)
            .Sum(l => Math.Max(0, l.TotalToPay - l.Paid - data.Deposits.Where(d => d.LoanId == l.Id && d.Date <= last).Sum(d => d.Amount)));
        decimal debts = data.Debts.Where(d => DateOnly.FromDateTime(d.Created) <= last || d.Payments.Any(p => p.Date <= last))
            .Sum(d => Math.Max(0, d.TotalToPay - d.Paid - d.Payments.Where(p => p.Date <= last).Sum(p => p.Amount)));
        decimal inGoals = data.Goals.Where(g => g.Currency == currency).Select(g => g.AccountId).Distinct().Sum(id => Math.Max(0, balances.GetValueOrDefault(id)));
        return new(FirstOf(month), balances.Values.Where(v => v > 0).Sum(), lent, debts, -balances.Values.Where(v => v < 0).Sum(), inGoals);
    }

    /// <summary>The months up to <paramref name="month"/> that had anything, oldest first (at most <see cref="Months"/>).</summary>
    public static IReadOnlyList<Worth> WorthOverTime(ReportData data, DateOnly month, string currency)
    {
        var ledger = Ledger(data);
        var all = Enumerable.Range(1 - Months, Months).Select(i => WorthAt(data, ledger, FirstOf(month).AddMonths(i), currency)).ToList();
        var from = all.SkipWhile(w => w is { Own: 0, Owe: 0 }).ToList();
        return from.Count > 0 ? from : [all[^1]];
    }
}
