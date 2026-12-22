namespace CoinTrace.WPF.Models;

/// <summary>Something you are saving for, as it is stored in goals.json. What is saved is not stored: it is the balance of its account.</summary>
public sealed class Goal
{
    /// <summary>The unique identifier, like "GL-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public decimal Target { get; set; }

    /// <summary>ISO code; always the currency of the account.</summary>
    public string Currency { get; set; } = "";

    /// <summary>The <see cref="Account.Id"/> whose balance is the progress. One goal per account.</summary>
    public string AccountId { get; set; } = "";

    public LoanPriority Priority { get; set; } = LoanPriority.Medium;

    /// <summary>When it should be reached, if there is a date.</summary>
    public DateOnly? TargetDate { get; set; }

    public string Notes { get; set; } = "";

    /// <summary>One of <see cref="CoinTrace.WPF.Modules.GoalIcons"/>; empty shows the plain one.</summary>
    public string Icon { get; set; } = "";

    /// <summary>The day the goal started following this account, and what the account had then: the line "behind" is measured against.</summary>
    public DateOnly Start { get; set; }

    public decimal StartBalance { get; set; }

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }
}
