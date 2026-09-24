using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
    /// <summary>What kind of bill or spending an expense is.</summary>
    public enum ExpenseCategory
    {
        CreditCard,
        Internet,
        Electricity,
        Water,
        Phone,
        Rent,
        Groceries,
        Transportation,
        Insurance,
        Subscriptions,
        Education,
        Health,
        Other
    }

    /// <summary>How often a bill comes back. None = a one-off expense.</summary>
    public enum ExpenseRepeat
    {
        None,
        Weekly,
        Monthly,
        Quarterly,
        Yearly
    }

    /// <summary>
    /// Derived from the due date and whether it's been paid - never picked by hand:
    ///   Upcoming - not paid, due more than 7 days from now
    ///   DueSoon  - not paid, due within the next 7 days (including today)
    ///   Overdue  - not paid, due date has passed
    ///   Paid     - paid
    /// </summary>
    public enum ExpenseStatus
    {
        Upcoming,
        DueSoon,
        Overdue,
        Paid
    }

    /// <summary>
    /// Display info per category: a friendly label, a MaterialDesign icon name and
    /// a color. Kept as plain strings so the model stays UI-free - WPF converts
    /// them to PackIconKind / Brush when bound.
    /// </summary>
    public static class ExpenseCategories
    {
        public sealed class Info
        {
            public ExpenseCategory Category { get; }
            public string Label { get; }
            public string Icon { get; }
            public string Color { get; }

            public Info(ExpenseCategory category, string label, string icon, string color)
            {
                Category = category;
                Label = label;
                Icon = icon;
                Color = color;
            }

            public override string ToString() => Label;
        }

        public static IReadOnlyList<Info> All { get; } = new List<Info>
        {
            new Info(ExpenseCategory.CreditCard,     "Credit card",     "CreditCardOutline",  "#8B5CF6"),
            new Info(ExpenseCategory.Internet,       "Internet",        "Wifi",               "#0EA5E9"),
            new Info(ExpenseCategory.Electricity,    "Electricity",     "FlashOutline",       "#F59E0B"),
            new Info(ExpenseCategory.Water,          "Water",           "WaterOutline",       "#06B6D4"),
            new Info(ExpenseCategory.Phone,          "Phone",           "CellphoneBasic",     "#6366F1"),
            new Info(ExpenseCategory.Rent,           "Rent",            "HomeOutline",        "#EF4444"),
            new Info(ExpenseCategory.Groceries,      "Groceries",       "CartOutline",        "#22C55E"),
            new Info(ExpenseCategory.Transportation, "Transportation",  "CarOutline",         "#F97316"),
            new Info(ExpenseCategory.Insurance,      "Insurance",       "ShieldCheckOutline", "#14B8A6"),
            new Info(ExpenseCategory.Subscriptions,  "Subscriptions",   "PlayBoxOutline",     "#EC4899"),
            new Info(ExpenseCategory.Education,      "Education",       "SchoolOutline",      "#3B82F6"),
            new Info(ExpenseCategory.Health,         "Health",          "HeartPulse",         "#E11D48"),
            new Info(ExpenseCategory.Other,          "Other",           "DotsHorizontal",     "#64748B"),
        };

        public static Info For(ExpenseCategory category)
            => All.FirstOrDefault(i => i.Category == category) ?? All.Last();

        public static string LabelFor(ExpenseRepeat repeat)
        {
            switch (repeat)
            {
                case ExpenseRepeat.Weekly: return "Weekly";
                case ExpenseRepeat.Monthly: return "Monthly";
                case ExpenseRepeat.Quarterly: return "Every 3 months";
                case ExpenseRepeat.Yearly: return "Yearly";
                default: return "One-off";
            }
        }
    }

    /// <summary>
    /// One bill or expense - e.g. "Credit card - BPI" due on the 15th, or a
    /// one-off car repair. A repeating bill is one row per period: marking this
    /// month's paid creates next month's (see ExpenseManager.MarkPaid), so the
    /// history of what was paid when stays in the list.
    /// Saved to expenses.json by ExpenseManager.
    /// </summary>
    public class Expense : ObservableObject
    {
        public const int DueSoonDays = 7;

        private int _id;
        private string _name = string.Empty;
        private ExpenseCategory _category = ExpenseCategory.Other;
        private decimal _amount;
        private DateTime _dueDate = DateTime.Today;
        private DateTime? _paidDate;
        private ExpenseRepeat _repeat = ExpenseRepeat.None;
        private string _notes = string.Empty;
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

        /// <summary>e.g. "Credit card - BPI", "PLDT Fiber", "Meralco".</summary>
        public string Name
        {
            get => _name;
            set => Set(ref _name, value ?? string.Empty);
        }

        public ExpenseCategory Category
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

        public DateTime DueDate
        {
            get => _dueDate;
            set
            {
                if (Set(ref _dueDate, value.Date))
                    RaiseStatusChanged();
            }
        }

        /// <summary>When it was paid; null = not paid yet.</summary>
        public DateTime? PaidDate
        {
            get => _paidDate;
            set
            {
                if (Set(ref _paidDate, value?.Date))
                {
                    OnPropertyChanged(nameof(IsPaid));
                    RaiseStatusChanged();
                }
            }
        }

        public ExpenseRepeat Repeat
        {
            get => _repeat;
            set
            {
                if (Set(ref _repeat, value))
                    OnPropertyChanged(nameof(RepeatLabel));
            }
        }

        public string Notes
        {
            get => _notes;
            set => Set(ref _notes, value ?? string.Empty);
        }


        /// <summary>The account it was paid from (counts once it's paid). Null = not linked to an account.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? AccountId
        {
            get => _accountId;
            set => Set(ref _accountId, value.HasValue && value.Value > 0 ? value : null);
        }

        // ---------------------------------------------------------------- calculated (not saved)

        [JsonIgnore] public string DisplayId => $"E-{Id:D4}";
        [JsonIgnore] public bool IsPaid => PaidDate.HasValue;

        [JsonIgnore] public string CategoryLabel => ExpenseCategories.For(Category).Label;
        [JsonIgnore] public string CategoryIcon => ExpenseCategories.For(Category).Icon;
        [JsonIgnore] public string CategoryColor => ExpenseCategories.For(Category).Color;
        [JsonIgnore] public string RepeatLabel => ExpenseCategories.LabelFor(Repeat);

        /// <summary>Days until due (negative = late). Null once paid.</summary>
        [JsonIgnore]
        public int? DaysLeft => IsPaid ? (int?)null : (int)(DueDate - DateTime.Today).TotalDays;

        [JsonIgnore]
        public ExpenseStatus Status
        {
            get
            {
                if (IsPaid) return ExpenseStatus.Paid;
                int days = DaysLeft ?? 0;
                if (days < 0) return ExpenseStatus.Overdue;
                if (days <= DueSoonDays) return ExpenseStatus.DueSoon;
                return ExpenseStatus.Upcoming;
            }
        }

        /// <summary>"Due soon" rather than "DueSoon", for the status badge.</summary>
        [JsonIgnore]
        public string StatusLabel => Status == ExpenseStatus.DueSoon ? "Due soon" : Status.ToString();

        /// <summary>Short relative text for the grid: "Due today", "In 5 days", "2 days late", "Paid 09/20/2026".</summary>
        [JsonIgnore]
        public string DueText
        {
            get
            {
                if (IsPaid) return $"Paid {PaidDate.ToDateText()}";
                int days = DaysLeft ?? 0;
                if (days == 0) return "Due today";
                if (days == 1) return "Due tomorrow";
                if (days > 1) return $"In {days} days";
                return days == -1 ? "1 day late" : $"{-days} days late";
            }
        }

        /// <summary>The due date of the next bill after this one, or null for a one-off.</summary>
        public DateTime? NextDueDate() => NextDueDate(DueDate, Repeat);

        public static DateTime? NextDueDate(DateTime from, ExpenseRepeat repeat)
        {
            switch (repeat)
            {
                case ExpenseRepeat.Weekly: return from.AddDays(7);
                case ExpenseRepeat.Monthly: return from.AddMonths(1);
                case ExpenseRepeat.Quarterly: return from.AddMonths(3);
                case ExpenseRepeat.Yearly: return from.AddYears(1);
                default: return null;
            }
        }

        private void RaiseStatusChanged()
        {
            OnPropertyChanged(nameof(DaysLeft));
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(DueText));
        }

        /// <summary>Shallow copy - used by ExpenseManager to roll back a failed save.</summary>
        public Expense Clone() => (Expense)MemberwiseClone();

        /// <summary>Copies every editable field (not Id) from another expense.</summary>
        public void CopyDetailsFrom(Expense other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Name = other.Name;
            Category = other.Category;
            Amount = other.Amount;
            DueDate = other.DueDate;
            PaidDate = other.PaidDate;
            Repeat = other.Repeat;
            Notes = other.Notes;
            AccountId = other.AccountId;
        }
    }
}
