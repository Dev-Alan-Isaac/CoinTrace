using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;   // [JsonIgnore] / [JsonProperty] - data files are read/written with Newtonsoft

namespace CoinTrace.WPF.Models
{
    // =====================================================================
    //  Shared base
    // =====================================================================

    /// <summary>
    /// Minimal INotifyPropertyChanged base so an edit made through a manager
    /// shows up in any DataGrid bound to the object immediately.
    /// </summary>
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }

    // =====================================================================
    //  Borrower
    // =====================================================================

    /// <summary>
    /// Where a borrower stands. Shown as a colored badge in the Borrowers grid
    /// (colors live in BorrowerView.xaml, not here, so the model stays UI-free).
    /// </summary>
    public enum BorrowerStatus
    {
        Active,
        Overdue,
        Settled,
        Inactive
    }

    /// <summary>One borrower record. Saved to borrowers.json by BorrowerManager.</summary>
    public class Borrower : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private string _address = string.Empty;
        private string _contact = string.Empty;
        private BorrowerStatus _status = BorrowerStatus.Active;
        private string _notes = string.Empty;
        private DateTime _createdAt = DateTime.Now;
        private int _loanCount;
        private decimal _balance;
        private string _legacyId;

        public int Id
        {
            get => _id;
            set
            {
                if (Set(ref _id, value))
                    OnPropertyChanged(nameof(DisplayId));
            }
        }

        public string Name
        {
            get => _name;
            set => Set(ref _name, value ?? string.Empty);
        }

        public string Address
        {
            get => _address;
            set => Set(ref _address, value ?? string.Empty);
        }

        /// <summary>Phone number, email, or whatever the user types - kept free-form.</summary>
        public string Contact
        {
            get => _contact;
            set => Set(ref _contact, value ?? string.Empty);
        }

        public BorrowerStatus Status
        {
            get => _status;
            set => Set(ref _status, value);
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set => Set(ref _createdAt, value);
        }

        /// <summary>
        /// The ID this borrower had in an older borrowers.json that used text/GUID
        /// IDs (e.g. "3f2b8c1e-..."). Kept so old loans that point at a borrower by
        /// that GUID still find the right person. Null for borrowers created in
        /// this version, and then left out of the file entirely.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string LegacyId
        {
            get => _legacyId;
            set => _legacyId = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>Zero-padded ID for display, e.g. "B-0007". Not saved to disk.</summary>
        [JsonIgnore]
        public string DisplayId => $"B-{Id:D4}";

        /// <summary>How many loans this borrower has. Kept up to date by LoanManager; not saved.</summary>
        [JsonIgnore]
        public int LoanCount
        {
            get => _loanCount;
            set => Set(ref _loanCount, value);
        }

        /// <summary>Total still owed across all of this borrower's loans. Kept up to date by LoanManager; not saved.</summary>
        [JsonIgnore]
        public decimal Balance
        {
            get => _balance;
            set => Set(ref _balance, value);
        }

        /// <summary>Shallow copy - used by BorrowerManager to roll back a failed save.</summary>
        public Borrower Clone() => (Borrower)MemberwiseClone();

        /// <summary>Copies every editable field (not Id / CreatedAt / loan totals) from another borrower.</summary>
        public void CopyDetailsFrom(Borrower other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Address = other.Address;
            Contact = other.Contact;
            Status = other.Status;
            Notes = other.Notes;
        }
    }

    // =====================================================================
    //  Loan
    // =====================================================================

    /// <summary>
    /// Derived from the amounts and the end date - never stored or picked by hand:
    ///   Unpaid  - nothing paid yet
    ///   Partial - something paid, balance remaining
    ///   Paid    - total (principal + interest) fully paid
    ///   Overdue - past its end date and still not fully paid (wins over Unpaid/Partial)
    /// </summary>
    public enum LoanStatus
    {
        Unpaid,
        Partial,
        Paid,
        Overdue
    }

    /// <summary>How urgently a loan needs attention - picked by the user. Sorts Low &lt; Medium &lt; High.</summary>
    public enum LoanPriority
    {
        Low,
        Medium,
        High
    }

    /// <summary>
    /// One loan, linked to a borrower by <see cref="BorrowerId"/>.
    ///
    /// Only Principal, InterestRate and AmountPaid are stored; everything
    /// else is calculated from them, so the numbers can never disagree:
    ///
    ///   Interest   = Principal x InterestRate / 100     15,000 x 33% = 4,950
    ///   TotalDue   = Principal + Interest                15,000 + 4,950 = 19,950
    ///   Remaining  = TotalDue - AmountPaid               19,950 - 5,000 = 14,950
    ///
    /// Interest is a flat, one-time percentage of the principal (not
    /// monthly/compounding). Saved to loans.json by LoanManager.
    /// </summary>
    public class Loan : ObservableObject
    {
        private int _id;
        private int _borrowerId;
        private string _name = string.Empty;
        private LoanPriority _priority = LoanPriority.Medium;
        private decimal _principal;
        private decimal _interestRate;
        private decimal _amountPaid;
        private DateTime _startDate = DateTime.Today;
        private DateTime? _endDate;
        private DateTime? _lastPaymentDate;
        private string _notes = string.Empty;
        private Borrower _borrower;

        public int Id
        {
            get => _id;
            set
            {
                if (Set(ref _id, value))
                    OnPropertyChanged(nameof(DisplayId));
            }
        }

        /// <summary>The link to the borrower - this is what gets saved.</summary>
        public int BorrowerId
        {
            get => _borrowerId;
            set => Set(ref _borrowerId, value);
        }

        /// <summary>What the loan is for, e.g. "Motorcycle" or "School fees". Optional.</summary>
        public string Name
        {
            get => _name;
            set
            {
                if (Set(ref _name, value ?? string.Empty))
                    OnPropertyChanged(nameof(DisplayName));
            }
        }

        public LoanPriority Priority
        {
            get => _priority;
            set => Set(ref _priority, value);
        }

        /// <summary>Amount borrowed, e.g. 15,000.</summary>
        public decimal Principal
        {
            get => _principal;
            set
            {
                if (Set(ref _principal, value))
                    RaiseAmountsChanged();
            }
        }

        /// <summary>Flat interest in percent, e.g. 33 for 33%.</summary>
        public decimal InterestRate
        {
            get => _interestRate;
            set
            {
                if (Set(ref _interestRate, value))
                    RaiseAmountsChanged();
            }
        }

        /// <summary>Total paid so far (sum of every recorded payment).</summary>
        public decimal AmountPaid
        {
            get => _amountPaid;
            set
            {
                if (Set(ref _amountPaid, value))
                    RaiseAmountsChanged();
            }
        }

        /// <summary>When the money was lent.</summary>
        public DateTime StartDate
        {
            get => _startDate;
            set
            {
                if (Set(ref _startDate, value.Date))
                    RaiseDatesChanged();
            }
        }

        /// <summary>
        /// Suggested end date - when the loan should be fully paid. Optional;
        /// once it has passed with money still owed, Status becomes Overdue.
        /// </summary>
        public DateTime? EndDate
        {
            get => _endDate;
            set
            {
                if (Set(ref _endDate, value?.Date))
                    RaiseDatesChanged();
            }
        }

        public DateTime? LastPaymentDate
        {
            get => _lastPaymentDate;
            set => Set(ref _lastPaymentDate, value);
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        /// <summary>
        /// Resolved from BorrowerId by LoanManager (not saved). Bind to
        /// Borrower.Name so a renamed borrower updates in the Loans grid too.
        /// </summary>
        [JsonIgnore]
        public Borrower Borrower
        {
            get => _borrower;
            set => Set(ref _borrower, value);
        }

        // ---------------------------------------------------------------- calculated

        [JsonIgnore]
        public string DisplayId => $"L-{Id:D4}";

        /// <summary>The loan's name, or "Loan L-0007" when it wasn't given one.</summary>
        [JsonIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Loan {DisplayId}" : Name;

        [JsonIgnore]
        public decimal InterestAmount => CalculateInterest(Principal, InterestRate);

        [JsonIgnore]
        public decimal TotalDue => Principal + InterestAmount;

        [JsonIgnore]
        public decimal Remaining => Math.Max(0m, TotalDue - AmountPaid);

        [JsonIgnore]
        public LoanStatus Status =>
            Remaining <= 0m && AmountPaid > 0m ? LoanStatus.Paid
            : IsPastEndDate ? LoanStatus.Overdue
            : AmountPaid <= 0m ? LoanStatus.Unpaid
            : LoanStatus.Partial;

        /// <summary>Past the end date with money still owed.</summary>
        [JsonIgnore]
        public bool IsPastEndDate => EndDate.HasValue && Remaining > 0m && DateTime.Today > EndDate.Value;

        /// <summary>
        /// Days until the end date (negative = days late). Null when there's
        /// no end date or the loan is fully paid.
        /// </summary>
        [JsonIgnore]
        public int? DaysLeft => EndDate.HasValue && Remaining > 0m
            ? (int)(EndDate.Value - DateTime.Today).TotalDays
            : (int?)null;

        /// <summary>Not overdue yet, but due within the next 7 days.</summary>
        [JsonIgnore]
        public bool IsDueSoon => DaysLeft.HasValue && DaysLeft.Value >= 0 && DaysLeft.Value <= 7;

        /// <summary>Short relative text for the grid: "Due today", "In 12 days", "3 days late".</summary>
        [JsonIgnore]
        public string DueText
        {
            get
            {
                if (Remaining <= 0m && AmountPaid > 0m) return "Paid off";
                if (!DaysLeft.HasValue) return "No end date";
                int days = DaysLeft.Value;
                if (days == 0) return "Due today";
                if (days == 1) return "Due tomorrow";
                if (days > 1) return $"In {days} days";
                return days == -1 ? "1 day late" : $"{-days} days late";
            }
        }

        /// <summary>0-100, for the progress bar / tooltip.</summary>
        [JsonIgnore]
        public double PaidPercent =>
            TotalDue <= 0m ? 0 : (double)Math.Min(100m, Math.Round(AmountPaid / TotalDue * 100m, 1));

        public static decimal CalculateInterest(decimal principal, decimal ratePercent)
            => Math.Round(principal * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);

        public static decimal CalculateTotal(decimal principal, decimal ratePercent)
            => principal + CalculateInterest(principal, ratePercent);

        private void RaiseAmountsChanged()
        {
            OnPropertyChanged(nameof(InterestAmount));
            OnPropertyChanged(nameof(TotalDue));
            OnPropertyChanged(nameof(Remaining));
            OnPropertyChanged(nameof(PaidPercent));
            RaiseDatesChanged();   // paying off / owing again changes Status and DueText too
        }

        private void RaiseDatesChanged()
        {
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(IsPastEndDate));
            OnPropertyChanged(nameof(DaysLeft));
            OnPropertyChanged(nameof(IsDueSoon));
            OnPropertyChanged(nameof(DueText));
        }

        /// <summary>Shallow copy - used by LoanManager to roll back a failed save.</summary>
        public Loan Clone() => (Loan)MemberwiseClone();

        /// <summary>Copies every editable field (not Id) from another loan.</summary>
        public void CopyDetailsFrom(Loan other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            BorrowerId = other.BorrowerId;
            Borrower = other.Borrower;
            Name = other.Name;
            Priority = other.Priority;
            Principal = other.Principal;
            InterestRate = other.InterestRate;
            AmountPaid = other.AmountPaid;
            StartDate = other.StartDate;
            EndDate = other.EndDate;
            LastPaymentDate = other.LastPaymentDate;
            Notes = other.Notes;
        }
    }

    // =====================================================================
    //  Deposit
    // =====================================================================

    /// <summary>
    /// One payment received on a loan ("deposit"), linked by <see cref="LoanId"/>.
    ///
    /// Deposits are the history; Loan.AmountPaid is the running total they add
    /// up into. DepositManager keeps the two in step: adding a deposit raises
    /// the loan's AmountPaid, editing moves the difference, removing takes it
    /// back off - so Paid / Left / Status on the Loans page are always right.
    /// Saved to deposits.json by DepositManager.
    /// </summary>
    public class Deposit : ObservableObject
    {
        private int _id;
        private int _loanId;
        private decimal _amount;
        private DateTime _date = DateTime.Today;
        private string _note = string.Empty;
        private Loan _loan;

        public int Id
        {
            get => _id;
            set
            {
                if (Set(ref _id, value))
                    OnPropertyChanged(nameof(DisplayId));
            }
        }

        /// <summary>The link to the loan - this is what gets saved.</summary>
        public int LoanId
        {
            get => _loanId;
            set => Set(ref _loanId, value);
        }

        public decimal Amount
        {
            get => _amount;
            set => Set(ref _amount, value);
        }

        /// <summary>The day the money was paid.</summary>
        public DateTime Date
        {
            get => _date;
            set => Set(ref _date, value.Date);
        }

        public string Note
        {
            get => _note;
            set => Set(ref _note, value ?? string.Empty);
        }

        /// <summary>
        /// Resolved from LoanId by DepositManager (not saved). Bind to
        /// Loan.DisplayName / Loan.Borrower.Name so renames show up everywhere.
        /// </summary>
        [JsonIgnore]
        public Loan Loan
        {
            get => _loan;
            set => Set(ref _loan, value);
        }

        [JsonIgnore]
        public string DisplayId => $"D-{Id:D4}";

        /// <summary>Shallow copy - used by DepositManager to roll back a failed save.</summary>
        public Deposit Clone() => (Deposit)MemberwiseClone();

        /// <summary>Copies every editable field (not Id) from another deposit.</summary>
        public void CopyDetailsFrom(Deposit other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            LoanId = other.LoanId;
            Loan = other.Loan;
            Amount = other.Amount;
            Date = other.Date;
            Note = other.Note;
        }
    }
}
