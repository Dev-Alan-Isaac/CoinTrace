using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The savings goals: create, read, update, delete. They live in %AppData%\CoinTrace\goals.json, a file the backup watches.
/// Same safety as the other stores. A goal needs an account of its currency that no other goal uses.
/// The methods that change something return null when it worked, or the key of the text that says what is wrong.
/// </summary>
public sealed class GoalStore
{
    public const string FileName = "goals.json";
    public const int MaxNameLength = 100;
    public const int MaxNotesLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<GoalStore> _instance = new(() => new GoalStore());

    public static GoalStore Instance => _instance.Value;

    private readonly string _path;
    private readonly BackupService _backups;
    private readonly Func<string, string, bool> _canLink;
    private readonly Func<string, decimal?> _balanceOf;
    private readonly object _gate = new();
    private List<Goal> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place; the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A goal was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public GoalStore() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"),
        (id, currency) => AccountStore.Instance.CanLink(id, currency),
        id => AccountLedger.CurrentBalances() is { } b && b.TryGetValue(id, out var v) ? v : null,
        BackupService.Instance)
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    public GoalStore(string dataFolder, Func<string, string, bool> canLink, Func<string, decimal?> balanceOf, BackupService? backups = null)
    {
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        _canLink = canLink;
        _balanceOf = balanceOf;
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Goal> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Goal? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(g => g.Id == id) is { } g ? Copy(g) : null;
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ create, update, delete

    /// <summary>Adds a goal (<paramref name="id"/> is null) or changes one.</summary>
    public string? Save(string? id, string name, decimal target, string currency, string accountId, LoanPriority priority, DateOnly? targetDate, string notes,
        string? icon = null)   // null keeps the one it has
    {
        // read before the lock: the balance comes from other stores
        decimal? balance = string.IsNullOrEmpty(accountId) ? null : _balanceOf(accountId);
        lock (_gate)
        {
            var item = id == null ? null : _items.FirstOrDefault(g => g.Id == id);
            if (id != null && item == null) return CanChange() ?? "Str_Goal_NotFound";

            string n = (name ?? "").Trim(), note = (notes ?? "").Trim();
            bool newAccount = item == null || item.AccountId != accountId;
            string? problem = CanChange();
            if (problem == null && n.Length == 0) problem = "Str_Goal_NameRequired";
            if (problem == null && n.Length > MaxNameLength) problem = "Str_Goal_NameTooLong";
            if (problem == null && (target <= 0 || target > LoanStore.MaxAmount)) problem = "Str_Goal_TargetInvalid";
            if (problem == null && string.IsNullOrEmpty(accountId)) problem = "Str_Goal_AccountRequired";
            // an unchanged account is accepted even if it is gone, so the rest of the goal can still be edited
            if (problem == null && (newAccount || item!.Currency != currency) && !_canLink(accountId, currency)) problem = "Str_Goal_AccountRequired";
            if (problem == null && _items.Any(g => g != item && g.AccountId == accountId)) problem = "Str_Goal_AccountTaken";
            // a date that was already there may stay after it passes
            if (problem == null && targetDate is { } d && d != item?.TargetDate && (d < DateOnly.FromDateTime(DateTime.Today) || d.Year > 2100)) problem = "Str_Goal_DateInvalid";
            if (problem == null && note.Length > MaxNotesLength) problem = "Str_Goal_NotesTooLong";
            if (problem == null && newAccount && balance == null) problem = "Str_Goal_NoBalance";
            if (problem != null) return problem;

            var now = DateTime.Now;
            var next = item == null ? new Goal { Id = NextId(), Created = now } : Copy(item);
            next.Name = n;
            next.Target = Math.Round(target, 2, MidpointRounding.AwayFromZero);
            next.Currency = currency;
            next.Priority = priority;
            next.TargetDate = targetDate;
            next.Notes = note;
            next.Icon = icon ?? next.Icon;
            next.Updated = now;
            if (newAccount)
            {
                next.AccountId = accountId;
                next.Start = DateOnly.FromDateTime(now);
                next.StartBalance = balance!.Value;
            }
            int index = item == null ? _items.Count : _items.IndexOf(item);
            if (item == null) _items.Add(next); else _items[index] = next;
            problem = Save();
            if (problem != null)
            {
                if (item == null) _items.RemoveAt(index); else _items[index] = item;
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public string? Delete(string id)
    {
        lock (_gate)
        {
            string? problem = CanChange();
            if (problem != null) return problem;
            var item = _items.FirstOrDefault(g => g.Id == id);
            if (item == null) return "Str_Goal_NotFound";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    private string? CanChange() => LoadError != null ? "Str_Goal_Unreadable" : null;

    private string NextId()
    {
        int max = _items
            .Select(g => g.Id.StartsWith("GL-", StringComparison.Ordinal) && int.TryParse(g.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"GL-{max + 1:D4}";
    }

    private static Goal Copy(Goal g) => new()
    {
        Id = g.Id, Name = g.Name, Target = g.Target, Currency = g.Currency, AccountId = g.AccountId, Priority = g.Priority,
        TargetDate = g.TargetDate, Notes = g.Notes, Icon = g.Icon, Start = g.Start, StartBalance = g.StartBalance, Created = g.Created, Updated = g.Updated,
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
                LoadError = "Str_Goal_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Goal> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Goal>>(text, Json);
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
        if (done == null) { LoadError = "Str_Goal_Unreadable"; return; }
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Goal_Unreadable";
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
            return "Str_Goal_SaveFailed";
        }
    }
}
