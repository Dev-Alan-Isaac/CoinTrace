using System.Text.Json.Serialization;

namespace CoinTrace.WPF.Models;

/// <summary>How much a loan matters to you, to know which one to look after first.</summary>
public enum LoanPriority
{
    Low,
    Medium,
    High,
}

public enum LoanState
{
    /// <summary>Still being paid and not yet due.</summary>
    Active,

    /// <summary>The finish date has passed and there is still something to pay.</summary>
    Overdue,

    /// <summary>Everything, interest included, has been paid.</summary>
    Paid,
}

/// <summary>
/// Money lent to a borrower, as it is stored in loans.json.
/// The interest is a percentage of the amount for the whole loan (not per month or per year), so the total to pay is amount + amount x interest / 100.
/// </summary>
public sealed class Loan
{
    /// <summary>The unique identifier, like "LN-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    /// <summary>What the loan is for, to know what is being paid (for example "Car repair"). Required for new loans.</summary>
    public string Name { get; set; } = "";

    /// <summary>The <see cref="Borrower.Id"/> of the person it was lent to.</summary>
    public string BorrowerId { get; set; } = "";

    public LoanPriority Priority { get; set; } = LoanPriority.Medium;

    /// <summary>The <see cref="Account.Id"/> the money was lent from, or empty when none was chosen.</summary>
    public string AccountId { get; set; } = "";

    /// <summary>What was lent.</summary>
    public decimal Amount { get; set; }

    /// <summary>Interest in percent of the amount, for the whole loan.</summary>
    public decimal InterestPercent { get; set; }

    /// <summary>What had been paid back before the deposits were used (interest included). The deposits are added to it, see <see cref="TotalPaid"/>.</summary>
    public decimal Paid { get; set; }

    /// <summary>The sum of the deposits of this loan. Not stored here: <see cref="CoinTrace.WPF.Modules.LoanStore"/> fills it when it hands the loan out.</summary>
    [JsonIgnore]
    public decimal Deposited { get; set; }

    /// <summary>The date of the latest deposit, if any (filled like <see cref="Deposited"/>).</summary>
    [JsonIgnore]
    public DateOnly? LastDeposit { get; set; }

    /// <summary>Everything paid so far: <see cref="Paid"/> plus the deposits.</summary>
    [JsonIgnore]
    public decimal TotalPaid => Paid + Deposited;

    /// <summary>The day the loan was completed, when it is paid: the last deposit, or the stored <see cref="PaidOn"/>, whichever is later.</summary>
    [JsonIgnore]
    public DateOnly? CompletedOn => Outstanding > 0 ? null : LastDeposit is { } d && (PaidOn is not { } p || d > p) ? d : PaidOn;

    /// <summary>
    /// How it is paid: 1 (or 0, for loans made before this existed) = in full, one payment by the finish date; more than 1 = that many monthly
    /// instalments, and the finish date is the start plus that many months.
    /// </summary>
    public int Installments { get; set; } = 1;

    /// <summary>When it started.</summary>
    public DateOnly Start { get; set; }

    /// <summary>When it has to be finished paying.</summary>
    public DateOnly End { get; set; }

    /// <summary>The day the last payment completed it. Set by the app when Paid reaches the total.</summary>
    public DateOnly? PaidOn { get; set; }

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }

    [JsonIgnore]
    public decimal TotalToPay => Math.Round(Amount * (1 + InterestPercent / 100m), 2, MidpointRounding.AwayFromZero);

    [JsonIgnore]
    public bool InInstallments => Installments > 1;

    /// <summary>One instalment (the total, rounded; the last one may differ by a few cents), or the whole total when it is paid in full.</summary>
    [JsonIgnore]
    public decimal InstallmentAmount => InInstallments ? Math.Round(TotalToPay / Installments, 2, MidpointRounding.AwayFromZero) : TotalToPay;

    [JsonIgnore]
    public decimal Interest => TotalToPay - Amount;

    [JsonIgnore]
    public decimal Outstanding => Math.Max(0, TotalToPay - TotalPaid);

    /// <summary>What was paid over the total to pay.</summary>
    [JsonIgnore]
    public decimal Extra => Math.Max(0, TotalPaid - TotalToPay);

    public LoanState StateOn(DateOnly today) => Outstanding <= 0 ? LoanState.Paid : End < today ? LoanState.Overdue : LoanState.Active;
}

/// <summary>Whether a borrower needs your attention.</summary>
public enum Attention
{
    None,

    /// <summary>Behind the payment schedule, but nothing is due yet.</summary>
    Watch,

    /// <summary>Has a loan past its finish date that is not paid.</summary>
    Overdue,
}

/// <summary>What the loans say about one borrower (worked out by <see cref="CoinTrace.WPF.Modules.LoanAnalysis"/>).</summary>
public readonly record struct BorrowerStats(
    int Loans, int Active, int Overdue, int Behind, int PaidLate, decimal Balance, int? Score, Attention Attention);

/// <summary>A payment received on a loan, as it is stored in deposits.json. The borrower is the one of the loan.</summary>
public sealed class Deposit
{
    /// <summary>The unique identifier, like "DP-0001". Made by the app and never changed afterwards.</summary>
    public string Id { get; set; } = "";

    /// <summary>The <see cref="Loan.Id"/> this payment is for.</summary>
    public string LoanId { get; set; } = "";

    /// <summary>The <see cref="Account.Id"/> the money went into, or empty when none was chosen.</summary>
    public string AccountId { get; set; } = "";

    /// <summary>The day it was paid.</summary>
    public DateOnly Date { get; set; }

    public decimal Amount { get; set; }

    public string Note { get; set; } = "";

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }
}
