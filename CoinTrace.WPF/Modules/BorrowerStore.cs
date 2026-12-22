using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The borrowers: create, read, update, delete. They live in %AppData%\CoinTrace\borrowers.json (one JSON list), which is also one of
/// the files the backup watches, so every change here is backed up by itself.
/// If that file is damaged (or written by another version), it is kept aside as "borrowers.json.bad-...", the newest backup that has a good
/// copy of it is put back, and when there is none a new empty list is started (see <see cref="Recovery"/>). Nothing is ever deleted.
/// If the file cannot even be moved aside, or is only locked, nothing is changed on disk: the list stays empty, <see cref="LoadError"/> says why,
/// and every change is refused, so a file you may still need is never overwritten.
/// The methods that change something return null when it worked, or the key of the text that says what is wrong.
/// </summary>
public sealed class BorrowerStore
{
    public const string FileName = "borrowers.json";
    public const int MaxNameLength = 100;
    public const int MaxNotesLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<BorrowerStore> _instance = new(() => new BorrowerStore());

    public static BorrowerStore Instance => _instance.Value;

    private readonly Func<string, int> _loanCount;
    private readonly string _path;
    private readonly BackupService _backups;
    private readonly object _gate = new();
    private List<Borrower> _items = [];

    /// <summary>Set when borrowers.json exists but could not be read. No change is accepted while it is set.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Set when borrowers.json was damaged and the store put something in its place (see <see cref="BackupService.RecoverDataFile"/>); the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A borrower was added, changed or removed, or the list was loaded again (for example after a restore). May come from another thread.</summary>
    public event EventHandler? Changed;

    public BorrowerStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), BackupService.Instance,
        id => LoanStore.Instance.StatsFor(id).Loans)
    {
        BackupService.Instance.Restored += (_, _) => Reload();   // a restored backup replaces borrowers.json
    }

    public BorrowerStore(string dataFolder, BackupService? backups = null, Func<string, int>? loanCount = null)
    {
        _loanCount = loanCount ?? (_ => 0);
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        Load();
    }

    // ============================================================ read

    /// <summary>All the borrowers, in the order they were created.</summary>
    public IReadOnlyList<Borrower> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Borrower? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(b => b.Id == id) is { } b ? Copy(b) : null;
    }

    /// <summary>What the loans say about a borrower: how many, what is owed, the score and whether they need attention.</summary>
    public BorrowerStats StatsFor(string id) => LoanStore.Instance.StatsFor(id);

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ create

    public string? Add(string name, BorrowerStatus status, string notes, out Borrower? created)
    {
        created = null;
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(name, notes);
            if (problem != null) return problem;

            var now = DateTime.Now;
            var borrower = new Borrower { Id = NextId(), Name = name.Trim(), Status = status, Notes = notes.Trim(), Created = now, Updated = now };
            _items.Add(borrower);
            problem = Save();
            if (problem != null) { _items.Remove(borrower); return problem; }
            created = Copy(borrower);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ update

    /// <summary>Changes the name, the status and the notes. The identifier never changes.</summary>
    public string? Update(string id, string name, BorrowerStatus status, string notes)
    {
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(name, notes);
            if (problem != null) return problem;
            var item = _items.FirstOrDefault(b => b.Id == id);
            if (item == null) return "Str_Borrower_NotFound";

            var before = Copy(item);
            item.Name = name.Trim();
            item.Status = status;
            item.Notes = notes.Trim();
            item.Updated = DateTime.Now;
            problem = Save();
            if (problem != null)
            {
                item.Name = before.Name; item.Status = before.Status; item.Notes = before.Notes; item.Updated = before.Updated;
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ delete

    /// <summary>Removes a borrower. One that has loans is refused: set it to Inactive instead, so its history stays.</summary>
    public string? Delete(string id)
    {
        lock (_gate)
        {
            string? problem = CanChange();
            if (problem != null) return problem;
            var item = _items.FirstOrDefault(b => b.Id == id);
            if (item == null) return "Str_Borrower_NotFound";
            if (_loanCount(id) > 0) return "Str_Borrower_HasLoans";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ rules

    private string? CanChange() => LoadError != null ? "Str_Borrower_Unreadable" : null;

    private static string? Validate(string name, string notes)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Str_Borrower_NameRequired";
        if (name.Trim().Length > MaxNameLength) return "Str_Borrower_NameTooLong";
        if (notes.Trim().Length > MaxNotesLength) return "Str_Borrower_NotesTooLong";
        return null;
    }

    /// <summary>"BR-0001", "BR-0002", ...: one more than the highest number used. A removed borrower's number is not reused while a higher one exists.</summary>
    private string NextId()
    {
        int max = _items
            .Select(b => b.Id.StartsWith("BR-", StringComparison.Ordinal) && int.TryParse(b.Id.AsSpan(3), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"BR-{max + 1:D4}";
    }

    private static Borrower Copy(Borrower b) => new() { Id = b.Id, Name = b.Name, Status = b.Status, Notes = b.Notes, Created = b.Created, Updated = b.Updated };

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
                LoadError = "Str_Borrower_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Borrower> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Borrower>>(text, Json);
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
        if (done == null) { LoadError = "Str_Borrower_Unreadable"; return; }   // the damaged file could not even be moved aside: leave it alone
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Borrower_Unreadable";
        }
    }

    /// <summary>Writes the whole list aside and moves it into place, so a failed write never leaves half a file.</summary>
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
            return "Str_Borrower_SaveFailed";
        }
    }
}
