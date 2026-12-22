using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>A type of account. <see cref="Name"/> is null while a built-in type keeps its own name, which follows the language.</summary>
public sealed record AccountType(string Key, string? Name, string Icon, string Color = "");

/// <summary>
/// The types of the accounts, in %AppData%\CoinTrace\accounttypes.json (backed up with the data). Until the first change the built-in ones are
/// offered and nothing is written. An account keeps the key of its type, so renaming a type needs no change in the accounts.
/// A type in use cannot be deleted, and there is always at least one. The methods that change something return null when it worked,
/// or the key of the text that says why not.
/// </summary>
public sealed class AccountTypeStore : IPickList
{
    public const string FileName = "accounttypes.json";
    public const string PlainIcon = "TagOutline";
    public const int MaxNameLength = 50;

    private static readonly string[] Icons =
    [
        PlainIcon, "BankOutline", "Cash", "CashMultiple", "CreditCardOutline", "PiggyBankOutline", "WalletOutline", "Safe", "CellphoneNfc",
        "ChartLine", "Bitcoin", "CurrencyUsd", "HandCoinOutline", "BriefcaseOutline", "HomeOutline", "CarOutline", "GiftOutline", "DotsHorizontal",
    ];

    private static readonly AccountType[] BuiltIn =
    [
        new("Bank", null, "BankOutline", "#2563EB"), new("Cash", null, "Cash", "#059669"), new("CreditCard", null, "CreditCardOutline", "#7C3AED"),
        new("Savings", null, "PiggyBankOutline", "#DB2777"), new("Wallet", null, "WalletOutline", "#EA580C"),
    ];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static AccountTypeStore? _instance;

    public static AccountTypeStore Instance => _instance ??= CreateDefault();

    private static AccountTypeStore CreateDefault()
    {
        var store = new AccountTypeStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"),
            () => AccountStore.Instance.LoadError != null ? null : AccountStore.Instance.All.Select(a => a.Type).ToList(),
            BackupService.Instance);
        BackupService.Instance.Restored += (_, _) => store.Reload();
        return store;
    }

    private readonly string _path;
    private readonly Func<IReadOnlyList<string>?> _used;
    private readonly BackupService _backups;
    private List<AccountType>? _items;   // null: no file yet, the built-in ones

    public string? LoadError { get; private set; }

    public event EventHandler? Changed;

    /// <param name="used">The type of every account, or null when the accounts cannot be read.</param>
    public AccountTypeStore(string dataFolder, Func<IReadOnlyList<string>?> used, BackupService? backups = null)
    {
        _path = Path.Combine(dataFolder, FileName);
        _used = used;
        _backups = backups ?? new BackupService(dataFolder);
        Load();
    }

    public IReadOnlyList<string> IconChoices => Icons;

    public string InUseKey => "Str_Type_InUse";

    /// <summary>The types in their order, then any an account has that is not among them.</summary>
    private List<AccountType> All()
    {
        var list = (_items ?? [.. BuiltIn]).DistinctBy(t => t.Key).ToList();
        foreach (string key in _used() ?? [])
            if (key.Length > 0 && !list.Any(t => t.Key == key)) list.Add(BuiltIn.FirstOrDefault(t => t.Key == key) ?? new AccountType(key, key, PlainIcon));
        return list;
    }

    private static string NameOf(AccountType t) => t.Name ?? Loc.T($"Str_Account_Type_{t.Key}");

    public List<PickItem> Items() => All().Select(t => new PickItem(t.Key, NameOf(t), t.Icon,
        PickColors.Or(t.Color.Length > 0 ? t.Color : BuiltIn.FirstOrDefault(b => b.Key == t.Key)?.Color, t.Key))).ToList();

    public int UseCount(string id) => _used()?.Count(k => k == id) ?? 0;

    public string? Save(string? id, string name, string icon, string? color = null)
    {
        name = (name ?? "").Trim();
        if (LoadError != null || _used() == null) return "Str_Type_Unreadable";
        if (name.Length == 0) return "Str_Cat_NameRequired";
        if (name.Length > MaxNameLength) return "Str_Cat_NameTooLong";

        var list = All();
        int at = id == null ? -1 : list.FindIndex(t => t.Key == id);
        if (list.Where((t, i) => i != at).Any(t => string.Equals(NameOf(t), name, StringComparison.CurrentCultureIgnoreCase))) return "Str_Type_Duplicate";
        if (!Icons.Contains(icon)) icon = PlainIcon;
        if (at < 0) list.Add(new AccountType("AT-" + Guid.NewGuid().ToString("N")[..8], name, icon, color ?? ""));
        // a built-in type whose name was not touched stays translated
        else list[at] = list[at] with { Name = list[at].Name == null && name == NameOf(list[at]) ? null : name, Icon = icon, Color = color ?? list[at].Color };
        return Write(list);
    }

    public string? Delete(string id)
    {
        if (LoadError != null || _used() == null) return "Str_Type_Unreadable";
        if (UseCount(id) > 0) return "Str_Type_InUse";
        var list = All();
        if (list.RemoveAll(t => t.Key == id) > 0 && list.Count == 0) return "Str_Type_Last";
        return Write(list);
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ disk

    private static List<AccountType> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<AccountType>>(text, Json);
        if (list == null || list.Count == 0 || list.Any(t => string.IsNullOrWhiteSpace(t.Key) || t.Icon == null)) throw new JsonException("types");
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
            // damaged: put back the newest good backup of this file, or go back to the built-in ones
            var done = _backups.RecoverDataFile(FileName, text =>
            {
                try { Parse(text); return true; }
                catch (JsonException) { return false; }
            });
            if (done == null) { LoadError = "Str_Type_Unreadable"; return; }
            if (File.Exists(_path)) _items = Parse(File.ReadAllText(_path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Type_Unreadable";   // maybe only locked for now: nothing is moved or replaced
        }
    }

    private string? Write(List<AccountType> list)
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
            return "Str_Type_SaveFailed";
        }
        _items = list;
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }
}
