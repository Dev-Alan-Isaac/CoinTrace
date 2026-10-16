using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Services;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Models
{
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
                    case BudgetLevel.Over: return Loc.Format("Str_Expense_BudgetStatusOver", Fmt.Money(Spent - Limit));
                    case BudgetLevel.Warning: return Loc.Format("Str_Expense_BudgetStatusWarn", Percent.ToString("0"), Fmt.Money(Left));
                    default: return Loc.Format("Str_Expense_BudgetStatusLeft", Fmt.Money(Left));
                }
            }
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
