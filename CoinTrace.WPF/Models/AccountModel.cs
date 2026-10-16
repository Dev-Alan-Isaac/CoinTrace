using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    /// <summary>What an account is connected to (optional): a savings goal or a debt.</summary>
    public enum AccountLinkKind
    {
        None,
        Savings,
        Debt
    }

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
            public Info(AccountType type, string icon, string color) { Type = type; Icon = icon; Color = color; }
            public AccountType Type { get; }
            public string Label => Loc.Get("Str_Account_Type_" + Type);
            public string Icon { get; }
            public string Color { get; }
            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(AccountType.Cash,    "Cash",          "#22C55E"),
            new Info(AccountType.Bank,    "Bank",          "#3B82F6"),
            new Info(AccountType.EWallet, "CellphoneNfc",  "#0EA5E9"),
            new Info(AccountType.Other,   "WalletOutline", "#64748B"),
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
        private int? _linkedGoalId;
        private int? _linkedDebtId;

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

        /// <summary>Optional: the savings goal this account holds the money for. Never set together with LinkedDebtId.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? LinkedGoalId
        {
            get => _linkedGoalId;
            set
            {
                if (Set(ref _linkedGoalId, value.HasValue && value.Value > 0 ? value : null))
                {
                    OnPropertyChanged(nameof(LinkLabel));
                    OnPropertyChanged(nameof(LinkKind));
                }
            }
        }

        /// <summary>Optional: the debt this account is for (a credit card, a loan account). Never set together with LinkedGoalId.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? LinkedDebtId
        {
            get => _linkedDebtId;
            set
            {
                if (Set(ref _linkedDebtId, value.HasValue && value.Value > 0 ? value : null))
                {
                    OnPropertyChanged(nameof(LinkLabel));
                    OnPropertyChanged(nameof(LinkKind));
                }
            }
        }

        /// <summary>"Savings: Emergency fund" / "Debt: BPI Visa", or empty when not connected (or the target was deleted).</summary>
        [JsonIgnore]
        public string LinkLabel
        {
            get
            {
                if (LinkedGoalId.HasValue)
                {
                    var goal = SavingsManager.Instance.FindGoal(LinkedGoalId.Value);
                    if (goal != null) return Loc.Format("Str_Account_LinkSavings", goal.Name);
                }
                if (LinkedDebtId.HasValue)
                {
                    var debt = DebtManager.Instance.Find(LinkedDebtId.Value);
                    if (debt != null) return Loc.Format("Str_Account_LinkDebt", debt.Name);
                }
                return string.Empty;
            }
        }

        /// <summary>Current balance (opening + everything linked). Set by AccountManager; not saved.</summary>
        [JsonIgnore]
        public decimal Balance
        {
            get => _balance;
            set
            {
                if (Set(ref _balance, value))
                {
                    OnPropertyChanged(nameof(PickerLabel));
                    OnPropertyChanged(nameof(IsOverdrawn));
                }
            }
        }

        /// <summary>How many records are linked to it (0 = it can be deleted). Not saved.</summary>
        [JsonIgnore]
        public int MovementCount
        {
            get => _movementCount;
            set => Set(ref _movementCount, value);
        }

        [JsonIgnore] public bool IsOverdrawn => Balance < 0m;
        [JsonIgnore] public string StatusLabel => Loc.Get(IsArchived ? "Str_Account_StatusClosed" : "Str_Account_StatusOpen");

        /// <summary>Which kind of thing the account is connected to (None when not connected or the target was deleted).</summary>
        [JsonIgnore]
        public AccountLinkKind LinkKind
        {
            get
            {
                if (LinkedGoalId.HasValue && SavingsManager.Instance.FindGoal(LinkedGoalId.Value) != null) return AccountLinkKind.Savings;
                if (LinkedDebtId.HasValue && DebtManager.Instance.Find(LinkedDebtId.Value) != null) return AccountLinkKind.Debt;
                return AccountLinkKind.None;
            }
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
            LinkedGoalId = other.LinkedGoalId;
            LinkedDebtId = other.LinkedDebtId;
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
        [JsonIgnore] public string KindLabel => Loc.Get(IsTransfer ? "Str_Account_KindTransfer" : ToAccountId.HasValue ? "Str_Account_KindAdded" : "Str_Account_KindOut");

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
    //  Find / summary / validation (plain data - the logic lives in AccountManager)
    // =====================================================================

    /// <summary>The open / closed choice of the Find sidebar.</summary>
    public enum AccountStatusFilter
    {
        Open,
        Closed,
        All
    }

    /// <summary>The Find sidebar choices. Type / Link null = any.</summary>
    public sealed record AccountFilter(
        string Text = "",
        AccountType? Type = null,
        AccountStatusFilter Status = AccountStatusFilter.Open,
        AccountLinkKind? Link = null)
    {
        public static AccountFilter None { get; } = new AccountFilter();

        /// <summary>Anything other than the default view (open accounts, no search).</summary>
        public bool IsActive => !string.IsNullOrWhiteSpace(Text) || Type.HasValue || Link.HasValue || Status != AccountStatusFilter.Open;
    }

    /// <summary>Numbers for the footer; money counts open accounts only.</summary>
    public sealed record AccountSummary(int Total, int Shown, int Open, int Closed, decimal Balance, decimal SavingsLinked, decimal DebtLinked);

    /// <summary>What is wrong with the account form (the view turns this into a translated message).</summary>
    public enum AccountError
    {
        None,
        NothingToSave,
        NameRequired,
        NameTooLong,    // Arg = max length
        NameTaken,      // Arg = the name
        DateMissing
    }

    public readonly record struct AccountIssue(AccountError Error, object Arg = null);

    /// <summary>What is wrong with the transfer / add / take-out form.</summary>
    public enum TransferError
    {
        None,
        NothingToSave,
        PickAccount,
        FromMissing,
        ToMissing,
        SameAccount,
        AmountRequired,
        FeeNegative,
        DateMissing,
        DateFuture,
        NoteTooLong     // Arg = max length
    }

    public readonly record struct TransferIssue(TransferError Error, object Arg = null);
}
