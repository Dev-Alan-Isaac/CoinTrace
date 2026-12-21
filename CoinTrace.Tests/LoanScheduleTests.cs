using CoinTrace.Core.Lending;

namespace CoinTrace.Tests;

public class LoanScheduleTests
{
    private static readonly DateOnly Start = new(2026, 1, 10);

    private static Loan Make(decimal principal, decimal interest, int count, PaymentFrequency f, DateOnly? firstDue = null) => new()
    {
        Id = 1,
        BorrowerId = 1,
        Principal = principal,
        InterestPercent = interest,
        StartDate = Start,
        FirstDueDate = firstDue ?? Start.AddDays(7),
        Installments = count,
        Frequency = f,
    };

    private static Payment Pay(decimal amount, int day = 12) => new() { LoanId = 1, Amount = amount, Date = new DateOnly(2026, 1, day) };

    [Fact]
    public void Total_adds_flat_interest_rounded_to_cents()
    {
        Assert.Equal(1100m, LoanSchedule.TotalToRepay(1000m, 10m));
        Assert.Equal(1000.01m, LoanSchedule.TotalToRepay(1000m, 0.0005m));
    }

    [Fact]
    public void Uneven_cents_go_to_the_last_installment_and_sum_exactly()
    {
        var s = LoanSchedule.Build(Make(1000m, 0m, 3, PaymentFrequency.Weekly));
        Assert.Equal(new[] { 333.33m, 333.33m, 333.34m }, s.Select(i => i.Amount));
        Assert.Equal(1000m, s.Sum(i => i.Amount));
    }

    [Fact]
    public void Once_always_has_one_installment()
    {
        var s = LoanSchedule.Build(Make(500m, 20m, 6, PaymentFrequency.Once));
        Assert.Single(s);
        Assert.Equal(600m, s[0].Amount);
    }

    [Fact]
    public void Weekly_and_biweekly_dates_step_by_days()
    {
        var first = new DateOnly(2026, 2, 1);
        Assert.Equal(new DateOnly(2026, 2, 15), LoanSchedule.DueDate(first, PaymentFrequency.Weekly, 2));
        Assert.Equal(new DateOnly(2026, 3, 1), LoanSchedule.DueDate(first, PaymentFrequency.Biweekly, 2));
    }

    [Fact]
    public void Monthly_from_the_31st_clamps_then_returns_to_the_31st()
    {
        var s = LoanSchedule.Build(Make(300m, 0m, 3, PaymentFrequency.Monthly, new DateOnly(2026, 1, 31)));
        Assert.Equal(new[] { new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 31) }, s.Select(i => i.DueDate));
    }

    [Fact]
    public void Payments_fill_installments_in_order_and_carry_over()
    {
        var loan = Make(300m, 0m, 3, PaymentFrequency.Weekly);   // 100 due 17, 24, 31 Jan
        var st = LoanSchedule.Evaluate(loan, new[] { Pay(150m) }, new DateOnly(2026, 1, 12));

        Assert.Equal(InstallmentState.Paid, st.Installments[0].State);
        Assert.Equal(50m, st.Installments[1].Paid);
        Assert.Equal(InstallmentState.Partial, st.Installments[1].State);
        Assert.Equal(InstallmentState.Upcoming, st.Installments[2].State);
        Assert.Equal(150m, st.Balance);
        Assert.Equal(LoanStatus.Active, st.Status);
        Assert.Equal(2, st.Next!.Number);
    }

    [Fact]
    public void Unpaid_past_due_is_overdue_and_counts_what_is_left()
    {
        var loan = Make(300m, 0m, 3, PaymentFrequency.Weekly);
        var st = LoanSchedule.Evaluate(loan, new[] { Pay(40m) }, new DateOnly(2026, 1, 25));

        Assert.Equal(LoanStatus.Overdue, st.Status);
        Assert.Equal(InstallmentState.Overdue, st.Installments[0].State);
        Assert.Equal(InstallmentState.Overdue, st.Installments[1].State);
        Assert.Equal(160m, st.OverdueAmount);   // 60 left of the first + 100 of the second
    }

    [Fact]
    public void Due_today_is_not_overdue_yet()
    {
        var loan = Make(100m, 0m, 1, PaymentFrequency.Once);
        var st = LoanSchedule.Evaluate(loan, Array.Empty<Payment>(), loan.FirstDueDate);
        Assert.Equal(InstallmentState.DueToday, st.Installments[0].State);
        Assert.Equal(LoanStatus.Active, st.Status);
    }

    [Fact]
    public void Fully_paid_loan_is_paid_even_when_late()
    {
        var loan = Make(100m, 10m, 1, PaymentFrequency.Once);
        var st = LoanSchedule.Evaluate(loan, new[] { Pay(110m, 30) }, new DateOnly(2026, 3, 1));
        Assert.Equal(LoanStatus.Paid, st.Status);
        Assert.Equal(0m, st.Balance);
        Assert.Null(st.Next);
    }

    [Theory]
    [InlineData(new LoanStatus[0], BorrowerStatus.NoLoans)]
    [InlineData(new[] { LoanStatus.Paid, LoanStatus.Overdue }, BorrowerStatus.Overdue)]
    [InlineData(new[] { LoanStatus.Paid, LoanStatus.Active }, BorrowerStatus.Active)]
    [InlineData(new[] { LoanStatus.Paid }, BorrowerStatus.Settled)]
    public void Borrower_status_follows_the_worst_loan(LoanStatus[] loans, BorrowerStatus expected)
        => Assert.Equal(expected, LoanSchedule.BorrowerStatusOf(loans));
}
