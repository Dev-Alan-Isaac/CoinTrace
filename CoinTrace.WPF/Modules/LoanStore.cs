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
    public const decimal MaxAmount = 1_000_000_000m;
    public const decimal MaxInterest = 1000m;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static LoanStore Instance { get; } = new();

    private readonly string _path;
    private readonly Func<string, Borrower?> _findBorrower;
    private readonly Func<string, (decimal Sum, DateOnly? Last)> _depositsOf;
    private readonly object _gate = new();
    private List<Loan> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>A loan was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public LoanStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), id => BorrowerStore.Instance.Get(id), id => DepositStore.Instance.SumFor(id))
    {
        BackupService.Instance.Restored += (_, _) => Reload();
        DepositStore.Instance.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);   // the paid amounts come from the deposits
        BorrowerStore.Instance.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);   // names and statuses shown with the loans
    }

    public LoanStore(string dataFolder, Func<string, Borrower?> findBorrower, Func<string, (decimal Sum, DateOnly? Last)>? depositsOf = null)
    {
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

    public string? Add(string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end, out Loan? created)
    {
        created = null;
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(amount, interest, paid, 0, start, end) ?? CheckBorrower(borrowerId, mustBeLendable: true);
            if (problem != null) return problem;

            var now = DateTime.Now;
            var loan = new Loan { Id = NextId(), BorrowerId = borrowerId, Created = now, Updated = now };
            Fill(loan, borrowerId, priority, amount, interest, paid, start, end);
            _items.Add(loan);
            problem = Save();
            if (problem != null) { _items.Remove(loan); return problem; }
            created = View(loan);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update

    public string? Update(string id, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(l => l.Id == id);
            if (item == null) return CanChange() ?? "Str_Loan_NotFound";
            string? problem = CanChange() ?? Validate(amount, interest, paid, _depositsOf(id).Sum, start, end);
            if (problem != null) return problem;
            // a loan that stays with its borrower may be edited even if the borrower was blocked since; moving it to someone else needs a lendable one
            problem = CheckBorrower(borrowerId, mustBeLendable: borrowerId != item.BorrowerId);
            if (problem != null) return problem;

            var before = Copy(item);
            Fill(item, borrowerId, priority, amount, interest, paid, start, end);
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

    private string? CheckBorrower(string borrowerId, bool mustBeLendable)
    {
        var borrower = string.IsNullOrEmpty(borrowerId) ? null : _findBorrower(borrowerId);
        if (borrower == null) return "Str_Loan_BorrowerRequired";
        if (mustBeLendable && borrower.Status == BorrowerStatus.Blocked) return "Str_Loan_BorrowerBlocked";
        return null;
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

    private static void Fill(Loan loan, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end)
    {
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
        Id = l.Id, BorrowerId = l.BorrowerId, Priority = l.Priority, Amount = l.Amount, InterestPercent = l.InterestPercent,
        Paid = l.Paid, Start = l.Start, End = l.End, PaidOn = l.PaidOn, Created = l.Created, Updated = l.Updated,
    };

    // ============================================================ disk

    private void Load()
    {
        lock (_gate)
        {
            LoadError = null;
            _items = [];
            if (!File.Exists(_path)) return;
            try
            {
                var list = JsonSerializer.Deserialize<List<Loan>>(File.ReadAllText(_path), Json);
                if (list == null || list.Any(l => string.IsNullOrWhiteSpace(l.Id)) || list.Select(l => l.Id).Distinct().Count() != list.Count)
                    throw new JsonException("ids");
                _items = list;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            {
                LoadError = "Str_Loan_Unreadable";
            }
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
