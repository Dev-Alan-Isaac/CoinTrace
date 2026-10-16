using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    public enum DebtKind
    {
        CreditCard,
        PersonalLoan,
        BankLoan,
        Family,     // borrowed from family / friends
        Other
    }

    public static class DebtKinds
    {
        public sealed class Info
        {
            public Info(DebtKind kind, string icon, string color) { Kind = kind; Icon = icon; Color = color; }
            public DebtKind Kind { get; }
            public string Label => Loc.Get("Str_Debt_Kind_" + Kind);
            public string Icon { get; }
            public string Color { get; }
            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(DebtKind.CreditCard,   "CreditCardOutline",   "#EF4444"),
            new Info(DebtKind.PersonalLoan, "AccountCashOutline",  "#F59E0B"),
            new Info(DebtKind.BankLoan,     "Bank",                "#3B82F6"),
            new Info(DebtKind.Family,       "AccountGroupOutline", "#8B5CF6"),
            new Info(DebtKind.Other,        "FileDocumentOutline", "#64748B"),
        };

        public static Info For(DebtKind kind) => All.FirstOrDefault(i => i.Kind == kind) ?? All.Last();
        public static string LabelFor(DebtKind kind) => For(kind).Label;
        public static string IconFor(DebtKind kind) => For(kind).Icon;
    }

    /// <summary>Where a debt stands: still owed, due within a week, or cleared.</summary>
    public enum DebtStatus
    {
        Open,
        DueSoon,
        PaidOff
    }
    /// <summary>
    /// Money you owe: a credit card balance, a loan you took. Balance =
    /// OpeningBalance + charges + interest - payments (worked out by DebtManager).
    /// Saved to debts.json.
    /// </summary>
    public class Debt : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private string _lender = string.Empty;
        private DebtKind _kind = DebtKind.CreditCard;
        private DateTime _startDate = DateTime.Today;
        private decimal _openingBalance;
        private decimal _interestRate;
        private decimal _minimumPayment;
        private int _dueDay;
        private string _notes = string.Empty;
        private decimal _balance;
        private decimal _paid;
        private DateTime? _lastPaymentDate;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        /// <summary>e.g. "BPI Visa", "SSS salary loan", "Tita Nena".</summary>
        public string Name
        {
            get => _name;
            set => Set(ref _name, value ?? string.Empty);
        }

        public string Lender
        {
            get => _lender;
            set => Set(ref _lender, value ?? string.Empty);
        }

        public DebtKind Kind
        {
            get => _kind;
            set
            {
                if (Set(ref _kind, value))
                {
                    OnPropertyChanged(nameof(KindLabel));
                    OnPropertyChanged(nameof(KindIcon));
                    OnPropertyChanged(nameof(KindColor));
                }
            }
        }

        /// <summary>When you started tracking it (the opening balance is as of this day).</summary>
        public DateTime StartDate
        {
            get => _startDate;
            set => Set(ref _startDate, value.Date);
        }

        public decimal OpeningBalance
        {
            get => _openingBalance;
            set => Set(ref _openingBalance, value);
        }

        /// <summary>Yearly interest in percent (credit cards: about 36-42%). 0 = none. Used by the payoff planner.</summary>
        public decimal InterestRate
        {
            get => _interestRate;
            set => Set(ref _interestRate, value);
        }

        /// <summary>The least you have to pay each month.</summary>
        public decimal MinimumPayment
        {
            get => _minimumPayment;
            set => Set(ref _minimumPayment, value);
        }

        /// <summary>Day of the month the payment is due (1-31); 0 = no fixed day.</summary>
        public int DueDay
        {
            get => _dueDay;
            set { if (Set(ref _dueDay, Math.Max(0, Math.Min(31, value)))) OnPropertyChanged(nameof(NextDueDate)); }
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        // ---------------------------------------------------------------- worked out (not saved)

        [JsonIgnore]
        public decimal Balance
        {
            get => _balance;
            set
            {
                if (Set(ref _balance, value))
                {
                    OnPropertyChanged(nameof(IsPaidOff));
                    OnPropertyChanged(nameof(PaidPercent));
                    OnPropertyChanged(nameof(Status));
                    OnPropertyChanged(nameof(StatusLabel));
                    OnPropertyChanged(nameof(NextDueDate));
                }
            }
        }

        [JsonIgnore]
        public decimal Paid
        {
            get => _paid;
            set { if (Set(ref _paid, value)) OnPropertyChanged(nameof(PaidPercent)); }
        }

        [JsonIgnore]
        public DateTime? LastPaymentDate
        {
            get => _lastPaymentDate;
            set => Set(ref _lastPaymentDate, value);
        }

        [JsonIgnore] public string DisplayId => $"DB-{Id:D4}";
        [JsonIgnore] public string KindLabel => DebtKinds.LabelFor(Kind);
        [JsonIgnore] public string KindIcon => DebtKinds.IconFor(Kind);
        [JsonIgnore] public string KindColor => DebtKinds.For(Kind).Color;

        /// <summary>Due within this many days counts as "due soon".</summary>
        public const int DueSoonDays = 7;

        [JsonIgnore]
        public DebtStatus Status
        {
            get
            {
                if (IsPaidOff) return DebtStatus.PaidOff;
                var due = NextDueDate;
                return due.HasValue && (due.Value - DateTime.Today).TotalDays <= DueSoonDays ? DebtStatus.DueSoon : DebtStatus.Open;
            }
        }

        [JsonIgnore] public string StatusLabel => Loc.Get("Str_Debt_Status_" + Status);
        [JsonIgnore] public bool IsPaidOff => Balance <= 0m;
        [JsonIgnore] public double PaidPercent => Paid + Balance <= 0m ? 100 : (double)Math.Round(Paid / (Paid + Math.Max(0m, Balance)) * 100m, 1);

        /// <summary>Next due date from DueDay (this month if not passed yet, else next month).</summary>
        [JsonIgnore]
        public DateTime? NextDueDate
        {
            get
            {
                if (DueDay <= 0 || IsPaidOff) return null;
                var today = DateTime.Today;
                DateTime For(DateTime month) => new DateTime(month.Year, month.Month, Math.Min(DueDay, DateTime.DaysInMonth(month.Year, month.Month)));
                var thisMonth = For(today);
                return thisMonth >= today ? thisMonth : For(today.AddMonths(1));
            }
        }

        public Debt Clone() => (Debt)MemberwiseClone();

        public void CopyDetailsFrom(Debt other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Lender = other.Lender;
            Kind = other.Kind;
            StartDate = other.StartDate;
            OpeningBalance = other.OpeningBalance;
            InterestRate = other.InterestRate;
            MinimumPayment = other.MinimumPayment;
            DueDay = other.DueDay;
            Notes = other.Notes;
        }
    }

    public enum DebtEntryKind
    {
        Payment,    // lowers the balance
        Charge,     // new purchase / more borrowed - raises it
        Interest    // interest or fees added - raises it
    }

    /// <summary>One change to a debt. Saved to debt-entries.json by DebtManager.</summary>
    public class DebtEntry : ObservableObject
    {
        private int _id;
        private int _debtId;
        private DateTime _date = DateTime.Today;
        private DebtEntryKind _kind = DebtEntryKind.Payment;
        private decimal _amount;
        private int? _accountId;
        private string _note = string.Empty;
        private Debt _debt;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        public int DebtId
        {
            get => _debtId;
            set => Set(ref _debtId, value);
        }

        public DateTime Date
        {
            get => _date;
            set => Set(ref _date, value.Date);
        }

        public DebtEntryKind Kind
        {
            get => _kind;
            set { if (Set(ref _kind, value)) { OnPropertyChanged(nameof(KindLabel)); OnPropertyChanged(nameof(SignedAmount)); } }
        }

        public decimal Amount
        {
            get => _amount;
            set { if (Set(ref _amount, value)) OnPropertyChanged(nameof(SignedAmount)); }
        }

        /// <summary>
        /// Payment: the account it was paid from. Charge: the account the borrowed
        /// cash went into (leave empty for card purchases). Null = not linked.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
        }

        public string Note
        {
            get => _note;
            set => Set(ref _note, value ?? string.Empty);
        }

        [JsonIgnore]
        public Debt Debt
        {
            get => _debt;
            set => Set(ref _debt, value);
        }

        [JsonIgnore] public string DisplayId => $"DP-{Id:D4}";
        [JsonIgnore] public string KindLabel => Loc.Get("Str_Debt_EntryKind_" + Kind);
        /// <summary>Effect on the balance: payments negative, charges and interest positive.</summary>
        [JsonIgnore] public decimal SignedAmount => Kind == DebtEntryKind.Payment ? -Amount : Amount;

        public DebtEntry Clone() => (DebtEntry)MemberwiseClone();

        public void CopyDetailsFrom(DebtEntry other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            DebtId = other.DebtId;
            Debt = other.Debt;
            Date = other.Date;
            Kind = other.Kind;
            Amount = other.Amount;
            AccountId = other.AccountId;
            Note = other.Note;
        }
    }

    // =====================================================================
    //  Find / summary / validation (plain data - the logic lives in DebtManager)
    // =====================================================================

    public enum DebtStatusFilter
    {
        All,
        StillOwed,      // open or due soon
        DueSoon,
        PaidOff
    }

    /// <summary>The Find sidebar choices. Kind null = any type.</summary>
    public sealed record DebtFilter(string Text = "", DebtKind? Kind = null, DebtStatusFilter Status = DebtStatusFilter.All)
    {
        public static DebtFilter None { get; } = new DebtFilter();

        public bool IsActive => !string.IsNullOrWhiteSpace(Text) || Kind.HasValue || Status != DebtStatusFilter.All;
    }

    /// <summary>Numbers for the footer, over the debts shown.</summary>
    public sealed record DebtSummary(int Total, int Shown, int StillOwed, int PaidOff, decimal Owed, decimal Minimums, decimal PaidThisMonth, decimal PaidTotal);

    /// <summary>What is wrong with the debt form (the view turns this into a translated message).</summary>
    public enum DebtError
    {
        None,
        NothingToSave,
        NameRequired,
        NameTooLong,        // Arg = max length
        BalanceNegative,
        RateRange,
        MinimumNegative,
        DueDayRange,
        DateMissing,
        DateFuture
    }

    public readonly record struct DebtIssue(DebtError Error, object Arg = null);

    /// <summary>What is wrong with the payment / charge / interest form.</summary>
    public enum DebtEntryError
    {
        None,
        NothingToSave,
        PickDebt,
        AmountRequired,
        DateMissing,
        DateFuture,
        DateBeforeStart,    // Arg = the debt's start date
        AlreadyPaid,        // Arg = debt name
        AmountTooHigh,      // Arg = what is owed (decimal), Arg2 = debt name
        NoteTooLong         // Arg = max length
    }

    public readonly record struct DebtEntryIssue(DebtEntryError Error, object Arg = null, object Arg2 = null);
}