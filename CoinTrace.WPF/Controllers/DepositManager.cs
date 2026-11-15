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
    /// Owns the deposit list - every payment received on a loan.
    ///
    /// A deposit changes two files: deposits.json (the history) and
    /// loans.json (the loan's running AmountPaid). Both are written on every
    /// change; if either write fails, memory is rolled back and the deposits
    /// file is re-saved, so the two never disagree.
    ///
    /// Storage: %AppData%\CoinTrace\deposits.json
    /// </summary>
    public class DepositManager
    {
        public const int MaxNoteLength = 500;

        public static DepositManager Instance { get; } = new DepositManager(LoanManager.Instance);

        private readonly LoanManager _loans;
        private int _nextId = 1;
        private bool _isLoaded;

        public ObservableCollection<Deposit> Deposits { get; } = new ObservableCollection<Deposit>();

        public string FilePath { get; }

        public DepositManager(LoanManager loans)
            : this(loans, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CoinTrace",
                "deposits.json"))
        {
        }

        public DepositManager(LoanManager loans, string filePath)
        {
            _loans = loans ?? throw new ArgumentNullException(nameof(loans));
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            _loans.LoansChanged = OnLoansChanged;
        }

        // ================================================================ schedules

        private DateTime _scheduledFor = DateTime.MinValue;

        /// <summary>
        /// A loan was added, edited or removed (or loans were loaded). Schedules need
        /// the payments, so if they aren't loaded yet (e.g. only the Borrowers page
        /// has opened) they're loaded now.
        /// </summary>
        private void OnLoansChanged()
        {
            if (!_isLoaded)
            {
                try
                {
                    Load();   // ends with RefreshSchedules
                }
                catch (Exception ex)
                {
                    // Let the Deposits page (or whoever calls EnsureLoaded next) show the error.
                    _isLoaded = false;
                    System.Diagnostics.Debug.WriteLine($"[DepositManager] Couldn't load deposits for schedules: {ex.Message}");
                }
                return;
            }
            RefreshSchedules();
        }

        /// <summary>
        /// Recomputes every loan's instalments and late fees and every borrower's
        /// reliability (LoanSchedule), then the borrowers' balances.
        /// </summary>
        public void RefreshSchedules() => RefreshSchedules(DateTime.Today);

        public void RefreshSchedules(DateTime today)
        {
            LoanSchedule.RefreshAll(_loans.Loans, Deposits, _loans.Borrowers.Borrowers, today);
            _scheduledFor = today.Date;
            _loans.RefreshBorrowerTotals();
        }

        /// <summary>Pages call this when shown: after midnight, payments can become late and fees fall due.</summary>
        public void RefreshIfDayChanged()
        {
            if (_isLoaded && _scheduledFor != DateTime.Today)
                RefreshSchedules();
        }

        // ================================================================ load / save

        /// <summary>Loads borrowers, loans (if needed) and then deposits, the first time only.</summary>
        public void EnsureLoaded()
        {
            _loans.EnsureLoaded();
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            _isLoaded = true;

            Deposits.Clear();
            _nextId = 1;

            var result = JsonDataFile.ReadRecords(FilePath, "Deposits");
            if (result.Format == JsonDataFile.FileFormat.Missing)
            {
                RefreshSchedules();
                return;
            }

            var loaded = result.Records.Select(FromRecord).ToList();
            bool idsRepaired = RepairIds(loaded);

            foreach (var deposit in loaded.OrderBy(d => d.Id))
            {
                deposit.Loan = _loans.FindById(deposit.LoanId);
                Deposits.Add(deposit);
            }

            int maxId = Deposits.Count == 0 ? 0 : Deposits.Max(d => d.Id);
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
                    System.Diagnostics.Debug.WriteLine($"[DepositManager] Couldn't upgrade {FilePath}: {ex.Message}");
                }
            }

            RefreshSchedules();
        }

        public void Save()
        {
            JsonDataFile.WriteAtomic(FilePath, new DepositStore
            {
                NextId = _nextId,
                Deposits = Deposits.ToList()
            });
        }

        private static Deposit FromRecord(JObject record) => new Deposit
        {
            Id = JsonDataFile.Int(record, "Id", "DepositId") is int id && id > 0 ? id : 0,
            LoanId = JsonDataFile.Int(record, "LoanId", "Loan_Id") ?? 0,
            Amount = JsonDataFile.Dec(record, "Amount", "Value", "Payment", "Paid"),
            Date = (JsonDataFile.Date(record, "Date", "DatePaid", "PaidOn", "PaymentDate", "CreatedAt") ?? DateTime.Today).Date,
            Note = JsonDataFile.Str(record, "Note", "Notes", "Remarks", "Comment", "Description"),
            AccountId = JsonDataFile.Int(record, "AccountId")
        };

        private static bool RepairIds(List<Deposit> deposits)
        {
            var seen = new HashSet<int>();
            int next = deposits.Count == 0 ? 1 : Math.Max(1, deposits.Max(d => d.Id) + 1);
            bool changed = false;

            foreach (var deposit in deposits)
            {
                if (deposit.Id <= 0 || !seen.Add(deposit.Id))
                {
                    deposit.Id = next++;
                    seen.Add(deposit.Id);
                    changed = true;
                }
            }

            return changed;
        }

        // ================================================================ CRUD

        /// <summary>Records a new deposit (LoanId, Amount, Date, Note) and adds it to the loan's paid amount.</summary>
        public Deposit Add(Deposit details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIfInvalid(details, editing: null);

            var loan = _loans.FindById(details.LoanId);
            var deposit = new Deposit { Id = _nextId };
            deposit.CopyDetailsFrom(Normalize(details, loan));

            var loanBackup = loan.Clone();

            Deposits.Add(deposit);
            _nextId++;
            ApplyToLoan(loan, +deposit.Amount);

            try
            {
                SaveBoth();
            }
            catch
            {
                Deposits.Remove(deposit);
                _nextId--;
                loan.CopyDetailsFrom(loanBackup);
                TryResave();
                RefreshSchedules();
                throw;
            }

            RefreshSchedules();
            return deposit;
        }

        /// <summary>
        /// Changes a deposit. If the amount or the loan changed, the difference is
        /// moved on the loan(s) too: the old loan gets the old amount back, the new
        /// loan gets the new amount.
        /// </summary>
        public void Update(Deposit target, Deposit details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Deposits.Contains(target))
                throw new InvalidOperationException("That deposit no longer exists.");
            ThrowIfInvalid(details, editing: target);

            var oldLoan = _loans.FindById(target.LoanId);
            var newLoan = _loans.FindById(details.LoanId);

            var depositBackup = target.Clone();
            var oldLoanBackup = oldLoan?.Clone();
            var newLoanBackup = newLoan?.Clone();

            if (oldLoan != null) ApplyToLoan(oldLoan, -target.Amount, excluding: target);
            target.CopyDetailsFrom(Normalize(details, newLoan));
            ApplyToLoan(newLoan, +target.Amount);
            if (oldLoan != null && !ReferenceEquals(oldLoan, newLoan))
                RefreshLastPaymentDate(oldLoan);

            try
            {
                SaveBoth();
            }
            catch
            {
                target.CopyDetailsFrom(depositBackup);
                if (oldLoan != null) oldLoan.CopyDetailsFrom(oldLoanBackup);
                if (newLoan != null) newLoan.CopyDetailsFrom(newLoanBackup);
                TryResave();
                RefreshSchedules();
                throw;
            }

            RefreshSchedules();
        }

        /// <summary>Removes a deposit and takes its amount back off the loan's paid amount.</summary>
        public void Delete(Deposit deposit)
        {
            if (deposit == null) throw new ArgumentNullException(nameof(deposit));

            int index = Deposits.IndexOf(deposit);
            if (index < 0) return;

            var loan = _loans.FindById(deposit.LoanId);
            var loanBackup = loan?.Clone();

            Deposits.RemoveAt(index);
            if (loan != null) ApplyToLoan(loan, -deposit.Amount);

            try
            {
                SaveBoth();
            }
            catch
            {
                Deposits.Insert(index, deposit);
                if (loan != null) loan.CopyDetailsFrom(loanBackup);
                TryResave();
                RefreshSchedules();
                throw;
            }

            RefreshSchedules();
        }

        /// <summary>
        /// Deletes a loan together with all of its deposits (used by the Loans
        /// page's Remove), so no deposit is left pointing at a missing loan.
        /// </summary>
        public void DeleteLoanWithDeposits(Loan loan)
        {
            if (loan == null) throw new ArgumentNullException(nameof(loan));

            var removed = Deposits.Where(d => d.LoanId == loan.Id).ToList();
            foreach (var deposit in removed)
                Deposits.Remove(deposit);

            try
            {
                if (removed.Count > 0)
                    Save();
                _loans.Delete(loan);   // saves loans.json; throws (and restores the loan) on failure
            }
            catch
            {
                foreach (var deposit in removed)
                    Deposits.Add(deposit);
                TryResave();
                RefreshSchedules();
                throw;
            }
        }

        // ================================================================ queries

        public int CountForLoan(Loan loan) => loan == null ? 0 : Deposits.Count(d => d.LoanId == loan.Id);

        /// <summary>
        /// The payment history of one loan, newest first: each payment with how much had been paid after
        /// it and how much was left. The last payment is the newest by date (then by id).
        /// </summary>
        public DepositHistory HistoryFor(Loan loan)
        {
            if (loan == null) return null;

            var payments = Deposits
                .Where(d => d.LoanId == loan.Id && d.Amount > 0m)
                .OrderBy(d => d.Date).ThenBy(d => d.Id)
                .ToList();

            decimal before = Math.Max(0m, loan.AmountPaid - payments.Sum(d => d.Amount));
            decimal running = before;
            var rows = new List<DepositHistoryRow>(payments.Count);
            for (int i = 0; i < payments.Count; i++)
            {
                running += payments[i].Amount;
                rows.Add(new DepositHistoryRow(i + 1, payments[i], running, Math.Max(0m, loan.TotalOwed - running), i == payments.Count - 1));
            }
            rows.Reverse();   // newest first

            return new DepositHistory(loan, rows, payments.Count == 0 ? null : payments[payments.Count - 1],
                loan.AmountPaid, loan.Remaining, before);
        }

        public IEnumerable<Deposit> ForLoan(Loan loan)
            => loan == null ? Enumerable.Empty<Deposit>() : Deposits.Where(d => d.LoanId == loan.Id);

        // ================================================================ validation

        /// <summary>
        /// Checks the deposit form and says what is wrong (code + the value the message
        /// mentions), or <see cref="DepositError.None"/>. <paramref name="editing"/> is the
        /// deposit being changed (its current amount counts as available again), or null.
        /// </summary>
        public DepositIssue Check(Deposit details, Deposit editing = null)
        {
            if (details == null) return new DepositIssue(DepositError.NothingToSave);

            var loan = _loans.FindById(details.LoanId);
            if (loan == null) return new DepositIssue(DepositError.PickLoan);

            if (details.Amount <= 0m) return new DepositIssue(DepositError.AmountRequired);

            decimal available = AvailableFor(loan, editing);
            if (available <= 0m)
                return new DepositIssue(DepositError.AlreadyPaid, loan.DisplayName);
            if (details.Amount > available)
                return new DepositIssue(DepositError.AmountTooHigh, available);

            if (details.Date == default) return new DepositIssue(DepositError.DateMissing);
            if (details.Date.Date > DateTime.Today) return new DepositIssue(DepositError.DateFuture);
            if (details.Date.Date < loan.StartDate.Date)
                return new DepositIssue(DepositError.DateBeforeLoan, loan.StartDate);

            if ((details.Note ?? string.Empty).Trim().Length > MaxNoteLength)
                return new DepositIssue(DepositError.NoteTooLong, MaxNoteLength);

            return default;
        }

        /// <summary>Developer-facing English text for an issue (used by the exceptions Add/Update throw).</summary>
        public static string Describe(DepositIssue issue)
        {
            switch (issue.Error)
            {
                case DepositError.None: return null;
                case DepositError.NothingToSave: return "Nothing to save.";
                case DepositError.PickLoan: return "Pick a loan.";
                case DepositError.AmountRequired: return "Amount must be more than 0.";
                case DepositError.AlreadyPaid: return $"{issue.Arg} is already fully paid.";
                case DepositError.AmountTooHigh: return $"That's more than what's left on this loan ({((decimal)issue.Arg).ToMoney()}).";
                case DepositError.DateMissing: return "Pick the date it was paid.";
                case DepositError.DateFuture: return "The payment date can't be in the future.";
                case DepositError.DateBeforeLoan: return $"The payment date can't be before the loan started ({((DateTime)issue.Arg).ToDateText()}).";
                case DepositError.NoteTooLong: return $"Note can be at most {issue.Arg} characters.";
                default: return "Invalid deposit.";
            }
        }

        /// <summary>English message or null - kept for callers that only need to know if it is valid.</summary>
        public string Validate(Deposit details, Deposit editing = null) => Describe(Check(details, editing));

        // ================================================================ find / summary / export

        /// <summary>Does <paramref name="deposit"/> pass the Find choices? (The grid's filter.)</summary>
        public static bool Matches(Deposit deposit, DepositFilter filter, DateTime? now = null)
        {
            if (deposit == null) return false;
            filter ??= DepositFilter.None;
            var today = (now ?? DateTime.Today).Date;

            switch (filter.Period)
            {
                case DepositPeriod.Today when deposit.Date != today: return false;
                case DepositPeriod.Last7Days when deposit.Date < today.AddDays(-6): return false;
                case DepositPeriod.ThisMonth when deposit.Date.Year != today.Year || deposit.Date.Month != today.Month: return false;
                case DepositPeriod.LastMonth:
                    var lastMonth = today.AddMonths(-1);
                    if (deposit.Date.Year != lastMonth.Year || deposit.Date.Month != lastMonth.Month) return false;
                    break;
                case DepositPeriod.ThisYear when deposit.Date.Year != today.Year: return false;
            }

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(deposit.DisplayId, search)
                || Has(deposit.Note, search)
                || Has(deposit.Loan?.Name, search)
                || Has(deposit.Loan?.DisplayId, search)
                || Has(deposit.Loan?.Borrower?.Name, search)
                || Has(deposit.Loan?.Borrower?.DisplayId, search);
        }

        /// <summary>Numbers for the sidebar summary over the rows that pass the filter.</summary>
        public DepositSummary Summarize(IReadOnlyCollection<Deposit> visible)
        {
            decimal sum = visible.Sum(d => d.Amount);
            return new DepositSummary(
                Total: Deposits.Count,
                Shown: visible.Count,
                Sum: sum,
                Average: visible.Count == 0 ? 0m : Math.Round(sum / visible.Count, 2),
                StillOwed: _loans.TotalOutstanding);
        }

        /// <summary>The grid as an export document; <paramref name="text"/> translates a <c>Str_Deposit_*</c> key.</summary>
        public ExportDocument BuildExport(IReadOnlyList<Deposit> rows, Func<string, string> text)
        {
            var document = new ExportDocument
            {
                Title = text("Str_Deposit_ExportTitle"),
                Subtitle = CoinTrace.WPF.View.ExportHelper.ShownText(rows.Count, Deposits.Count, text("Str_Deposit_ExportNoun"))
            };

            var table = document.AddSection();
            table.AddColumn(text("Str_Deposit_ColId"), ExportKind.Text, 0.6)
                 .AddColumn(text("Str_Deposit_ColDatePaidExport"), ExportKind.Date, 0.9)
                 .AddColumn(text("Str_Deposit_ColLoan"), ExportKind.Text, 1.6)
                 .AddColumn(text("Str_Deposit_ColPerson"), ExportKind.Text, 1.4)
                 .AddColumn(text("Str_Deposit_ColAmount"), ExportKind.Money, 1)
                 .AddColumn(text("Str_Deposit_ColNote"), ExportKind.Text, 2.4);
            foreach (var d in rows)
                table.AddRow(d.DisplayId, d.Date, d.Loan?.DisplayName ?? string.Empty, d.Loan?.Borrower?.Name ?? string.Empty, d.Amount, d.Note);
            table.Totals = new object[] { null, text("Str_Deposit_ExportTotal"), null, null, rows.Sum(d => d.Amount), null };
            return document;
        }

        /// <summary>How much can still be paid on <paramref name="loan"/> - including the deposit being edited, if it's on this loan.</summary>
        public decimal AvailableFor(Loan loan, Deposit editing = null)
        {
            if (loan == null) return 0m;
            decimal available = loan.Remaining;
            if (editing != null && editing.LoanId == loan.Id)
                available += editing.Amount;
            return available;
        }

        private void ThrowIfInvalid(Deposit details, Deposit editing)
        {
            var error = Validate(details, editing);
            if (error != null) throw new ArgumentException(error);
        }

        // ================================================================ helpers

        private static Deposit Normalize(Deposit details, Loan loan) => new Deposit
        {
            LoanId = details.LoanId,
            Loan = loan,
            Amount = Math.Round(details.Amount, 2),
            Date = details.Date.Date,
            Note = (details.Note ?? string.Empty).Trim(),
            AccountId = details.AccountId
        };

        /// <summary>Adds <paramref name="delta"/> to the loan's AmountPaid (never below 0) and updates its last payment date.</summary>
        private void ApplyToLoan(Loan loan, decimal delta, Deposit excluding = null)
        {
            if (loan == null) return;
            loan.AmountPaid = Math.Max(0m, loan.AmountPaid + delta);
            RefreshLastPaymentDate(loan, excluding);
        }

        /// <summary>Last payment date = the newest deposit on the loan (or none, if nothing's paid).</summary>
        private void RefreshLastPaymentDate(Loan loan, Deposit excluding = null)
        {
            var latest = Deposits
                .Where(d => d.LoanId == loan.Id && !ReferenceEquals(d, excluding))
                .Select(d => (DateTime?)d.Date)
                .Max();

            // Keep a date from before deposits were tracked if money was paid then.
            loan.LastPaymentDate = latest ?? (loan.AmountPaid > 0m ? loan.LastPaymentDate : null);
        }

        private void SaveBoth()
        {
            Save();
            _loans.Save();
        }

        /// <summary>After a rollback, write the restored state back so both files match again.</summary>
        private void TryResave()
        {
            try { SaveBoth(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[DepositManager] Re-save after rollback failed: {ex.Message}"); }
        }

        /// <summary>On-disk shape of deposits.json.</summary>
        private class DepositStore
        {
            public int NextId { get; set; } = 1;
            public List<Deposit> Deposits { get; set; } = new List<Deposit>();
        }
    }
}
