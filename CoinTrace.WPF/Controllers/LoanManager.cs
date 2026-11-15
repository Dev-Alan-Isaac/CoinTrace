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
    /// Owns the loan list: loading, adding, editing, recording payments,
    /// deleting and saving. Works the same way as BorrowerManager - every
    /// change is saved immediately and rolled back in memory if the save
    /// fails.
    ///
    /// Each loan stores only its BorrowerId; after loading, this class
    /// points <see cref="Loan.Borrower"/> at the live Borrower object from
    /// BorrowerManager, and keeps each borrower's LoanCount / Balance
    /// up to date for the Borrowers grid.
    ///
    /// Storage: %AppData%\CoinTrace\loans.json
    /// </summary>
    public class LoanManager
    {
        /// <summary>Sanity cap on the rate field, catches typos like 330 instead of 33.</summary>
        public const decimal MaxInterestRate = 1000m;

        public const int MaxNameLength = 100;

        public static LoanManager Instance { get; } = new LoanManager(BorrowerManager.Instance);

        private readonly BorrowerManager _borrowers;
        private int _nextId = 1;
        private bool _isLoaded;

        public ObservableCollection<Loan> Loans { get; } = new ObservableCollection<Loan>();

        public string FilePath { get; }

        /// <summary>
        /// Called after loans are loaded or changed. DepositManager hooks in here to
        /// recompute schedules, late fees and reliability (it has the payments).
        /// </summary>
        public Action LoansChanged { get; set; }

        /// <summary>The borrower list these loans belong to.</summary>
        public BorrowerManager Borrowers => _borrowers;

        public LoanManager(BorrowerManager borrowers)
            : this(borrowers, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CoinTrace",
                "loans.json"))
        {
        }

        public LoanManager(BorrowerManager borrowers, string filePath)
        {
            _borrowers = borrowers ?? throw new ArgumentNullException(nameof(borrowers));
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        }

        // ---------------------------------------------------------------- load / save

        /// <summary>Loads borrowers (if needed) and then loans, the first time only.</summary>
        public void EnsureLoaded()
        {
            _borrowers.EnsureLoaded();
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            _isLoaded = true;

            Loans.Clear();
            _nextId = 1;

            // Raw records first, then built into Loans one field at a time (see
            // JsonDataFile). If the file isn't JSON at all this throws AFTER
            // copying it to a backup, so nothing can be overwritten.
            var result = JsonDataFile.ReadRecords(FilePath, "Loans");

            if (result.Format != JsonDataFile.FileFormat.Missing)
            {
                bool linksRepaired = false;
                var loaded = new List<Loan>();

                foreach (var record in result.Records)
                {
                    loaded.Add(FromRecord(record, out bool relinked));
                    linksRepaired |= relinked;
                }

                bool idsRepaired = RepairIds(loaded);

                foreach (var loan in loaded.OrderBy(l => l.Id))
                {
                    loan.Borrower = _borrowers.FindById(loan.BorrowerId);
                    Loans.Add(loan);
                }

                int maxId = Loans.Count == 0 ? 0 : Loans.Max(l => l.Id);
                _nextId = Math.Max(result.NextId, maxId + 1);

                // Old format, text IDs, or borrower links that had to be translated
                // from GUIDs: rewrite once in the current format.
                if (result.Format == JsonDataFile.FileFormat.Legacy || idsRepaired || linksRepaired)
                    UpgradeFile();
            }

            AfterChange();
        }

        /// <summary>Schedules first (they change Remaining), then the borrower totals.</summary>
        private void AfterChange()
        {
            LoansChanged?.Invoke();
            RefreshBorrowerTotals();
        }

        /// <summary>
        /// Builds a Loan from one raw record, accepting older field names. Never
        /// throws. <paramref name="relinked"/> is true when the borrower link had
        /// to be translated from an old text/GUID ID to the borrower's new number.
        /// </summary>
        private Loan FromRecord(JObject record, out bool relinked)
        {
            relinked = false;

            decimal principal = JsonDataFile.Dec(record, "Principal", "Amount", "LoanAmount", "AmountBorrowed", "Borrowed", "Capital");

            var loan = new Loan
            {
                Principal = principal,
                InterestRate = ReadInterestRate(record, principal),
                AmountPaid = JsonDataFile.Dec(record, "AmountPaid", "Paid", "TotalPaid", "PaidAmount", "Payments"),
                Name = JsonDataFile.Str(record, "Name", "LoanName", "Title", "Label"),
                Priority = ParsePriority(JsonDataFile.Find(record, "Priority", "Importance", "Urgency")),
                StartDate = (JsonDataFile.Date(record, "StartDate", "LoanDate", "Date", "DateBorrowed", "DateIssued", "CreatedAt")
                             ?? DateTime.Today).Date,
                EndDate = JsonDataFile.Date(record, "EndDate", "SuggestedEndDate", "DueDate", "Due", "MaturityDate", "Deadline")?.Date,
                LastPaymentDate = JsonDataFile.Date(record, "LastPaymentDate", "LastPaid", "LastPayment", "DatePaid"),
                Notes = JsonDataFile.Str(record, "Notes", "Note", "Remarks", "Comment", "Description", "Purpose"),
                InstallmentCount = Math.Min(LoanSchedule.MaxInstallments, Math.Max(0, JsonDataFile.Int(record, "InstallmentCount", "Installments", "Instalments", "Terms") ?? 0)),
                Frequency = ParseFrequency(JsonDataFile.Str(record, "Frequency", "PaymentFrequency")),
                FirstDueDate = JsonDataFile.Date(record, "FirstDueDate", "FirstPaymentDate")?.Date,
                LateFee = Math.Max(0m, JsonDataFile.Dec(record, "LateFee", "Penalty")),
                LateFeeGraceDays = Math.Min(LoanSchedule.MaxGraceDays, Math.Max(0, JsonDataFile.Int(record, "LateFeeGraceDays", "GraceDays") ?? 3)),
                AccountId = JsonDataFile.Int(record, "AccountId")
            };

            // Loan's own Id: numbers are kept; GUID/text ones become 0 and get a
            // fresh number in RepairIds (nothing else refers to a loan's ID).
            loan.Id = JsonDataFile.Int(record, "Id", "LoanId") is int id && id > 0 ? id : 0;

            // Link to the borrower - a number, an old GUID, or a nested { "Borrower": { "Id": ... } }.
            var borrowerToken = JsonDataFile.Find(record, "BorrowerId", "Borrower_Id", "ClientId", "CustomerId");
            if (borrowerToken == null && JsonDataFile.Find(record, "Borrower") is JObject nested)
                borrowerToken = JsonDataFile.Find(nested, "Id", "BorrowerId");

            var numericBorrowerId = JsonDataFile.AsInt(borrowerToken);
            if (numericBorrowerId > 0 && _borrowers.FindById(numericBorrowerId.Value) != null)
            {
                loan.BorrowerId = numericBorrowerId.Value;
            }
            else if (borrowerToken != null)
            {
                // Old GUID (or a number that no longer exists): look it up through
                // the IDs borrowers had before the upgrade.
                var match = _borrowers.FindByLegacyId(JsonDataFile.AsString(borrowerToken));
                if (match != null)
                {
                    loan.BorrowerId = match.Id;
                    relinked = true;
                }
                else
                {
                    loan.BorrowerId = numericBorrowerId ?? 0;   // shown as "(unknown borrower)" - fix via Edit
                }
            }

            return loan;
        }

        private static PaymentFrequency ParseFrequency(string text)
            => Enum.TryParse(text, ignoreCase: true, out PaymentFrequency f) && Enum.IsDefined(typeof(PaymentFrequency), f)
                ? f : PaymentFrequency.Monthly;

        /// <summary>"High"/"high"/2, plus synonyms like "urgent" or "normal"; anything unknown = Medium.</summary>
        private static LoanPriority ParsePriority(JToken token)
        {
            var number = JsonDataFile.AsInt(token);
            if (number.HasValue)
                return Enum.IsDefined(typeof(LoanPriority), number.Value) ? (LoanPriority)number.Value : LoanPriority.Medium;

            var text = JsonDataFile.AsString(token);
            if (Enum.TryParse(text, ignoreCase: true, out LoanPriority parsed) && Enum.IsDefined(typeof(LoanPriority), parsed))
                return parsed;

            switch (text.Trim().ToLowerInvariant())
            {
                case "urgent":
                case "critical":
                case "important":
                    return LoanPriority.High;
                case "minor":
                case "lowest":
                    return LoanPriority.Low;
                default:
                    return LoanPriority.Medium;
            }
        }

        /// <summary>
        /// Interest as a percentage. Older files may store it as a percent
        /// ("InterestRate": 33), as an amount ("Interest": 4950), or only as a
        /// total to pay ("Total": 19950) - all three are turned into the rate.
        /// </summary>
        private static decimal ReadInterestRate(JObject record, decimal principal)
        {
            var rateToken = JsonDataFile.Find(record, "InterestRate", "Rate", "InterestPercent", "InterestPercentage");
            if (rateToken != null)
                return JsonDataFile.AsDecimal(rateToken) ?? 0m;

            if (principal <= 0m)
                return JsonDataFile.Dec(record, "Interest");

            // "Interest": 33 is a percent; "Interest": 4950 on a 15,000 loan is an amount.
            var interestToken = JsonDataFile.Find(record, "Interest");
            if (interestToken != null)
            {
                var interest = JsonDataFile.AsDecimal(interestToken) ?? 0m;
                return interest > 100m ? Math.Round(interest / principal * 100m, 4) : interest;
            }

            var total = JsonDataFile.Dec(record, "TotalDue", "Total", "TotalAmount", "TotalToPay", "AmountDue");
            return total > principal ? Math.Round((total - principal) / principal * 100m, 4) : 0m;
        }

        /// <summary>Gives a proper ID to any loan whose ID is missing, negative or duplicated.</summary>
        private static bool RepairIds(List<Loan> loans)
        {
            var seen = new HashSet<int>();
            int next = loans.Count == 0 ? 1 : Math.Max(1, loans.Max(l => l.Id) + 1);
            bool changed = false;

            foreach (var loan in loans)
            {
                if (loan.Id <= 0 || !seen.Add(loan.Id))
                {
                    loan.Id = next++;
                    seen.Add(loan.Id);
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>Saves in the current format, keeping a copy of the old file first.</summary>
        private void UpgradeFile()
        {
            try
            {
                JsonDataFile.BackUp(FilePath, "before-upgrade");
                Save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LoanManager] Couldn't upgrade {FilePath}: {ex.Message}");
            }
        }

        public void Save()
        {
            JsonDataFile.WriteAtomic(FilePath, new LoanStore
            {
                NextId = _nextId,
                Loans = Loans.ToList()
            });
        }

        // ---------------------------------------------------------------- CRUD

        /// <summary>
        /// Creates a loan from <paramref name="details"/> (BorrowerId, Principal,
        /// InterestRate, AmountPaid, Notes) and saves it.
        /// </summary>
        public Loan Add(Loan details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIfInvalid(details);

            var loan = new Loan { Id = _nextId };
            loan.CopyDetailsFrom(Normalize(details));
            if (details.StartDate == default)
                loan.StartDate = DateTime.Today;
            if (loan.AmountPaid > 0 && loan.LastPaymentDate == null)
                loan.LastPaymentDate = DateTime.Today;

            Loans.Add(loan);
            _nextId++;

            try
            {
                Save();
            }
            catch
            {
                Loans.Remove(loan);
                _nextId--;
                throw;
            }

            AfterChange();
            return loan;
        }

        /// <summary>
        /// Copies the editable fields of <paramref name="details"/> onto
        /// <paramref name="target"/> and saves. AmountPaid is NOT editable here -
        /// it only changes through deposits (DepositManager), so it always
        /// matches the payment history.
        /// </summary>
        public void Update(Loan target, Loan details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Loans.Contains(target))
                throw new InvalidOperationException("That loan no longer exists.");

            // Validate as it will actually be saved: with what's really been paid.
            var check = details.Clone();
            check.AmountPaid = target.AmountPaid;
            check.ApplySchedule(target.Schedule, target.LateFees);   // fees already charged count as owed
            var error = Validate(check);
            if (error != null)
            {
                // e.g. lowering the amount below what's already been paid
                if (details.AmountPaid != target.AmountPaid && error.StartsWith("Amount paid"))
                    error = $"{target.AmountPaid.ToMoney()} has already been paid on this loan, so the total to pay can't be less than that.";
                throw new ArgumentException(error);
            }

            var backup = target.Clone();
            var normalized = Normalize(details);
            normalized.AmountPaid = target.AmountPaid;
            normalized.LastPaymentDate = target.LastPaymentDate;

            target.CopyDetailsFrom(normalized);

            try
            {
                Save();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                throw;
            }

            AfterChange();
        }

        public void Delete(Loan loan)
        {
            if (loan == null) throw new ArgumentNullException(nameof(loan));

            int index = Loans.IndexOf(loan);
            if (index < 0) return;

            Loans.RemoveAt(index);

            try
            {
                Save();
            }
            catch
            {
                Loans.Insert(index, loan);
                throw;
            }

            AfterChange();
        }

        // ---------------------------------------------------------------- queries

        public Loan FindById(int id) => Loans.FirstOrDefault(l => l.Id == id);

        public int CountForBorrower(Borrower borrower)
            => borrower == null ? 0 : Loans.Count(l => l.BorrowerId == borrower.Id);

        public decimal TotalLent => Loans.Sum(l => l.Principal);
        public decimal TotalExpected => Loans.Sum(l => l.TotalOwed);
        public decimal TotalCollected => Loans.Sum(l => Math.Min(l.AmountPaid, l.TotalOwed));
        public decimal TotalOutstanding => Loans.Sum(l => l.Remaining);
        public int OverdueCount => Loans.Count(l => l.Status == LoanStatus.Overdue);

        /// <summary>
        /// Recomputes LoanCount and Balance on every borrower. Cheap enough to
        /// run after every change for a personal lending book.
        /// </summary>
        public void RefreshBorrowerTotals()
        {
            var byBorrower = Loans
                .GroupBy(l => l.BorrowerId)
                .ToDictionary(g => g.Key, g => (Count: g.Count(), Balance: g.Sum(l => l.Remaining)));

            foreach (var borrower in _borrowers.Borrowers)
            {
                if (byBorrower.TryGetValue(borrower.Id, out var totals))
                {
                    borrower.LoanCount = totals.Count;
                    borrower.Balance = totals.Balance;
                }
                else
                {
                    borrower.LoanCount = 0;
                    borrower.Balance = 0m;
                }
            }
        }

        // ---------------------------------------------------------------- validation

        /// <summary>
        /// Checks the loan form and says what is wrong (code + the number the message
        /// mentions), or <see cref="LoanError.None"/>. The view translates it.
        /// </summary>
        public LoanIssue Check(Loan details)
        {
            if (details == null) return new LoanIssue(LoanError.NothingToSave);

            if (_borrowers.FindById(details.BorrowerId) == null)
                return new LoanIssue(LoanError.PickBorrower);
            if (details.Principal <= 0m)
                return new LoanIssue(LoanError.PrincipalRequired);
            if (details.InterestRate < 0m)
                return new LoanIssue(LoanError.InterestNegative);
            if (details.InterestRate > MaxInterestRate)
                return new LoanIssue(LoanError.InterestTooHigh, MaxInterestRate);
            if (details.AmountPaid < 0m)
                return new LoanIssue(LoanError.PaidNegative);
            if ((details.Name ?? string.Empty).Trim().Length > MaxNameLength)
                return new LoanIssue(LoanError.NameTooLong, MaxNameLength);
            if (details.EndDate.HasValue && details.StartDate != default && details.EndDate.Value.Date < details.StartDate.Date)
                return new LoanIssue(LoanError.EndBeforeStart);

            if (details.InstallmentCount < 0 || details.InstallmentCount > LoanSchedule.MaxInstallments)
                return new LoanIssue(LoanError.InstallmentsRange, LoanSchedule.MaxInstallments);
            if (details.HasInstallments)
            {
                if (!details.FirstDueDate.HasValue)
                    return new LoanIssue(LoanError.FirstDueMissing);
                if (details.StartDate != default && details.FirstDueDate.Value.Date < details.StartDate.Date)
                    return new LoanIssue(LoanError.FirstDueBeforeStart);
            }
            if (details.LateFee < 0m)
                return new LoanIssue(LoanError.LateFeeNegative);
            if (details.LateFeeGraceDays < 0 || details.LateFeeGraceDays > LoanSchedule.MaxGraceDays)
                return new LoanIssue(LoanError.GraceRange, LoanSchedule.MaxGraceDays);

            // Late fees already charged count as owed too, so they may already have been paid.
            var total = Loan.CalculateTotal(details.Principal, details.InterestRate) + details.LateFees;
            if (details.AmountPaid > total)
                return new LoanIssue(LoanError.PaidOverTotal, total);

            return default;
        }

        /// <summary>Developer-facing English text for an issue (used by the exceptions Add/Update throw).</summary>
        public static string Describe(LoanIssue issue)
        {
            switch (issue.Error)
            {
                case LoanError.None: return null;
                case LoanError.NothingToSave: return "Nothing to save.";
                case LoanError.PickBorrower: return "Pick a borrower.";
                case LoanError.PrincipalRequired: return "Amount borrowed must be more than 0.";
                case LoanError.InterestNegative: return "Interest can't be negative.";
                case LoanError.InterestTooHigh: return $"Interest can be at most {issue.Arg:0}%.";
                case LoanError.PaidNegative: return "Amount paid can't be negative.";
                case LoanError.NameTooLong: return $"Loan name can be at most {issue.Arg} characters.";
                case LoanError.EndBeforeStart: return "The end date can't be before the start date.";
                case LoanError.InstallmentsRange: return $"Use 2 to {issue.Arg} instalments (or one payment).";
                case LoanError.FirstDueMissing: return "Pick when the first instalment is due.";
                case LoanError.FirstDueBeforeStart: return "The first instalment can't be due before the loan starts.";
                case LoanError.LateFeeNegative: return "The late fee can't be negative.";
                case LoanError.GraceRange: return $"Grace days must be between 0 and {issue.Arg}.";
                case LoanError.PaidOverTotal: return $"Amount paid can't be more than the total to pay ({((decimal)issue.Arg).ToMoney()}).";
                default: return "Invalid loan.";
            }
        }

        /// <summary>English message or null - kept for callers that only need to know if it is valid.</summary>
        public string Validate(Loan details) => Describe(Check(details));

        // ---------------------------------------------------------------- find / summary / export

        /// <summary>Does <paramref name="loan"/> pass the Find choices? (The grid's filter.)</summary>
        public static bool Matches(Loan loan, LoanFilter filter)
        {
            if (loan == null) return false;
            filter ??= LoanFilter.None;

            if (filter.Section == LoanSection.Active && loan.IsCompleted) return false;
            if (filter.Section == LoanSection.Completed && !loan.IsCompleted) return false;
            if (filter.Status.HasValue && loan.Status != filter.Status.Value) return false;
            if (filter.NotFullyPaid && loan.Status == LoanStatus.Paid) return false;
            if (filter.Priority.HasValue && loan.Priority != filter.Priority.Value) return false;

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;

            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(loan.Name, search)
                || Has(loan.Borrower?.Name, search)
                || Has(loan.Borrower?.DisplayId, search)
                || Has(loan.DisplayId, search);
        }

        /// <summary>Totals over <paramref name="visible"/> (the rows that pass the filter).</summary>
        public LoanSummary Summarize(IReadOnlyCollection<Loan> visible) => new LoanSummary(
            Total: Loans.Count,
            Shown: visible.Count,
            Lent: visible.Sum(l => l.Principal),
            Expected: visible.Sum(l => l.TotalOwed),   // includes late fees charged
            Collected: visible.Sum(l => Math.Min(l.AmountPaid, l.TotalOwed)),
            Outstanding: visible.Sum(l => l.Remaining),
            Overdue: visible.Count(l => l.Status == LoanStatus.Overdue),
            FinishedOnTime: visible.Count(l => l.FinishedOnTime == true),
            FinishedLate: visible.Count(l => l.FinishedOnTime == false));

        /// <summary>
        /// The grid as an export document. <paramref name="text"/> translates a
        /// <c>Str_Loan_*</c> key so headers follow the app language.
        /// </summary>
        public ExportDocument BuildExport(IReadOnlyList<Loan> rows, Func<string, string> text)
        {
            var document = new ExportDocument
            {
                Title = text("Str_Loan_ExportTitle"),
                Subtitle = CoinTrace.WPF.View.ExportHelper.ShownText(rows.Count, Loans.Count, text("Str_Loan_ExportNoun"))
            };

            var table = document.AddSection();
            table.AddColumn(text("Str_Loan_ColId"), ExportKind.Text, 0.6)
                 .AddColumn(text("Str_Loan_ColLoan"), ExportKind.Text, 1.6)
                 .AddColumn(text("Str_Loan_ColBorrower"), ExportKind.Text, 1.4)
                 .AddColumn(text("Str_Loan_ColPriority"), ExportKind.Text, 0.7)
                 .AddColumn(text("Str_Loan_ColBorrowed"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Loan_ColInterest"), ExportKind.Percent, 0.7)
                 .AddColumn(text("Str_Loan_ColTotal"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Loan_ColPaid"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Loan_ColLeft"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Loan_ColStatus"), ExportKind.Text, 0.7)
                 .AddColumn(text("Str_Loan_ColStart"), ExportKind.Date, 0.9)
                 .AddColumn(text("Str_Loan_ColNextDue"), ExportKind.Date, 0.9);
            foreach (var l in rows)
                table.AddRow(l.DisplayId, l.DisplayName, l.Borrower?.Name ?? string.Empty, text("Str_Loan_Priority_" + l.Priority),
                    l.Principal, l.InterestRate, l.TotalOwed, l.AmountPaid, l.Remaining, text("Str_Loan_Status_" + l.Status), l.StartDate,
                    l.Remaining > 0m ? l.NextDueDate : null);
            table.Totals = new object[]
            {
                null, text("Str_Loan_ExportTotal"), null, null, rows.Sum(l => l.Principal), null,
                rows.Sum(l => l.TotalOwed), rows.Sum(l => l.AmountPaid), rows.Sum(l => l.Remaining), null, null, null
            };
            return document;
        }

        private void ThrowIfInvalid(Loan details)
        {
            var error = Validate(details);
            if (error != null) throw new ArgumentException(error);
        }

        private Loan Normalize(Loan details)
        {
            bool plan = details.InstallmentCount > 1 && details.FirstDueDate.HasValue;
            return new Loan
            {
                BorrowerId = details.BorrowerId,
                Borrower = _borrowers.FindById(details.BorrowerId),
                Name = (details.Name ?? string.Empty).Trim(),
                Priority = details.Priority,
                // With instalments, the end date is simply the last one's due date.
                EndDate = plan ? LoanSchedule.LastDueDate(details.InstallmentCount, details.Frequency, details.FirstDueDate) : details.EndDate,
                InstallmentCount = plan ? details.InstallmentCount : 0,
                Frequency = details.Frequency,
                FirstDueDate = plan ? details.FirstDueDate : null,
                LateFee = Math.Round(details.LateFee, 2),
                LateFeeGraceDays = details.LateFeeGraceDays,
                AccountId = details.AccountId,
                Principal = Math.Round(details.Principal, 2),
                InterestRate = Math.Round(details.InterestRate, 2),
                AmountPaid = Math.Round(details.AmountPaid, 2),
                StartDate = details.StartDate == default ? DateTime.Today : details.StartDate,
                LastPaymentDate = details.LastPaymentDate,
                Notes = (details.Notes ?? string.Empty).Trim()
            };
        }

        /// <summary>On-disk shape of loans.json.</summary>
        private class LoanStore
        {
            public int NextId { get; set; } = 1;
            public List<Loan> Loans { get; set; } = new List<Loan>();
        }
    }
}
