using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoinTrace.WPF.Modules;

/// <summary>One value of the price list: a price, a labor price, how much a work takes of an item, or the waste.</summary>
public sealed record PriceSetting(string Key, decimal Value);

/// <summary>The construction projects (construction.json) and the price list they share (constructionprices.json).</summary>
public sealed class ConstructionStore
{
    public const string FileName = "construction.json";
    public const string PricesFileName = "constructionprices.json";
    public const int MaxNameLength = 80;
    public const int MaxProjects = 100;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    // made on first use only (see SafetyTests)
    private static readonly Lazy<ConstructionStore> _instance = new(() => new ConstructionStore(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"), BackupService.Instance, watchRestore: true));

    public static ConstructionStore Instance => _instance.Value;

    private readonly string _folder;
    private readonly BackupService _backups;
    private List<Project> _projects = [];
    private Dictionary<string, decimal> _settings = [];

    /// <summary>Set when a file cannot be read: every change is then refused, so nothing is overwritten.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Set when a file was damaged and the store put something in its place; the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    public event EventHandler? Reloaded;

    public ConstructionStore(string dataFolder, BackupService? backups = null, bool watchRestore = false)
    {
        _folder = dataFolder;
        _backups = backups ?? new BackupService(dataFolder);
        if (watchRestore) _backups.Restored += (_, _) => { Load(); Reloaded?.Invoke(this, EventArgs.Empty); };
        Load();
    }

    public IReadOnlyList<Project> Projects => _projects;

    public decimal? Setting(string key) => _settings.TryGetValue(key, out var v) ? v : null;

    private void Load()
    {
        LoadError = null;
        Recovery = null;
        _projects = Read<Project>(FileName)
            .Where(p => p?.Elements != null && !string.IsNullOrWhiteSpace(p.Id))
            .Select(p => p with
            {
                Name = p.Name ?? "",
                Elements = p.Elements.Select(Construction.Sanitize).OfType<Element>().Take(Construction.MaxElements).ToList(),
            })
            .ToList();
        _settings = Read<PriceSetting>(PricesFileName)
            .Where(s => s?.Key != null && s.Value >= 0 && s.Value <= LoanStore.MaxAmount)
            .GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Last().Value);
    }

    private List<T> Read<T>(string file)
    {
        string path = Path.Combine(_folder, file);
        if (!File.Exists(path)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), Json) ?? [];
        }
        catch (JsonException)
        {
            var recovery = _backups.RecoverDataFile(file, text =>
            {
                try { return JsonSerializer.Deserialize<List<T>>(text, Json) != null; }
                catch (JsonException) { return false; }
            });
            if (recovery == null) LoadError = "Str_Build_CannotRead";
            else
            {
                Recovery = recovery;
                if (recovery.BackupName != null) return Read<T>(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LoadError = "Str_Build_CannotRead"; }
        return [];
    }

    /// <summary>Adds the project, or replaces the one with its id. Returns null or the key of the problem.</summary>
    public string? Save(Project project)
    {
        if (LoadError != null) return LoadError;
        string name = project.Name.Trim();
        if (name.Length == 0) return "Str_Build_NameRequired";
        project = project with { Name = name.Length > MaxNameLength ? name[..MaxNameLength] : name };
        var next = _projects.ToList();
        int at = next.FindIndex(p => p.Id == project.Id);
        if (at >= 0) next[at] = project;
        else if (next.Count >= MaxProjects) return "Str_Build_TooMany";
        else next.Add(project);
        return Commit(next);
    }

    public string? Delete(string id) => LoadError ?? Commit(_projects.Where(p => p.Id != id).ToList());

    public string? Set(string key, decimal? value)
    {
        if (LoadError != null) return LoadError;
        if (value is < 0 or > LoanStore.MaxAmount) return "Str_Build_BadNumber";
        var next = new Dictionary<string, decimal>(_settings);
        if (value is { } v) next[key] = v;
        else next.Remove(key);
        if (!Write(PricesFileName, next.Select(s => new PriceSetting(s.Key, s.Value)).ToList())) return "Str_Build_CannotSave";
        _settings = next;
        return null;
    }

    private string? Commit(List<Project> next)
    {
        if (!Write(FileName, next)) return "Str_Build_CannotSave";
        _projects = next;
        return null;
    }

    private bool Write<T>(string file, List<T> items)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            string path = Path.Combine(_folder, file), temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(items, Json));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
