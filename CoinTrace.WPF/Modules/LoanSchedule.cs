using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

public enum InstalmentState
{
    Pending,
    Partial,
    Overdue,
    Paid,
}

/// <summary>One payment the borrower has to make.</summary>
public sealed record Instalment(int Number, DateOnly Due, decimal Amount, decimal Paid, InstalmentState State);

/// <summary>
/// The payments of a loan and how far what has been paid reaches into them (the oldest is covered first).
/// The dates and amounts are the ones <see cref="LoanReminderPlanner"/> reminds about.
/// </summary>
public static class LoanSchedule
{
    public static List<Instalment> Of(Loan loan, DateOnly today)
    {
        int n = loan.InInstallments ? loan.Installments : 1;
        decimal Cumulative(int j) => j >= n ? loan.TotalToPay : Math.Round(loan.TotalToPay * j / n, 2, MidpointRounding.AwayFromZero);

        var rows = new List<Instalment>(n);
        for (int j = 1; j <= n; j++)
        {
            decimal before = Cumulative(j - 1), amount = Cumulative(j) - before;
            decimal paid = Math.Clamp(loan.TotalPaid - before, 0, amount);
            var due = loan.InInstallments ? loan.Start.AddMonths(j) : loan.End;
            var state = paid + 0.005m >= amount ? InstalmentState.Paid
                : due < today ? InstalmentState.Overdue
                : paid > 0 ? InstalmentState.Partial
                : InstalmentState.Pending;
            rows.Add(new Instalment(j, due, amount, paid, state));
        }
        return rows;
    }
}
