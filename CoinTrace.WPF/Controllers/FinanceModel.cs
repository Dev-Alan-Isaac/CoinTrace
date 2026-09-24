using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    // =====================================================================
    //  Accounts / wallets
    // =====================================================================

    public enum AccountType
    {
        Cash,
        Bank,
        EWallet,    // GCash, Maya...
        Other
    }

    public static class AccountTypes
    {
        public sealed class Info
        {
            public Info(AccountType type, string label, string icon, string color) { Type = type; Label = label; Icon = icon; Color = color; }
            public AccountType Type { get; }
            public string Label { get; }
            public string Icon { get; }
            public string Color { get; }
            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(AccountType.Cash,    "Cash",            "Cash",              "#22C55E"),
            new Info(AccountType.Bank,    "Bank account",    "Bank",              "#3B82F6"),
            new Info(AccountType.EWallet, "E-wallet",        "CellphoneNfc",      "#0EA5E9"),
            new Info(AccountType.Other,   "Other",           "WalletOutline",     "#64748B"),
        };

        public static Info For(AccountType type) => All.FirstOrDefault(i => i.Type == type) ?? All.Last();
    }

    /// <summary>
    /// Somewhere money is kept: a wallet, a bank account, GCash. Only the opening
    /// balance is saved; the current Balance is worked out by FinanceLedger from
    /// everything linked to the account (income, paid bills, loan payments,
    /// transfers...), so it can't drift. Saved to accounts.json by AccountManager.
    /// </summary>
    public class Account : ObservableObject
    {
        private int _id;
        private string _name = string.Empty;
        private AccountType _type = AccountType.Cash;
        private decimal _openingBalance;
        private DateTime _openingDate = DateTime.Today;
        private bool _isArchived;
        private string _notes = string.Empty;
        private decimal _balance;
        private int _movementCount;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        /// <summary>e.g. "Wallet", "BPI Savings", "GCash".</summary>
        public string Name
        {
            get => _name;
            set { if (Set(ref _name, value ?? string.Empty)) OnPropertyChanged(nameof(PickerLabel)); }
        }

        public AccountType Type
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

        /// <summary>What was in it when you started tracking it.</summary>
        public decimal OpeningBalance
        {
            get => _openingBalance;
            set => Set(ref _openingBalance, value);
        }

        public DateTime OpeningDate
        {
            get => _openingDate;
            set => Set(ref _openingDate, value.Date);
        }

        /// <summary>Closed accounts are hidden from pickers but keep their history.</summary>
        public bool IsArchived
        {
            get => _isArchived;
            set => Set(ref _isArchived, value);
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        /// <summary>Current balance (opening + everything linked). Set by AccountManager; not saved.</summary>
        [JsonIgnore]
        public decimal Balance
        {
            get => _balance;
            set { if (Set(ref _balance, value)) OnPropertyChanged(nameof(PickerLabel)); }
        }

        /// <summary>How many records are linked to it (0 = it can be deleted). Not saved.</summary>
        [JsonIgnore]
        public int MovementCount
        {
            get => _movementCount;
            set => Set(ref _movementCount, value);
        }

        [JsonIgnore] public string DisplayId => $"A-{Id:D4}";
        [JsonIgnore] public string TypeLabel => AccountTypes.For(Type).Label;
        [JsonIgnore] public string TypeIcon => AccountTypes.For(Type).Icon;
        [JsonIgnore] public string TypeColor => AccountTypes.For(Type).Color;

        /// <summary>"GCash · ₱2,450.00" for account pickers.</summary>
        [JsonIgnore] public string PickerLabel => $"{Name}  ·  {Fmt.Money(Balance)}";

        public Account Clone() => (Account)MemberwiseClone();

        public void CopyDetailsFrom(Account other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Type = other.Type;
            OpeningBalance = other.OpeningBalance;
            OpeningDate = other.OpeningDate;
            IsArchived = other.IsArchived;
            Notes = other.Notes;
        }
    }

    /// <summary>
    /// Money moved between accounts, or in/out of one account by hand:
    ///   From + To  = a transfer (e.g. bank -> GCash)
    ///   To only    = money added that isn't income (a correction, a found 500)
    ///   From only  = money taken out that isn't a bill (a correction, cash lost)
    /// Saved to account-transfers.json by AccountManager.
    /// </summary>
    public class AccountTransfer : ObservableObject
    {
        private int _id;
        private DateTime _date = DateTime.Today;
        private int? _fromAccountId;
        private int? _toAccountId;
        private decimal _amount;
        private decimal _fee;
        private string _note = string.Empty;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        public DateTime Date
        {
            get => _date;
            set => Set(ref _date, value.Date);
        }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? FromAccountId
        {
            get => _fromAccountId;
            set { if (Set(ref _fromAccountId, value.HasValue && value.Value > 0 ? value : null)) OnPropertyChanged(nameof(KindLabel)); }
        }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? ToAccountId
        {
            get => _toAccountId;
            set { if (Set(ref _toAccountId, value.HasValue && value.Value > 0 ? value : null)) OnPropertyChanged(nameof(KindLabel)); }
        }

        /// <summary>The amount that arrives (or is added / removed). Always positive.</summary>
        public decimal Amount
        {
            get => _amount;
            set => Set(ref _amount, value);
        }

        /// <summary>Transfer fee charged on the "from" side (e.g. ₱15 bank fee). 0 = none.</summary>
        public decimal Fee
        {
            get => _fee;
            set => Set(ref _fee, Math.Max(0m, value));
        }

        public string Note
        {
            get => _note;
            set => Set(ref _note, value ?? string.Empty);
        }

        [JsonIgnore] public string DisplayId => $"X-{Id:D4}";
        [JsonIgnore] public bool IsTransfer => FromAccountId.HasValue && ToAccountId.HasValue;
        [JsonIgnore] public string KindLabel => IsTransfer ? "Transfer" : ToAccountId.HasValue ? "Added" : "Taken out";

        public AccountTransfer Clone() => (AccountTransfer)MemberwiseClone();

        public void CopyDetailsFrom(AccountTransfer other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Date = other.Date;
            FromAccountId = other.FromAccountId;
            ToAccountId = other.ToAccountId;
            Amount = other.Amount;
            Fee = other.Fee;
            Note = other.Note;
        }
    }

    // =====================================================================
    //  Income
    // =====================================================================

    public enum IncomeCategory
    {
        Salary,
        SideJob,
        Sales,
        Business,
        Commission,
        Allowance,
        Gift,
        Interest,
        Refund,
        Other
    }

    public static class IncomeCategories
    {
        public sealed class Info
        {
            public Info(IncomeCategory category, string label, string icon, string color) { Category = category; Label = label; Icon = icon; Color = color; }
            public IncomeCategory Category { get; }
            public string Label { get; }
            public string Icon { get; }
            public string Color { get; }
            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(IncomeCategory.Salary,     "Salary",          "BriefcaseOutline",   "#3B82F6"),
            new Info(IncomeCategory.SideJob,    "Side job",        "HammerWrench",       "#8B5CF6"),
            new Info(IncomeCategory.Sales,      "Sales",           "StorefrontOutline",  "#22C55E"),
            new Info(IncomeCategory.Business,   "Business",        "DomainPlus",         "#14B8A6"),
            new Info(IncomeCategory.Commission, "Commission",      "PercentOutline",     "#F59E0B"),
            new Info(IncomeCategory.Allowance,  "Allowance",       "HandCoinOutline",    "#EC4899"),
            new Info(IncomeCategory.Gift,       "Gift",            "GiftOutline",        "#E11D48"),
            new Info(IncomeCategory.Interest,   "Interest",        "BankTransferIn",     "#0EA5E9"),
            new Info(IncomeCategory.Refund,     "Refund",          "CashRefund",         "#F97316"),
            new Info(IncomeCategory.Other,      "Other",           "DotsHorizontal",     "#64748B"),
        };

        public static Info For(IncomeCategory category) => All.FirstOrDefault(i => i.Category == category) ?? All.Last();
    }

    /// <summary>Money received that isn't a loan payment: salary, side jobs, sales... Saved to incomes.json by IncomeManager.</summary>
    public class Income : ObservableObject
    {
        private int _id;
        private DateTime _date = DateTime.Today;
        private string _source = string.Empty;
        private IncomeCategory _category = IncomeCategory.Salary;
        private decimal _amount;
        private int? _accountId;
        private string _notes = string.Empty;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        public DateTime Date
        {
            get => _date;
            set => Set(ref _date, value.Date);
        }

        /// <summary>Who paid / what for, e.g. "ACME payroll", "Logo design for Ana".</summary>
        public string Source
        {
            get => _source;
            set => Set(ref _source, value ?? string.Empty);
        }

        public IncomeCategory Category
        {
            get => _category;
            set
            {
                if (Set(ref _category, value))
                {
                    OnPropertyChanged(nameof(CategoryLabel));
                    OnPropertyChanged(nameof(CategoryIcon));
                    OnPropertyChanged(nameof(CategoryColor));
                }
            }
        }

        public decimal Amount
        {
            get => _amount;
            set => Set(ref _amount, value);
        }

        /// <summary>The account it went into. Null = not linked.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }

        [JsonIgnore] public string DisplayId => $"I-{Id:D4}";
        [JsonIgnore] public string CategoryLabel => IncomeCategories.For(Category).Label;
        [JsonIgnore] public string CategoryIcon => IncomeCategories.For(Category).Icon;
        [JsonIgnore] public string CategoryColor => IncomeCategories.For(Category).Color;

        public Income Clone() => (Income)MemberwiseClone();

        public void CopyDetailsFrom(Income other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Date = other.Date;
            Source = other.Source;
            Category = other.Category;
            Amount = other.Amount;
            AccountId = other.AccountId;
            Notes = other.Notes;
        }
    }

    // =====================================================================
    //  Budgets
    // =====================================================================

    /// <summary>A monthly spending limit for one expense category. Saved to budgets.json by BudgetManager.</summary>
    public class Budget
    {
        public ExpenseCategory Category { get; set; }
        public decimal MonthlyLimit { get; set; }
    }

    public enum BudgetLevel
    {
        Ok,
        Warning,    // 80% or more used
        Over        // more than the limit
    }

    /// <summary>One category's budget for one month (worked out, not saved).</summary>
    public sealed class BudgetLine
    {
        public const double WarningPercent = 80;

        public ExpenseCategory Category { get; set; }
        public decimal Limit { get; set; }
        public decimal Spent { get; set; }
        public int BillCount { get; set; }

        public string Label => ExpenseCategories.For(Category).Label;
        public string Icon => ExpenseCategories.For(Category).Icon;
        public string Color => ExpenseCategories.For(Category).Color;
        public decimal Left => Limit - Spent;
        public double Percent => Limit <= 0m ? 0 : (double)Math.Round(Spent / Limit * 100m, 1);
        /// <summary>For a progress bar: 0-100.</summary>
        public double BarPercent => Math.Min(100, Percent);

        public BudgetLevel Level => Spent > Limit ? BudgetLevel.Over : Percent >= WarningPercent ? BudgetLevel.Warning : BudgetLevel.Ok;

        public string StatusText
        {
            get
            {
                switch (Level)
                {
                    case BudgetLevel.Over: return $"{Fmt.Money(Spent - Limit)} over";
                    case BudgetLevel.Warning: return $"{Percent:0}% used · {Fmt.Money(Left)} left";
                    default: return $"{Fmt.Money(Left)} left";
                }
            }
        }
    }

    // =====================================================================
    //  Debts you owe
    // =====================================================================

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
        public static string LabelFor(DebtKind kind)
        {
            switch (kind)
            {
                case DebtKind.CreditCard: return "Credit card";
                case DebtKind.PersonalLoan: return "Personal loan";
                case DebtKind.BankLoan: return "Bank / salary loan";
                case DebtKind.Family: return "Family / friends";
                default: return "Other";
            }
        }

        public static string IconFor(DebtKind kind)
        {
            switch (kind)
            {
                case DebtKind.CreditCard: return "CreditCardOutline";
                case DebtKind.PersonalLoan: return "AccountCashOutline";
                case DebtKind.BankLoan: return "Bank";
                case DebtKind.Family: return "AccountGroupOutline";
                default: return "FileDocumentOutline";
            }
        }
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
            set { if (Set(ref _balance, value)) { OnPropertyChanged(nameof(IsPaidOff)); OnPropertyChanged(nameof(PaidPercent)); } }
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
        [JsonIgnore] public string KindLabel => Kind == DebtEntryKind.Payment ? "Payment" : Kind == DebtEntryKind.Charge ? "New charge" : "Interest / fee";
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
    //  Net worth
    // =====================================================================

    /// <summary>Net worth at one moment, split into what you own and what you owe.</summary>
    public sealed class NetWorthBreakdown
    {
        public decimal Accounts { get; set; }        // positive account balances
        public decimal Savings { get; set; }         // money in savings goals
        public decimal LentOut { get; set; }         // still owed to you on loans
        public decimal LentOutOverdue { get; set; }  // of which, late
        public decimal Debts { get; set; }           // what you owe on debts
        public decimal NegativeAccounts { get; set; } // accounts below zero (overdrawn)

        public decimal Assets => Accounts + Savings + LentOut;
        public decimal Liabilities => Debts + NegativeAccounts;
        public decimal NetWorth => Assets - Liabilities;
    }

    /// <summary>Net worth as recorded for one month. Saved to networth-history.json.</summary>
    public class NetWorthSnapshot
    {
        /// <summary>First day of the month.</summary>
        public DateTime Month { get; set; }
        /// <summary>When it was last updated (the latest value in that month is kept).</summary>
        public DateTime TakenAt { get; set; }
        public decimal Accounts { get; set; }
        public decimal Savings { get; set; }
        public decimal LentOut { get; set; }
        public decimal Debts { get; set; }
        public decimal NegativeAccounts { get; set; }

        [JsonIgnore] public decimal Assets => Accounts + Savings + LentOut;
        [JsonIgnore] public decimal Liabilities => Debts + NegativeAccounts;
        [JsonIgnore] public decimal NetWorth => Assets - Liabilities;
        [JsonIgnore] public string MonthLabel => Month.ToString("MMM yyyy");
    }
}
