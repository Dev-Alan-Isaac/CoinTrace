namespace CoinTrace.Tests;

/// <summary>
/// The app's stores wired to each other inside a temporary folder that is removed after the test.
/// Tests must never use a <c>.Instance</c>: those read the real data in %AppData%\CoinTrace (see <see cref="SafetyTests"/>).
/// </summary>
public sealed class Sandbox : IDisposable
{
    public static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "CoinTrace.Tests", Guid.NewGuid().ToString("N"));

    public BackupService Backups { get; }
    public BorrowerStore Borrowers { get; }
    public LoanStore Loans { get; }
    public DepositStore Deposits { get; }
    public ExpenseStore Expenses { get; }
    public BudgetStore Budgets { get; }
    public AccountStore Accounts { get; }
    public DebtStore Debts { get; }
    public GoalStore Goals { get; }
    public CategoryStore Categories { get; }
    public AccountTypeStore AccountTypes { get; }

    public Sandbox()
    {
        Directory.CreateDirectory(Folder);
        Backups = new BackupService(Folder);
        Borrowers = new BorrowerStore(Folder, Backups, id => Loans!.All.Count(l => l.BorrowerId == id));
        Loans = new LoanStore(Folder, id => Borrowers.Get(id), id => Deposits!.SumFor(id), Backups, id => Accounts!.CanLink(id, "USD"));
        Deposits = new DepositStore(Folder, id => Loans.Get(id), Backups, id => Accounts!.CanLink(id, "USD"));
        Expenses = new ExpenseStore(Folder, Backups, id => Accounts!.CanLink(id, "USD"));
        Budgets = new BudgetStore(Folder, Backups);
        Debts = new DebtStore(Folder, Backups, id => Accounts!.CanLink(id, "USD"));
        Accounts = new AccountStore(Folder, LinkedAccounts, code => code is "USD" or "MXN", Backups);
        Goals = new GoalStore(Folder, (id, currency) => Accounts.CanLink(id, currency), id => Balance(id), Backups);
        Categories = new CategoryStore(Folder, () => Expenses.All.Select(e => e.Category).Concat(Budgets.All.Select(b => b.Category)).ToList(),
            (from, to) => Expenses.RenameCategory(from, to) ?? Budgets.RenameCategory(from, to), Backups);
        AccountTypes = new AccountTypeStore(Folder, () => Accounts.All.Select(a => a.Type).ToList(), Backups);
    }

    private IReadOnlyList<string> LinkedAccounts()
        => Loans.All.Select(l => l.AccountId).Concat(Deposits.All.Select(d => d.AccountId)).Concat(Expenses.All.Select(e => e.AccountId))
            .Concat(Goals.All.Select(g => g.AccountId)).Concat(Debts.All.SelectMany(d => d.Payments).Select(p => p.AccountId))
            .Where(id => id.Length > 0).ToList();

    public decimal? Balance(string accountId)
        => AccountLedger.Balances(AccountLedger.Build(Accounts.All, Accounts.Movements, Loans.All, Deposits.All, Expenses.All, Debts.All))
            .TryGetValue(accountId, out var balance) ? balance : null;

    public Borrower Borrower(string name = "Sam Sample")
    {
        Assert.IsNull(Borrowers.Add(name, BorrowerStatus.Active, "", out var created));
        return created!;
    }

    public Account Account(string name = "Bank", decimal opening = 1000, string currency = "USD", string type = "Bank")
    {
        Assert.IsNull(Accounts.Add(name, type, currency, opening, "", "", out var created));
        return created!;
    }

    /// <summary>A loan of 1,000 at 20% (1,200 to pay back).</summary>
    public Loan Loan(string borrowerId, DateOnly? start = null, int installments = 1, string accountId = "", decimal amount = 1000)
    {
        var from = start ?? Today.AddMonths(-1);
        Assert.IsNull(Loans.Add("Car repair", borrowerId, LoanPriority.Medium, amount, 20, 0, from, from.AddMonths(Math.Max(installments, 3)), installments, out var created, accountId));
        return created!;
    }

    public void Dispose()
    {
        Backups.Dispose();
        try { Directory.Delete(Folder, recursive: true); }
        catch (IOException) { }
    }
}

/// <summary>Every test class gets a fresh sandbox per test.</summary>
public abstract class SandboxTest
{
    protected Sandbox S = null!;

    protected static DateOnly Today => Sandbox.Today;

    [TestInitialize]
    public void Create() => S = new Sandbox();

    [TestCleanup]
    public void Remove() => S.Dispose();
}
