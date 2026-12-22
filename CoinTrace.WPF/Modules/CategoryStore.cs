using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>An expense category: its name (what expenses and budgets keep) and the name of its icon.</summary>
public sealed record Category(string Name, string Icon, string Color = "");

/// <summary>
/// The categories of the drop-down, in %AppData%\CoinTrace\categories.json (backed up with the data). Until the first change the usual ones
/// are offered and nothing is written. A name already used by an expense or a budget is always listed, even if it is not in the file.
/// Renaming a category renames it in the expenses and budgets; a category in use cannot be deleted.
/// Same safety as the other stores; the methods that change something return null when it worked, or the key of the text that says why not.
/// </summary>
public sealed class CategoryStore : IPickList
{
    public const string FileName = "categories.json";
    public const string PlainIcon = "TagOutline";

    /// <summary>The icons that can be picked (names of MaterialDesign's PackIconKind).</summary>
    public static readonly string[] Icons =
    [
        PlainIcon, "Wifi", "CreditCardOutline", "LightningBolt", "WaterOutline", "Fire", "PhoneOutline", "HomeOutline", "CartOutline", "SilverwareForkKnife",
        "CarOutline", "GasStationOutline", "Bus", "HeartPulse", "Pill", "Dumbbell", "ShieldCheckOutline", "TelevisionClassic", "Youtube", "MusicNote",
        "GamepadVariantOutline", "SchoolOutline", "BookOpenVariant", "TshirtCrewOutline", "PawOutline", "GiftOutline", "Airplane", "BankOutline",
        "CashMultiple", "Tools", "Broom", "BabyCarriage", "Church", "DotsHorizontal",
    ];

    private static readonly (string Key, string Icon, string Color)[] Defaults =
    [
        ("Str_Expense_Cat_Wifi", "Wifi", "#2563EB"),
        ("Str_Expense_Cat_CreditCard", "CreditCardOutline", "#7C3AED"),
        ("Str_Expense_Cat_Electricity", "LightningBolt", "#CA8A04"),
        ("Str_Expense_Cat_Water", "WaterOutline", "#0891B2"),
        ("Str_Expense_Cat_Phone", "PhoneOutline", "#4F46E5"),
        ("Str_Expense_Cat_Rent", "HomeOutline", "#A16207"),
        ("Str_Expense_Cat_Food", "SilverwareForkKnife", "#EA580C"),
        ("Str_Expense_Cat_Transport", "CarOutline", "#64748B"),
        ("Str_Expense_Cat_Health", "HeartPulse", "#DC2626"),
        ("Str_Expense_Cat_Insurance", "ShieldCheckOutline", "#059669"),
        ("Str_Expense_Cat_Subscriptions", "TelevisionClassic", "#DB2777"),
        ("Str_Expense_Cat_Education", "SchoolOutline", "#65A30D"),
        ("Str_Expense_Cat_Entertainment", "GamepadVariantOutline", "#DB2777"),
        ("Str_Expense_Cat_Other", "DotsHorizontal", "#64748B"),
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static CategoryStore? _instance;

    public static CategoryStore Instance => _instance ??= CreateDefault();

    private static CategoryStore CreateDefault()
    {
        var store = new CategoryStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"),
            () => ExpenseStore.Instance.LoadError != null || BudgetStore.Instance.LoadError != null ? null
                : ExpenseStore.Instance.All.Select(e => e.Category).Concat(BudgetStore.Instance.All.Select(b => b.Category)).ToList(),
            (from, to) => ExpenseStore.Instance.RenameCategory(from, to) ?? BudgetStore.Instance.RenameCategory(from, to),
            BackupService.Instance);
        BackupService.Instance.Restored += (_, _) => store.Reload();
        return store;
    }

    private readonly string _path;
    private readonly Func<IReadOnlyList<string>?> _used;
    private readonly Func<string, string, string?> _rename;
    private readonly BackupService _backups;
    private List<Category>? _items;   // null: no file yet, the usual ones

    public string? LoadError { get; private set; }

