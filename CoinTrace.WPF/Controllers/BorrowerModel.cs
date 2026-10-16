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
                    case InstallmentState.Paid: return Loc.Get("Str_Loan_Inst_Paid");
                    case InstallmentState.PaidLate: return DaysLate == 1 ? Loc.Get("Str_Loan_Inst_PaidLateOne") : Loc.Format("Str_Loan_Inst_PaidLateDays", DaysLate);
                    case InstallmentState.Late: return (Paid > 0m ? Loc.Get("Str_Loan_Inst_PartPrefix") : string.Empty) + (DaysLate == 1 ? Loc.Get("Str_Loan_Inst_LateOne") : Loc.Format("Str_Loan_Inst_LateDays", DaysLate));
                    case InstallmentState.DueSoon:
                        int days = (int)(DueDate.Value - Today).TotalDays;
                        return (Paid > 0m ? Loc.Get("Str_Loan_Inst_PartPrefix") : string.Empty) + (days == 0 ? Loc.Get("Str_Loan_Inst_DueToday") : days == 1 ? Loc.Get("Str_Loan_Inst_DueTomorrow") : Loc.Format("Str_Loan_Inst_DueInDays", days));
                    default: return Paid > 0m ? Loc.Get("Str_Loan_Inst_PartPaid") : Loc.Get("Str_Loan_Inst_Upcoming");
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
                    case ReliabilityRating.OnTime: return Loc.Get("Str_Loan_Rel_OnTime");
                    case ReliabilityRating.SometimesLate: return Loc.Get("Str_Loan_Rel_SometimesLate");
                    case ReliabilityRating.OftenLate: return Loc.Get("Str_Loan_Rel_OftenLate");
                    default: return Loc.Get("Str_Loan_Rel_New");
                }
            }
        }

        /// <summary>"9 of 10 payments on time · late ones by 4 days on average".</summary>
        public string Summary
        {
            get
            {
                if (DueCount == 0) return Loc.Get("Str_Loan_Rel_NoneDue");
                string text = Loc.Format("Str_Loan_Rel_OnTimeCount", OnTimeCount, DueCount);
                if (LateCount > 0) text += Loc.Format("Str_Loan_Rel_LateBy", AverageDaysLate.ToString("0.#"));
                if (CurrentlyLate > 0) text += Loc.Format("Str_Loan_Rel_LateNow", CurrentlyLate);
                return text;
            }
        }
    }

}
