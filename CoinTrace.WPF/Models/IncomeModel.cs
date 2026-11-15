using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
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
            public Info(IncomeCategory category, string label, string icon, string color) { Category = category; Icon = icon; Color = color; }
            public IncomeCategory Category { get; }
            /// <summary>The name in the current language (Str_Income_Cat_*).</summary>
            public string Label => Loc.Get("Str_Income_Cat_" + Category);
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
        private ExpenseRepeat _repeat;
        private DateTime? _nextDate;

        public int Id
        {
            get => _id;
            set { if (Set(ref _id, value)) OnPropertyChanged(nameof(DisplayId)); }
        }

        /// <summary>
        /// A repeating income (a salary): this record is the "master". When <see cref="NextDate"/> arrives the app
        /// adds a normal one-off income with the same details (IncomeManager.GenerateDue). None = a one-off.
        /// </summary>
        public ExpenseRepeat Repeat
        {
            get => _repeat;
            set
            {
                if (Set(ref _repeat, value))
                {
                    OnPropertyChanged(nameof(IsRecurring));
                    OnPropertyChanged(nameof(RepeatLabel));
                    OnPropertyChanged(nameof(CategoryLine));
                }
            }
        }

        /// <summary>The date the next copy is added (only for a repeating income).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public DateTime? NextDate
        {
            get => _nextDate;
            set => Set(ref _nextDate, value?.Date);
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

        [JsonIgnore] public bool IsRecurring => Repeat != ExpenseRepeat.None;
        [JsonIgnore] public string RepeatLabel => Loc.Get("Str_Expense_Repeat_" + Repeat);

        /// <summary>Second line of the Source cell: the category, plus how often it repeats when it does.</summary>
        [JsonIgnore] public string CategoryLine => IsRecurring ? $"{CategoryLabel}  ·  {RepeatLabel}" : CategoryLabel;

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
            Repeat = other.Repeat;
            NextDate = other.NextDate;
        }
    }

    // =====================================================================
    //  Find / summary / validation (plain data - the logic lives in IncomeManager)
    // =====================================================================

    public enum IncomePeriod
    {
        AnyTime,
        Today,
        Last7Days,
        ThisMonth,
        LastMonth,
        ThisYear,
        Custom       // From / To of the filter (either may be empty = no limit on that side)
    }

    /// <summary>The Find sidebar choices. A null Category means "all categories".</summary>
    public sealed record IncomeFilter(string Text = "", IncomePeriod Period = IncomePeriod.AnyTime, IncomeCategory? Category = null, DateTime? From = null, DateTime? To = null)
    {
        public static IncomeFilter None { get; } = new IncomeFilter();
    }

    /// <summary>One line of the "By category" list.</summary>
    public sealed record IncomeCategoryTotal(string Label, string Icon, string Color, decimal Amount);

    /// <summary>Numbers for the footer and the category list, over the rows shown.</summary>
    public sealed record IncomeSummary(int Total, int Shown, decimal Sum, decimal? Average, decimal? PerMonth, IReadOnlyList<IncomeCategoryTotal> ByCategory);

    public enum IncomeError
    {
        None,
        NothingToSave,
        AmountRequired,
        DateMissing,
        DateFuture,
        SourceTooLong,   // Arg = max length
        NotesTooLong     // Arg = max length
    }

    public readonly record struct IncomeIssue(IncomeError Error, object Arg = null);
}