    public event EventHandler? Changed;

    /// <param name="used">The category of every expense and budget, or null when they cannot be read.</param>
    /// <param name="rename">Renames a category in the expenses and budgets.</param>
    public CategoryStore(string dataFolder, Func<IReadOnlyList<string>?> used, Func<string, string, string?> rename, BackupService? backups = null)
    {
        _path = Path.Combine(dataFolder, FileName);
        _used = used;
        _rename = rename;
        _backups = backups ?? new BackupService(dataFolder);
        Load();
    }

    public IReadOnlyList<string> IconChoices => Icons;

    public string InUseKey => "Str_Cat_InUse";

    // records keep the name; a category saved without a colour takes the usual one of its icon
    public List<PickItem> Items() => List().Select(c => new PickItem(c.Name, c.Name, c.Icon,
        PickColors.Or(c.Color.Length > 0 ? c.Color : Defaults.FirstOrDefault(d => d.Icon == c.Icon).Color, c.Name))).ToList();

    /// <summary>The categories in their order, then the names in use that are not among them.</summary>
    public List<Category> List()
    {
        var list = (_items ?? Defaults.Select(d => new Category(Loc.T(d.Key), d.Icon, d.Color))).DistinctBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (string name in _used() ?? [])
            if (name.Length > 0 && !list.Any(c => Same(c.Name, name))) list.Add(new Category(name, PlainIcon));
        return list;
    }

    /// <summary>How many expenses and budgets use a category.</summary>
    public int UseCount(string name) => _used()?.Count(n => Same(n, name)) ?? 0;

    /// <summary>Adds a category (<paramref name="oldName"/> null) or changes the one with that name.</summary>
    public string? Save(string? oldName, string name, string icon, string? color = null)
    {
        name = (name ?? "").Trim();
        if (LoadError != null || _used() == null) return "Str_Cat_Unreadable";
        if (name.Length == 0) return "Str_Cat_NameRequired";
        if (name.Length > ExpenseStore.MaxCategoryLength) return "Str_Cat_NameTooLong";

        var list = List();
        int at = oldName == null ? -1 : list.FindIndex(c => Same(c.Name, oldName));
        if (list.Where((c, i) => i != at).Any(c => Same(c.Name, name))) return "Str_Cat_Duplicate";
        var item = new Category(name, Icons.Contains(icon) ? icon : PlainIcon, color ?? (at < 0 ? "" : list[at].Color));
        if (at < 0) list.Add(item);
        else
        {
            if (list[at].Name != name && UseCount(list[at].Name) > 0 && _rename(list[at].Name, name) is { } problem) return problem;
            list[at] = item;
        }
        return Write(list);
    }

    public string? Delete(string name)
    {
        if (LoadError != null || _used() == null) return "Str_Cat_Unreadable";
        if (UseCount(name) > 0) return "Str_Cat_InUse";
        var list = List();
        list.RemoveAll(c => Same(c.Name, name));
        return Write(list);
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    // ============================================================ disk

    private static List<Category> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Category>>(text, Json);
        if (list == null || list.Any(c => string.IsNullOrWhiteSpace(c.Name) || c.Icon == null)) throw new JsonException("names");
        return list;
    }

    private void Load()
    {
        LoadError = null;
        _items = null;
        if (!File.Exists(_path)) return;
        try
        {
            _items = Parse(File.ReadAllText(_path));
        }
        catch (JsonException)
        {
            // damaged: put back the newest good backup of this file, or go back to the usual ones
            var done = _backups.RecoverDataFile(FileName, text =>
            {
                try { Parse(text); return true; }
                catch (JsonException) { return false; }
            });
            if (done == null) { LoadError = "Str_Cat_Unreadable"; return; }
            if (File.Exists(_path)) _items = Parse(File.ReadAllText(_path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Cat_Unreadable";   // maybe only locked for now: nothing is moved or replaced
        }
    }

    private string? Write(List<Category> list)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(list, Json));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Str_Cat_SaveFailed";
        }
        _items = list;
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }
}
