using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    /// <summary>What a savings goal is for - picks its icon and color.</summary>
    public enum SavingsGoalType
    {
        EmergencyFund,
        Travel,
        Gadget,
        House,
        Car,
        Education,
        Wedding,
        Business,
        Retirement,
        Other
    }

    /// <summary>
    /// Derived - never picked by hand:
    ///   Reached    - saved at least the target
    ///   OnTrack    - has a target date and saved is at or above the straight-line pace
    ///   Behind     - has a target date and saved is below that pace
    ///   Missed     - target date has passed without reaching the target
    ///   NoDeadline - no target date (nothing to be on or off track against)
    /// </summary>
    public enum SavingsGoalStatus
    {
        OnTrack,
        Behind,
        Missed,
        NoDeadline,
        Reached
    }

    /// <summary>Money put into or taken out of a goal.</summary>
    public enum SavingsEntryKind
    {
        Deposit,
        Withdrawal
    }

    /// <summary>Label / MaterialDesign icon name / color per goal type (plain strings - WPF converts when bound).</summary>
    public static class SavingsGoalTypes
    {
        public sealed class Info
        {
            public SavingsGoalType Type { get; }
            /// <summary>The name in the current language (Str_Savings_Type_*).</summary>
            public string Label => Loc.Get("Str_Savings_Type_" + Type);
            public string Icon { get; }
            public string Color { get; }

            public Info(SavingsGoalType type, string label, string icon, string color)
            {
                Type = type;
                Icon = icon;
                Color = color;
            }

            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(SavingsGoalType.EmergencyFund, "Emergency fund", "Lifebuoy",           "#EF4444"),
            new Info(SavingsGoalType.Travel,        "Travel",         "AirplaneTakeoff",    "#0EA5E9"),
            new Info(SavingsGoalType.Gadget,        "Gadget",         "LaptopAccount",      "#8B5CF6"),
            new Info(SavingsGoalType.House,         "House",          "HomeHeart",          "#F97316"),
            new Info(SavingsGoalType.Car,           "Car",            "CarSports",          "#6366F1"),
            new Info(SavingsGoalType.Education,     "Education",      "SchoolOutline",      "#3B82F6"),
            new Info(SavingsGoalType.Wedding,       "Wedding",        "RingOutline",        "#EC4899"),
            new Info(SavingsGoalType.Business,      "Business",       "StorefrontOutline",  "#14B8A6"),
            new Info(SavingsGoalType.Retirement,    "Retirement",     "Beach",              "#F59E0B"),
            new Info(SavingsGoalType.Other,         "Other",          "PiggyBankOutline",   "#22C55E"),
        };

        public static Info For(SavingsGoalType type) => All.FirstOrDefault(i => i.Type == type) ?? All.Last();
    }

    /// <summary>
    /// A savings goal, e.g. "Japan trip - 80,000 by April". <see cref="Saved"/> is
    /// not stored: SavingsManager sets it from the goal's entries (deposits minus
    /// withdrawals), so the history is the single source of truth.
    /// Saved to savings.json by SavingsManager.
    /// </summary>
    public class SavingsGoal : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private SavingsGoalType _type = SavingsGoalType.Other;
        private decimal _targetAmount;
        private DateTime? _targetDate;
        private DateTime _createdAt = DateTime.Today;
        private string _notes = string.Empty;
        private decimal _saved;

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

        public SavingsGoalType Type
        {
            get => _type;
            set
            {
                if (Set(ref _type, value))
                {
                    OnPropertyChanged(nameof(TypeLabel));
                    OnPropertyChanged(nameof(TypeIcon));
                    OnPropertyChanged(nameof(TypeColor));
                }
            }
        }

        public decimal TargetAmount
        {
            get => _targetAmount;
            set
            {
                if (Set(ref _targetAmount, value))
                    RaiseProgressChanged();
            }
        }

        /// <summary>Optional date to reach the target by.</summary>
        public DateTime? TargetDate
        {
            get => _targetDate;
            set
            {
                if (Set(ref _targetDate, value?.Date))
                    RaiseProgressChanged();
            }
        }

        /// <summary>When the goal was started - the "on track" pace is measured from here.</summary>
        public DateTime CreatedAt
        {
            get => _createdAt;
            set
            {
                if (Set(ref _createdAt, value.Date))
                    RaiseProgressChanged();
            }
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        // ---------------------------------------------------------------- calculated (not saved)

        /// <summary>Deposits minus withdrawals - set by SavingsManager.</summary>
        [JsonIgnore]
        public decimal Saved
        {
            get => _saved;
            set
            {
                if (Set(ref _saved, value))
                    RaiseProgressChanged();
            }
        }

        [JsonIgnore] public string DisplayId => $"S-{Id:D4}";
        [JsonIgnore] public string TypeLabel => SavingsGoalTypes.For(Type).Label;
        [JsonIgnore] public string TypeIcon => SavingsGoalTypes.For(Type).Icon;
        [JsonIgnore] public string TypeColor => SavingsGoalTypes.For(Type).Color;

        [JsonIgnore] public decimal Remaining => Math.Max(0m, TargetAmount - Saved);
        [JsonIgnore] public bool IsReached => TargetAmount > 0m && Saved >= TargetAmount;

        /// <summary>0-100.</summary>
        [JsonIgnore]
        public double Percent => TargetAmount <= 0m ? 0 : (double)Math.Min(100m, Math.Round(Saved / TargetAmount * 100m, 1));

        /// <summary>Whole months until the target date (0 if this month or past); null without a date.</summary>
        [JsonIgnore]
        public int? MonthsLeft
        {
            get
            {
                if (!TargetDate.HasValue) return null;
                var today = DateTime.Today;
                var target = TargetDate.Value;
                if (target <= today) return 0;
                int months = (target.Year - today.Year) * 12 + target.Month - today.Month;
                if (target.Day < today.Day) months--;
                return Math.Max(0, months);
            }
        }

        /// <summary>How much to put in each month to reach the target on time (whole remaining if under a month left).</summary>
        [JsonIgnore]
        public decimal? NeededPerMonth
        {
            get
            {
                if (IsReached || !TargetDate.HasValue) return null;
                int months = Math.Max(1, MonthsLeft ?? 0);
                return Math.Round(Remaining / months, 2, MidpointRounding.AwayFromZero);
            }
        }

        /// <summary>Where saved should be by today on a straight line from CreatedAt (0) to TargetDate (target).</summary>
        [JsonIgnore]
        public decimal ExpectedByToday
        {
            get
            {
                if (!TargetDate.HasValue || TargetAmount <= 0m) return 0m;
                var total = (TargetDate.Value - CreatedAt).TotalDays;
                if (total <= 0) return TargetAmount;
                var elapsed = Math.Min(total, Math.Max(0, (DateTime.Today - CreatedAt).TotalDays));
                return Math.Round(TargetAmount * (decimal)(elapsed / total), 2);
            }
        }

        [JsonIgnore]
        public SavingsGoalStatus Status
        {
            get
            {
                if (IsReached) return SavingsGoalStatus.Reached;
                if (!TargetDate.HasValue) return SavingsGoalStatus.NoDeadline;
                if (DateTime.Today > TargetDate.Value) return SavingsGoalStatus.Missed;
                return Saved >= ExpectedByToday ? SavingsGoalStatus.OnTrack : SavingsGoalStatus.Behind;
            }
        }

        [JsonIgnore]
        public string StatusLabel
        {
            get
            {
                return Loc.Get("Str_Savings_Status_" + Status);
            }
        }

        /// <summary>Line under the target date: "5 months left · 3,200.00/month", "Reached!", "Deadline passed".</summary>
        [JsonIgnore]
        public string PaceText
        {
            get
            {
                if (IsReached) return Loc.Get("Str_Savings_PaceReached");
                if (!TargetDate.HasValue) return Loc.Get("Str_Savings_PaceNoDate");
                if (DateTime.Today > TargetDate.Value) return Loc.Get("Str_Savings_PaceMissed");
                int months = MonthsLeft ?? 0;
                string left = months == 0 ? Loc.Get("Str_Savings_PaceThisMonth") : months == 1 ? Loc.Get("Str_Savings_PaceOneMonth") : Loc.Format("Str_Savings_PaceMonths", months);
                return NeededPerMonth.HasValue ? Loc.Format("Str_Savings_PacePerMonth", left, NeededPerMonth.Value.ToMoney()) : left;
            }
        }

        private void RaiseProgressChanged()
        {
            OnPropertyChanged(nameof(Remaining));
            OnPropertyChanged(nameof(IsReached));
            OnPropertyChanged(nameof(Percent));
            OnPropertyChanged(nameof(MonthsLeft));
            OnPropertyChanged(nameof(NeededPerMonth));
            OnPropertyChanged(nameof(ExpectedByToday));
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(PaceText));
        }

        public SavingsGoal Clone() => (SavingsGoal)MemberwiseClone();

        /// <summary>Copies every editable field (not Id / Saved) from another goal.</summary>
        public void CopyDetailsFrom(SavingsGoal other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Type = other.Type;
            TargetAmount = other.TargetAmount;
            TargetDate = other.TargetDate;
            CreatedAt = other.CreatedAt;
            Notes = other.Notes;
        }
    }

    /// <summary>
    /// Money added to or taken from a goal. Amount is always positive; Kind says
    /// which way. Saved to savings-entries.json by SavingsManager.
    /// </summary>
    public class SavingsEntry : ObservableObject
    {
        private int _id;
        private int _goalId;
        private SavingsEntryKind _kind = SavingsEntryKind.Deposit;
        private decimal _amount;
        private DateTime _date = DateTime.Today;
        private string _note = string.Empty;
        private SavingsGoal _goal;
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

        public int GoalId
        {
            get => _goalId;
            set => Set(ref _goalId, value);
        }

        public SavingsEntryKind Kind
        {
            get => _kind;
            set
            {
                if (Set(ref _kind, value))
                {
                    OnPropertyChanged(nameof(SignedAmount));
                    OnPropertyChanged(nameof(KindLabel));
                }
            }
        }

        public decimal Amount
        {
            get => _amount;
            set
            {
                if (Set(ref _amount, value))
                    OnPropertyChanged(nameof(SignedAmount));
            }
        }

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

        /// <summary>The account the money came from (added) or went back to (withdrawn). Null = not linked to an account.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
        }

        [JsonIgnore]
        public SavingsGoal Goal
        {
            get => _goal;
            set => Set(ref _goal, value);
        }

        [JsonIgnore] public string DisplayId => $"T-{Id:D4}";

        /// <summary>+Amount for a deposit, -Amount for a withdrawal.</summary>
        [JsonIgnore] public decimal SignedAmount => Kind == SavingsEntryKind.Withdrawal ? -Amount : Amount;

        [JsonIgnore] public string KindLabel => Loc.Get("Str_Savings_Kind_" + Kind);

        public SavingsEntry Clone() => (SavingsEntry)MemberwiseClone();

        public void CopyDetailsFrom(SavingsEntry other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            GoalId = other.GoalId;
            Goal = other.Goal;
            Kind = other.Kind;
            Amount = other.Amount;
            Date = other.Date;
            Note = other.Note;
            AccountId = other.AccountId;
        }
    }

    // =====================================================================
    //  Find / summary / validation (plain data - the logic lives in SavingsManager)
    // =====================================================================

    public enum SavingsStatusFilter
    {
        Any,
        StillSaving,
        OnTrack,
        Behind,
        Missed,
        NoDeadline,
        Reached
    }

    public sealed record SavingsFilter(string Text = "", SavingsStatusFilter Status = SavingsStatusFilter.Any)
    {
        public static SavingsFilter None { get; } = new SavingsFilter();
    }

    public sealed record SavingsSummary(int Total, int Shown, decimal Target, decimal Saved, decimal Left, int Reached, double OverallPercent);

    public enum SavingsError
    {
        None,
        NothingToSave,
        NameRequired,
        NameTooLong,         // Arg1 = max length
        TargetRequired,
        DatePast,
        NotesTooLong,        // Arg1 = max length
        PickGoal,
        AmountRequired,
        DateMissing,
        DateFuture,
        MoveBelowZero,       // Arg1 = goal name
        NothingToWithdraw,   // Arg1 = goal name
        WithdrawAtMost,      // Arg1 = available (decimal), Arg2 = goal name
        LessThanWithdrawn,
        NoteTooLong          // Arg1 = max length
    }

    public readonly record struct SavingsIssue(SavingsError Error, object Arg1 = null, object Arg2 = null);
}
