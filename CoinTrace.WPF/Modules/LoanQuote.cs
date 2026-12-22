namespace CoinTrace.WPF.Modules;

/// <summary>What a loan would cost. <see cref="Price"/> minus <see cref="Down"/> is borrowed.</summary>
/// <param name="PerYear">True: the rate is per year, charged each month on what is still owed (vehicles, mortgages).
/// False: the rate is a percentage of the amount for the whole loan (how Lent and Debts keep it).</param>
/// <param name="Single">Paid in one payment after <see cref="Months"/> months instead of monthly.</param>
public sealed record QuoteInput(
    decimal Price, decimal Down, decimal Rate, bool PerYear, int Months, bool Single, DateOnly Start,
    decimal MonthlyInsurance = 0, decimal YearlyInsurance = 0, decimal Fees = 0);

public sealed record QuoteRow(int Number, DateOnly Due, decimal Principal, decimal Interest, decimal Insurance, decimal Balance)
{
    public decimal Payment => Principal + Interest + Insurance;
}

public sealed record Quote(QuoteInput Input, decimal Borrowed, decimal Interest, decimal Insurance, IReadOnlyList<QuoteRow> Rows)
{
    /// <summary>Loan and interest, without insurance.</summary>
    public decimal LoanTotal => Borrowed + Interest;

    /// <summary>Everything it costs you: down payment, fees, the loan, its interest and the insurance.</summary>
    public decimal Total => Input.Down + Input.Fees + LoanTotal + Insurance;

    public DateOnly LastDue => Rows[^1].Due;

    /// <summary>The interest as a percentage of the amount for the whole loan, the way Lent and Debts keep it (2 decimals).</summary>
    public decimal WholeLoanPercent => Math.Round(Interest * 100 / Borrowed, 2, MidpointRounding.AwayFromZero);
}

public static class LoanQuote
{
    private static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>The quote, or null with the key of the text that says what is wrong.</summary>
    public static Quote? Of(QuoteInput q, out string? problem)
    {
        problem = q.Price <= 0 || q.Price > LoanStore.MaxAmount ? "Str_Quote_AmountInvalid"
            : q.Down < 0 || q.Down >= q.Price ? "Str_Quote_DownInvalid"
            : q.Rate < 0 || q.Rate > 200 ? "Str_Quote_RateInvalid"
            : q.Months < 1 || q.Months > LoanStore.MaxInstallments ? "Str_Quote_TermInvalid"
            : q.MonthlyInsurance < 0 || q.YearlyInsurance < 0 || q.Fees < 0
                || q.MonthlyInsurance > LoanStore.MaxAmount || q.YearlyInsurance > LoanStore.MaxAmount || q.Fees > LoanStore.MaxAmount ? "Str_Quote_ExtraInvalid"
            : q.Start.Year is < 2000 or > 2100 ? "Str_Quote_DateInvalid"
            : null;
        if (problem != null) return null;

        decimal borrowed = Money(q.Price - q.Down);
        int n = q.Single ? 1 : q.Months;
        // insurance is paid with each payment; in one payment it is all the months together
        decimal Insurance(int months) => Money((q.MonthlyInsurance + q.YearlyInsurance / 12m) * months);

        var rows = new List<QuoteRow>(n);
        if (q.PerYear && !q.Single && q.Rate > 0)
        {
            // fixed monthly payment (French amortization): interest on what is still owed, the rest pays the loan down
            double r = (double)q.Rate / 1200;
            decimal payment = Money(borrowed * (decimal)(r / (1 - Math.Pow(1 + r, -n))));
            decimal balance = borrowed;
            for (int j = 1; j <= n; j++)
            {
                decimal interest = Money(balance * q.Rate / 1200m);
                decimal principal = j == n ? balance : Math.Min(balance, payment - interest);
                balance -= principal;
                rows.Add(new(j, q.Start.AddMonths(j), principal, interest, Insurance(1), balance));
            }
        }
        else
        {
            decimal total = Money(q.PerYear ? borrowed * q.Rate / 100m * q.Months / 12m : borrowed * q.Rate / 100m);
            decimal Part(decimal whole, int j) => j >= n ? whole : Money(whole * j / n);
            for (int j = 1; j <= n; j++)
                rows.Add(new(j, q.Start.AddMonths(q.Single ? q.Months : j), Part(borrowed, j) - Part(borrowed, j - 1),
                    Part(total, j) - Part(total, j - 1), Insurance(q.Single ? q.Months : 1), borrowed - Part(borrowed, j)));
        }
        return new(q, borrowed, rows.Sum(x => x.Interest), rows.Sum(x => x.Insurance), rows);
    }
}
