using System.IO;
using System.Text.Json;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The deposits (payments received on loans): create, read, update, delete. They live in %AppData%\CoinTrace\deposits.json, a file the backup watches.
/// Same rules as <see cref="LoanStore"/>: an unreadable file is never overwritten, and the methods that change something return null when it worked,
/// or the key of the text that says what is wrong.
/// A deposit belongs to one loan (that never changes) and cannot be more than what the loan still owes, nor dated before the loan started or in the future.
/// </summary>
public sealed class DepositStore
{
    public const string FileName = "deposits.json";
    public const int MaxNoteLength = 500;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<DepositStore> _instance = new(() => new DepositStore());

    public static DepositStore Instance => _instance.Value;

    private readonly string _path;
    private readonly Func<string, Loan?> _findLoan;
    private readonly BackupService _backups;
    private readonly Func<string, bool> _canLink;
    private readonly object _gate = new();
    private List<Deposit> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place (see <see cref="BackupService.RecoverDataFile"/>); the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A deposit was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public DepositStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), id => LoanStore.Instance.Get(id), BackupService.Instance, id => AccountStore.Instance.CanLink(id, Preferences.Currency))
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    public DepositStore(string dataFolder, Func<string, Loan?> findLoan, BackupService? backups = null, Func<string, bool>? canLink = null)
    {
        _canLink = canLink ?? (_ => true);
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        _findLoan = findLoan;
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Deposit> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Deposit? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(d => d.Id == id) is { } d ? Copy(d) : null;
    }

    /// <summary>What has been deposited on a loan, and the date of the latest deposit.</summary>
    public (decimal Sum, DateOnly? Last) SumFor(string loanId)
    {
        lock (_gate)
        {
            var mine = _items.Where(d => d.LoanId == loanId).ToList();
            return (mine.Sum(d => d.Amount), mine.Count == 0 ? null : mine.Max(d => d.Date));
        }
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ create

    public string? Add(string loanId, DateOnly date, decimal amount, string note, out Deposit? created, string accountId = "")
    {
        created = null;
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(loanId, date, amount, note, ignore: null) ?? CheckAccount(accountId, "");
            if (problem != null) return problem;

            var now = DateTime.Now;
            var deposit = new Deposit { Id = NextId(), LoanId = loanId, AccountId = accountId, Created = now, Updated = now };
            Fill(deposit, date, amount, note);
            _items.Add(deposit);
            problem = Save();
            if (problem != null) { _items.Remove(deposit); return problem; }
            created = Copy(deposit);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update (the loan stays the same)

    public string? Update(string id, DateOnly date, decimal amount, string note, string? accountId = null)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(d => d.Id == id);
            if (item == null) return CanChange() ?? "Str_Deposit_NotFound";
            string? problem = CanChange() ?? Validate(item.LoanId, date, amount, note, ignore: item) ?? CheckAccount(accountId, item.AccountId);
            if (problem != null) return problem;

            var before = Copy(item);
            Fill(item, date, amount, note);
            item.AccountId = accountId ?? item.AccountId;
            item.Updated = DateTime.Now;
            problem = Save();
            if (problem != null) { _items[_items.IndexOf(item)] = before; return problem; }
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
            var item = _items.FirstOrDefault(d => d.Id == id);
            if (item == null) return "Str_Deposit_NotFound";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ rules

    private string? CheckAccount(string? accountId, string current)
        => string.IsNullOrEmpty(accountId) || accountId == current || _canLink(accountId) ? null : "Str_Account_NotLinkable";

    private string? CanChange() => LoadError != null ? "Str_Deposit_Unreadable" : null;

    /// <param name="ignore">The deposit being edited: its own amount does not count against what the loan owes.</param>
    private string? Validate(string loanId, DateOnly date, decimal amount, string note, Deposit? ignore)
    {
        var loan = string.IsNullOrEmpty(loanId) ? null : _findLoan(loanId);
        if (loan == null) return "Str_Deposit_LoanRequired";
        if (amount <= 0 || amount > LoanStore.MaxAmount) return "Str_Deposit_AmountInvalid";
        if (date < loan.Start || date > DateOnly.FromDateTime(DateTime.Today)) return "Str_Deposit_DateInvalid";
        if ((note ?? "").Trim().Length > MaxNoteLength) return "Str_Deposit_NoteTooLong";
        // the loan's Outstanding already has this deposit taken out, so give it back when editing
        decimal available = loan.Outstanding + (ignore?.Amount ?? 0);
        if (Math.Round(amount, 2, MidpointRounding.AwayFromZero) > available) return "Str_Deposit_AmountTooMuch";
        return null;
    }

    private static void Fill(Deposit deposit, DateOnly date, decimal amount, string note)
    {
        deposit.Date = date;
        deposit.Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        deposit.Note = (note ?? "").Trim();
    }

    private string NextId()
    {
        int max = _items
            .Select(d => d.Id.StartsWith("DP-", StringComparison.Ordinal) && int.TryParse(d.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"DP-{max + 1:D4}";
    }

    private static Deposit Copy(Deposit d) => new()
    {
        Id = d.Id, LoanId = d.LoanId, AccountId = d.AccountId, Date = d.Date, Amount = d.Amount, Note = d.Note, Created = d.Created, Updated = d.Updated,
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
                LoadError = "Str_Deposit_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Deposit> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Deposit>>(text, Json);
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
        if (done == null) { LoadError = "Str_Deposit_Unreadable"; return; }   // the damaged file could not even be moved aside: leave it alone
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Deposit_Unreadable";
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
            return "Str_Deposit_SaveFailed";
        }
    }
}
