using System.Text.Json.Serialization;

namespace CoinTrace.WPF.Models;

public enum DebtState
{
    Active,

    /// <summary>The next due date has passed and there is still something to pay.</summary>
    Overdue,

    /// <summary>Everything, interest included, has been paid.</summary>
    Paid,
}

/// <summary>
/// Money you owe, as it is stored in debts.json with its payments. The interest is a percentage of the amount for the whole debt (like the loans you
/// give), so the total to pay is amount + amount x interest / 100, and the balance is that total minus everything paid.
/// </summary>
public sealed class Debt
{
    /// <summary>The unique identifier, like "DB-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>One of <see cref="CoinTrace.WPF.Modules.DebtCategories"/>; empty shows "Other".</summary>
    public string Category { get; set; } = "";

    /// <summary>What was borrowed.</summary>
    public decimal Amount { get; set; }

    public decimal InterestPercent { get; set; }

    /// <summary>What had been paid before the payments recorded here.</summary>
    public decimal Paid { get; set; }

    public DateOnly NextDue { get; set; }

    /// <summary>The day of the month the payments fall on, so a debt due on the 31st comes back to the 31st after February.</summary>
    public int AnchorDay { get; set; }

    public List<DebtPayment> Payments { get; set; } = [];

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }

    [JsonIgnore]
    public decimal TotalToPay => Math.Round(Amount * (1 + InterestPercent / 100m), 2, MidpointRounding.AwayFromZero);

    [JsonIgnore]
    public decimal TotalPaid => Paid + Payments.Sum(p => p.Amount);

    [JsonIgnore]
    public decimal Balance => Math.Max(0, TotalToPay - TotalPaid);

    public DebtState StateOn(DateOnly today) => Balance <= 0 ? DebtState.Paid : NextDue < today ? DebtState.Overdue : DebtState.Active;
}

/// <summary>One payment made on a debt.</summary>
public sealed class DebtPayment
{
    /// <summary>Like "PY-0001", unique across all debts.</summary>
    public string Id { get; set; } = "";

    public DateOnly Date { get; set; }

    public decimal Amount { get; set; }

    /// <summary>The <see cref="Account.Id"/> it was paid from, or empty.</summary>
    public string AccountId { get; set; } = "";

    public string Note { get; set; } = "";

    /// <summary>The next due date before and after this payment moved it, so deleting the payment can put it back.</summary>
    public DateOnly DueBefore { get; set; }

    public DateOnly DueAfter { get; set; }

    public DateTime Created { get; set; }
}
