using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The expenses: create, read, update, delete, and mark as paid (or unpaid). They live in %AppData%\CoinTrace\expenses.json, a file the backup watches.
/// Same safety as the other stores: a damaged file is kept aside and replaced by the newest good backup (or a new list), a file that is only locked is never
/// touched (<see cref="LoadError"/>, every change refused). The methods that change something return null when it worked, or the key of the text that says what is wrong.
/// Marking a repeating expense as paid creates the next one (once), so the month ahead is always there.
/// </summary>
public sealed class ExpenseStore
{
    public const string FileName = "expenses.json";
    public const int MaxCategoryLength = 50;
    public const int MaxNotesLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<ExpenseStore> _instance = new(() => new ExpenseStore());

    public static ExpenseStore Instance => _instance.Value;

    private readonly string _path;
    private readonly BackupService _backups;
    private readonly Func<string, bool> _canLink;
    private readonly object _gate = new();
    private List<Expense> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place; the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>An expense was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public ExpenseStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), BackupService.Instance, id => AccountStore.Instance.CanLink(id, Preferences.Currency))
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    public ExpenseStore(string dataFolder, BackupService? backups = null, Func<string, bool>? canLink = null)
    {
        _canLink = canLink ?? (_ => true);
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Expense> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Expense? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(e => e.Id == id) is { } e ? Copy(e) : null;
    }

    /// <summary>A category was renamed in Settings: every expense of the old name takes the new one.</summary>
    public string? RenameCategory(string from, string to)
    {
        lock (_gate)
        {
            if (CanChange() is { } no) return no;
            var mine = _items.Where(e => string.Equals(e.Category, from, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (mine.Count == 0) return null;
            var old = mine.Select(e => e.Category).ToList();
            foreach (var e in mine) e.Category = to;
            if (Save() is { } problem)
            {
                for (int i = 0; i < mine.Count; i++) mine[i].Category = old[i];
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ create

    public string? Add(string category, decimal amount, DateOnly due, ExpenseRepeat repeat, ExpenseStatus status, string notes, out Expense? created, string accountId = "")
    {
        created = null;
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(category, amount, due, notes) ?? CheckAccount(accountId, "");
            if (problem != null) return problem;

            var now = DateTime.Now;
            var item = new Expense { Id = NextId(), Created = now, Updated = now, AnchorDay = due.Day, AccountId = accountId };
            Fill(item, category, amount, due, repeat, notes);
            var added = new List<Expense> { item };
            if (status == ExpenseStatus.Paid) added.AddRange(MarkPaidCore(item, itemInList: false));
            _items.Add(item);
            _items.AddRange(added.Skip(1));
            problem = Save();
            if (problem != null) { foreach (var a in added) _items.Remove(a); return problem; }
            created = Copy(item);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update

    public string? Update(string id, string category, decimal amount, DateOnly due, ExpenseRepeat repeat, ExpenseStatus status, string notes, string? accountId = null)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(e => e.Id == id);
            if (item == null) return CanChange() ?? "Str_Expense_NotFound";
            string? problem = CanChange() ?? Validate(category, amount, due, notes) ?? CheckAccount(accountId, item.AccountId);
            if (problem != null) return problem;

            var before = Copy(item);
            int countBefore = _items.Count;
            Fill(item, category, amount, due, repeat, notes);
            item.AccountId = accountId ?? item.AccountId;   // before the status, so the next one of a series gets it too
            if (due != before.DueDate && repeat != ExpenseRepeat.None) item.AnchorDay = due.Day;   // moved to another day: the series follows it
            _items.AddRange(ApplyStatus(item, status));
            problem = Save();
            if (problem != null)
            {
                _items.RemoveRange(countBefore, _items.Count - countBefore);
                _items[_items.IndexOf(item)] = before;
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>The quick action: marks it paid today (and creates the next one if it repeats), or back to pending. <paramref name="next"/> is the new one, if any.</summary>
    public string? SetPaid(string id, bool paid, out Expense? next)
    {
        next = null;
        lock (_gate)
        {
            var item = _items.FirstOrDefault(e => e.Id == id);
            if (item == null) return CanChange() ?? "Str_Expense_NotFound";
            string? problem = CanChange();
            if (problem != null) return problem;

            var before = Copy(item);
            int countBefore = _items.Count;
            var created = ApplyStatus(item, paid ? ExpenseStatus.Paid : ExpenseStatus.Pending);
            _items.AddRange(created);
            problem = Save();
            if (problem != null)
            {
                _items.RemoveRange(countBefore, _items.Count - countBefore);
                _items[_items.IndexOf(item)] = before;
                return problem;
            }
            next = created.Count > 0 ? Copy(created[0]) : null;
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
            var item = _items.FirstOrDefault(e => e.Id == id);
            if (item == null) return "Str_Expense_NotFound";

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

    private string? CanChange() => LoadError != null ? "Str_Expense_Unreadable" : null;

    private static string? Validate(string category, decimal amount, DateOnly due, string notes)
    {
        string c = (category ?? "").Trim();
        if (c.Length == 0) return "Str_Expense_CategoryRequired";
        if (c.Length > MaxCategoryLength) return "Str_Expense_CategoryTooLong";
        if (amount <= 0 || amount > LoanStore.MaxAmount) return "Str_Expense_AmountInvalid";
        if (due.Year is < 2000 or > 2100) return "Str_Expense_DateInvalid";
        if ((notes ?? "").Trim().Length > MaxNotesLength) return "Str_Expense_NotesTooLong";
        return null;
    }

    private static void Fill(Expense e, string category, decimal amount, DateOnly due, ExpenseRepeat repeat, string notes)
    {
        e.Category = category.Trim();
        e.Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        e.DueDate = due;
        e.Repeat = repeat;
        e.Notes = (notes ?? "").Trim();
    }

    /// <summary>Sets the status; returns the new expenses it made (the next one of a repeating expense that was just paid), to be added to the list.</summary>
    private List<Expense> ApplyStatus(Expense item, ExpenseStatus status)
    {
        item.Updated = DateTime.Now;
        if (status == ExpenseStatus.Paid) return item.Status == ExpenseStatus.Paid ? [] : MarkPaidCore(item);
        item.Status = ExpenseStatus.Pending;
        item.PaidOn = null;
        return [];
    }

    private List<Expense> MarkPaidCore(Expense item, bool itemInList = true)
    {
        item.Status = ExpenseStatus.Paid;
        item.PaidOn = DateOnly.FromDateTime(DateTime.Today);
        if (item.Repeat == ExpenseRepeat.None || item.Renewed || item.NextDue is not { } due) return [];
        item.Renewed = true;
        var now = DateTime.Now;
        var next = new Expense
        {
            Id = NextId(extra: itemInList ? 0 : 1), AccountId = item.AccountId, Category = item.Category, Amount = item.Amount, DueDate = due, Repeat = item.Repeat,
            Status = ExpenseStatus.Pending, Notes = item.Notes, AnchorDay = item.AnchorDay > 0 ? item.AnchorDay : item.DueDate.Day, Created = now, Updated = now,
        };
        return [next];
    }

    /// <summary>The next free number. When the expense that makes this one is not in the list yet (it is being added), <paramref name="extra"/> skips the number it will take.</summary>
    private string NextId(int extra = 0)
    {
        int max = _items
            .Select(e => e.Id.StartsWith("EX-", StringComparison.Ordinal) && int.TryParse(e.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"EX-{max + 1 + extra:D4}";
    }

    private static Expense Copy(Expense e) => new()
    {
        Id = e.Id, AccountId = e.AccountId, Category = e.Category, Amount = e.Amount, DueDate = e.DueDate, Repeat = e.Repeat, Status = e.Status, PaidOn = e.PaidOn,
        Notes = e.Notes, AnchorDay = e.AnchorDay, Renewed = e.Renewed, Created = e.Created, Updated = e.Updated,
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
                LoadError = "Str_Expense_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Expense> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Expense>>(text, Json);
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
        if (done == null) { LoadError = "Str_Expense_Unreadable"; return; }
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Expense_Unreadable";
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
            return "Str_Expense_SaveFailed";
        }
    }
}
