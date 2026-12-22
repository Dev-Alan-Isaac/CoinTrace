namespace CoinTrace.Tests;

[TestClass]
public class LoanQuoteTests
{
    private static readonly DateOnly Start = new(2026, 1, 31);

    private static Quote Of(QuoteInput input)
    {
        var quote = LoanQuote.Of(input, out string? problem);
        Assert.IsNull(problem);
        return quote!;
    }

    [TestMethod]
    public void WholeLoanPercentMatchesHowLentKeepsIt()
    {
        var q = Of(new(10000, 0, 15, false, 6, false, Start));
        Assert.AreEqual(1500m, q.Interest);
        Assert.AreEqual(11500m, q.Rows.Sum(r => r.Payment));
        Assert.AreEqual(15m, q.WholeLoanPercent);
        Assert.AreEqual(new DateOnly(2026, 2, 28), q.Rows[0].Due);
        var single = Of(new(10000, 0, 15, false, 6, true, Start));
        Assert.AreEqual(11500m, single.Rows.Single().Payment);
        Assert.AreEqual(new DateOnly(2026, 7, 31), single.LastDue);
    }

    [TestMethod]
    public void YearlyRateAmortizesToZeroWithInsurance()
    {
        // 100,000 at 12% a year over 12 months is 8,884.88 a month
        var q = Of(new(125000, 25000, 12, true, 12, false, Start, MonthlyInsurance: 100, YearlyInsurance: 1200, Fees: 500));
        Assert.AreEqual(100000m, q.Borrowed);
        Assert.AreEqual(8884.88m, q.Rows[0].Principal + q.Rows[0].Interest);
        Assert.AreEqual(1000m, q.Rows[0].Interest);
        Assert.AreEqual(200m, q.Rows[0].Insurance);
        Assert.AreEqual(0m, q.Rows[^1].Balance);
        Assert.AreEqual(100000m, q.Rows.Sum(r => r.Principal));
        Assert.AreEqual(25000m + 500m + q.LoanTotal + 2400m, q.Total);
    }

    [TestMethod]
    public void BadInputIsRefused()
    {
        Assert.IsNull(LoanQuote.Of(new(100, 100, 5, true, 12, false, Start), out var down));
        Assert.AreEqual("Str_Quote_DownInvalid", down);
        Assert.IsNull(LoanQuote.Of(new(100, 0, 5, true, 361, false, Start), out var term));
        Assert.AreEqual("Str_Quote_TermInvalid", term);
    }
}
