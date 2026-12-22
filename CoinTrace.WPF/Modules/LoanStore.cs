using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The loans: create, read, update, delete. They live in %AppData%\CoinTrace\loans.json (one JSON list), a file the backup watches.
/// Like <see cref="BorrowerStore"/>: an unreadable file is never overwritten (every change is refused and <see cref="LoadError"/> says why),
/// and the methods that change something return null when it worked, or the key of the text that says what is wrong.
/// A loan can only be given to a borrower that exists and is not Blocked.
/// </summary>
public sealed class LoanStore
{
    public const string FileName = "loans.json";
    public const int MaxNameLength = 100;
    public const int MaxInstallments = 360;
    public const decimal MaxAmount = 1_000_000_000m;
    public const decimal MaxInterest = 1000m;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<LoanStore> _instance = new(() => new LoanStore());

    public static LoanStore Instance => _instance.Value;

    private readonly string _path;
    private readonly Func<string, Borrower?> _findBorrower;
    private readonly Func<string, (decimal Sum, DateOnly? Last)> _depositsOf;
    private readonly BackupService _backups;
    private readonly Func<string, bool> _canLink;
    private readonly object _gate = new();
    private List<Loan> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place (see <see cref="BackupService.RecoverDataFile"/>); the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A loan was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public LoanStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), id => BorrowerStore.Instance.Get(id), id => DepositStore.Instance.SumFor(id), BackupService.Instance, id => AccountStore.Instance.CanLink(id, Preferences.Currency))
    {
        BackupService.Instance.Restored += (_, _) => Reload();
        DepositStore.Instance.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);   // the paid amounts come from the deposits
        BorrowerStore.Instance.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);   // names and statuses shown with the loans
    }

    public LoanStore(string dataFolder, Func<string, Borrower?> findBorrower, Func<string, (decimal Sum, DateOnly? Last)>? depositsOf = null, BackupService? backups = null, Func<string, bool>? canLink = null)
    {
        _canLink = canLink ?? (_ => true);
        _backups = backups ?? new BackupService(dataFolder);
        _depositsOf = depositsOf ?? (_ => (0m, null));
        _path = Path.Combine(dataFolder, FileName);
        _findBorrower = findBorrower;
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Loan> All
    {
        get { lock (_gate) return _items.Select(View).ToList(); }
    }

    public Loan? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(l => l.Id == id) is { } l ? View(l) : null;
    }

    public IReadOnlyList<Loan> ForBorrower(string borrowerId)
    {
        lock (_gate) return _items.Where(l => l.BorrowerId == borrowerId).Select(View).ToList();
    }

    /// <summary>What the loans say about one borrower: counts, what is still owed, the score.</summary>
    public BorrowerStats StatsFor(string borrowerId, DateOnly? today = null)
        => LoanAnalysis.Analyze(ForBorrower(borrowerId), today ?? DateOnly.FromDateTime(DateTime.Today));

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ create

    public string? Add(string name, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end, int installments, out Loan? created, string accountId = "")
    {
        created = null;
        end = EffectiveEnd(start, end, installments);
        lock (_gate)
        {
            string? problem = CanChange() ?? CheckName(name) ?? CheckInstallments(installments) ?? Validate(amount, interest, paid, 0, start, end) ?? CheckBorrower(borrowerId, mustBeLendable: true) ?? CheckAccount(accountId, "");
            if (problem != null) return problem;

            var now = DateTime.Now;
            var loan = new Loan { Id = NextId(), BorrowerId = borrowerId, Created = now, Updated = now };
            Fill(loan, name, borrowerId, priority, amount, interest, paid, start, end, installments);
            loan.AccountId = accountId;
            _items.Add(loan);
            problem = Save();
            if (problem != null) { _items.Remove(loan); return problem; }
            created = View(loan);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update

    public string? Update(string id, string name, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end, int installments, string? accountId = null)
    {
        end = EffectiveEnd(start, end, installments);
        lock (_gate)
        {
            var item = _items.FirstOrDefault(l => l.Id == id);
            if (item == null) return CanChange() ?? "Str_Loan_NotFound";
            string? problem = CanChange() ?? CheckName(name) ?? CheckInstallments(installments) ?? Validate(amount, interest, paid, _depositsOf(id).Sum, start, end);
            if (problem != null) return problem;
            // a loan that stays with its borrower may be edited even if the borrower was blocked since; moving it to someone else needs a lendable one
            problem = CheckBorrower(borrowerId, mustBeLendable: borrowerId != item.BorrowerId) ?? CheckAccount(accountId, item.AccountId);
            if (problem != null) return problem;

            var before = Copy(item);
            Fill(item, name, borrowerId, priority, amount, interest, paid, start, end, installments);
            item.AccountId = accountId ?? item.AccountId;
            item.Updated = DateTime.Now;
            problem = Save();
            if (problem != null)
            {
                int index = _items.IndexOf(item);
                _items[index] = before;
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ delete

    public string? Delete(string id)
    {
        lock (_gate)
        {
            string? problem = CanChange();
            if (problem != null) return problem;
            var item = _items.FirstOrDefault(l => l.Id == id);
            if (item == null) return "Str_Loan_NotFound";
            if (_depositsOf(id).Sum > 0) return "Str_Loan_HasDeposits";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ rules

    private string? CanChange() => LoadError != null ? "Str_Loan_Unreadable" : null;

    private string? CheckAccount(string? accountId, string current)
        => string.IsNullOrEmpty(accountId) || accountId == current || _canLink(accountId) ? null : "Str_Account_NotLinkable";

    private string? CheckBorrower(string borrowerId, bool mustBeLendable)
    {
        var borrower = string.IsNullOrEmpty(borrowerId) ? null : _findBorrower(borrowerId);
        if (borrower == null) return "Str_Loan_BorrowerRequired";
        if (mustBeLendable && borrower.Status == BorrowerStatus.Blocked) return "Str_Loan_BorrowerBlocked";
        return null;
    }

    private static string? CheckInstallments(int installments)
        => installments is < 1 or > MaxInstallments ? "Str_Loan_InstallmentsInvalid" : null;

    /// <summary>With instalments the loan ends when the last one is due: the start plus that many months. Paid in full keeps the date given.</summary>
    private static DateOnly EffectiveEnd(DateOnly start, DateOnly end, int installments)
        => installments is > 1 and <= MaxInstallments ? start.AddMonths(installments) : end;

    private static string? CheckName(string? name)
    {
        string n = (name ?? "").Trim();
        return n.Length == 0 ? "Str_Loan_NameRequired" : n.Length > MaxNameLength ? "Str_Loan_NameTooLong" : null;
    }

    private static string? Validate(decimal amount, decimal interest, decimal paid, decimal deposited, DateOnly start, DateOnly end)
    {
        if (amount <= 0 || amount > MaxAmount) return "Str_Loan_AmountInvalid";
        if (interest < 0 || interest > MaxInterest) return "Str_Loan_InterestInvalid";
        if (end < start) return "Str_Loan_DatesInvalid";
        if (paid < 0) return "Str_Loan_PaidInvalid";
        decimal total = Math.Round(amount * (1 + interest / 100m), 2, MidpointRounding.AwayFromZero);
        if (paid + deposited > total) return "Str_Loan_PaidTooMuch";
        return null;
    }

    private static void Fill(Loan loan, string name, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end, int installments)
    {
        loan.Installments = installments < 1 ? 1 : installments;
        loan.Name = (name ?? "").Trim();
        loan.BorrowerId = borrowerId;
        loan.Priority = priority;
        loan.Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        loan.InterestPercent = Math.Round(interest, 2, MidpointRounding.AwayFromZero);
        loan.Paid = Math.Round(paid, 2, MidpointRounding.AwayFromZero);
        loan.Start = start;
        loan.End = end;
        // the day it was completed is kept; if payments are corrected down so it is no longer complete, it is forgotten
        if (loan.Outstanding > 0) loan.PaidOn = null;
        else loan.PaidOn ??= DateOnly.FromDateTime(DateTime.Today);
    }

    private string NextId()
    {
        int max = _items
            .Select(l => l.Id.StartsWith("LN-", StringComparison.Ordinal) && int.TryParse(l.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"LN-{max + 1:D4}";
    }

    /// <summary>A copy to hand out: the stored loan plus what its deposits say.</summary>
    private Loan View(Loan l)
    {
        var copy = Copy(l);
        (copy.Deposited, copy.LastDeposit) = _depositsOf(l.Id);
        return copy;
    }

    private static Loan Copy(Loan l) => new()
    {
        Id = l.Id, AccountId = l.AccountId, Name = l.Name, BorrowerId = l.BorrowerId, Priority = l.Priority, Amount = l.Amount, InterestPercent = l.InterestPercent,
        Paid = l.Paid, Installments = l.Installments, Start = l.Start, End = l.End, PaidOn = l.PaidOn, Created = l.Created, Updated = l.Updated,
    };

    // ============================================================ disk

    private void Load()
    {
        lock (_gate)
        {
            LoadError = null;
            Recovery = null;
            _items = [];
            if (!File.Exists(_path)) return;
            try
            {
                _items = Parse(File.ReadAllText(_path));
            }
            catch (JsonException)
            {
                Recover();   // damaged: put back the newest good backup of this file, or start a new one
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                LoadError = "Str_Loan_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Loan> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Loan>>(text, Json);
        if (list == null || list.Any(x => string.IsNullOrWhiteSpace(x.Id)) || list.Select(x => x.Id).Distinct().Count() != list.Count)
            throw new JsonException("ids");
        return list;
    }

    private void Recover()
    {
        var done = _backups.RecoverDataFile(FileName, text =>
        {
            try { Parse(text); return true; }
            catch (JsonException) { return false; }
        });
        if (done == null) { LoadError = "Str_Loan_Unreadable"; return; }   // the damaged file could not even be moved aside: leave it alone
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Loan_Unreadable";
        }
    }

    private string? Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_items, Json));
            File.Move(temp, _path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Str_Loan_SaveFailed";
        }
    }
}
