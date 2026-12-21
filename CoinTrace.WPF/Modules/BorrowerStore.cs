using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The borrowers: create, read, update, delete. They live in %AppData%\CoinTrace\borrowers.json (one JSON list), which is also one of
/// the files the backup watches, so every change here is backed up by itself.
/// If that file cannot be read (damaged, or written by another version), nothing is changed on disk: the list stays empty,
/// <see cref="LoadError"/> says why, and every change is refused, so a file you may still need is never overwritten.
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

    public static BorrowerStore Instance { get; } = new();

    private readonly string _path;
    private readonly object _gate = new();
    private List<Borrower> _items = [];

    /// <summary>Set when borrowers.json exists but could not be read. No change is accepted while it is set.</summary>
    public string? LoadError { get; private set; }

    /// <summary>A borrower was added, changed or removed, or the list was loaded again (for example after a restore). May come from another thread.</summary>
    public event EventHandler? Changed;

    public BorrowerStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"))
    {
        BackupService.Instance.Restored += (_, _) => Reload();   // a restored backup replaces borrowers.json
    }

    public BorrowerStore(string dataFolder)
    {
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

    /// <summary>
    /// Loans, balance and records of a borrower. There are no loans in the app yet, so this is zero for everyone;
    /// it is the one place to connect them when the Lent page exists.
    /// </summary>
    public BorrowerStats StatsFor(string id) => default;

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
            if (StatsFor(id).Loans > 0) return "Str_Borrower_HasLoans";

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
            _items = [];
            if (!File.Exists(_path)) return;
            try
            {
                var list = JsonSerializer.Deserialize<List<Borrower>>(File.ReadAllText(_path), Json);
                if (list == null || list.Any(b => string.IsNullOrWhiteSpace(b.Id)) || list.Select(b => b.Id).Distinct().Count() != list.Count)
                    throw new JsonException("ids");
                _items = list;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                LoadError = "Str_Borrower_Unreadable";
            }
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
