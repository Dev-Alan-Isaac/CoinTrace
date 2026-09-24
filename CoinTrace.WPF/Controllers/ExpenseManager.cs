using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CoinTrace.WPF.Models;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Owns the expense list - bills (credit card, internet, utilities...) and
    /// one-off spending. Same pattern as the other managers: every change is
    /// saved immediately and rolled back in memory if the save fails.
    ///
    /// Repeating bills: <see cref="MarkPaid"/> creates the next period's bill
    /// (same name, category, amount and repeat; next due date), so you never
    /// have to re-enter your monthly internet or credit card bill.
    ///
    /// Storage: %AppData%\CoinTrace\expenses.json
    /// </summary>
    public class ExpenseManager
    {
        public const int MaxNameLength = 100;
        public const int MaxNotesLength = 1000;

        public static ExpenseManager Instance { get; } = new ExpenseManager();

        private int _nextId = 1;
        private bool _isLoaded;

        public ObservableCollection<Expense> Expenses { get; } = new ObservableCollection<Expense>();

        public string FilePath { get; }

        public ExpenseManager()
            : this(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CoinTrace",
                "expenses.json"))
        {
        }

        public ExpenseManager(string filePath)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        }

        // ================================================================ load / save

        public void EnsureLoaded()
        {
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            _isLoaded = true;

            Expenses.Clear();
            _nextId = 1;

            var result = JsonDataFile.ReadRecords(FilePath, "Expenses");
            if (result.Format == JsonDataFile.FileFormat.Missing)
                return;

            var loaded = result.Records.Select(FromRecord).ToList();
            bool idsRepaired = RepairIds(loaded);

            foreach (var expense in loaded.OrderBy(e => e.Id))
                Expenses.Add(expense);

            int maxId = Expenses.Count == 0 ? 0 : Expenses.Max(e => e.Id);
            _nextId = Math.Max(result.NextId, maxId + 1);

            if (result.Format == JsonDataFile.FileFormat.Legacy || idsRepaired)
            {
                try
                {
                    JsonDataFile.BackUp(FilePath, "before-upgrade");
                    Save();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ExpenseManager] Couldn't upgrade {FilePath}: {ex.Message}");
                }
            }
        }

        public void Save()
        {
            JsonDataFile.WriteAtomic(FilePath, new ExpenseStore
            {
                NextId = _nextId,
                Expenses = Expenses.ToList()
            });
        }

        private static Expense FromRecord(JObject record) => new Expense
        {
            Id = JsonDataFile.Int(record, "Id", "ExpenseId") is int id && id > 0 ? id : 0,
            Name = JsonDataFile.Str(record, "Name", "Title", "Description", "Payee", "Bill"),
            Category = ParseEnum(JsonDataFile.Find(record, "Category", "Type"), ExpenseCategory.Other),
            Amount = JsonDataFile.Dec(record, "Amount", "Value", "Cost", "Price", "Total"),
            DueDate = (JsonDataFile.Date(record, "DueDate", "Due", "Date") ?? DateTime.Today).Date,
            PaidDate = JsonDataFile.Date(record, "PaidDate", "DatePaid", "PaidOn")?.Date,
            Repeat = ParseEnum(JsonDataFile.Find(record, "Repeat", "Recurrence", "Frequency"), ExpenseRepeat.None),
            Notes = JsonDataFile.Str(record, "Notes", "Note", "Remarks", "Comment"),
            AccountId = JsonDataFile.Int(record, "AccountId", "PaidFromAccountId")
        };

        /// <summary>Enum by name ("CreditCard", "credit card", "credit_card") or number; fallback if unknown.</summary>
        private static T ParseEnum<T>(JToken token, T fallback) where T : struct, Enum
        {
            var number = JsonDataFile.AsInt(token);
            if (number.HasValue)
                return Enum.IsDefined(typeof(T), number.Value) ? (T)Enum.ToObject(typeof(T), number.Value) : fallback;

            var text = JsonDataFile.AsString(token).Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);
            return Enum.TryParse(text, ignoreCase: true, out T parsed) && Enum.IsDefined(typeof(T), parsed) ? parsed : fallback;
        }

        private static bool RepairIds(List<Expense> expenses)
        {
            var seen = new HashSet<int>();
            int next = expenses.Count == 0 ? 1 : Math.Max(1, expenses.Max(e => e.Id) + 1);
            bool changed = false;

            foreach (var expense in expenses)
            {
                if (expense.Id <= 0 || !seen.Add(expense.Id))
                {
                    expense.Id = next++;
                    seen.Add(expense.Id);
                    changed = true;
                }
            }

            return changed;
        }

        // ================================================================ CRUD

        public Expense Add(Expense details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIfInvalid(details);

            var expense = new Expense { Id = _nextId };
            expense.CopyDetailsFrom(Normalize(details));

            Expenses.Add(expense);
            _nextId++;

            try
            {
                Save();
            }
            catch
            {
                Expenses.Remove(expense);
                _nextId--;
                throw;
            }

            return expense;
        }

        public void Update(Expense target, Expense details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Expenses.Contains(target))
                throw new InvalidOperationException("That expense no longer exists.");
            ThrowIfInvalid(details);

            var backup = target.Clone();
            target.CopyDetailsFrom(Normalize(details));

            try
            {
                Save();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                throw;
            }
        }

        public void Delete(Expense expense)
        {
            if (expense == null) throw new ArgumentNullException(nameof(expense));

            int index = Expenses.IndexOf(expense);
            if (index < 0) return;

            Expenses.RemoveAt(index);

            try
            {
                Save();
            }
            catch
            {
                Expenses.Insert(index, expense);
                throw;
            }
        }

        /// <summary>
        /// Marks <paramref name="expense"/> paid on <paramref name="paidDate"/>. For a
        /// repeating bill, also creates the next period's bill - unless one with the
        /// same name and category is already on that date. Returns the new bill, or null.
        /// </summary>
        public Expense MarkPaid(Expense expense, DateTime paidDate) => MarkPaid(expense, paidDate, expense?.AccountId);

        /// <summary>Same, recording which account it was paid from (null = none).</summary>
        public Expense MarkPaid(Expense expense, DateTime paidDate, int? accountId)
        {
            if (expense == null) throw new ArgumentNullException(nameof(expense));
            if (!Expenses.Contains(expense))
                throw new InvalidOperationException("That expense no longer exists.");

            var error = ValidatePaidDate(paidDate);
            if (error != null) throw new ArgumentException(error);

            var previousPaid = expense.PaidDate;
            var previousAccount = expense.AccountId;
            expense.PaidDate = paidDate.Date;
            expense.AccountId = accountId;

            Expense next = null;
            var nextDue = expense.NextDueDate();
            if (nextDue.HasValue && FindOccurrence(expense, nextDue.Value) == null)
            {
                next = new Expense
                {
                    Id = _nextId,
                    Name = expense.Name,
                    Category = expense.Category,
                    Amount = expense.Amount,
                    DueDate = nextDue.Value,
                    Repeat = expense.Repeat,
                    Notes = expense.Notes,
                    AccountId = accountId   // next time, suggest the same account
                };
                Expenses.Add(next);
                _nextId++;
            }

            try
            {
                Save();
            }
            catch
            {
                expense.PaidDate = previousPaid;
                expense.AccountId = previousAccount;
                if (next != null)
                {
                    Expenses.Remove(next);
                    _nextId--;
                }
                throw;
            }

            return next;
        }

        /// <summary>Undoes a "paid". The next period's bill, if one was created, is kept.</summary>
        public void MarkUnpaid(Expense expense)
        {
            if (expense == null) throw new ArgumentNullException(nameof(expense));

            var previousPaid = expense.PaidDate;
            expense.PaidDate = null;

            try
            {
                Save();
            }
            catch
            {
                expense.PaidDate = previousPaid;
                throw;
            }
        }

        // ================================================================ queries

        /// <summary>Would marking this paid create a next bill? (Used by the dialog to say so up front.)</summary>
        public DateTime? NextBillThatWouldBeCreated(Expense expense)
        {
            var nextDue = expense?.NextDueDate();
            return nextDue.HasValue && FindOccurrence(expense, nextDue.Value) == null ? nextDue : null;
        }

        private Expense FindOccurrence(Expense like, DateTime dueDate)
            => Expenses.FirstOrDefault(e => !ReferenceEquals(e, like)
                && e.Category == like.Category
                && string.Equals(e.Name, like.Name, StringComparison.OrdinalIgnoreCase)
                && e.DueDate == dueDate.Date);

        // ================================================================ validation

        public string Validate(Expense details)
        {
            if (details == null) return "Nothing to save.";

            var name = (details.Name ?? string.Empty).Trim();
            if (name.Length == 0) return "Give it a name, e.g. \"Credit card - BPI\" or \"Internet\".";
            if (name.Length > MaxNameLength) return $"Name can be at most {MaxNameLength} characters.";
            if (details.Amount <= 0m) return "Amount must be more than 0.";
            if (details.DueDate == default) return "Pick the due date.";
            if (details.PaidDate.HasValue)
            {
                var paidError = ValidatePaidDate(details.PaidDate.Value);
                if (paidError != null) return paidError;
            }
            if ((details.Notes ?? string.Empty).Trim().Length > MaxNotesLength)
                return $"Notes can be at most {MaxNotesLength} characters.";
            return null;
        }

        public static string ValidatePaidDate(DateTime paidDate)
            => paidDate.Date > DateTime.Today ? "The paid date can't be in the future." : null;

        private void ThrowIfInvalid(Expense details)
        {
            var error = Validate(details);
            if (error != null) throw new ArgumentException(error);
        }

        private static Expense Normalize(Expense details) => new Expense
        {
            Name = (details.Name ?? string.Empty).Trim(),
            Category = details.Category,
            Amount = Math.Round(details.Amount, 2),
            DueDate = details.DueDate.Date,
            PaidDate = details.PaidDate?.Date,
            Repeat = details.Repeat,
            Notes = (details.Notes ?? string.Empty).Trim(),
            AccountId = details.AccountId
        };

        /// <summary>On-disk shape of expenses.json.</summary>
        private class ExpenseStore
        {
            public int NextId { get; set; } = 1;
            public List<Expense> Expenses { get; set; } = new List<Expense>();
        }
    }
}
