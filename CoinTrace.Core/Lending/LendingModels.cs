namespace CoinTrace.Core.Lending;

/// <summary>Someone you lend money to.</summary>
public sealed record Borrower
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Address { get; init; } = "";
    public string Notes { get; init; } = "";
    public DateOnly CreatedOn { get; init; }
}

/// <summary>How often a loan's instalments fall due.</summary>
public enum PaymentFrequency
{
    Once,
    Weekly,
    Biweekly,
    Monthly,
}

/// <summary>
/// Money lent to one borrower. The amount to pay back is the principal plus a flat
/// interest percentage of it, split into equal instalments starting on <see cref="FirstDueDate"/>.
/// </summary>
public sealed record Loan
{
    public long Id { get; init; }
    public long BorrowerId { get; init; }
    public decimal Principal { get; init; }
    /// <summary>Flat interest on the principal, in percent (10 = pay back 110 %).</summary>
    public decimal InterestPercent { get; init; }
    public DateOnly StartDate { get; init; }
    public DateOnly FirstDueDate { get; init; }
    public int Installments { get; init; } = 1;
    public PaymentFrequency Frequency { get; init; } = PaymentFrequency.Once;
    public string Notes { get; init; } = "";
}

public enum PaymentMethod
{
    Cash,
    Transfer,
}

/// <summary>Money received against a loan.</summary>
public sealed record Payment
{
    public long Id { get; init; }
    public long LoanId { get; init; }
    public DateOnly Date { get; init; }
    public decimal Amount { get; init; }
    public PaymentMethod Method { get; init; } = PaymentMethod.Cash;
    public string Note { get; init; } = "";
}

/// <summary>Where a loan stands today.</summary>
public enum LoanStatus
{
    Active,
    Overdue,
    Paid,
}

/// <summary>Where a borrower stands today, from their loans.</summary>
public enum BorrowerStatus
{
    NoLoans,
    Active,
    Overdue,
    Settled,
}

/// <summary>State of one instalment after the payments are applied in date order.</summary>
public enum InstallmentState
{
    Upcoming,
    DueToday,
    Partial,
    Overdue,
    Paid,
}
