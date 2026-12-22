namespace CoinTrace.WPF.Models;

/// <summary>How a category is doing against its budget in a month.</summary>
public enum BudgetState
{
    OnTrack,

    /// <summary>Used at least <see cref="Budget.NearLimitPercent"/> percent of it.</summary>
    NearLimit,

    /// <summary>Spent more than the budget.</summary>
    Over,

    /// <summary>The category has expenses that month but no budget.</summary>
    NoBudget,
}

/// <summary>
/// How much you plan to spend on a category, as it is stored in budgets.json. It is linked to the expenses by the category name
/// (the same text, upper or lower case does not matter): what was spent is the sum of the expenses due that month in that category.
/// </summary>
public sealed class Budget
{
    /// <summary>A budget that has used this percent of its amount is "near the limit".</summary>
    public const int NearLimitPercent = 80;

    /// <summary>The unique identifier, like "BG-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    public string Category { get; set; } = "";

    /// <summary>The most to spend on the category in a month.</summary>
    public decimal Amount { get; set; }

    /// <summary>The first day of the one month this budget is for, or null when it is for every month. A budget for one month wins over the one for every month.</summary>
    public DateOnly? Month { get; set; }

    public string Notes { get; set; } = "";

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }

    public bool AppliesTo(DateOnly month) => Month is not { } m || (m.Year == month.Year && m.Month == month.Month);

    public static BudgetState StateFor(decimal budget, decimal spent)
        => spent > budget ? BudgetState.Over : budget > 0 && spent * 100 >= budget * NearLimitPercent ? BudgetState.NearLimit : BudgetState.OnTrack;
}
