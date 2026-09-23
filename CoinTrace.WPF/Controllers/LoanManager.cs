using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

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

        public static LoanManager Instance { get; } = new LoanManager(BorrowerManager.Instance);

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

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

            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var store = JsonSerializer.Deserialize<LoanStore>(json, JsonOptions) ?? new LoanStore();

                    foreach (var loan in store.Loans.OrderBy(l => l.Id))
                    {
                        loan.Borrower = _borrowers.FindById(loan.BorrowerId);
                        Loans.Add(loan);
                    }

                    int maxId = Loans.Count == 0 ? 0 : Loans.Max(l => l.Id);
                    _nextId = Math.Max(store.NextId, maxId + 1);
                }
            }

            RefreshBorrowerTotals();
        }

        public void Save()
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var store = new LoanStore
            {
                NextId = _nextId,
                Loans = Loans.ToList()
            };

            var tempPath = FilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(store, JsonOptions));
            File.Move(tempPath, FilePath, true);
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
            loan.LoanDate = details.LoanDate == default ? DateTime.Today : details.LoanDate.Date;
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
            normalized.LoanDate = target.LoanDate;                 // issue date isn't editable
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
            Principal = Math.Round(details.Principal, 2),
            InterestRate = Math.Round(details.InterestRate, 2),
            AmountPaid = Math.Round(details.AmountPaid, 2),
            LoanDate = details.LoanDate,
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
