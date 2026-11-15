using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CoinTrace.WPF.Models;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    internal static class DataPaths
    {
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace");
        public static string File(string name) => Path.Combine(Folder, name);
    }

    // =====================================================================
    //  Income
    // =====================================================================

    /// <summary>Income records (salary, side jobs, sales...). Storage: incomes.json.</summary>
    public class IncomeManager
    {
        public const string FileName = "incomes.json";
        public const int MaxSourceLength = 100;
        public const int MaxNotesLength = 500;

        public static IncomeManager Instance { get; } = new IncomeManager(DataPaths.File(FileName));

        private readonly JsonListStore<Income> _store;

        public IncomeManager(string filePath)
        {
            _store = new JsonListStore<Income>(filePath, "Incomes", FromRecord, i => i.Id, (i, id) => i.Id = id);
        }

        public ObservableCollection<Income> Incomes => _store.Items;
        public string FilePath => _store.FilePath;
        public void EnsureLoaded() => _store.EnsureLoaded();

        private static Income FromRecord(JObject r) => new Income
        {
            Id = JsonDataFile.Int(r, "Id") ?? 0,
            Date = (JsonDataFile.Date(r, "Date", "ReceivedOn") ?? DateTime.Today).Date,
            Source = JsonDataFile.Str(r, "Source", "Name", "From", "Description"),
            Category = RecordParse.Enum(JsonDataFile.Find(r, "Category", "Type"), IncomeCategory.Other),
            Amount = JsonDataFile.Dec(r, "Amount", "Value"),
            AccountId = RecordParse.PositiveInt(r, "AccountId"),
            Notes = JsonDataFile.Str(r, "Notes", "Note"),
            Repeat = RecordParse.Enum(JsonDataFile.Find(r, "Repeat"), ExpenseRepeat.None),
            NextDate = JsonDataFile.Date(r, "NextDate")
        };

        public Income Add(Income details)
        {
            ThrowIfInvalid(details);
            var income = Normalize(details);
            income.NextDate = income.Repeat == ExpenseRepeat.None ? (DateTime?)null : Occurrence(income.Date, income.Repeat, 1);
            return _store.Add(income);
        }

        public void Update(Income target, Income details)
        {
            if (target == null || !Incomes.Contains(target)) throw new InvalidOperationException("That income record no longer exists.");
            ThrowIfInvalid(details);
            var backup = target.Clone();
            var normalized = Normalize(details);

            // The next copy keeps its place unless the schedule itself (repeat or first date) was changed.
            bool sameSchedule = target.Repeat == normalized.Repeat && target.Date == normalized.Date && target.NextDate.HasValue;
            normalized.NextDate = normalized.Repeat == ExpenseRepeat.None ? (DateTime?)null
                : sameSchedule ? target.NextDate : Occurrence(normalized.Date, normalized.Repeat, 1);

            _store.Commit(() => target.CopyDetailsFrom(normalized), () => target.CopyDetailsFrom(backup));
        }

        /// <summary>The date of the n-th repetition after <paramref name="start"/> (counted from the start, so a 31st does not drift to the 28th).</summary>
        public static DateTime Occurrence(DateTime start, ExpenseRepeat repeat, int n)
        {
            switch (repeat)
            {
                case ExpenseRepeat.Weekly: return start.AddDays(7 * n);
                case ExpenseRepeat.Monthly: return start.AddMonths(n);
                case ExpenseRepeat.Quarterly: return start.AddMonths(3 * n);
                case ExpenseRepeat.Yearly: return start.AddYears(n);
                default: return start;
            }
        }

        /// <summary>
        /// Adds a one-off income for every repetition of a repeating income that has come due (up to <paramref name="today"/>),
        /// then moves the master's NextDate on. Returns how many were added. Runs at start-up and when the page opens.
        /// </summary>
        public int GenerateDue(DateTime today)
        {
            today = today.Date;
            int added = 0;

            foreach (var master in Incomes.Where(i => i.Repeat != ExpenseRepeat.None && i.NextDate.HasValue && i.NextDate.Value <= today).ToList())
            {
                // Which repetition is NextDate? (Counted from the master's own date.)
                int n = 1;
                while (n < 1000 && Occurrence(master.Date, master.Repeat, n) < master.NextDate.Value) n++;

                var previousNext = master.NextDate;
                int guard = 0;   // an old master date would otherwise add years of entries in one go
                while (guard++ < 60 && Occurrence(master.Date, master.Repeat, n) <= today)
                {
                    _store.Add(new Income
                    {
                        Date = Occurrence(master.Date, master.Repeat, n),
                        Source = master.Source,
                        Category = master.Category,
                        Amount = master.Amount,
                        AccountId = master.AccountId,
                        Notes = master.Notes,
                        Repeat = ExpenseRepeat.None
                    });
                    added++;
                    n++;
                }

                var next = Occurrence(master.Date, master.Repeat, n);
                _store.Commit(() => master.NextDate = next, () => master.NextDate = previousNext);
            }
            return added;
        }

        public void Delete(Income income) => _store.Remove(income);

        /// <summary>Checks the income form and says what is wrong (code + number), or <see cref="IncomeError.None"/>.</summary>
        public IncomeIssue Check(Income d)
        {
            if (d == null) return new IncomeIssue(IncomeError.NothingToSave);
            if (d.Amount <= 0m) return new IncomeIssue(IncomeError.AmountRequired);
            if (d.Date == default) return new IncomeIssue(IncomeError.DateMissing);
            if (d.Date.Date > DateTime.Today) return new IncomeIssue(IncomeError.DateFuture);
            if ((d.Source ?? string.Empty).Trim().Length > MaxSourceLength) return new IncomeIssue(IncomeError.SourceTooLong, MaxSourceLength);
            if ((d.Notes ?? string.Empty).Trim().Length > MaxNotesLength) return new IncomeIssue(IncomeError.NotesTooLong, MaxNotesLength);
            return default;
        }

        /// <summary>Developer-facing English text for an issue.</summary>
        public static string Describe(IncomeIssue issue)
        {
            switch (issue.Error)
            {
                case IncomeError.None: return null;
                case IncomeError.NothingToSave: return "Nothing to save.";
                case IncomeError.AmountRequired: return "Amount must be more than 0.";
                case IncomeError.DateMissing: return "Pick the date it was received.";
                case IncomeError.DateFuture: return "The date can't be in the future - add it when it's received.";
                case IncomeError.SourceTooLong: return $"Source can be at most {issue.Arg} characters.";
                case IncomeError.NotesTooLong: return $"Notes can be at most {issue.Arg} characters.";
                default: return "Invalid income.";
            }
        }

        public string Validate(Income d) => Describe(Check(d));

        /// <summary>The dates a period covers (null = no limit on that side).</summary>
        public static (DateTime? From, DateTime? To) RangeFor(IncomePeriod period, DateTime today)
        {
            today = today.Date;
            var month = new DateTime(today.Year, today.Month, 1);
            switch (period)
            {
                case IncomePeriod.Today: return (today, today);
                case IncomePeriod.Last7Days: return (today.AddDays(-6), today);
                case IncomePeriod.ThisMonth: return (month, month.AddMonths(1).AddDays(-1));
                case IncomePeriod.LastMonth: return (month.AddMonths(-1), month.AddDays(-1));
                case IncomePeriod.ThisYear: return (new DateTime(today.Year, 1, 1), new DateTime(today.Year, 12, 31));
                default: return (null, null);
            }
        }

        /// <summary>Does <paramref name="income"/> pass the Find choices? (The grid's filter.)</summary>
        public static bool Matches(Income income, IncomeFilter filter, DateTime? now = null)
        {
            if (income == null) return false;
            filter ??= IncomeFilter.None;

            var (from, to) = filter.Period == IncomePeriod.Custom
                ? (filter.From?.Date, filter.To?.Date)
                : RangeFor(filter.Period, now ?? DateTime.Today);
            if (from.HasValue && income.Date < from.Value) return false;
            if (to.HasValue && income.Date > to.Value) return false;
            if (filter.Category.HasValue && income.Category != filter.Category.Value) return false;

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(income.Source, search) || Has(income.Notes, search) || Has(income.DisplayId, search) || Has(income.CategoryLabel, search);
        }

        /// <summary>Footer numbers and the by-category list over the rows shown.</summary>
        public IncomeSummary Summarize(IReadOnlyCollection<Income> visible)
        {
            decimal sum = visible.Sum(i => i.Amount);
            int months = visible.Count == 0 ? 0 : visible.Select(i => new DateTime(i.Date.Year, i.Date.Month, 1)).Distinct().Count();
            var byCategory = visible.GroupBy(i => i.Category)
                .Select(g => { var info = IncomeCategories.For(g.Key); return new IncomeCategoryTotal(info.Label, info.Icon, info.Color, g.Sum(i => i.Amount)); })
                .OrderByDescending(x => x.Amount).ToList();
            return new IncomeSummary(
                Total: Incomes.Count,
                Shown: visible.Count,
                Sum: sum,
                Average: visible.Count == 0 ? (decimal?)null : sum / visible.Count,
                PerMonth: months == 0 ? (decimal?)null : sum / months,
                ByCategory: byCategory);
        }

        /// <summary>The grid as an export document; <paramref name="text"/> translates a <c>Str_Income_*</c> key.</summary>
        public ExportDocument BuildExport(IReadOnlyList<Income> rows, string scope, Func<string, string> text)
        {
            var doc = new ExportDocument
            {
                Title = text("Str_Income_ExportTitle"),
                Subtitle = scope + "  ·  " + CoinTrace.WPF.View.ExportHelper.ShownText(rows.Count, Incomes.Count, text("Str_Income_ExportNoun"))
            };
            var t = doc.AddSection();
            t.AddColumn(text("Str_Income_ColId"), ExportKind.Text, 0.6).AddColumn(text("Str_Income_ExpReceived"), ExportKind.Date, 0.9)
             .AddColumn(text("Str_Income_ExpSource"), ExportKind.Text, 1.8).AddColumn(text("Str_Income_ExpCategory"), ExportKind.Text, 1)
             .AddColumn(text("Str_Income_ExpAmount"), ExportKind.Money, 1).AddColumn(text("Str_Income_ExpAccount"), ExportKind.Text, 1)
             .AddColumn(text("Str_Income_ExpNotes"), ExportKind.Text, 1.8);
            foreach (var i in rows)
                t.AddRow(i.DisplayId, i.Date, i.Source, i.CategoryLabel, i.Amount, AccountManager.Instance.Find(i.AccountId)?.Name ?? string.Empty, i.Notes);
            t.Totals = new object[] { null, null, text("Str_Income_ExportTotal"), null, rows.Sum(i => i.Amount), null, null };
            return doc;
        }

        private void ThrowIfInvalid(Income d)
        {
            var error = Validate(d);
            if (error != null) throw new ArgumentException(error);
        }

        private static Income Normalize(Income d) => new Income
        {
            Date = d.Date.Date,
            Source = (d.Source ?? string.Empty).Trim(),
            Category = d.Category,
            Amount = Math.Round(d.Amount, 2),
            AccountId = d.AccountId,
            Notes = (d.Notes ?? string.Empty).Trim(),
            Repeat = d.Repeat
        };

        public IEnumerable<Income> Between(DateTime? from, DateTime? to)
            => Incomes.Where(i => (!from.HasValue || i.Date >= from.Value.Date) && (!to.HasValue || i.Date <= to.Value.Date));
    }

    // =====================================================================
    //  Accounts
    // =====================================================================

    /// <summary>
    /// Accounts / wallets and the transfers between them. Balances are worked out
    /// by <see cref="Finance.Refresh"/> from everything linked to each account.
    /// Storage: accounts.json, account-transfers.json.
    /// </summary>
    public class AccountManager
    {
        public const string AccountsFile = "accounts.json";
        public const string TransfersFile = "account-transfers.json";
        public const int MaxNameLength = 60;

        public static AccountManager Instance { get; } = new AccountManager(DataPaths.Folder);

        private readonly JsonListStore<Account> _accounts;
        private readonly JsonListStore<AccountTransfer> _transfers;

        public AccountManager(string folder)
        {
            _accounts = new JsonListStore<Account>(Path.Combine(folder, AccountsFile), "Accounts", AccountFromRecord, a => a.Id, (a, id) => a.Id = id);
            _transfers = new JsonListStore<AccountTransfer>(Path.Combine(folder, TransfersFile), "Transfers", TransferFromRecord, t => t.Id, (t, id) => t.Id = id);
        }

        public ObservableCollection<Account> Accounts => _accounts.Items;
        public ObservableCollection<AccountTransfer> Transfers => _transfers.Items;

        /// <summary>The last worked-out movements of every account (see Finance.Refresh).</summary>
        public List<AccountMovement> Movements { get; private set; } = new List<AccountMovement>();

        public void EnsureLoaded()
        {
            _accounts.EnsureLoaded();
            _transfers.EnsureLoaded();
        }

        /// <summary>Open (not archived) accounts, for pickers.</summary>
        public IEnumerable<Account> Active => Accounts.Where(a => !a.IsArchived).OrderBy(a => a.Type).ThenBy(a => a.Name);

        public Account Find(int? id) => id.HasValue ? _accounts.Find(id.Value) : null;

        private static Account AccountFromRecord(JObject r) => new Account
        {
            Id = JsonDataFile.Int(r, "Id") ?? 0,
            Name = JsonDataFile.Str(r, "Name"),
            Type = RecordParse.Enum(JsonDataFile.Find(r, "Type", "Kind"), AccountType.Other),
            OpeningBalance = JsonDataFile.Dec(r, "OpeningBalance", "StartingBalance", "Balance"),
            OpeningDate = (JsonDataFile.Date(r, "OpeningDate", "StartDate") ?? DateTime.Today).Date,
            IsArchived = JsonDataFile.Find(r, "IsArchived", "Archived")?.Type == JTokenType.Boolean && (bool)JsonDataFile.Find(r, "IsArchived", "Archived"),
            Notes = JsonDataFile.Str(r, "Notes", "Note"),
            LinkedGoalId = RecordParse.PositiveInt(r, "LinkedGoalId", "SavingsGoalId", "GoalId"),
            LinkedDebtId = RecordParse.PositiveInt(r, "LinkedDebtId", "DebtId")
        };

        private static AccountTransfer TransferFromRecord(JObject r) => new AccountTransfer
        {
            Id = JsonDataFile.Int(r, "Id") ?? 0,
            Date = (JsonDataFile.Date(r, "Date") ?? DateTime.Today).Date,
            FromAccountId = RecordParse.PositiveInt(r, "FromAccountId", "From"),
            ToAccountId = RecordParse.PositiveInt(r, "ToAccountId", "To"),
            Amount = JsonDataFile.Dec(r, "Amount"),
            Fee = JsonDataFile.Dec(r, "Fee"),
            Note = JsonDataFile.Str(r, "Note", "Notes")
        };

        // ---------------------------------------------------------------- accounts

        public Account AddAccount(Account details)
        {
            var error = ValidateAccount(details, null);
            if (error != null) throw new ArgumentException(error);
            var account = new Account();
            account.CopyDetailsFrom(NormalizeAccount(details));
            account.Balance = account.OpeningBalance;
            return _accounts.Add(account);
        }

        public void UpdateAccount(Account target, Account details)
        {
            if (target == null || !Accounts.Contains(target)) throw new InvalidOperationException("That account no longer exists.");
            var error = ValidateAccount(details, target);
            if (error != null) throw new ArgumentException(error);
            var backup = target.Clone();
            var normalized = NormalizeAccount(details);
            _accounts.Commit(() => target.CopyDetailsFrom(normalized), () => target.CopyDetailsFrom(backup));
        }

        /// <summary>Only accounts nothing is linked to can be deleted - otherwise archive them.</summary>
        public void DeleteAccount(Account account)
        {
            if (account == null) return;
            if (account.MovementCount > 0 || Transfers.Any(t => t.FromAccountId == account.Id || t.ToAccountId == account.Id))
                throw new InvalidOperationException($"{account.Name} has {account.MovementCount} linked record(s), so its history would be lost. Close (archive) it instead.");
            _accounts.Remove(account);
        }

        public void SetArchived(Account account, bool archived)
        {
            var details = account.Clone();
            details.IsArchived = archived;
            UpdateAccount(account, details);
        }

        /// <summary>Checks the account form and says what is wrong (code + argument), or <see cref="AccountError.None"/>.</summary>
        public AccountIssue CheckAccount(Account d, Account editing)
        {
            if (d == null) return new AccountIssue(AccountError.NothingToSave);
            var name = (d.Name ?? string.Empty).Trim();
            if (name.Length == 0) return new AccountIssue(AccountError.NameRequired);
            if (name.Length > MaxNameLength) return new AccountIssue(AccountError.NameTooLong, MaxNameLength);
            if (Accounts.Any(a => !ReferenceEquals(a, editing) && string.Equals(a.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                return new AccountIssue(AccountError.NameTaken, name);
            if (d.OpeningDate == default) return new AccountIssue(AccountError.DateMissing);
            return default;
        }

        /// <summary>Developer-facing English text for an issue.</summary>
        public static string Describe(AccountIssue issue)
        {
            switch (issue.Error)
            {
                case AccountError.None: return null;
                case AccountError.NothingToSave: return "Nothing to save.";
                case AccountError.NameRequired: return "Give it a name, e.g. \"Wallet\", \"BPI Savings\" or \"GCash\".";
                case AccountError.NameTooLong: return $"Name can be at most {issue.Arg} characters.";
                case AccountError.NameTaken: return $"There's already an account called \"{issue.Arg}\".";
                case AccountError.DateMissing: return "Pick the date of the starting balance.";
                default: return "Invalid account.";
            }
        }

        public string ValidateAccount(Account d, Account editing) => Describe(CheckAccount(d, editing));

        /// <summary>Does <paramref name="account"/> pass the Find choices? (The grid's filter.)</summary>
        public static bool Matches(Account account, AccountFilter filter)
        {
            if (account == null) return false;
            filter ??= AccountFilter.None;

            if (filter.Status == AccountStatusFilter.Open && account.IsArchived) return false;
            if (filter.Status == AccountStatusFilter.Closed && !account.IsArchived) return false;
            if (filter.Type.HasValue && account.Type != filter.Type.Value) return false;
            if (filter.Link.HasValue && account.LinkKind != filter.Link.Value) return false;

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(account.Name, search) || Has(account.Notes, search) || Has(account.DisplayId, search)
                || Has(account.TypeLabel, search) || Has(account.LinkLabel, search);
        }

        /// <summary>Footer numbers over the accounts shown (money counts the open ones).</summary>
        public AccountSummary Summarize(IReadOnlyCollection<Account> visible)
        {
            var open = visible.Where(a => !a.IsArchived).ToList();
            return new AccountSummary(
                Total: Accounts.Count,
                Shown: visible.Count,
                Open: open.Count,
                Closed: visible.Count - open.Count,
                Balance: open.Sum(a => a.Balance),
                SavingsLinked: open.Where(a => a.LinkKind == AccountLinkKind.Savings).Sum(a => a.Balance),
                DebtLinked: open.Where(a => a.LinkKind == AccountLinkKind.Debt).Sum(a => a.Balance));
        }

        /// <summary>The grid (and the selected account's history) as an export document; <paramref name="text"/> translates a <c>Str_Account_*</c> key.</summary>
        public ExportDocument BuildExport(IReadOnlyList<Account> rows, Account selected, string scope, Func<string, string> text)
        {
            var doc = new ExportDocument
            {
                Title = text("Str_Account_ExportTitle"),
                Subtitle = scope + "  ·  " + CoinTrace.WPF.View.ExportHelper.ShownText(rows.Count, Accounts.Count, text("Str_Account_ExportNoun"))
            };
            var t = doc.AddSection(text("Str_Account_ExportAccounts"));
            t.AddColumn(text("Str_Account_ColAccount"), ExportKind.Text, 1.5).AddColumn(text("Str_Account_ColType"), ExportKind.Text, 1)
             .AddColumn(text("Str_Account_ExpStarted"), ExportKind.Money, 1).AddColumn(text("Str_Account_ColBalance"), ExportKind.Money, 1)
             .AddColumn(text("Str_Account_ColConnected"), ExportKind.Text, 1.3).AddColumn(text("Str_Account_ColRecords"), ExportKind.Number, 0.7)
             .AddColumn(text("Str_Account_ColStatus"), ExportKind.Text, 0.7);
            foreach (var a in rows)
                t.AddRow(a.Name, a.TypeLabel, a.OpeningBalance, a.Balance, a.LinkLabel, a.MovementCount, a.StatusLabel);
            t.Totals = new object[] { text("Str_Account_ExportTotal"), null, null, rows.Where(a => !a.IsArchived).Sum(a => a.Balance), null, null, null };

            if (selected != null)
            {
                var h = doc.AddSection(text("Str_Account_ExportHistory").Replace("{0}", selected.Name));
                h.AddColumn(text("Str_Account_ColDate"), ExportKind.Date, 0.9).AddColumn(text("Str_Account_ColWhat"), ExportKind.Text, 2)
                 .AddColumn(text("Str_Account_ColDetail"), ExportKind.Text, 1.3).AddColumn(text("Str_Account_ColKind"), ExportKind.Text, 1)
                 .AddColumn(text("Str_Account_ColAmount"), ExportKind.Money, 1).AddColumn(text("Str_Account_ColBalance"), ExportKind.Money, 1);
                foreach (var m in FinanceLedger.History(selected, Movements))
                    h.AddRow(m.Date, m.Description, m.Detail, m.SourceLabel, m.Amount, m.BalanceAfter);
            }
            return doc;
        }

        private static Account NormalizeAccount(Account d) => new Account
        {
            Name = (d.Name ?? string.Empty).Trim(),
            Type = d.Type,
            OpeningBalance = Math.Round(d.OpeningBalance, 2),
            OpeningDate = d.OpeningDate.Date,
            IsArchived = d.IsArchived,
            Notes = (d.Notes ?? string.Empty).Trim(),
            LinkedGoalId = d.LinkedGoalId,
            LinkedDebtId = d.LinkedGoalId.HasValue ? null : d.LinkedDebtId   // one link at most
        };

        /// <summary>The account connected to a savings goal, if any (open accounts first).</summary>
        public Account ForGoal(int goalId) => Accounts.Where(a => a.LinkedGoalId == goalId).OrderBy(a => a.IsArchived).FirstOrDefault();

        /// <summary>The account connected to a debt, if any (open accounts first).</summary>
        public Account ForDebt(int debtId) => Accounts.Where(a => a.LinkedDebtId == debtId).OrderBy(a => a.IsArchived).FirstOrDefault();

        // ---------------------------------------------------------------- transfers / adjustments

        public AccountTransfer AddTransfer(AccountTransfer details)
        {
            var error = ValidateTransfer(details);
            if (error != null) throw new ArgumentException(error);
            var t = new AccountTransfer();
            t.CopyDetailsFrom(NormalizeTransfer(details));
            return _transfers.Add(t);
        }

        public void UpdateTransfer(AccountTransfer target, AccountTransfer details)
        {
            if (target == null || !Transfers.Contains(target)) throw new InvalidOperationException("That transfer no longer exists.");
            var error = ValidateTransfer(details);
            if (error != null) throw new ArgumentException(error);
            var backup = target.Clone();
            var normalized = NormalizeTransfer(details);
            _transfers.Commit(() => target.CopyDetailsFrom(normalized), () => target.CopyDetailsFrom(backup));
        }

        public void DeleteTransfer(AccountTransfer t) => _transfers.Remove(t);

        public const int MaxTransferNoteLength = 200;

        /// <summary>Checks the transfer form and says what is wrong (code + argument), or <see cref="TransferError.None"/>.</summary>
        public TransferIssue CheckTransfer(AccountTransfer d)
        {
            if (d == null) return new TransferIssue(TransferError.NothingToSave);
            if (!d.FromAccountId.HasValue && !d.ToAccountId.HasValue) return new TransferIssue(TransferError.PickAccount);
            if (d.FromAccountId.HasValue && Find(d.FromAccountId) == null) return new TransferIssue(TransferError.FromMissing);
            if (d.ToAccountId.HasValue && Find(d.ToAccountId) == null) return new TransferIssue(TransferError.ToMissing);
            if (d.FromAccountId.HasValue && d.FromAccountId == d.ToAccountId) return new TransferIssue(TransferError.SameAccount);
            if (d.Amount <= 0m) return new TransferIssue(TransferError.AmountRequired);
            if (d.Fee < 0m) return new TransferIssue(TransferError.FeeNegative);
            if (d.Date == default) return new TransferIssue(TransferError.DateMissing);
            if (d.Date.Date > DateTime.Today) return new TransferIssue(TransferError.DateFuture);
            if ((d.Note ?? string.Empty).Trim().Length > MaxTransferNoteLength) return new TransferIssue(TransferError.NoteTooLong, MaxTransferNoteLength);
            return default;
        }

        /// <summary>Developer-facing English text for an issue.</summary>
        public static string Describe(TransferIssue issue)
        {
            switch (issue.Error)
            {
                case TransferError.None: return null;
                case TransferError.NothingToSave: return "Nothing to save.";
                case TransferError.PickAccount: return "Pick an account.";
                case TransferError.FromMissing: return "The \"from\" account no longer exists.";
                case TransferError.ToMissing: return "The \"to\" account no longer exists.";
                case TransferError.SameAccount: return "Pick two different accounts.";
                case TransferError.AmountRequired: return "Amount must be more than 0.";
                case TransferError.FeeNegative: return "The fee can't be negative.";
                case TransferError.DateMissing: return "Pick the date.";
                case TransferError.DateFuture: return "The date can't be in the future.";
                case TransferError.NoteTooLong: return $"Note can be at most {issue.Arg} characters.";
                default: return "Invalid transfer.";
            }
        }

        public string ValidateTransfer(AccountTransfer d) => Describe(CheckTransfer(d));

        private static AccountTransfer NormalizeTransfer(AccountTransfer d) => new AccountTransfer
        {
            Date = d.Date.Date,
            FromAccountId = d.FromAccountId,
            ToAccountId = d.ToAccountId,
            Amount = Math.Round(d.Amount, 2),
            Fee = d.FromAccountId.HasValue ? Math.Round(d.Fee, 2) : 0m,
            Note = (d.Note ?? string.Empty).Trim()
        };

        /// <summary>Recomputes balances from <paramref name="sources"/> (accounts and transfers are filled in here).</summary>
        public void RefreshBalances(LedgerSources sources)
        {
            sources.Accounts = Accounts;
            sources.Transfers = Transfers;
            Movements = FinanceLedger.Movements(sources);
            FinanceLedger.ApplyBalances(Accounts, Movements);
        }

        public decimal TotalBalance => Accounts.Where(a => !a.IsArchived).Sum(a => a.Balance);
    }

    // =====================================================================
    //  Budgets
    // =====================================================================

    /// <summary>Monthly limits per expense category. Storage: budgets.json.</summary>
    public class BudgetManager
    {
        public const string FileName = "budgets.json";
        public static BudgetManager Instance { get; } = new BudgetManager(DataPaths.File(FileName));

        private bool _loaded;
        public string FilePath { get; }
        public List<Budget> Budgets { get; } = new List<Budget>();

        public BudgetManager(string filePath) { FilePath = filePath; }

        public void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            Budgets.Clear();
            var result = JsonDataFile.ReadRecords(FilePath, "Budgets");
            foreach (var r in result.Records)
            {
                var category = RecordParse.Enum(JsonDataFile.Find(r, "Category"), (ExpenseCategory)(-1));
                var limit = JsonDataFile.Dec(r, "MonthlyLimit", "Limit", "Amount");
                if (Enum.IsDefined(typeof(ExpenseCategory), category) && limit > 0m && Budgets.All(b => b.Category != category))
                    Budgets.Add(new Budget { Category = category, MonthlyLimit = limit });
            }
        }

        public decimal LimitFor(ExpenseCategory category) => Budgets.FirstOrDefault(b => b.Category == category)?.MonthlyLimit ?? 0m;

        /// <summary>Sets all limits at once (0 or less removes a category's budget) and saves.</summary>
        public void SetLimits(IDictionary<ExpenseCategory, decimal> limits)
        {
            if (limits.Values.Any(v => v < 0m)) throw new ArgumentException("A budget can't be negative.");
            var backup = Budgets.Select(b => new Budget { Category = b.Category, MonthlyLimit = b.MonthlyLimit }).ToList();
            Budgets.Clear();
            foreach (var kv in limits.Where(kv => kv.Value > 0m).OrderBy(kv => kv.Key))
                Budgets.Add(new Budget { Category = kv.Key, MonthlyLimit = Math.Round(kv.Value, 2) });
            try
            {
                JsonDataFile.WriteAtomic(FilePath, new Dictionary<string, object> { ["Budgets"] = Budgets });
            }
            catch
            {
                Budgets.Clear();
                Budgets.AddRange(backup);
                throw;
            }
        }
    }

    // =====================================================================
    //  Debts
    // =====================================================================

    /// <summary>Debts you owe and their payments / charges. Storage: debts.json, debt-entries.json.</summary>
    public class DebtManager
    {
        public const string DebtsFile = "debts.json";
        public const int MaxNameLength = 80;

        public static DebtManager Instance { get; } = new DebtManager(DataPaths.Folder);

        private readonly JsonListStore<Debt> _debts;
        private readonly JsonListStore<DebtEntry> _entries;

        public DebtManager(string folder)
        {
            _debts = new JsonListStore<Debt>(Path.Combine(folder, DebtsFile), "Debts", DebtFromRecord, d => d.Id, (d, id) => d.Id = id);
            _entries = new JsonListStore<DebtEntry>(Path.Combine(folder, "debt-entries.json"), "Entries", EntryFromRecord, e => e.Id, (e, id) => e.Id = id);
        }

        public ObservableCollection<Debt> Debts => _debts.Items;
        public ObservableCollection<DebtEntry> Entries => _entries.Items;

        public void EnsureLoaded()
        {
            if (_debts.IsLoaded && _entries.IsLoaded) return;
            _debts.EnsureLoaded();
            _entries.EnsureLoaded();
            foreach (var e in Entries) e.Debt = _debts.Find(e.DebtId);
            RefreshBalances();
        }

        public Debt Find(int id) => _debts.Find(id);
        public IEnumerable<DebtEntry> EntriesFor(Debt debt) => debt == null ? Enumerable.Empty<DebtEntry>() : Entries.Where(e => e.DebtId == debt.Id);
        public IEnumerable<Debt> Open => Debts.Where(d => d.Balance > 0m);
        public decimal TotalOwed => Debts.Sum(d => Math.Max(0m, d.Balance));

        private static Debt DebtFromRecord(JObject r) => new Debt
        {
            Id = JsonDataFile.Int(r, "Id") ?? 0,
            Name = JsonDataFile.Str(r, "Name"),
            Lender = JsonDataFile.Str(r, "Lender", "Creditor", "Bank"),
            Kind = RecordParse.Enum(JsonDataFile.Find(r, "Kind", "Type"), DebtKind.Other),
            StartDate = (JsonDataFile.Date(r, "StartDate", "Date") ?? DateTime.Today).Date,
            OpeningBalance = JsonDataFile.Dec(r, "OpeningBalance", "Balance", "Amount"),
            InterestRate = JsonDataFile.Dec(r, "InterestRate", "Apr", "Rate"),
            MinimumPayment = JsonDataFile.Dec(r, "MinimumPayment", "MinPayment"),
            DueDay = JsonDataFile.Int(r, "DueDay") ?? 0,
            Notes = JsonDataFile.Str(r, "Notes", "Note")
        };

        private static DebtEntry EntryFromRecord(JObject r) => new DebtEntry
        {
            Id = JsonDataFile.Int(r, "Id") ?? 0,
            DebtId = JsonDataFile.Int(r, "DebtId") ?? 0,
            Date = (JsonDataFile.Date(r, "Date") ?? DateTime.Today).Date,
            Kind = RecordParse.Enum(JsonDataFile.Find(r, "Kind", "Type"), DebtEntryKind.Payment),
            Amount = Math.Abs(JsonDataFile.Dec(r, "Amount")),
            AccountId = RecordParse.PositiveInt(r, "AccountId"),
            Note = JsonDataFile.Str(r, "Note", "Notes")
        };

        /// <summary>Balance = opening + charges + interest - payments; also total paid and last payment date.</summary>
        public void RefreshBalances()
        {
            var byDebt = Entries.ToLookup(e => e.DebtId);
            foreach (var d in Debts)
            {
                var mine = byDebt[d.Id].ToList();
                d.Balance = d.OpeningBalance + mine.Sum(e => e.SignedAmount);
                d.Paid = mine.Where(e => e.Kind == DebtEntryKind.Payment).Sum(e => e.Amount);
                d.LastPaymentDate = mine.Where(e => e.Kind == DebtEntryKind.Payment).Select(e => (DateTime?)e.Date).Max();
            }
        }

        // ---------------------------------------------------------------- debts

        public Debt AddDebt(Debt details)
        {
            var error = ValidateDebt(details);
            if (error != null) throw new ArgumentException(error);
            var debt = new Debt();
            debt.CopyDetailsFrom(NormalizeDebt(details));
            _debts.Add(debt);
            RefreshBalances();
            return debt;
        }

        public void UpdateDebt(Debt target, Debt details)
        {
            if (target == null || !Debts.Contains(target)) throw new InvalidOperationException("That debt no longer exists.");
            var error = ValidateDebt(details);
            if (error != null) throw new ArgumentException(error);
            var backup = target.Clone();
            var normalized = NormalizeDebt(details);
            _debts.Commit(() => target.CopyDetailsFrom(normalized), () => target.CopyDetailsFrom(backup));
            RefreshBalances();
        }

        /// <summary>Removes a debt and its whole history.</summary>
        public void DeleteDebt(Debt debt)
        {
            if (debt == null) return;
            var removed = EntriesFor(debt).ToList();
            foreach (var e in removed) Entries.Remove(e);
            try
            {
                if (removed.Count > 0) _entries.Save();
                _debts.Remove(debt);
            }
            catch
            {
                foreach (var e in removed) Entries.Add(e);
                try { _entries.Save(); } catch { /* best effort */ }
                throw;
            }
            RefreshBalances();
        }

        /// <summary>Checks the debt form and says what is wrong (code + argument), or <see cref="DebtError.None"/>.</summary>
        public DebtIssue CheckDebt(Debt d)
        {
            if (d == null) return new DebtIssue(DebtError.NothingToSave);
            var name = (d.Name ?? string.Empty).Trim();
            if (name.Length == 0) return new DebtIssue(DebtError.NameRequired);
            if (name.Length > MaxNameLength) return new DebtIssue(DebtError.NameTooLong, MaxNameLength);
            if (d.OpeningBalance < 0m) return new DebtIssue(DebtError.BalanceNegative);
            if (d.InterestRate < 0m || d.InterestRate > 200m) return new DebtIssue(DebtError.RateRange);
            if (d.MinimumPayment < 0m) return new DebtIssue(DebtError.MinimumNegative);
            if (d.DueDay < 0 || d.DueDay > 31) return new DebtIssue(DebtError.DueDayRange);
            if (d.StartDate == default) return new DebtIssue(DebtError.DateMissing);
            if (d.StartDate.Date > DateTime.Today) return new DebtIssue(DebtError.DateFuture);
            return default;
        }

        /// <summary>Developer-facing English text for an issue.</summary>
        public static string Describe(DebtIssue issue)
        {
            switch (issue.Error)
            {
                case DebtError.None: return null;
                case DebtError.NothingToSave: return Loc.Get("Str_DebtVal_NothingToSave");
                case DebtError.NameRequired: return Loc.Get("Str_DebtVal_NameRequired");
                case DebtError.NameTooLong: return Loc.Format("Str_DebtVal_NameTooLong", issue.Arg);
                case DebtError.BalanceNegative: return Loc.Get("Str_DebtVal_BalanceNegative");
                case DebtError.RateRange: return Loc.Get("Str_DebtVal_RateRange");
                case DebtError.MinimumNegative: return Loc.Get("Str_DebtVal_MinimumNegative");
                case DebtError.DueDayRange: return Loc.Get("Str_DebtVal_DueDayRange");
                case DebtError.DateMissing: return Loc.Get("Str_DebtVal_DateMissing");
                case DebtError.DateFuture: return Loc.Get("Str_DebtVal_DateFuture");
                default: return "Invalid debt.";
            }
        }

        public string ValidateDebt(Debt d) => Describe(CheckDebt(d));

        /// <summary>Does <paramref name="debt"/> pass the Find choices? (The grid's filter.)</summary>
        public static bool Matches(Debt debt, DebtFilter filter)
        {
            if (debt == null) return false;
            filter ??= DebtFilter.None;

            if (filter.Kind.HasValue && debt.Kind != filter.Kind.Value) return false;
            switch (filter.Status)
            {
                case DebtStatusFilter.StillOwed: if (debt.IsPaidOff) return false; break;
                case DebtStatusFilter.DueSoon: if (debt.Status != DebtStatus.DueSoon) return false; break;
                case DebtStatusFilter.PaidOff: if (!debt.IsPaidOff) return false; break;
            }

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(debt.Name, search) || Has(debt.Lender, search) || Has(debt.Notes, search)
                || Has(debt.DisplayId, search) || Has(debt.KindLabel, search);
        }

        /// <summary>Footer numbers over the debts shown.</summary>
        public DebtSummary Summarize(IReadOnlyCollection<Debt> visible, DateTime? now = null)
        {
            var today = (now ?? DateTime.Today).Date;
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var ids = new HashSet<int>(visible.Select(d => d.Id));
            var open = visible.Where(d => !d.IsPaidOff).ToList();
            return new DebtSummary(
                Total: Debts.Count,
                Shown: visible.Count,
                StillOwed: open.Count,
                PaidOff: visible.Count - open.Count,
                Owed: open.Sum(d => d.Balance),
                Minimums: open.Sum(d => d.MinimumPayment),
                PaidThisMonth: Entries.Where(e => e.Kind == DebtEntryKind.Payment && e.Date >= monthStart && ids.Contains(e.DebtId)).Sum(e => e.Amount),
                PaidTotal: visible.Sum(d => d.Paid));
        }

        /// <summary>
        /// The grid plus both payoff plans as an export document; <paramref name="text"/> translates a
        /// <c>Str_Debt_*</c> key. <paramref name="extra"/> is the planner's extra amount per month.
        /// </summary>
        public ExportDocument BuildExport(IReadOnlyList<Debt> rows, decimal extra, string scope, Func<string, string> text)
        {
            var doc = new ExportDocument
            {
                Title = text("Str_Debt_ExportTitle"),
                Subtitle = scope + "  ·  " + CoinTrace.WPF.View.ExportHelper.ShownText(rows.Count, Debts.Count, text("Str_Debt_ExportNoun"))
            };
            var t = doc.AddSection(text("Str_Debt_ExportDebts"));
            t.AddColumn(text("Str_Debt_ColDebt"), ExportKind.Text, 1.5).AddColumn(text("Str_Debt_ColType"), ExportKind.Text, 1)
             .AddColumn(text("Str_Debt_ColLender"), ExportKind.Text, 1.1).AddColumn(text("Str_Debt_ColBalance"), ExportKind.Money, 1)
             .AddColumn(text("Str_Debt_ColInterest"), ExportKind.Percent, 0.7).AddColumn(text("Str_Debt_ColMinimum"), ExportKind.Money, 0.9)
             .AddColumn(text("Str_Debt_ColNextDue"), ExportKind.Date, 0.9).AddColumn(text("Str_Debt_ColPaidSoFar"), ExportKind.Money, 1);
            foreach (var d in rows)
                t.AddRow(d.Name, d.KindLabel, d.Lender, d.Balance, d.InterestRate, d.MinimumPayment, d.NextDueDate, d.Paid);
            t.Totals = new object[] { text("Str_Debt_ExportTotal"), null, null, rows.Sum(d => Math.Max(0m, d.Balance)), null,
                rows.Where(d => !d.IsPaidOff).Sum(d => d.MinimumPayment), null, rows.Sum(d => d.Paid) };

            var open = Open.ToList();
            if (open.Count > 0)
            {
                foreach (var strategy in new[] { PayoffStrategy.Avalanche, PayoffStrategy.Snowball })
                {
                    var plan = DebtPlanner.Simulate(open, extra, strategy, DateTime.Today);
                    var s = doc.AddSection(string.Format(text(strategy == PayoffStrategy.Avalanche ? "Str_Debt_ExportPlanAval" : "Str_Debt_ExportPlanSnow"), Fmt.Money(plan.MonthlyBudget)));
                    s.AddColumn("#", ExportKind.Number, 0.4).AddColumn(text("Str_Debt_ColDebt"), ExportKind.Text, 1.6)
                     .AddColumn(text("Str_Debt_ExpPaidOff"), ExportKind.Text, 1).AddColumn(text("Str_Debt_ExpInterestPaid"), ExportKind.Money, 1);
                    foreach (var r in plan.Debts)
                        s.AddRow(r.Order, r.Debt.Name, r.PaidOffDate?.ToString("MMM yyyy") ?? "-", r.InterestPaid);
                    s.Totals = new object[] { null,
                        plan.Finishes ? string.Format(text("Str_Debt_ExportDebtFree"), plan.DebtFreeDate?.ToString("MMMM yyyy")) : text("Str_Debt_ExportNoFinish"),
                        null, plan.TotalInterest };
                }
            }
            return doc;
        }
        private static Debt NormalizeDebt(Debt d) => new Debt
        {
            Name = (d.Name ?? string.Empty).Trim(),
            Lender = (d.Lender ?? string.Empty).Trim(),
            Kind = d.Kind,
            StartDate = d.StartDate.Date,
            OpeningBalance = Math.Round(d.OpeningBalance, 2),
            InterestRate = Math.Round(d.InterestRate, 2),
            MinimumPayment = Math.Round(d.MinimumPayment, 2),
            DueDay = d.DueDay,
            Notes = (d.Notes ?? string.Empty).Trim()
        };

        // ---------------------------------------------------------------- entries

        public DebtEntry AddEntry(DebtEntry details)
        {
            var error = ValidateEntry(details, null);
            if (error != null) throw new ArgumentException(error);
            var e = new DebtEntry();
            e.CopyDetailsFrom(NormalizeEntry(details));
            _entries.Add(e);
            RefreshBalances();
            return e;
        }

        public void UpdateEntry(DebtEntry target, DebtEntry details)
        {
            if (target == null || !Entries.Contains(target)) throw new InvalidOperationException("That entry no longer exists.");
            var error = ValidateEntry(details, target);
            if (error != null) throw new ArgumentException(error);
            var backup = target.Clone();
            var normalized = NormalizeEntry(details);
            _entries.Commit(() => target.CopyDetailsFrom(normalized), () => target.CopyDetailsFrom(backup));
            RefreshBalances();
        }

        public void DeleteEntry(DebtEntry entry)
        {
            _entries.Remove(entry);
            RefreshBalances();
        }

        /// <summary>What's owed on <paramref name="debt"/>, counting the entry being edited as not there.</summary>
        public decimal BalanceExcluding(Debt debt, DebtEntry editing)
            => debt == null ? 0m : debt.Balance - (editing != null && editing.DebtId == debt.Id ? editing.SignedAmount : 0m);

        public const int MaxEntryNoteLength = 200;

        /// <summary>Checks the payment / charge / interest form and says what is wrong, or <see cref="DebtEntryError.None"/>.</summary>
        public DebtEntryIssue CheckEntry(DebtEntry d, DebtEntry editing)
        {
            if (d == null) return new DebtEntryIssue(DebtEntryError.NothingToSave);
            var debt = Find(d.DebtId);
            if (debt == null) return new DebtEntryIssue(DebtEntryError.PickDebt);
            if (d.Amount <= 0m) return new DebtEntryIssue(DebtEntryError.AmountRequired);
            if (d.Date == default) return new DebtEntryIssue(DebtEntryError.DateMissing);
            if (d.Date.Date > DateTime.Today) return new DebtEntryIssue(DebtEntryError.DateFuture);
            if (d.Date.Date < debt.StartDate) return new DebtEntryIssue(DebtEntryError.DateBeforeStart, debt.StartDate);
            if (d.Kind == DebtEntryKind.Payment)
            {
                var owed = BalanceExcluding(debt, editing);
                if (owed <= 0m) return new DebtEntryIssue(DebtEntryError.AlreadyPaid, debt.Name);
                if (d.Amount > owed) return new DebtEntryIssue(DebtEntryError.AmountTooHigh, owed, debt.Name);
            }
            if ((d.Note ?? string.Empty).Trim().Length > MaxEntryNoteLength) return new DebtEntryIssue(DebtEntryError.NoteTooLong, MaxEntryNoteLength);
            return default;
        }

        /// <summary>Developer-facing English text for an issue.</summary>
        public static string Describe(DebtEntryIssue issue)
        {
            switch (issue.Error)
            {
                case DebtEntryError.None: return null;
                case DebtEntryError.NothingToSave: return "Nothing to save.";
                case DebtEntryError.PickDebt: return "Pick a debt.";
                case DebtEntryError.AmountRequired: return "Amount must be more than 0.";
                case DebtEntryError.DateMissing: return "Pick the date.";
                case DebtEntryError.DateFuture: return "The date can't be in the future.";
                case DebtEntryError.DateBeforeStart: return $"The date can't be before the debt's starting balance ({Fmt.Date((DateTime)issue.Arg)}).";
                case DebtEntryError.AlreadyPaid: return $"{issue.Arg} is already paid off.";
                case DebtEntryError.AmountTooHigh: return $"That's more than what's owed on {issue.Arg2} ({Fmt.Money((decimal)issue.Arg)}).";
                case DebtEntryError.NoteTooLong: return $"Note can be at most {issue.Arg} characters.";
                default: return "Invalid entry.";
            }
        }

        public string ValidateEntry(DebtEntry d, DebtEntry editing) => Describe(CheckEntry(d, editing));
        private DebtEntry NormalizeEntry(DebtEntry d) => new DebtEntry
        {
            DebtId = d.DebtId,
            Debt = Find(d.DebtId),
            Date = d.Date.Date,
            Kind = d.Kind,
            Amount = Math.Round(d.Amount, 2),
            AccountId = d.Kind == DebtEntryKind.Interest ? null : d.AccountId,
            Note = (d.Note ?? string.Empty).Trim()
        };
    }

    // =====================================================================
    //  Net worth history
    // =====================================================================

    /// <summary>One snapshot per month (the latest value in the month is kept). Storage: networth-history.json.</summary>
    public class NetWorthHistory
    {
        public const string FileName = "networth-history.json";
        public static NetWorthHistory Instance { get; } = new NetWorthHistory(DataPaths.File(FileName));

        private bool _loaded;
        public string FilePath { get; }
        public List<NetWorthSnapshot> Snapshots { get; } = new List<NetWorthSnapshot>();

        public NetWorthHistory(string filePath) { FilePath = filePath; }

        public void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            Snapshots.Clear();
            foreach (var r in JsonDataFile.ReadRecords(FilePath, "Snapshots").Records)
            {
                var month = JsonDataFile.Date(r, "Month");
                if (!month.HasValue) continue;
                var m = new DateTime(month.Value.Year, month.Value.Month, 1);
                if (Snapshots.Any(s => s.Month == m)) continue;
                Snapshots.Add(new NetWorthSnapshot
                {
                    Month = m,
                    TakenAt = JsonDataFile.Date(r, "TakenAt") ?? m,
                    Accounts = JsonDataFile.Dec(r, "Accounts"),
                    Savings = JsonDataFile.Dec(r, "Savings"),
                    LentOut = JsonDataFile.Dec(r, "LentOut"),
                    Debts = JsonDataFile.Dec(r, "Debts"),
                    NegativeAccounts = JsonDataFile.Dec(r, "NegativeAccounts")
                });
            }
            Snapshots.Sort((a, b) => a.Month.CompareTo(b.Month));
        }

        /// <summary>Records <paramref name="breakdown"/> as this month's snapshot (replacing an earlier one this month). Returns false if saving failed.</summary>
        public bool Record(NetWorthBreakdown breakdown, DateTime now)
        {
            EnsureLoaded();
            var snap = NetWorthCalculator.Snapshot(breakdown, now);
            int index = Snapshots.FindIndex(s => s.Month == snap.Month);
            var previous = index >= 0 ? Snapshots[index] : null;
            if (index >= 0) Snapshots[index] = snap;
            else { Snapshots.Add(snap); Snapshots.Sort((a, b) => a.Month.CompareTo(b.Month)); }

            try
            {
                JsonDataFile.WriteAtomic(FilePath, new Dictionary<string, object> { ["Snapshots"] = Snapshots });
                return true;
            }
            catch (Exception ex)
            {
                if (previous != null) Snapshots[Snapshots.FindIndex(s => s.Month == snap.Month)] = previous;
                else Snapshots.Remove(snap);
                System.Diagnostics.Debug.WriteLine($"[NetWorthHistory] Couldn't save: {ex.Message}");
                return false;
            }
        }
    }

    // =====================================================================
    //  Finance - one call that brings everything up to date
    // =====================================================================

    /// <summary>
    /// Loads whatever isn't loaded yet and recomputes the numbers that depend on
    /// several files: account balances, debt balances, net worth. Pages that show
    /// any of these call <see cref="Refresh"/> when they're shown. Load problems are
    /// collected in <see cref="LastErrors"/> instead of stopping the page.
    /// </summary>
    public static class Finance
    {
        public static List<string> LastErrors { get; } = new List<string>();

        public static NetWorthBreakdown Refresh()
        {
            LastErrors.Clear();
            void Try(string what, Action load)
            {
                try { load(); }
                catch (Exception ex) { LastErrors.Add($"{what}: {ex.Message}"); }
            }

            Try("Loans", () => DepositManager.Instance.EnsureLoaded());
            Try("Expenses", () => ExpenseManager.Instance.EnsureLoaded());
            Try("Savings", () => SavingsManager.Instance.EnsureLoaded());
            Try("Income", () => IncomeManager.Instance.EnsureLoaded());
            Try("Accounts", () => AccountManager.Instance.EnsureLoaded());
            Try("Debts", () => DebtManager.Instance.EnsureLoaded());

            DepositManager.Instance.RefreshIfDayChanged();
            DebtManager.Instance.RefreshBalances();
            AccountManager.Instance.RefreshBalances(new LedgerSources
            {
                Incomes = IncomeManager.Instance.Incomes,
                Expenses = ExpenseManager.Instance.Expenses,
                Loans = LoanManager.Instance.Loans,
                Deposits = DepositManager.Instance.Deposits,
                SavingsEntries = SavingsManager.Instance.Entries,
                DebtEntries = DebtManager.Instance.Entries
            });

            return NetWorthCalculator.Compute(AccountManager.Instance.Accounts, SavingsManager.Instance.Goals,
                                              LoanManager.Instance.Loans, DebtManager.Instance.Debts);
        }

        /// <summary>Refreshes and records this month's net worth snapshot. Never throws (runs at start-up).</summary>
        public static void RecordMonthlySnapshot()
        {
            try
            {
                var breakdown = Refresh();
                bool anything = AccountManager.Instance.Accounts.Count > 0 || DebtManager.Instance.Debts.Count > 0
                                || SavingsManager.Instance.Goals.Count > 0 || LoanManager.Instance.Loans.Count > 0;
                if (anything && LastErrors.Count == 0)
                    NetWorthHistory.Instance.Record(breakdown, DateTime.Now);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Finance] Snapshot failed: {ex.Message}");
            }
        }
    }
}
