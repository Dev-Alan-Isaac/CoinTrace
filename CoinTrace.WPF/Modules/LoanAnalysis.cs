using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// How a borrower is doing, from their loans. The score (0 to 100) is made of punctuality and amount; the share of each is set in Settings (<see cref="ScoreSettings"/>, 60% and 40% at first):
///   punctuality: the share of loans that are on time (not overdue, not paid after the finish date, not behind schedule);
///   amount: what has been paid compared with what should be paid by today (paid loans count in full, and a loan is expected to be paid evenly from start to end).
/// A borrower with no loans has no score.
/// </summary>
public static class LoanAnalysis
{
    /// <summary>With the weights chosen in Settings.</summary>
    public static BorrowerStats Analyze(IReadOnlyCollection<Loan> loans, DateOnly today)
        => Analyze(loans, today, ScoreSettings.Punctuality, ScoreSettings.Behind);

    /// <param name="punctualityPercent">Percent of the score that is punctuality (the rest is the amount paid).</param>
    /// <param name="behindPercent">An active loan is behind when more than this percent of its total should already be paid but is not.</param>
    public static BorrowerStats Analyze(IReadOnlyCollection<Loan> loans, DateOnly today, int punctualityPercent, int behindPercent)
    {
        decimal behindTolerance = behindPercent / 100m;
        if (loans.Count == 0) return new BorrowerStats(0, 0, 0, 0, 0, 0, null, Attention.None);

        int active = 0, overdue = 0, behind = 0, paidLate = 0, onTime = 0;
        decimal balance = 0, expectedSum = 0, doneSum = 0;

        foreach (var loan in loans)
        {
            var state = loan.StateOn(today);
            decimal total = loan.TotalToPay;
            balance += loan.Outstanding;

            decimal expected = state == LoanState.Active ? total * Elapsed(loan, today) : total;
            expectedSum += expected;
            doneSum += Math.Min(loan.TotalPaid, expected);

            bool late;
            switch (state)
            {
                case LoanState.Overdue:
                    overdue++; active++; late = true;
                    break;
                case LoanState.Paid:
                    late = loan.CompletedOn is { } day && day > loan.End;
                    if (late) paidLate++;
                    break;
                default:
                    active++;
                    late = expected - loan.TotalPaid > behindTolerance * total;
                    if (late) behind++;
                    break;
            }
            if (!late) onTime++;
        }

        double punctuality = (double)onTime / loans.Count;
        double amount = expectedSum <= 0 ? 1 : (double)(doneSum / expectedSum);
        int score = (int)Math.Round(punctualityPercent * punctuality + (100 - punctualityPercent) * Math.Clamp(amount, 0, 1));
        var attention = overdue > 0 ? Attention.Overdue : behind > 0 ? Attention.Watch : Attention.None;
        return new BorrowerStats(loans.Count, active, overdue, behind, paidLate, balance, score, attention);
    }

    /// <summary>How much of the time between start and end has gone by (0 to 1).</summary>
    private static decimal Elapsed(Loan loan, DateOnly today)
    {
        int span = loan.End.DayNumber - loan.Start.DayNumber;
        if (span <= 0) return 1;
        return Math.Clamp((decimal)(today.DayNumber - loan.Start.DayNumber) / span, 0, 1);
    }
}
