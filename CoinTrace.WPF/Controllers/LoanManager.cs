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
                Notes = JsonDataFile.Str(record, "Notes", "Note", "Remarks", "Comment", "Description", "Purpose")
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

            RefreshBorrowerTotals();
            return loan;
        }

        /// <summary>Copies the editable fields of <paramref name="details"/> onto <paramref name="target"/> and saves.</summary>
        public void Update(Loan target, Loan details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Loans.Contains(target))
                throw new InvalidOperationException("That loan no longer exists.");
            ThrowIfInvalid(details);

            var backup = target.Clone();
            var normalized = Normalize(details);
            normalized.LastPaymentDate = target.AmountPaid != normalized.AmountPaid
                ? DateTime.Today
                : target.LastPaymentDate;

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

            RefreshBorrowerTotals();
        }

        /// <summary>Adds a payment to the loan's AmountPaid and saves.</summary>
        public void RecordPayment(Loan loan, decimal amount)
        {
            if (loan == null) throw new ArgumentNullException(nameof(loan));

            var error = ValidatePayment(loan, amount);
            if (error != null) throw new ArgumentException(error, nameof(amount));

            var previousPaid = loan.AmountPaid;
            var previousDate = loan.LastPaymentDate;

            loan.AmountPaid = previousPaid + amount;
            loan.LastPaymentDate = DateTime.Today;

            try
            {
                Save();
            }
            catch
            {
                loan.AmountPaid = previousPaid;
                loan.LastPaymentDate = previousDate;
                throw;
            }

            RefreshBorrowerTotals();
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

            RefreshBorrowerTotals();
        }

        // ---------------------------------------------------------------- queries

        public int CountForBorrower(Borrower borrower)
            => borrower == null ? 0 : Loans.Count(l => l.BorrowerId == borrower.Id);

        public decimal TotalLent => Loans.Sum(l => l.Principal);
        public decimal TotalExpected => Loans.Sum(l => l.TotalDue);
        public decimal TotalCollected => Loans.Sum(l => Math.Min(l.AmountPaid, l.TotalDue));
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

        /// <summary>Returns a user-facing error for the loan form, or null when it's valid.</summary>
        public string Validate(Loan details)
        {
            if (details == null) return "Nothing to save.";

            if (_borrowers.FindById(details.BorrowerId) == null)
                return "Pick a borrower.";
            if (details.Principal <= 0m)
                return "Amount borrowed must be more than 0.";
            if (details.InterestRate < 0m)
                return "Interest can't be negative.";
            if (details.InterestRate > MaxInterestRate)
                return $"Interest can be at most {MaxInterestRate:0}%.";
            if (details.AmountPaid < 0m)
                return "Amount paid can't be negative.";
            if ((details.Name ?? string.Empty).Trim().Length > MaxNameLength)
                return $"Loan name can be at most {MaxNameLength} characters.";
            if (details.EndDate.HasValue && details.StartDate != default && details.EndDate.Value.Date < details.StartDate.Date)
                return "The end date can't be before the start date.";

            var total = Loan.CalculateTotal(details.Principal, details.InterestRate);
            if (details.AmountPaid > total)
                return $"Amount paid can't be more than the total to pay ({total:N2}).";

            return null;
        }

        public static string ValidatePayment(Loan loan, decimal amount)
        {
            if (loan == null) return "No loan selected.";
            if (amount <= 0m) return "Payment must be more than 0.";
            if (loan.Remaining <= 0m) return "This loan is already fully paid.";
            if (amount > loan.Remaining)
                return $"Payment is more than the remaining balance ({loan.Remaining:N2}).";
            return null;
        }

        private void ThrowIfInvalid(Loan details)
        {
            var error = Validate(details);
            if (error != null) throw new ArgumentException(error);
        }

        private Loan Normalize(Loan details) => new Loan
        {
            BorrowerId = details.BorrowerId,
            Borrower = _borrowers.FindById(details.BorrowerId),
            Name = (details.Name ?? string.Empty).Trim(),
            Priority = details.Priority,
            EndDate = details.EndDate,
            Principal = Math.Round(details.Principal, 2),
            InterestRate = Math.Round(details.InterestRate, 2),
            AmountPaid = Math.Round(details.AmountPaid, 2),
            StartDate = details.StartDate == default ? DateTime.Today : details.StartDate,
            LastPaymentDate = details.LastPaymentDate,
            Notes = (details.Notes ?? string.Empty).Trim()
        };

        /// <summary>On-disk shape of loans.json.</summary>
        private class LoanStore
        {
            public int NextId { get; set; } = 1;
            public List<Loan> Loans { get; set; } = new List<Loan>();
        }
    }
}
