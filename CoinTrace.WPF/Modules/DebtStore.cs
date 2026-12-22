using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Your debts and their payments, in %AppData%\CoinTrace\debts.json (one file, so a payment and the due date it moves are saved together).
/// Same safety as the other stores. The methods that change something return null when it worked, or the key of the text that says what is wrong.
/// Recording a payment moves the next due date one month; a debt with payments cannot be deleted.
/// </summary>
public sealed class DebtStore
{
    public const string FileName = "debts.json";
    public const int MaxNameLength = 100;
    public const int MaxNoteLength = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<DebtStore> _instance = new(() => new DebtStore());

    public static DebtStore Instance => _instance.Value;

    private readonly string _path;
    private readonly BackupService _backups;
    private readonly Func<string, bool> _canLink;
    private readonly object _gate = new();
    private List<Debt> _items = [];

    public string? LoadError { get; private set; }

    /// <summary>Set when the file was damaged and the store put something in its place; the page tells the user.</summary>
    public BackupService.DataRecovery? Recovery { get; private set; }

    /// <summary>A debt or a payment was added, changed or removed, or the list was loaded again. May come from another thread.</summary>
    public event EventHandler? Changed;

    public DebtStore() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"),
        BackupService.Instance, id => AccountStore.Instance.CanLink(id, Preferences.Currency))
    {
        BackupService.Instance.Restored += (_, _) => Reload();
    }

    public DebtStore(string dataFolder, BackupService? backups = null, Func<string, bool>? canLink = null)
    {
        _backups = backups ?? new BackupService(dataFolder);
        _path = Path.Combine(dataFolder, FileName);
        _canLink = canLink ?? (_ => true);
        Load();
    }

    // ============================================================ read

    public IReadOnlyList<Debt> All
    {
        get { lock (_gate) return _items.Select(Copy).ToList(); }
    }

    public Debt? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(d => d.Id == id) is { } d ? Copy(d) : null;
    }

    public void Reload()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ============================================================ debts

    /// <summary>Adds a debt (<paramref name="id"/> is null) or changes one.</summary>
    public string? Save(string? id, string name, decimal amount, decimal interest, decimal paid, DateOnly nextDue,
        string? category = null)   // null keeps the one it has
    {
        lock (_gate)
        {
            var item = id == null ? null : _items.FirstOrDefault(d => d.Id == id);
            if (id != null && item == null) return CanChange() ?? "Str_Debt_NotFound";

            string n = (name ?? "").Trim();
            string? problem = CanChange();
            if (problem == null && n.Length == 0) problem = "Str_Debt_NameRequired";
            if (problem == null && n.Length > MaxNameLength) problem = "Str_Debt_NameTooLong";
            if (problem == null && (amount <= 0 || amount > LoanStore.MaxAmount)) problem = "Str_Debt_AmountInvalid";
            if (problem == null && (interest < 0 || interest > LoanStore.MaxInterest)) problem = "Str_Debt_InterestInvalid";
            if (problem == null && paid < 0) problem = "Str_Debt_PaidInvalid";
            if (problem == null && nextDue.Year is < 2000 or > 2100) problem = "Str_Debt_DateInvalid";
            if (problem != null) return problem;

            var now = DateTime.Now;
            var next = item == null ? new Debt { Id = NextId("DB-", _items.Select(d => d.Id)), Created = now } : Copy(item);
            next.Name = n;
            next.Category = category ?? next.Category;
            next.Amount = Money(amount);
            next.InterestPercent = Money(interest);
            next.Paid = Money(paid);
            if (item == null || nextDue != item.NextDue) next.AnchorDay = nextDue.Day;
            next.NextDue = nextDue;
            next.Updated = now;
            if (next.TotalPaid > next.TotalToPay) return "Str_Debt_PaidTooMuch";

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
            var item = _items.FirstOrDefault(d => d.Id == id);
            if (item == null) return "Str_Debt_NotFound";
            if (item.Payments.Count > 0) return "Str_Debt_HasPayments";

            int index = _items.IndexOf(item);
            _items.RemoveAt(index);
            problem = Save();
            if (problem != null) { _items.Insert(index, item); return problem; }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ payments

    /// <summary>Records a payment (<paramref name="paymentId"/> is null), which moves the next due date one month, or corrects one (the date due stays).</summary>
    public string? SavePayment(string debtId, string? paymentId, DateOnly date, decimal amount, string accountId, string note)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(d => d.Id == debtId);
            if (item == null) return CanChange() ?? "Str_Debt_Required";
            var old = paymentId == null ? null : item.Payments.FirstOrDefault(p => p.Id == paymentId);
            if (paymentId != null && old == null) return CanChange() ?? "Str_Debt_PaymentNotFound";

            string n = (note ?? "").Trim();
            string? problem = CanChange();
            if (problem == null && (amount <= 0 || amount > LoanStore.MaxAmount)) problem = "Str_Debt_PaymentInvalid";
            if (problem == null && Money(amount) > item.Balance + (old?.Amount ?? 0)) problem = "Str_Debt_PaymentTooMuch";
            if (problem == null && (date.Year < 2000 || date > DateOnly.FromDateTime(DateTime.Today))) problem = "Str_Debt_PaymentDateInvalid";
            if (problem == null && n.Length > MaxNoteLength) problem = "Str_Debt_NoteTooLong";
            if (problem == null && accountId.Length > 0 && accountId != old?.AccountId && !_canLink(accountId)) problem = "Str_Account_NotLinkable";
            if (problem != null) return problem;

            var next = Copy(item);
            if (old == null)
            {
                var after = OneMonthAfter(item);
                next.Payments.Add(new DebtPayment
                {
                    Id = NextId("PY-", _items.SelectMany(d => d.Payments).Select(p => p.Id)), Date = date, Amount = Money(amount), AccountId = accountId,
                    Note = n, DueBefore = item.NextDue, DueAfter = after, Created = DateTime.Now,
                });
                next.NextDue = after;
            }
            else
            {
                var p = next.Payments.First(x => x.Id == paymentId);
                (p.Date, p.Amount, p.AccountId, p.Note) = (date, Money(amount), accountId, n);
            }
            problem = Replace(item, next);
            if (problem != null) return problem;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>Removes a payment. The due date goes back too, unless it was changed since that payment moved it.</summary>
    public string? DeletePayment(string debtId, string paymentId)
    {
        lock (_gate)
        {
            string? problem = CanChange();
            if (problem != null) return problem;
            var item = _items.FirstOrDefault(d => d.Id == debtId);
            var payment = item?.Payments.FirstOrDefault(p => p.Id == paymentId);
            if (item == null || payment == null) return "Str_Debt_PaymentNotFound";

            var next = Copy(item);
            next.Payments.RemoveAll(p => p.Id == paymentId);
            if (next.NextDue == payment.DueAfter) next.NextDue = payment.DueBefore;
            problem = Replace(item, next);
            if (problem != null) return problem;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    // ============================================================ rules

    private string? CanChange() => LoadError != null ? "Str_Debt_Unreadable" : null;

    private string? Replace(Debt old, Debt next)
    {
        next.Updated = DateTime.Now;
        int index = _items.IndexOf(old);
        _items[index] = next;
        string? problem = Save();
        if (problem != null) _items[index] = old;
        return problem;
    }

    private static DateOnly OneMonthAfter(Debt d)
    {
        var moved = d.NextDue.AddMonths(1);
        return new DateOnly(moved.Year, moved.Month, Math.Min(d.AnchorDay > 0 ? d.AnchorDay : d.NextDue.Day, DateTime.DaysInMonth(moved.Year, moved.Month)));
    }

    private static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static string NextId(string prefix, IEnumerable<string> ids)
    {
        int max = ids.Select(i => i.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(i.AsSpan(prefix.Length), out int n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return $"{prefix}{max + 1:D4}";
    }

    private static Debt Copy(Debt d) => new()
    {
        Id = d.Id, Name = d.Name, Category = d.Category, Amount = d.Amount, InterestPercent = d.InterestPercent, Paid = d.Paid, NextDue = d.NextDue, AnchorDay = d.AnchorDay,
        Created = d.Created, Updated = d.Updated,
        Payments = d.Payments.Select(p => new DebtPayment
        {
            Id = p.Id, Date = p.Date, Amount = p.Amount, AccountId = p.AccountId, Note = p.Note, DueBefore = p.DueBefore, DueAfter = p.DueAfter, Created = p.Created,
        }).ToList(),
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
                LoadError = "Str_Debt_Unreadable";   // maybe only locked for now: nothing is moved or replaced
            }
        }
    }

    private static List<Debt> Parse(string text)
    {
        var list = JsonSerializer.Deserialize<List<Debt>>(text, Json);
        if (list == null || list.Any(x => string.IsNullOrWhiteSpace(x.Id) || x.Payments == null) || list.Select(x => x.Id).Distinct().Count() != list.Count)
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
        if (done == null) { LoadError = "Str_Debt_Unreadable"; return; }
        Recovery = done;
        if (!File.Exists(_path)) return;
        try { _items = Parse(File.ReadAllText(_path)); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Str_Debt_Unreadable";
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
            return "Str_Debt_SaveFailed";
        }
    }
}
