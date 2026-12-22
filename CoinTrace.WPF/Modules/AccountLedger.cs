using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

public enum EntryKind
{
    Opening,
    In,
    Out,
    TransferIn,
    TransferOut,
    Loan,
    Deposit,
    Expense,
    DebtPayment,
}

/// <summary>
/// One line of the history of an account. <paramref name="Amount"/> is signed (negative = money out) and <paramref name="Balance"/> is what the
/// account had after it. <paramref name="SourceId"/> is the record it comes from (movement, loan, deposit or expense).
/// </summary>
public sealed record LedgerEntry(string AccountId, DateOnly Date, EntryKind Kind, decimal Amount, decimal Balance, string SourceId, string Text, DateTime Created);

/// <summary>
/// Works out the history and balance of the accounts from the records, so nothing is stored twice: unmarking, editing or deleting a record
/// corrects the balance by itself. A lent loan takes its amount out of its account, a deposit puts it into its account, a paid expense takes it out.
/// </summary>
public static class AccountLedger
{
    public static IReadOnlyList<LedgerEntry> Build(
        IEnumerable<Account> accounts, IEnumerable<AccountMovement> movements,
        IEnumerable<Loan> loans, IEnumerable<Deposit> deposits, IEnumerable<Expense> expenses,
        IEnumerable<Debt>? debts = null)
    {
        var byId = accounts.ToDictionary(a => a.Id);
        var lines = byId.Keys.ToDictionary(id => id, _ => new List<LedgerEntry>());

        void Put(string accountId, DateOnly date, EntryKind kind, decimal amount, string source, string text, DateTime created)
        {
            if (lines.TryGetValue(accountId, out var list)) list.Add(new(accountId, date, kind, amount, 0, source, text, created));
        }
        static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p))).ReplaceLineEndings(" ");
        string NameOf(string id) => byId.TryGetValue(id, out var a) ? a.Name : id;

        foreach (var m in movements)
        {
            if (m.Kind == MovementKind.Transfer)
            {
                Put(m.AccountId, m.Date, EntryKind.TransferOut, -m.Amount, m.Id, Join("→ " + NameOf(m.ToAccountId), m.Note), m.Created);
                Put(m.ToAccountId, m.Date, EntryKind.TransferIn, m.ToAmount, m.Id, Join("← " + NameOf(m.AccountId), m.Note), m.Created);
            }
            else
            {
                bool incoming = m.Kind == MovementKind.In;
                Put(m.AccountId, m.Date, incoming ? EntryKind.In : EntryKind.Out, incoming ? m.Amount : -m.Amount, m.Id, Join(m.Note), m.Created);
            }
        }

        var loanList = loans.ToList();
        foreach (var l in loanList) Put(l.AccountId, l.Start, EntryKind.Loan, -l.Amount, l.Id, Join(l.Id, l.Name), l.Created);
        foreach (var d in deposits)
            Put(d.AccountId, d.Date, EntryKind.Deposit, d.Amount, d.Id, Join(d.LoanId, loanList.FirstOrDefault(l => l.Id == d.LoanId)?.Name ?? "", d.Note), d.Created);
        foreach (var e in expenses.Where(e => e.Status == ExpenseStatus.Paid))
            Put(e.AccountId, e.PaidOn ?? e.DueDate, EntryKind.Expense, -e.Amount, e.Id, Join(e.Category, e.Notes), e.Created);

        foreach (var debt in debts ?? [])
            foreach (var p in debt.Payments)
                Put(p.AccountId, p.Date, EntryKind.DebtPayment, -p.Amount, p.Id, Join(debt.Name, p.Note), p.Created);

        var result = new List<LedgerEntry>();
        foreach (var account in byId.Values)
        {
            decimal balance = account.OpeningBalance;
            result.Add(new(account.Id, DateOnly.FromDateTime(account.Created), EntryKind.Opening, balance, balance, account.Id, "", account.Created));
            foreach (var line in lines[account.Id].OrderBy(x => x.Date).ThenBy(x => x.Created))
            {
                balance += line.Amount;
                result.Add(line with { Balance = balance });
            }
        }
        return result;
    }

    /// <summary>The balances of the app's own records now, or null when one of the lists they come from cannot be read (they would be wrong).</summary>
    public static IReadOnlyDictionary<string, decimal>? CurrentBalances()
    {
        if (AccountStore.Instance.LoadError != null || LoanStore.Instance.LoadError != null
            || DepositStore.Instance.LoadError != null || ExpenseStore.Instance.LoadError != null
            || DebtStore.Instance.LoadError != null) return null;
        return Balances(Build(AccountStore.Instance.All, AccountStore.Instance.Movements,
            LoanStore.Instance.All, DepositStore.Instance.All, ExpenseStore.Instance.All, DebtStore.Instance.All));
    }

    /// <summary>What each account has now: the balance after its last line.</summary>
    public static IReadOnlyDictionary<string, decimal> Balances(IReadOnlyList<LedgerEntry> entries)
        => entries.GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Last().Balance);
}
