namespace CoinTrace.Core.Lending;

/// <summary>Why a change was refused. The app shows Str_Error_&lt;code&gt;.</summary>
public enum LendingError
{
    None,
    NameRequired,
    NameTooLong,
    NameTaken,
    TextTooLong,
    BorrowerNotFound,
    BorrowerHasLoans,
    AmountMustBePositive,
    AmountTooLarge,
    InterestOutOfRange,
    InstallmentsOutOfRange,
    FirstDueBeforeStart,
    LoanNotFound,
    LoanHasPayments,
    TotalBelowPaid,
    PaymentMoreThanBalance,
    PaymentBeforeLoanStart,
    PaymentInFuture,
    PaymentNotFound,
}

/// <summary>Result of a change: the saved record's id, or the reason it was refused.</summary>
public readonly record struct LendingResult(LendingError Error, long Id = 0)
{
    public bool Ok => Error == LendingError.None;
    public static LendingResult Fail(LendingError error) => new(error);
    public static LendingResult Done(long id) => new(LendingError.None, id);
}

/// <summary>Checks on single records. Rules that need other records (names taken, balances) live in <see cref="LendingService"/>.</summary>
public static class LendingRules
{
    public const int MaxNameLength = 80;
    public const int MaxTextLength = 1000;
    public const decimal MaxAmount = 100_000_000m;
    public const decimal MaxInterestPercent = 1000m;
    public const int MaxInstallments = 520;

    public static LendingError Check(Borrower b)
    {
        string name = b.Name.Trim();
        if (name.Length == 0) return LendingError.NameRequired;
        if (name.Length > MaxNameLength) return LendingError.NameTooLong;
        if (b.Phone.Length > MaxNameLength || b.Address.Length > MaxTextLength || b.Notes.Length > MaxTextLength)
            return LendingError.TextTooLong;
        return LendingError.None;
    }

    public static LendingError Check(Loan l)
    {
        if (l.Principal <= 0m) return LendingError.AmountMustBePositive;
        if (l.Principal > MaxAmount) return LendingError.AmountTooLarge;
        if (l.InterestPercent < 0m || l.InterestPercent > MaxInterestPercent) return LendingError.InterestOutOfRange;
        if (l.Installments < 1 || l.Installments > MaxInstallments) return LendingError.InstallmentsOutOfRange;
        if (l.FirstDueDate < l.StartDate) return LendingError.FirstDueBeforeStart;
        if (l.Notes.Length > MaxTextLength) return LendingError.TextTooLong;
        return LendingError.None;
    }

    public static LendingError Check(Payment p, Loan loan, decimal balanceBefore, DateOnly today)
    {
        if (p.Amount <= 0m) return LendingError.AmountMustBePositive;
        if (p.Amount > balanceBefore) return LendingError.PaymentMoreThanBalance;
        if (p.Date < loan.StartDate) return LendingError.PaymentBeforeLoanStart;
        if (p.Date > today) return LendingError.PaymentInFuture;
        if (p.Note.Length > MaxTextLength) return LendingError.TextTooLong;
        return LendingError.None;
    }

    /// <summary>A "once" loan always has one instalment, whatever was typed.</summary>
    public static Loan Normalize(Loan l) => l with
    {
        Principal = Money.Round(l.Principal),
        InterestPercent = Math.Round(l.InterestPercent, 4),
        Installments = l.Frequency == PaymentFrequency.Once ? 1 : l.Installments,
        Notes = l.Notes.Trim(),
    };

    public static Borrower Normalize(Borrower b) => b with
    {
        Name = b.Name.Trim(),
        Phone = b.Phone.Trim(),
        Address = b.Address.Trim(),
        Notes = b.Notes.Trim(),
    };
}
