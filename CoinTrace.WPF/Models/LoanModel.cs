using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;   // [JsonIgnore] / [JsonProperty] - data files are read/written with Newtonsoft

namespace CoinTrace.WPF.Models
{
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
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Loc.Format("Str_Loan_DefaultName", DisplayId) : Name;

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

        // ---------------------------------------------------------------- completed loans (not saved)

        /// <summary>Paid in full. Such a loan moves from the Active tab to the Completed tab of the Loans page.</summary>
        [JsonIgnore]
        public bool IsCompleted => Status == LoanStatus.Paid;

        /// <summary>The day the last payment that finished the loan was made (null while it is not completed).</summary>
        [JsonIgnore]
        public DateTime? CompletedOn => IsCompleted ? (_schedule?.Max(i => i.PaidOn) ?? LastPaymentDate) : null;

        /// <summary>
        /// Instalments that were paid more than <see cref="LoanSchedule.OnTimeToleranceDays"/> day(s) after their due
        /// date - the same rule that decides a borrower's reliability.
        /// </summary>
        [JsonIgnore]
        public int LatePaymentCount => _schedule?.Count(i => i.IsPaid && i.DaysLate > LoanSchedule.OnTimeToleranceDays) ?? 0;

        /// <summary>The longest delay of any paid instalment, in days (0 = never late).</summary>
        [JsonIgnore]
        public int WorstDaysLate => _schedule == null ? 0 : _schedule.Where(i => i.IsPaid).Select(i => i.DaysLate).DefaultIfEmpty(0).Max();

        /// <summary>True = completed with every payment on time, false = completed with late payments, null = not completed (or no schedule yet).</summary>
        [JsonIgnore]
        public bool? FinishedOnTime => IsCompleted && _schedule != null ? LatePaymentCount == 0 : (bool?)null;

        /// <summary>"On time", "3 days late" or "2 of 6 payments late (worst 5 days)"; empty while the loan is not completed.</summary>
        [JsonIgnore]
        public string CompletionText
        {
            get
            {
                if (!IsCompleted || _schedule == null) return string.Empty;
                int late = LatePaymentCount;
                if (late == 0) return Loc.Get("Str_Loan_Done_OnTime");
                int worst = WorstDaysLate;
                if (_schedule.Count == 1)
                    return worst == 1 ? Loc.Get("Str_Loan_Done_LateOne") : Loc.Format("Str_Loan_Done_LateDays", worst);
                return Loc.Format("Str_Loan_Done_SomeLate", late, _schedule.Count, worst);
            }
        }

        /// <summary>Short relative text for the grid: "Due today", "In 12 days", "3 days late".</summary>
        [JsonIgnore]
        public string DueText
        {
            get
            {
                if (Remaining <= 0m && AmountPaid > 0m) return Loc.Get("Str_Loan_DuePaidOff");
                if (!DaysLeft.HasValue) return Loc.Get("Str_Loan_DueNoEnd");
                int days = DaysLeft.Value;
                string text = days == 0 ? Loc.Get("Str_Loan_DueToday")
                    : days == 1 ? Loc.Get("Str_Loan_DueTomorrow")
                    : days > 1 ? Loc.Format("Str_Loan_DueInDays", days)
                    : days == -1 ? Loc.Get("Str_Loan_DueLateOne") : Loc.Format("Str_Loan_DueLateDays", -days);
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
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(CompletedOn));
            OnPropertyChanged(nameof(LatePaymentCount));
            OnPropertyChanged(nameof(WorstDaysLate));
            OnPropertyChanged(nameof(FinishedOnTime));
            OnPropertyChanged(nameof(CompletionText));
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
    //  Find / summary / validation (plain data - the logic lives in LoanManager)
    // =====================================================================

    /// <summary>The tabs of the Loans page: loans still owing money, loans paid in full, or both.</summary>
    public enum LoanSection
    {
        All,
        Active,
        Completed
    }

    /// <summary>The Find sidebar choices. Null means "any". <see cref="Section"/> is the Active/Completed tab, not a Find choice, so it does not count in <see cref="IsActive"/>.</summary>
    public sealed record LoanFilter(
        string Text = "",
        LoanStatus? Status = null,
        bool NotFullyPaid = false,
        LoanPriority? Priority = null,
        LoanSection Section = LoanSection.All)
    {
        public static LoanFilter None { get; } = new LoanFilter();

        public bool IsActive => !string.IsNullOrWhiteSpace(Text) || Status != null || NotFullyPaid || Priority != null;
    }

    /// <summary>Totals over the loans currently shown (the summary under the list).</summary>
    public sealed record LoanSummary(
        int Total, int Shown, decimal Lent, decimal Expected, decimal Collected, decimal Outstanding, int Overdue,
        int FinishedOnTime = 0, int FinishedLate = 0);

    /// <summary>What is wrong with a loan form (the view turns this into a translated message).</summary>
    public enum LoanError
    {
        None,
        NothingToSave,
        PickBorrower,
        PrincipalRequired,
        InterestNegative,
        InterestTooHigh,        // Arg = max percent
        PaidNegative,
        NameTooLong,            // Arg = max length
        EndBeforeStart,
        InstallmentsRange,      // Arg = max instalments
        FirstDueMissing,
        FirstDueBeforeStart,
        LateFeeNegative,
        GraceRange,             // Arg = max days
        PaidOverTotal           // Arg = total (decimal)
    }

    /// <summary>One validation problem: a code plus the number the message mentions, if any.</summary>
    public readonly record struct LoanIssue(LoanError Error, object Arg = null);
}
