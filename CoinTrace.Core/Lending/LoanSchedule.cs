namespace CoinTrace.Core.Lending;

/// <summary>One instalment of a loan, before any payment.</summary>
public sealed record ScheduledInstallment(int Number, DateOnly DueDate, decimal Amount);

/// <summary>One instalment after the payments were applied.</summary>
public sealed record InstallmentStanding(int Number, DateOnly DueDate, decimal Amount, decimal Paid, InstallmentState State)
{
    public decimal Left => Amount - Paid;
}

/// <summary>Everything about a loan on a given day: totals, instalments, status.</summary>
public sealed record LoanStanding(
    decimal Total,
    decimal Paid,
    LoanStatus Status,
    IReadOnlyList<InstallmentStanding> Installments)
{
    public decimal Balance => Math.Max(0m, Total - Paid);

    /// <summary>The first instalment not fully paid, or null when the loan is paid.</summary>
    public InstallmentStanding? Next => Installments.FirstOrDefault(i => i.State != InstallmentState.Paid);

    /// <summary>What is past its due date and still unpaid.</summary>
    public decimal OverdueAmount => Installments.Where(i => i.State == InstallmentState.Overdue).Sum(i => i.Left);
}

/// <summary>Pure maths of a loan: the schedule and how payments fill it. No storage, no clock.</summary>
public static class LoanSchedule
{
    /// <summary>Principal plus flat interest, rounded to cents.</summary>
    public static decimal TotalToRepay(decimal principal, decimal interestPercent)
        => Money.Round(principal * (1m + interestPercent / 100m));

    /// <summary>
    /// Equal instalments in cents; the cents that do not divide evenly go to the last one,
    /// so the instalments always add up to the total exactly.
    /// </summary>
    public static IReadOnlyList<ScheduledInstallment> Build(Loan loan)
    {
        int count = loan.Frequency == PaymentFrequency.Once ? 1 : Math.Max(1, loan.Installments);
        long totalCents = Money.ToCents(TotalToRepay(loan.Principal, loan.InterestPercent));
        long each = totalCents / count;

        var list = new List<ScheduledInstallment>(count);
        for (int i = 0; i < count; i++)
        {
            long cents = i == count - 1 ? totalCents - each * (count - 1) : each;
            list.Add(new ScheduledInstallment(i + 1, DueDate(loan.FirstDueDate, loan.Frequency, i), Money.FromCents(cents)));
        }
        return list;
    }

    /// <summary>
    /// Due date of instalment <paramref name="index"/> (0 = first). Monthly dates count from the
    /// first due date, so a loan due on the 31st falls on the last day of shorter months and
    /// goes back to the 31st afterwards.
    /// </summary>
    public static DateOnly DueDate(DateOnly first, PaymentFrequency frequency, int index) => frequency switch
    {
        PaymentFrequency.Weekly => first.AddDays(7 * index),
        PaymentFrequency.Biweekly => first.AddDays(14 * index),
        PaymentFrequency.Monthly => first.AddMonths(index),
        _ => first,
    };

    /// <summary>
    /// Applies the payments (oldest first) to the instalments in order and says where the loan
    /// stands on <paramref name="today"/>. A payment larger than an instalment carries over to the next.
    /// </summary>
    public static LoanStanding Evaluate(Loan loan, IEnumerable<Payment> payments, DateOnly today)
    {
        var schedule = Build(loan);
        decimal paidTotal = payments.Sum(p => p.Amount);
        decimal pool = paidTotal;

        var result = new List<InstallmentStanding>(schedule.Count);
        foreach (var s in schedule)
        {
            decimal paid = Math.Min(s.Amount, Math.Max(0m, pool));
            pool -= paid;

            InstallmentState state;
            if (paid >= s.Amount) state = InstallmentState.Paid;
            else if (s.DueDate < today) state = InstallmentState.Overdue;
            else if (s.DueDate == today) state = InstallmentState.DueToday;
            else if (paid > 0m) state = InstallmentState.Partial;
            else state = InstallmentState.Upcoming;

            result.Add(new InstallmentStanding(s.Number, s.DueDate, s.Amount, paid, state));
        }

        decimal total = schedule.Sum(s => s.Amount);
        LoanStatus status =
            paidTotal >= total ? LoanStatus.Paid
            : result.Any(i => i.State == InstallmentState.Overdue) ? LoanStatus.Overdue
            : LoanStatus.Active;

        return new LoanStanding(total, paidTotal, status, result);
    }

    /// <summary>A borrower's status from the status of each of their loans.</summary>
    public static BorrowerStatus BorrowerStatusOf(IReadOnlyCollection<LoanStatus> loans)
    {
        if (loans.Count == 0) return BorrowerStatus.NoLoans;
        if (loans.Contains(LoanStatus.Overdue)) return BorrowerStatus.Overdue;
        if (loans.Contains(LoanStatus.Active)) return BorrowerStatus.Active;
        return BorrowerStatus.Settled;
    }
}
