using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The accounts (accounts.json) and the money moved by hand between them (movements.json), both watched by the backup.
/// Same safety as the other stores: a damaged file is kept aside and replaced by the newest good backup (or a new list), a file that is only locked
/// is never touched. The methods that change something return null when it worked, or the key of the text that says what is wrong.
/// An account that has movements, loans, deposits, expenses or a goal cannot be deleted or change currency.
/// </summary>
public sealed class AccountStore
{
    public const string AccountsFile = "accounts.json";
    public const string MovementsFile = "movements.json";
    public const int MaxNameLength = 50;
    public const int MaxNoteLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<AccountStore> _instance = new(() => new AccountStore());

    public static AccountStore Instance => _instance.Value;

    private readonly BackupService _backups;
    private readonly string _folder;
    private readonly Func<IReadOnlyList<string>?> _linkedIds;
    private readonly Func<string, bool> _knownCurrency;
    private readonly object _gate = new();
    private List<Account> _accounts = [];
    private List<AccountMovement> _movements = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when a file was damaged and the store put something in its place; the page tells the user.</summary>
    public (string File, BackupService.DataRecovery Done)? Recovery { get; private set; }

    /// <summary>An account or a movement was added, changed or removed, or the lists were loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public AccountStore() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"),
        LinkedFromStores, code => Preferences.Currencies.Any(c => c.Code == code), BackupService.Instance)
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    /// <param name="linkedIds">The account of every loan, deposit, expense and goal that has one, or null when one of those lists cannot be read.</param>
    public AccountStore(string dataFolder, Func<IReadOnlyList<string>?> linkedIds, Func<string, bool> knownCurrency, BackupService? backups = null)
    {
        _backups = backups ?? new BackupService(dataFolder);
        _folder = dataFolder;
        _linkedIds = linkedIds;
        _knownCurrency = knownCurrency;
        Load();
    }

    private static IReadOnlyList<string>? LinkedFromStores()
    {
        if (LoanStore.Instance.LoadError != null || DepositStore.Instance.LoadError != null || ExpenseStore.Instance.LoadError != null
            || GoalStore.Instance.LoadError != null || DebtStore.Instance.LoadError != null) return null;
        return LoanStore.Instance.All.Select(l => l.AccountId)
            .Concat(DepositStore.Instance.All.Select(d => d.AccountId))
            .Concat(ExpenseStore.Instance.All.Select(e => e.AccountId))
            .Concat(GoalStore.Instance.All.Select(g => g.AccountId))
            .Concat(DebtStore.Instance.All.SelectMany(d => d.Payments).Select(p => p.AccountId))
            .Where(id => id.Length > 0).ToList();
    }

    // ============================================================ read

    public IReadOnlyList<Account> All
    {
        get { lock (_gate) return _accounts.Select(Copy).ToList(); }
    }

    public IReadOnlyList<AccountMovement> Movements
    {
        get { lock (_gate) return _movements.Select(Copy).ToList(); }
    }

    public Account? Get(string id)
    {
        lock (_gate) return _accounts.FirstOrDefault(a => a.Id == id) is { } a ? Copy(a) : null;
    }

    public AccountMovement? GetMovement(string id)
    {
        lock (_gate) return _movements.FirstOrDefault(m => m.Id == id) is { } m ? Copy(m) : null;
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ accounts

    public string? Add(string name, string type, string currency, decimal opening, string bank, string last4, out Account? created, Payday? payday = null)
    {
        created = null;
        var linked = _linkedIds();
        lock (_gate)
        {
            string? problem = CanChange() ?? Validate(name, currency, opening, bank, last4, existing: null) ?? Validate(payday);
            if (problem != null) return problem;

            var now = DateTime.Now;
            // a number still named by some record is never given to a new account, or it would inherit that history
            var account = new Account { Id = NextId("AC-", _accounts.Select(a => a.Id).Concat(linked ?? [])), Created = now, Updated = now };
            Fill(account, name, type, currency, opening, bank, last4);
            account.Payday = Clean(payday, handled: null);
            _accounts.Add(account);
            problem = Save(AccountsFile, _accounts);
            if (problem != null) { _accounts.Remove(account); return problem; }
            created = Copy(account);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <remarks><paramref name="payday"/> replaces the one it has (null removes it); what was already confirmed stays confirmed.</remarks>
    public string? Update(string id, string name, string type, string currency, decimal opening, string bank, string last4, Payday? payday = null)
    {
        var linked = _linkedIds();
        lock (_gate)
        {
            var item = _accounts.FirstOrDefault(a => a.Id == id);
            if (item == null) return CanChange() ?? "Str_Account_NotFound";
            string? problem = CanChange() ?? Validate(name, currency, opening, bank, last4, item) ?? Validate(payday);
            if (problem == null && currency != item.Currency)
                problem = linked == null ? "Str_Account_CannotCheck" : IsUsed(id, linked) ? "Str_Account_CurrencyInUse" : null;
            if (problem != null) return problem;

            var before = Copy(item);
            Fill(item, name, type, currency, opening, bank, last4);
            item.Payday = Clean(payday, item.Payday?.Handled);
            item.Updated = DateTime.Now;
            problem = Save(AccountsFile, _accounts);
            if (problem != null) { _accounts[_accounts.IndexOf(item)] = before; return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public string? Delete(string id)
    {
        var linked = _linkedIds();
        lock (_gate)
        {
            var item = _accounts.FirstOrDefault(a => a.Id == id);
            if (item == null) return CanChange() ?? "Str_Account_NotFound";
            string? problem = CanChange() ?? (linked == null ? "Str_Account_CannotCheck" : IsUsed(id, linked) ? "Str_Account_InUse" : null);
            if (problem != null) return problem;

            int index = _accounts.IndexOf(item);
            _accounts.RemoveAt(index);
            problem = Save(AccountsFile, _accounts);
            if (problem != null) { _accounts.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ movements

    /// <summary>Adds a movement (<paramref name="id"/> is null) or changes one.</summary>
    public string? SaveMovement(string? id, MovementKind kind, string accountId, string toAccountId, DateOnly date, decimal amount, decimal toAmount, string note)
    {
        lock (_gate)
        {
            var item = id == null ? null : _movements.FirstOrDefault(m => m.Id == id);
            if (id != null && item == null) return CanChange() ?? "Str_Movement_NotFound";

            var from = _accounts.FirstOrDefault(a => a.Id == accountId);
            var to = kind == MovementKind.Transfer ? _accounts.FirstOrDefault(a => a.Id == toAccountId) : null;
            string? problem = CanChange();
            if (problem == null && from == null) problem = "Str_Movement_AccountRequired";
            if (problem == null && kind == MovementKind.Transfer && (to == null || to == from)) problem = "Str_Movement_ToRequired";
            if (problem == null && (amount <= 0 || amount > LoanStore.MaxAmount)) problem = "Str_Movement_AmountInvalid";
            bool exchange = to != null && from != null && to.Currency != from.Currency;
            if (problem == null && exchange && (toAmount <= 0 || toAmount > LoanStore.MaxAmount)) problem = "Str_Movement_ToAmountInvalid";
            if (problem == null && (date.Year < 2000 || date > DateOnly.FromDateTime(DateTime.Today))) problem = "Str_Movement_DateInvalid";
            if (problem == null && kind == MovementKind.Out && string.IsNullOrWhiteSpace(note)) problem = "Str_Movement_WhyRequired";
            if (problem == null && (note ?? "").Trim().Length > MaxNoteLength) problem = "Str_Movement_NoteTooLong";
            if (problem != null) return problem;

            var now = DateTime.Now;
            var next = new AccountMovement
            {
                Id = item?.Id ?? NextId("MV-", _movements.Select(m => m.Id)), Kind = kind, AccountId = accountId,
                ToAccountId = to?.Id ?? "", Date = date, Amount = Money(amount),
                ToAmount = to == null ? 0 : Money(exchange ? toAmount : amount),
                Note = (note ?? "").Trim(), Created = item?.Created ?? now, Updated = now,
            };
            int index = item == null ? _movements.Count : _movements.IndexOf(item);
            if (item == null) _movements.Add(next); else _movements[index] = next;
            problem = Save(MovementsFile, _movements);
            if (problem != null)
            {
                if (item == null) _movements.RemoveAt(index); else _movements[index] = item;
                return problem;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public string? DeleteMovement(string id)
    {
        lock (_gate)
        {
            string? problem = CanChange();
            if (problem != null) return problem;
            var item = _movements.FirstOrDefault(m => m.Id == id);
            if (item == null) return "Str_Movement_NotFound";

            int index = _movements.IndexOf(item);
            _movements.RemoveAt(index);
            problem = Save(MovementsFile, _movements);
            if (problem != null) { _movements.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ paydays

    /// <summary>Puts the money of the oldest pending payday into the account (<paramref name="amount"/> may differ from the usual one).</summary>
    public string? ConfirmPayday(string id, decimal amount, string note = "", DateOnly? today = null)
    {
        if (NextPending(id, today) is not { } day) return CanChange() ?? "Str_Pay_NothingPending";
        // the movement first: if the payday could not then be marked, it is taken out again
        var before = Movements.Select(m => m.Id).ToHashSet();
        string? problem = SaveMovement(null, MovementKind.In, id, "", day.Paid, amount, 0, note);
        if (problem != null) return problem;
        problem = MarkHandled(id, day.Date);
        if (problem != null)
            foreach (var added in Movements.Where(m => !before.Contains(m.Id)))
                DeleteMovement(added.Id);
        return problem;
    }

    /// <summary>Forgets the oldest pending payday: no money is added.</summary>
    public string? SkipPayday(string id, DateOnly? today = null)
        => NextPending(id, today) is { } day ? MarkHandled(id, day.Date) : CanChange() ?? "Str_Pay_NothingPending";

    private PaySchedule.Day? NextPending(string id, DateOnly? today)
    {
        if (LoadError != null || Get(id)?.Payday is not { } payday) return null;
        var pending = PaySchedule.Pending(payday, today ?? DateOnly.FromDateTime(DateTime.Today));
        return pending.Count > 0 ? pending[0] : null;
    }

    private string? MarkHandled(string id, DateOnly date)
    {
        lock (_gate)
        {
            var item = _accounts.FirstOrDefault(a => a.Id == id);
            if (item?.Payday == null) return "Str_Account_NotFound";
            var before = item.Payday.Handled;
            item.Payday.Handled = date;
            string? problem = Save(AccountsFile, _accounts);
            if (problem != null) { item.Payday.Handled = before; return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    private static string? Validate(Payday? p)
    {
        if (p == null) return null;
        if (p.Amount <= 0 || p.Amount > LoanStore.MaxAmount) return "Str_Pay_AmountInvalid";
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (p.Start < today.AddYears(-1) || p.Start > today.AddYears(1)) return "Str_Pay_StartInvalid";
        if (p.Repeat == PayRepeat.TwiceMonth && (p.Day1 is < 1 or > 31 || p.Day2 is < 1 or > 31 || p.Day1 == p.Day2)) return "Str_Pay_DaysInvalid";
        return null;
    }

    private static Payday? Clean(Payday? p, DateOnly? handled) => p == null ? null : new Payday
    {
        Repeat = p.Repeat, Amount = Money(p.Amount), Start = p.Start, Handled = handled,
        Day1 = p.Repeat == PayRepeat.TwiceMonth ? p.Day1 : 0, Day2 = p.Repeat == PayRepeat.TwiceMonth ? p.Day2 : 0,
    };

    // ============================================================ rules

    /// <summary>Whether a record in <paramref name="currency"/> may be given this account: it exists and has that currency.</summary>
    public bool CanLink(string id, string currency)
    {
        lock (_gate) return LoadError == null && _accounts.Any(a => a.Id == id && a.Currency == currency);
    }

    private bool IsUsed(string id, IReadOnlyList<string> linked)
        => linked.Contains(id) || _movements.Any(m => m.AccountId == id || m.ToAccountId == id);

    private string? CanChange() => LoadError != null ? "Str_Account_Unreadable" : null;

    private string? Validate(string name, string currency, decimal opening, string bank, string last4, Account? existing)
    {
        string n = (name ?? "").Trim(), l = (last4 ?? "").Trim();
        if (n.Length == 0) return "Str_Account_NameRequired";
        if (n.Length > MaxNameLength || (bank ?? "").Trim().Length > MaxNameLength) return "Str_Account_NameTooLong";
        if (_accounts.Any(a => a != existing && a.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase))) return "Str_Account_NameExists";
        if (currency != existing?.Currency && !_knownCurrency(currency)) return "Str_Account_CurrencyRequired";
        if (Math.Abs(opening) > LoanStore.MaxAmount) return "Str_Account_OpeningInvalid";
        if (l.Length > 0 && (l.Length != 4 || !l.All(char.IsAsciiDigit))) return "Str_Account_Last4Invalid";
        return null;
    }

    private static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static void Fill(Account a, string name, string type, string currency, decimal opening, string bank, string last4)
    {
        a.Name = name.Trim();
        a.Type = string.IsNullOrWhiteSpace(type) ? "Bank" : type;
        a.Currency = currency;
        a.OpeningBalance = Money(opening);
        a.Bank = (bank ?? "").Trim();
        a.Last4 = (last4 ?? "").Trim();
    }

    private static string NextId(string prefix, IEnumerable<string> ids)
    {
        int max = ids.Select(i => i.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(i.AsSpan(prefix.Length), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"{prefix}{max + 1:D4}";
    }

    private static Account Copy(Account a) => new()
    {
        Id = a.Id, Name = a.Name, Type = a.Type, Currency = a.Currency, OpeningBalance = a.OpeningBalance, Bank = a.Bank, Last4 = a.Last4,
        Created = a.Created, Updated = a.Updated, Payday = a.Payday == null ? null : Clean(a.Payday, a.Payday.Handled),
    };

    private static AccountMovement Copy(AccountMovement m) => new()
    {
        Id = m.Id, Kind = m.Kind, AccountId = m.AccountId, ToAccountId = m.ToAccountId, Date = m.Date, Amount = m.Amount, ToAmount = m.ToAmount,
        Note = m.Note, Created = m.Created, Updated = m.Updated,
    };

    // ============================================================ disk

    private void Load()
    {
        lock (_gate)
        {
            LoadError = null;
            Recovery = null;
            _accounts = LoadFile<Account>(AccountsFile, a => a.Id);
            _movements = LoadFile<AccountMovement>(MovementsFile, m => m.Id);
        }
    }

    private List<T> LoadFile<T>(string file, Func<T, string> id)
    {
        string path = Path.Combine(_folder, file);
        if (!File.Exists(path)) return [];
        try
        {
            return Parse(File.ReadAllText(path), id);
        }
        catch (JsonException)
        {
            // damaged: put back the newest good backup of this file, or start a new one
            var done = _backups.RecoverDataFile(file, text =>
            {
                try { Parse(text, id); return true; }
                catch (JsonException) { return false; }
            });
            if (done == null) { LoadError = "Str_Account_Unreadable"; return []; }
            Recovery = (file, done);
            if (!File.Exists(path)) return [];
            try { return Parse(File.ReadAllText(path), id); }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                LoadError = "Str_Account_Unreadable";
                return [];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            LoadError = "Str_Account_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            return [];
        }
    }

    private static List<T> Parse<T>(string text, Func<T, string> id)
    {
        var list = JsonSerializer.Deserialize<List<T>>(text, Json);
        if (list == null || list.Any(x => x == null || string.IsNullOrWhiteSpace(id(x))) || list.Select(id).Distinct().Count() != list.Count)
            throw new JsonException("ids");
        return list;
    }

    private string? Save<T>(string file, List<T> items)
    {
        try
        {
            string path = Path.Combine(_folder, file);
            Directory.CreateDirectory(_folder);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(items, Json));
            File.Move(path + ".tmp", path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Str_Account_SaveFailed";
        }
    }
}
