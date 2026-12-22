using System.Text.Json.Serialization;

namespace CoinTrace.WPF.Models;

/// <summary>How often an expense comes back.</summary>
public enum ExpenseRepeat
{
    None,
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>What is stored: paid or not. Whether a pending expense is late depends on the day, see <see cref="Expense.StateOn"/>.</summary>
public enum ExpenseStatus
{
    Pending,
    Paid,
}

/// <summary>What is shown: the stored status, with "Overdue" for a pending expense whose due date has passed.</summary>
public enum ExpenseState
{
    Pending,
    Overdue,
    Paid,
}

/// <summary>An expense to pay, as it is stored in expenses.json.</summary>
public sealed class Expense
{
    /// <summary>The unique identifier, like "EX-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    /// <summary>What kind of expense it is (Rent, Food...). The Budgets page will use it to compare each category with its budget.</summary>
    public string Category { get; set; } = "";

    public decimal Amount { get; set; }

    public DateOnly DueDate { get; set; }

    public ExpenseRepeat Repeat { get; set; } = ExpenseRepeat.None;

    public ExpenseStatus Status { get; set; } = ExpenseStatus.Pending;

    /// <summary>The day it was marked as paid.</summary>
    public DateOnly? PaidOn { get; set; }

    /// <summary>The <see cref="Account.Id"/> the money is paid from, or empty when none was chosen.</summary>
    public string AccountId { get; set; } = "";

    public string Notes { get; set; } = "";

    /// <summary>The day of the month the series started on, so a monthly expense of the 31st comes back on the 28th in February and the 31st again after.</summary>
    public int AnchorDay { get; set; }

    /// <summary>The next one of a repeating expense was already created (when this one was first marked as paid), so it is never created twice.</summary>
    public bool Renewed { get; set; }

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }

    public ExpenseState StateOn(DateOnly today)
        => Status == ExpenseStatus.Paid ? ExpenseState.Paid : DueDate < today ? ExpenseState.Overdue : ExpenseState.Pending;

    /// <summary>The due date of the next one, or null when it does not repeat.</summary>
    [JsonIgnore]
    public DateOnly? NextDue
    {
        get
        {
            if (Repeat == ExpenseRepeat.None) return null;
            if (Repeat == ExpenseRepeat.Weekly) return DueDate.AddDays(7);
            int months = Repeat == ExpenseRepeat.Yearly ? 12 : 1;
            var moved = DueDate.AddMonths(months);
            int day = Math.Min(AnchorDay > 0 ? AnchorDay : DueDate.Day, DateTime.DaysInMonth(moved.Year, moved.Month));
            return new DateOnly(moved.Year, moved.Month, day);
        }
    }
}
