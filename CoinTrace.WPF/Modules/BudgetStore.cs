using System.IO;
using System.Text.Json;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The budgets: create, read, update, delete. They live in %AppData%\CoinTrace\budgets.json, a file the backup watches.
/// There is one budget per category and period (every month, or one month): a second one for the same category and period is refused.
/// Same safety as the other stores: a damaged file is kept aside and replaced by the newest good backup (or a new list), a file that is only
/// locked is never touched (<see cref="LoadError"/>, every change refused). The methods that change something return null when it worked,
/// or the key of the text that says what is wrong.
/// </summary>
public sealed class BudgetStore
{
    public const string FileName = "budgets.json";
    public const int MaxNotesLength = 500;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<BudgetStore> _instance = new(() => new BudgetStore());

    public static BudgetStore Instance => _instance.Value;

    private readonly string _path;
    private readonly BackupService _backups;
    private readonly object _gate = new();
    private List<Budget> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place; the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A budget was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public BudgetStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), BackupService.Instance)
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    public BudgetStore(string dataFolder, BackupService? backups = null)
    {
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Budget> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Budget? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(b => b.Id == id) is { } b ? Copy(b) : null;
    }

    /// <summary>The budget that counts for a category in a month: the one for that month if there is one, else the one for every month.</summary>
    public static Budget? Effective(IEnumerable<Budget> budgets, string category, DateOnly month)
    {
        var mine = budgets.Where(b => string.Equals(b.Category, category, StringComparison.CurrentCultureIgnoreCase) && b.AppliesTo(month)).ToList();
        return mine.FirstOrDefault(b => b.Month != null) ?? mine.FirstOrDefault();
    }

    /// <summary>A category was renamed in Settings: every budget of the old name takes the new one.</summary>
    public string? RenameCategory(string from, string to)
    {
        lock (_gate)
        {
            if (CanChange() is { } no) return no;
            var mine = _items.Where(b => string.Equals(b.Category, from, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (mine.Count == 0) return null;
            var old = mine.Select(b => b.Category).ToList();
            foreach (var b in mine) b.Category = to;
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

    public string? Add(string category, decimal amount, DateOnly? month, string notes, out Budget? created)
    {
        created = null;
        month = FirstOfMonth(month);
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(category, amount, notes) ?? CheckDuplicate(category, month, ignoreId: null);
            if (problem != null) return problem;

            var now = DateTime.Now;
            var item = new Budget { Id = NextId(), Created = now, Updated = now };
            Fill(item, category, amount, month, notes);
            _items.Add(item);
            problem = Save();
            if (problem != null) { _items.Remove(item); return problem; }
            created = Copy(item);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update

    public string? Update(string id, string category, decimal amount, DateOnly? month, string notes)
    {
        month = FirstOfMonth(month);
        lock (_gate)
        {
            var item = _items.FirstOrDefault(b => b.Id == id);
            if (item == null) return CanChange() ?? "Str_Budget_NotFound";
            string? problem = CanChange() ?? Validate(category, amount, notes) ?? CheckDuplicate(category, month, ignoreId: id);
            if (problem != null) return problem;

            var before = Copy(item);
            Fill(item, category, amount, month, notes);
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
            var item = _items.FirstOrDefault(b => b.Id == id);
            if (item == null) return "Str_Budget_NotFound";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ rules

    private string? CanChange() => LoadError != null ? "Str_Budget_Unreadable" : null;

    private static DateOnly? FirstOfMonth(DateOnly? d) => d is { } x ? new DateOnly(x.Year, x.Month, 1) : null;

    private static string? Validate(string category, decimal amount, string notes)
    {
        string c = (category ?? "").Trim();
        if (c.Length == 0) return "Str_Budget_CategoryRequired";
        if (c.Length > ExpenseStore.MaxCategoryLength) return "Str_Budget_CategoryTooLong";
        if (amount <= 0 || amount > LoanStore.MaxAmount) return "Str_Budget_AmountInvalid";
        if ((notes ?? "").Trim().Length > MaxNotesLength) return "Str_Budget_NotesTooLong";
        return null;
    }

    private string? CheckDuplicate(string category, DateOnly? month, string? ignoreId)
        => _items.Any(b => b.Id != ignoreId && b.Month == month && string.Equals(b.Category, category.Trim(), StringComparison.CurrentCultureIgnoreCase))
            ? "Str_Budget_Duplicate" : null;

    private static void Fill(Budget b, string category, decimal amount, DateOnly? month, string notes)
    {
        b.Category = category.Trim();
        b.Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        b.Month = month;
        b.Notes = (notes ?? "").Trim();
    }

    private string NextId()
    {
        int max = _items
            .Select(b => b.Id.StartsWith("BG-", StringComparison.Ordinal) && int.TryParse(b.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"BG-{max + 1:D4}";
    }

    private static Budget Copy(Budget b) => new()
    {
        Id = b.Id, Category = b.Category, Amount = b.Amount, Month = b.Month, Notes = b.Notes, Created = b.Created, Updated = b.Updated,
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
                LoadError = "Str_Budget_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Budget> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Budget>>(text, Json);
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
        if (done == null) { LoadError = "Str_Budget_Unreadable"; return; }
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Budget_Unreadable";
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
            return "Str_Budget_SaveFailed";
        }
    }
}
