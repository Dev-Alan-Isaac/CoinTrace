using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    // =====================================================================
    //  Account ledger
    // =====================================================================

    public enum MovementSource
    {
        Income,
        Bill,
        LoanOut,
        LoanPayment,
        ToSavings,
        FromSavings,
        DebtPayment,
        DebtBorrowed,
        Transfer,
        Adjustment
    }

    /// <summary>One line in an account's history (worked out, never saved).</summary>
    public sealed class AccountMovement
    {
        public DateTime Date { get; set; }
        public int AccountId { get; set; }
        /// <summary>+ money in, - money out.</summary>
        public decimal Amount { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public MovementSource Source { get; set; }
        /// <summary>The record behind it (Income, Expense, Deposit...), so a page can open it.</summary>
        public object Record { get; set; }
        public bool IsOut => Amount < 0m;
        /// <summary>Transfers and adjustments are edited on the Accounts page; everything else where it was recorded.</summary>
        public bool IsEditableHere => Record is AccountTransfer;

        /// <summary>Running balance after this line (set by FinanceLedger.History).</summary>
        public decimal BalanceAfter { get; set; }

        public string SourceLabel
        {
            get
            {
                switch (Source)
                {
                    case MovementSource.Income: return "Income";
                    case MovementSource.Bill: return "Bill paid";
                    case MovementSource.LoanOut: return "Loan given";
                    case MovementSource.LoanPayment: return "Loan payment";
                    case MovementSource.ToSavings: return "To savings";
                    case MovementSource.FromSavings: return "From savings";
                    case MovementSource.DebtPayment: return "Debt payment";
                    case MovementSource.DebtBorrowed: return "Borrowed";
                    case MovementSource.Transfer: return "Transfer";
                    default: return "Adjustment";
                }
            }
        }
    }

    /// <summary>Everything that can move money in or out of an account.</summary>
    public sealed class LedgerSources
    {
        public IEnumerable<Account> Accounts { get; set; } = Enumerable.Empty<Account>();
        public IEnumerable<Income> Incomes { get; set; } = Enumerable.Empty<Income>();
        public IEnumerable<Expense> Expenses { get; set; } = Enumerable.Empty<Expense>();
        public IEnumerable<Loan> Loans { get; set; } = Enumerable.Empty<Loan>();
        public IEnumerable<Deposit> Deposits { get; set; } = Enumerable.Empty<Deposit>();
        public IEnumerable<SavingsEntry> SavingsEntries { get; set; } = Enumerable.Empty<SavingsEntry>();
        public IEnumerable<DebtEntry> DebtEntries { get; set; } = Enumerable.Empty<DebtEntry>();
        public IEnumerable<AccountTransfer> Transfers { get; set; } = Enumerable.Empty<AccountTransfer>();
    }

    /// <summary>
    /// Works out account balances from everything linked to them:
    ///   + income, loan payments received, savings withdrawn, money borrowed, transfers in
    ///   - bills paid, money lent out, money put into savings, debt payments, transfers out (+ fee)
    /// Balance = opening balance + all of that. Nothing is stored, so editing or
    /// deleting any record fixes the balance by itself.
    /// </summary>
    public static class FinanceLedger
    {
        public static List<AccountMovement> Movements(LedgerSources s)
        {
            var names = (s.Accounts ?? Enumerable.Empty<Account>()).ToDictionary(a => a.Id, a => a.Name);
            string NameOf(int? id) => id.HasValue && names.TryGetValue(id.Value, out var n) ? n : "(deleted account)";
            var list = new List<AccountMovement>();

            void Add(int? accountId, DateTime date, decimal amount, MovementSource source, string description, string detail, object record)
            {
                if (!accountId.HasValue || amount == 0m) return;
                list.Add(new AccountMovement
                {
                    AccountId = accountId.Value,
                    Date = date.Date,
                    Amount = amount,
                    Source = source,
                    Description = description ?? string.Empty,
                    Detail = detail ?? string.Empty,
                    Record = record
                });
            }

            foreach (var i in s.Incomes ?? Enumerable.Empty<Income>())
                Add(i.AccountId, i.Date, i.Amount, MovementSource.Income,
                    string.IsNullOrWhiteSpace(i.Source) ? i.CategoryLabel : i.Source, i.CategoryLabel, i);

            foreach (var e in s.Expenses ?? Enumerable.Empty<Expense>())
                if (e.PaidDate.HasValue)
                    Add(e.AccountId, e.PaidDate.Value, -e.Amount, MovementSource.Bill, e.Name, e.CategoryLabel, e);

            foreach (var l in s.Loans ?? Enumerable.Empty<Loan>())
                Add(l.AccountId, l.StartDate, -l.Principal, MovementSource.LoanOut,
                    $"Lent to {l.Borrower?.Name ?? "(unknown borrower)"}", l.DisplayName, l);

            foreach (var d in s.Deposits ?? Enumerable.Empty<Deposit>())
                Add(d.AccountId, d.Date, d.Amount, MovementSource.LoanPayment,
                    $"Payment from {d.Loan?.Borrower?.Name ?? "(unknown borrower)"}", d.Loan?.DisplayName, d);

            foreach (var e in s.SavingsEntries ?? Enumerable.Empty<SavingsEntry>())
            {
                bool withdraw = e.Kind == SavingsEntryKind.Withdrawal;
                Add(e.AccountId, e.Date, withdraw ? e.Amount : -e.Amount,
                    withdraw ? MovementSource.FromSavings : MovementSource.ToSavings,
                    withdraw ? $"From savings: {e.Goal?.Name}" : $"To savings: {e.Goal?.Name}", e.Note, e);
            }

            foreach (var e in s.DebtEntries ?? Enumerable.Empty<DebtEntry>())
            {
                if (e.Kind == DebtEntryKind.Payment)
                    Add(e.AccountId, e.Date, -e.Amount, MovementSource.DebtPayment, $"Paid {e.Debt?.Name}", e.Note, e);
                else if (e.Kind == DebtEntryKind.Charge)
                    Add(e.AccountId, e.Date, e.Amount, MovementSource.DebtBorrowed, $"Borrowed: {e.Debt?.Name}", e.Note, e);
                // Interest never moves cash - it only raises what's owed.
            }

            foreach (var t in s.Transfers ?? Enumerable.Empty<AccountTransfer>())
            {
                if (t.IsTransfer)
                {
                    Add(t.FromAccountId, t.Date, -(t.Amount + t.Fee), MovementSource.Transfer,
                        $"Transfer to {NameOf(t.ToAccountId)}", t.Fee > 0m ? $"incl. {Fmt.Money(t.Fee)} fee" + (string.IsNullOrWhiteSpace(t.Note) ? "" : " · " + t.Note) : t.Note, t);
                    Add(t.ToAccountId, t.Date, t.Amount, MovementSource.Transfer, $"Transfer from {NameOf(t.FromAccountId)}", t.Note, t);
                }
                else if (t.ToAccountId.HasValue)
                {
                    Add(t.ToAccountId, t.Date, t.Amount, MovementSource.Adjustment, string.IsNullOrWhiteSpace(t.Note) ? "Money added" : t.Note, "Added by hand", t);
                }
                else
                {
                    Add(t.FromAccountId, t.Date, -(t.Amount + t.Fee), MovementSource.Adjustment, string.IsNullOrWhiteSpace(t.Note) ? "Money taken out" : t.Note, "Taken out by hand", t);
                }
            }

            return list;
        }

        /// <summary>Sets every account's Balance and MovementCount from the movements.</summary>
        public static void ApplyBalances(IEnumerable<Account> accounts, IEnumerable<AccountMovement> movements)
        {
            var byAccount = movements.GroupBy(m => m.AccountId).ToDictionary(g => g.Key, g => (Sum: g.Sum(m => m.Amount), Count: g.Count()));
            foreach (var a in accounts)
            {
                byAccount.TryGetValue(a.Id, out var t);
                a.Balance = a.OpeningBalance + t.Sum;
                a.MovementCount = t.Count;
            }
        }

        /// <summary>One account's history, newest first, with the running balance after each line.</summary>
        public static List<AccountMovement> History(Account account, IEnumerable<AccountMovement> movements)
        {
            var mine = movements.Where(m => m.AccountId == account.Id)
                                .OrderBy(m => m.Date).ThenBy(m => (int)m.Source).ToList();
            decimal running = account.OpeningBalance;
            foreach (var m in mine)
            {
                running += m.Amount;
                m.BalanceAfter = running;
            }
            mine.Reverse();
            return mine;
        }
    }

    // =====================================================================
    //  Budgets
    // =====================================================================

    public static class BudgetCalculator
    {
        public static DateTime MonthOf(DateTime date) => new DateTime(date.Year, date.Month, 1);

        /// <summary>Budget lines for a month: bills PAID in that month count against their category's limit.</summary>
        public static List<BudgetLine> ForMonth(IEnumerable<Budget> budgets, IEnumerable<Expense> expenses, DateTime month)
        {
            var start = MonthOf(month);
            var end = start.AddMonths(1);
            var paid = (expenses ?? Enumerable.Empty<Expense>())
                .Where(e => e.PaidDate.HasValue && e.PaidDate.Value >= start && e.PaidDate.Value < end)
                .ToList();

            return (budgets ?? Enumerable.Empty<Budget>())
                .Where(b => b.MonthlyLimit > 0m)
                .Select(b =>
                {
                    var inCategory = paid.Where(e => e.Category == b.Category).ToList();
                    return new BudgetLine
                    {
                        Category = b.Category,
                        Limit = b.MonthlyLimit,
                        Spent = inCategory.Sum(e => e.Amount),
                        BillCount = inCategory.Count
                    };
                })
                .OrderByDescending(l => l.Level).ThenByDescending(l => l.Percent)
                .ToList();
        }

        /// <summary>
        /// The warning to show after a bill is paid, if it pushed its category to
        /// 80% or over its limit (and it wasn't already there). Null = nothing to say.
        /// </summary>
        public static string WarningAfterPaying(IEnumerable<Budget> budgets, IEnumerable<Expense> expenses, Expense paid)
        {
            if (paid?.PaidDate == null) return null;
            var budget = (budgets ?? Enumerable.Empty<Budget>()).FirstOrDefault(b => b.Category == paid.Category && b.MonthlyLimit > 0m);
            if (budget == null) return null;

            var all = (expenses ?? Enumerable.Empty<Expense>()).ToList();
            var after = ForMonth(new[] { budget }, all, paid.PaidDate.Value).First();
            var before = new BudgetLine { Category = budget.Category, Limit = budget.MonthlyLimit, Spent = after.Spent - paid.Amount };
            if (after.Level == before.Level || after.Level == BudgetLevel.Ok) return null;

            string month = paid.PaidDate.Value.ToString("MMMM");
            return after.Level == BudgetLevel.Over
                ? Loc.Format("Str_Expense_BudgetWarnOver", after.Label, Fmt.Money(after.Spent - after.Limit), month, Fmt.Money(after.Limit))
                : Loc.Format("Str_Expense_BudgetWarnClose", after.Label, after.Percent.ToString("0"), month, Fmt.Money(after.Left), Fmt.Money(after.Limit));
        }
    }

    // =====================================================================
    //  Debt payoff planner
    // =====================================================================

    public enum PayoffStrategy
    {
        Snowball,   // smallest balance first - quick wins
        Avalanche   // highest interest first - least interest paid
    }

    public static class DebtPlanner
    {
        public const int MaxMonths = 600;   // 50 years - past this, the plan never finishes

        public sealed class DebtResult
        {
            public Debt Debt { get; set; }
            public int Order { get; set; }            // 1 = paid off first
            public int? PaidOffMonth { get; set; }    // months from now (1 = next month)
            public DateTime? PaidOffDate { get; set; }
            public decimal InterestPaid { get; set; }
        }

        public sealed class Plan
        {
            public PayoffStrategy Strategy { get; set; }
            public bool Finishes { get; set; }
            public int Months { get; set; }
            public DateTime? DebtFreeDate { get; set; }
            public decimal TotalInterest { get; set; }
            public decimal TotalPaid { get; set; }
            public decimal MonthlyBudget { get; set; }
            public List<DebtResult> Debts { get; set; } = new List<DebtResult>();
            /// <summary>Why it can't finish, when it can't.</summary>
            public string Problem { get; set; }
        }

        /// <summary>The order debts are targeted in, by strategy.</summary>
        public static List<Debt> Order(IEnumerable<Debt> debts, PayoffStrategy strategy)
        {
            var open = debts.Where(d => d.Balance > 0m).ToList();
            return strategy == PayoffStrategy.Snowball
                ? open.OrderBy(d => d.Balance).ThenByDescending(d => d.InterestRate).ToList()
                : open.OrderByDescending(d => d.InterestRate).ThenBy(d => d.Balance).ToList();
        }

        /// <summary>
        /// Month by month: interest is added (yearly rate / 12), every debt gets its
        /// minimum, and everything left of the monthly budget (minimums + extra, plus
        /// the minimums of debts already paid off - the "snowball") goes to the target
        /// debt. Returns when each debt is paid off, total interest and the debt-free date.
        /// </summary>
        public static Plan Simulate(IEnumerable<Debt> debts, decimal extraPerMonth, PayoffStrategy strategy, DateTime today)
        {
            var order = Order(debts, strategy);
            var plan = new Plan { Strategy = strategy };
            if (order.Count == 0)
            {
                plan.Finishes = true;
                plan.DebtFreeDate = today.Date;
                return plan;
            }

            var balance = order.ToDictionary(d => d, d => d.Balance);
            var results = order.Select((d, i) => new DebtResult { Debt = d, Order = i + 1 }).ToDictionary(r => r.Debt);
            decimal budget = order.Sum(d => Math.Max(0m, d.MinimumPayment)) + Math.Max(0m, extraPerMonth);
            plan.MonthlyBudget = budget;

            if (budget <= 0m)
            {
                plan.Problem = "Enter a minimum payment for your debts (or an extra amount), so there's something to pay each month.";
                plan.Debts = results.Values.ToList();
                return plan;
            }

            int month = 0;
            while (balance.Values.Any(b => b > 0m) && month < MaxMonths)
            {
                month++;
                // 1. Interest
                foreach (var d in order)
                {
                    if (balance[d] <= 0m || d.InterestRate <= 0m) continue;
                    var interest = Math.Round(balance[d] * d.InterestRate / 100m / 12m, 2);
                    balance[d] += interest;
                    results[d].InterestPaid += interest;
                    plan.TotalInterest += interest;
                }

                // 2. Minimums
                decimal money = budget;
                foreach (var d in order)
                {
                    if (balance[d] <= 0m) continue;
                    var pay = Math.Min(balance[d], Math.Min(Math.Max(0m, d.MinimumPayment), money));
                    balance[d] -= pay;
                    money -= pay;
                }

                // 3. Everything left goes to the targets, in order
                foreach (var d in order)
                {
                    if (money <= 0m) break;
                    if (balance[d] <= 0m) continue;
                    var pay = Math.Min(balance[d], money);
                    balance[d] -= pay;
                    money -= pay;
                }

                plan.TotalPaid += budget - money;
                foreach (var d in order)
                {
                    if (balance[d] <= 0m && results[d].PaidOffMonth == null)
                    {
                        results[d].PaidOffMonth = month;
                        results[d].PaidOffDate = new DateTime(today.Year, today.Month, 1).AddMonths(month);
                    }
                }

                // Stuck: the budget doesn't even cover this month's interest.
                if (month == 1 && order.Sum(d => balance[d]) >= order.Sum(d => d.Balance))
                {
                    plan.Problem = $"{Fmt.Money(budget)} a month doesn't cover the interest, so the debt keeps growing. Pay more each month.";
                    break;
                }
            }

            plan.Finishes = balance.Values.All(b => b <= 0m);
            plan.Months = plan.Finishes ? month : 0;
            plan.DebtFreeDate = plan.Finishes ? new DateTime(today.Year, today.Month, 1).AddMonths(month) : (DateTime?)null;
            if (!plan.Finishes && plan.Problem == null)
                plan.Problem = $"At {Fmt.Money(budget)} a month this takes more than {MaxMonths / 12} years. Pay more each month.";
            plan.TotalInterest = Math.Round(plan.TotalInterest, 2);
            plan.Debts = results.Values.OrderBy(r => r.Order).ToList();
            return plan;
        }

        /// <summary>"4 years 2 months" / "11 months".</summary>
        public static string Duration(int months)
        {
            if (months <= 0) return "now";
            int y = months / 12, m = months % 12;
            string ys = y == 0 ? "" : y == 1 ? "1 year" : $"{y} years";
            string ms = m == 0 ? "" : m == 1 ? "1 month" : $"{m} months";
            return string.Join(" ", new[] { ys, ms }.Where(x => x.Length > 0));
        }
    }

    // =====================================================================
    //  Net worth
    // =====================================================================

    public static class NetWorthCalculator
    {
        /// <summary>
        /// Own: account balances above zero + money in savings goals + what borrowers
        /// still owe you. Owe: debt balances + accounts below zero.
        /// (Savings added FROM a linked account already left that account, so nothing is counted twice.)
        /// </summary>
        public static NetWorthBreakdown Compute(IEnumerable<Account> accounts, IEnumerable<SavingsGoal> goals, IEnumerable<Loan> loans, IEnumerable<Debt> debts)
        {
            var acc = (accounts ?? Enumerable.Empty<Account>()).ToList();
            var ln = (loans ?? Enumerable.Empty<Loan>()).ToList();
            return new NetWorthBreakdown
            {
                Accounts = acc.Where(a => a.Balance > 0m).Sum(a => a.Balance),
                NegativeAccounts = acc.Where(a => a.Balance < 0m).Sum(a => -a.Balance),
                Savings = (goals ?? Enumerable.Empty<SavingsGoal>()).Sum(g => Math.Max(0m, g.Saved)),
                LentOut = ln.Sum(l => l.Remaining),
                LentOutOverdue = ln.Sum(l => l.LateAmount),
                Debts = (debts ?? Enumerable.Empty<Debt>()).Sum(d => Math.Max(0m, d.Balance))
            };
        }

        /// <summary>A snapshot for the month of <paramref name="now"/> from a breakdown.</summary>
        public static NetWorthSnapshot Snapshot(NetWorthBreakdown b, DateTime now) => new NetWorthSnapshot
        {
            Month = new DateTime(now.Year, now.Month, 1),
            TakenAt = now,
            Accounts = b.Accounts,
            Savings = b.Savings,
            LentOut = b.LentOut,
            Debts = b.Debts,
            NegativeAccounts = b.NegativeAccounts
        };
    }
}
