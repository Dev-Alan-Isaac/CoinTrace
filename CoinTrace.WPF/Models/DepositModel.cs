using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;   // [JsonIgnore] / [JsonProperty] - data files are read/written with Newtonsoft

namespace CoinTrace.WPF.Models
{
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
            set { if (Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null)) OnPropertyChanged(nameof(IsTransfer)); }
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

        /// <summary>How it was paid: true = bank / e-wallet transfer into <see cref="AccountId"/>, false = physical (cash in hand). Worked out from AccountId, so old files keep working.</summary>
        [JsonIgnore]
        public bool IsTransfer => AccountId.HasValue;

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

    // =====================================================================
    //  Find / summary / validation (plain data - the logic lives in DepositManager)
    // =====================================================================

    /// <summary>The time-period choice of the Find sidebar.</summary>
    public enum DepositPeriod
    {
        AnyTime,
        Today,
        Last7Days,
        ThisMonth,
        LastMonth,
        ThisYear
    }

    public sealed record DepositFilter(string Text = "", DepositPeriod Period = DepositPeriod.AnyTime)
    {
        public static DepositFilter None { get; } = new DepositFilter();

        public bool IsActive => !string.IsNullOrWhiteSpace(Text) || Period != DepositPeriod.AnyTime;
    }

    /// <summary>One line of a loan's payment history: the deposit plus the running totals after it.</summary>
    public sealed record DepositHistoryRow(int Number, Deposit Deposit, decimal PaidSoFar, decimal LeftAfter, bool IsLast);

    /// <summary>
    /// Every payment on one loan, newest first, with what was paid in total and the last payment.
    /// <see cref="PaidBeforeTracking"/> is money counted as paid on the loan that has no deposit
    /// (the loan was entered with an amount already paid).
    /// </summary>
    public sealed record DepositHistory(
        Loan Loan,
        IReadOnlyList<DepositHistoryRow> Rows,
        Deposit Last,
        decimal TotalPaid,
        decimal Left,
        decimal PaidBeforeTracking);

    /// <summary>Numbers shown in the sidebar summary.</summary>
    public sealed record DepositSummary(int Total, int Shown, decimal Sum, decimal Average, decimal StillOwed);

    /// <summary>What is wrong with a deposit form (the view turns this into a translated message).</summary>
    public enum DepositError
    {
        None,
        NothingToSave,
        PickLoan,
        AmountRequired,
        AlreadyPaid,        // Arg = loan display name
        AmountTooHigh,      // Arg = available (decimal)
        DateMissing,
        DateFuture,
        DateBeforeLoan,     // Arg = loan start date
        NoteTooLong         // Arg = max length
    }

    public readonly record struct DepositIssue(DepositError Error, object Arg = null);
}
