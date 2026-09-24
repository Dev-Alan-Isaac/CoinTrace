using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using CoinTrace.WPF.Services;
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
        private BorrowerReliability _reliability = BorrowerReliability.None;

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

        /// <summary>How reliably this borrower pays, from their payment history. Kept up to date by DepositManager; not saved.</summary>
        [JsonIgnore]
        public BorrowerReliability Reliability
        {
            get => _reliability;
            set => Set(ref _reliability, value ?? BorrowerReliability.None);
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

    /// <summary>How often instalments fall due.</summary>
    public enum PaymentFrequency
    {
        Monthly,
        TwiceAMonth,     // e.g. the 15th and the 30th ("kinsenas")
        EveryTwoWeeks,
        Weekly,
        Daily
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
    ///
    /// Payment plan: with InstallmentCount of 2 or more, TotalDue is split into
    /// that many instalments, the first due on FirstDueDate and then every
    /// Frequency (e.g. 6 monthly payments of 3,325). With 0 or 1 the whole
    /// amount is one payment due on EndDate. Either way the live schedule -
    /// which instalment is paid, partly paid or late, plus any late fees -
    /// is worked out from the deposits by LoanSchedule and set with
    /// ApplySchedule; it is never saved, so it can't drift from the deposits.
    ///
    ///   TotalOwed  = TotalDue + LateFees
    ///   Remaining  = TotalOwed - AmountPaid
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
        private int _installmentCount;
        private PaymentFrequency _frequency = PaymentFrequency.Monthly;
        private DateTime? _firstDueDate;
        private decimal _lateFee;
        private int _lateFeeGraceDays = 3;
        private IReadOnlyList<Installment> _schedule;
        private decimal _lateFees;
        private int? _accountId;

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

        // ---------------------------------------------------------------- payment plan (saved)

        /// <summary>Number of instalments. 0 or 1 = one payment on EndDate.</summary>
        public int InstallmentCount
        {
            get => _installmentCount;
            set
            {
                if (Set(ref _installmentCount, Math.Max(0, value)))
                    OnPropertyChanged(nameof(HasInstallments));
            }
        }

        public PaymentFrequency Frequency
        {
            get => _frequency;
            set => Set(ref _frequency, value);
        }

        /// <summary>Due date of the first instalment (only used with 2+ instalments).</summary>
        public DateTime? FirstDueDate
        {
            get => _firstDueDate;
            set => Set(ref _firstDueDate, value?.Date);
        }

        /// <summary>Flat fee added once to an instalment still unpaid after the grace days. 0 = no late fees.</summary>
        public decimal LateFee
        {
            get => _lateFee;
            set => Set(ref _lateFee, Math.Max(0m, value));
        }

        /// <summary>Days after the due date before the late fee is added (e.g. 3: due on the 15th, fee from the 19th).</summary>
        public int LateFeeGraceDays
        {
            get => _lateFeeGraceDays;
            set => Set(ref _lateFeeGraceDays, Math.Max(0, value));
        }


        /// <summary>The account the money was lent out from (taken out of its balance on the start date). Null = not linked to an account.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
        }

        [JsonIgnore]
        public bool HasInstallments => InstallmentCount > 1;

        // ---------------------------------------------------------------- live schedule (not saved)

        /// <summary>
        /// Every instalment with what's been paid on it (oldest first), or null
        /// until LoanSchedule has run. A loan without a plan has one instalment.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<Installment> Schedule => _schedule;

        /// <summary>Late fees charged so far (part of what's owed).</summary>
        [JsonIgnore]
        public decimal LateFees => _lateFees;

        /// <summary>Sets the schedule worked out by LoanSchedule and refreshes everything that depends on it.</summary>
        public void ApplySchedule(IReadOnlyList<Installment> schedule, decimal lateFees)
        {
            _schedule = schedule;
            _lateFees = lateFees;
            OnPropertyChanged(nameof(Schedule));
            OnPropertyChanged(nameof(LateFees));
            OnPropertyChanged(nameof(TotalOwed));
            OnPropertyChanged(nameof(NextInstallment));
            OnPropertyChanged(nameof(NextDueDate));
            OnPropertyChanged(nameof(NextAmountDue));
            OnPropertyChanged(nameof(LateInstallmentCount));
            OnPropertyChanged(nameof(LateAmount));
            OnPropertyChanged(nameof(PlanText));
            RaiseAmountsChanged();
        }

        /// <summary>The first instalment not fully paid yet, or null when everything's paid.</summary>
        [JsonIgnore]
        public Installment NextInstallment => _schedule?.FirstOrDefault(i => !i.IsPaid);

        /// <summary>When the next payment is due: the next instalment, or EndDate before a schedule exists.</summary>
        [JsonIgnore]
        public DateTime? NextDueDate => _schedule != null ? NextInstallment?.DueDate : EndDate;

        /// <summary>What's left on the next instalment (including its late fee).</summary>
        [JsonIgnore]
        public decimal NextAmountDue => NextInstallment?.Left ?? Remaining;

        /// <summary>What's overdue right now: the unpaid part of the late instalments (with their fees).</summary>
        [JsonIgnore]
        public decimal LateAmount => _schedule != null
            ? _schedule.Where(i => i.IsLate).Sum(i => i.Left)
            : (IsPastEndDate ? Remaining : 0m);

        /// <summary>Instalments past their due date and not fully paid.</summary>
        [JsonIgnore]
        public int LateInstallmentCount => _schedule?.Count(i => i.IsLate) ?? 0;

        /// <summary>"6 monthly payments of ₱3,325.00" / "One payment".</summary>
        [JsonIgnore]
        public string PlanText => LoanSchedule.DescribePlan(this);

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

        /// <summary>TotalDue plus any late fees charged.</summary>
        [JsonIgnore]
        public decimal TotalOwed => TotalDue + LateFees;

        [JsonIgnore]
        public decimal Remaining => Math.Max(0m, TotalOwed - AmountPaid);

        [JsonIgnore]
        public LoanStatus Status =>
            Remaining <= 0m && AmountPaid > 0m ? LoanStatus.Paid
            : IsPastEndDate ? LoanStatus.Overdue
            : AmountPaid <= 0m ? LoanStatus.Unpaid
            : LoanStatus.Partial;

        /// <summary>
        /// A payment is late: an instalment past its due date and not fully paid
        /// (before the schedule exists: past the end date with money owed).
        /// </summary>
        [JsonIgnore]
        public bool IsPastEndDate => Remaining > 0m && (_schedule != null
            ? LateInstallmentCount > 0
            : EndDate.HasValue && DateTime.Today > EndDate.Value);

        /// <summary>
        /// Days until the next payment is due (negative = days late). Null when
        /// there's no due date or the loan is fully paid.
        /// </summary>
        [JsonIgnore]
        public int? DaysLeft => NextDueDate.HasValue && Remaining > 0m
            ? (int)(NextDueDate.Value - DateTime.Today).TotalDays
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
                string text = days == 0 ? "Due today"
                    : days == 1 ? "Due tomorrow"
                    : days > 1 ? $"In {days} days"
                    : days == -1 ? "1 day late" : $"{-days} days late";
                // With instalments, say which one: "#3 · In 5 days".
                return HasInstallments && NextInstallment != null ? $"#{NextInstallment.Number} · {text}" : text;
            }
        }

        /// <summary>0-100, for the progress bar / tooltip.</summary>
        [JsonIgnore]
        public double PaidPercent =>
            TotalOwed <= 0m ? 0 : (double)Math.Min(100m, Math.Round(AmountPaid / TotalOwed * 100m, 1));

        public static decimal CalculateInterest(decimal principal, decimal ratePercent)
            => Math.Round(principal * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);

        public static decimal CalculateTotal(decimal principal, decimal ratePercent)
            => principal + CalculateInterest(principal, ratePercent);

        private void RaiseAmountsChanged()
        {
            OnPropertyChanged(nameof(InterestAmount));
            OnPropertyChanged(nameof(TotalDue));
            OnPropertyChanged(nameof(TotalOwed));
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
            OnPropertyChanged(nameof(NextDueDate));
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
            InstallmentCount = other.InstallmentCount;
            Frequency = other.Frequency;
            FirstDueDate = other.FirstDueDate;
            LateFee = other.LateFee;
            LateFeeGraceDays = other.LateFeeGraceDays;
            AccountId = other.AccountId;
        }
    }

    // =====================================================================
    //  Instalment (worked out, never saved)
    // =====================================================================

    public enum InstallmentState
    {
        Upcoming,    // not due yet
        DueSoon,     // due within 7 days
        Late,        // past due, not fully paid
        Paid,        // paid by the due date
        PaidLate     // paid, but after the due date
    }

    /// <summary>
    /// One scheduled payment of a loan, with what's been paid on it. Built by
    /// LoanSchedule from the loan and its deposits (payments fill the oldest
    /// instalment first); a snapshot, replaced whenever anything changes.
    /// </summary>
    public sealed class Installment
    {
        public int Number { get; set; }
        /// <summary>Null only for a one-payment loan without an end date.</summary>
        public DateTime? DueDate { get; set; }
        /// <summary>The instalment's share of principal + interest.</summary>
        public decimal Amount { get; set; }
        /// <summary>Late fee charged on this instalment (0 if none).</summary>
        public decimal Fee { get; set; }
        public decimal Paid { get; set; }
        /// <summary>The day the payment that completed it was made.</summary>
        public DateTime? PaidOn { get; set; }
        /// <summary>Set by LoanSchedule: the day the schedule was worked out for.</summary>
        public DateTime Today { get; set; } = DateTime.Today;

        public decimal Owed => Amount + Fee;
        public decimal Left => Math.Max(0m, Owed - Paid);
        public bool IsPaid => Left <= 0m;

        /// <summary>Past the due date and not fully paid.</summary>
        public bool IsLate => !IsPaid && DueDate.HasValue && Today > DueDate.Value;

        /// <summary>Days late: until it was paid, or until today if still unpaid. 0 = on time.</summary>
        public int DaysLate
        {
            get
            {
                if (!DueDate.HasValue) return 0;
                var end = IsPaid ? (PaidOn ?? DueDate.Value) : Today;
                return Math.Max(0, (int)(end - DueDate.Value).TotalDays);
            }
        }

        public InstallmentState State
        {
            get
            {
                if (IsPaid) return DaysLate > 0 ? InstallmentState.PaidLate : InstallmentState.Paid;
                if (IsLate) return InstallmentState.Late;
                if (DueDate.HasValue && (DueDate.Value - Today).TotalDays <= 7) return InstallmentState.DueSoon;
                return InstallmentState.Upcoming;
            }
        }

        public string StateLabel
        {
            get
            {
                switch (State)
                {
                    case InstallmentState.Paid: return "Paid";
                    case InstallmentState.PaidLate: return DaysLate == 1 ? "Paid 1 day late" : $"Paid {DaysLate} days late";
                    case InstallmentState.Late: return (Paid > 0m ? "Part paid · " : string.Empty) + (DaysLate == 1 ? "1 day late" : $"{DaysLate} days late");
                    case InstallmentState.DueSoon:
                        int days = (int)(DueDate.Value - Today).TotalDays;
                        return (Paid > 0m ? "Part paid · " : string.Empty) + (days == 0 ? "Due today" : days == 1 ? "Due tomorrow" : $"Due in {days} days");
                    default: return Paid > 0m ? "Part paid" : "Upcoming";
                }
            }
        }
    }

    // =====================================================================
    //  Borrower reliability (worked out, never saved)
    // =====================================================================

    public enum ReliabilityRating
    {
        New,             // nothing has fallen due yet
        OnTime,          // pays on time
        SometimesLate,
        OftenLate
    }

    /// <summary>How reliably a borrower has paid, from every instalment that has fallen due.</summary>
    public sealed class BorrowerReliability
    {
        public static readonly BorrowerReliability None = new BorrowerReliability();

        public ReliabilityRating Rating { get; set; } = ReliabilityRating.New;
        /// <summary>Share of due instalments paid on time, 0-100; null when nothing is due yet.</summary>
        public int? Score { get; set; }
        public int DueCount { get; set; }
        public int OnTimeCount { get; set; }
        public int LateCount { get; set; }
        public int CurrentlyLate { get; set; }
        public double AverageDaysLate { get; set; }
        public int WorstDaysLate { get; set; }

        public string Label
        {
            get
            {
                switch (Rating)
                {
                    case ReliabilityRating.OnTime: return "Pays on time";
                    case ReliabilityRating.SometimesLate: return "Sometimes late";
                    case ReliabilityRating.OftenLate: return "Often late";
                    default: return "New";
                }
            }
        }

        /// <summary>"9 of 10 payments on time · late ones by 4 days on average".</summary>
        public string Summary
        {
            get
            {
                if (DueCount == 0) return "No payments have fallen due yet.";
                string text = $"{OnTimeCount} of {DueCount} payment{(DueCount == 1 ? "" : "s")} on time";
                if (LateCount > 0) text += $" · late ones by {AverageDaysLate:0.#} day{(Math.Abs(AverageDaysLate - 1) < 0.05 ? "" : "s")} on average";
                if (CurrentlyLate > 0) text += $" · {CurrentlyLate} late right now";
                return text;
            }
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
        private int? _accountId;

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

        /// <summary>The account the money went into. Null = not linked to an account.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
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
            AccountId = other.AccountId;
        }
    }
}
