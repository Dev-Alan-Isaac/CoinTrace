using CoinTrace.Core;
using CoinTrace.Core.Data;
using CoinTrace.Core.Lending;

namespace CoinTrace.Tests;

public sealed class LendingServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateOnly Today { get; set; } = new(2026, 6, 15);
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), "cointrace-test-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly FixedClock _clock = new();
    private readonly LendingService _service;
    private readonly SettingsStore _settings;

    public LendingServiceTests()
    {
        var db = new Database(_file);
        _service = new LendingService(new LendingStore(db), _clock);
        _settings = new SettingsStore(db);
    }

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }

    private long AddBorrower(string name = "Ana")
    {
        var r = _service.SaveBorrower(new Borrower { Name = name });
        Assert.True(r.Ok);
        return r.Id;
    }

    private long AddLoan(long borrowerId, decimal principal = 1000m, decimal interest = 10m)
    {
        var r = _service.SaveLoan(new Loan
        {
            BorrowerId = borrowerId,
            Principal = principal,
            InterestPercent = interest,
            StartDate = new DateOnly(2026, 6, 1),
            FirstDueDate = new DateOnly(2026, 7, 1),
            Installments = 2,
            Frequency = PaymentFrequency.Monthly,
        });
        Assert.True(r.Ok, r.Error.ToString());
        return r.Id;
    }

    [Fact]
    public void Borrower_round_trips_and_names_are_trimmed()
    {
        long id = AddBorrower("  Luis  ");
        var b = Assert.Single(_service.Snapshot().Borrowers);
        Assert.Equal(id, b.Borrower.Id);
        Assert.Equal("Luis", b.Borrower.Name);
        Assert.Equal(_clock.Today, b.Borrower.CreatedOn);
        Assert.Equal(BorrowerStatus.NoLoans, b.Status);
    }

    [Fact]
    public void Same_name_in_other_case_is_refused()
    {
        AddBorrower("Ana");
        Assert.Equal(LendingError.NameTaken, _service.SaveBorrower(new Borrower { Name = "ANA" }).Error);
        Assert.Equal(LendingError.NameRequired, _service.SaveBorrower(new Borrower { Name = "  " }).Error);
    }

    [Fact]
    public void Borrower_with_loans_cannot_be_deleted()
    {
        long b = AddBorrower();
        long loan = AddLoan(b);
        Assert.Equal(LendingError.BorrowerHasLoans, _service.DeleteBorrower(b).Error);

        Assert.True(_service.DeleteLoan(loan, withPayments: false).Ok);
        Assert.True(_service.DeleteBorrower(b).Ok);
        Assert.Empty(_service.Snapshot().Borrowers);
    }

    [Fact]
    public void Loan_amounts_survive_storage_exactly()
    {
        long b = AddBorrower();
        AddLoan(b, 1234.56m, 7.5m);
        var s = Assert.Single(_service.Snapshot().Loans);
        Assert.Equal(1234.56m, s.Loan.Principal);
        Assert.Equal(7.5m, s.Loan.InterestPercent);
        Assert.Equal(1327.15m, s.Standing.Total);   // 1234.56 * 1.075 = 1327.152
        Assert.Equal("Ana", s.BorrowerName);
    }

    [Fact]
    public void Payment_larger_than_the_balance_or_in_the_future_is_refused()
    {
        long loan = AddLoan(AddBorrower());   // total 1100
        Assert.Equal(LendingError.PaymentMoreThanBalance,
            _service.RecordPayment(new Payment { LoanId = loan, Amount = 1100.01m, Date = _clock.Today }).Error);
        Assert.Equal(LendingError.PaymentInFuture,
            _service.RecordPayment(new Payment { LoanId = loan, Amount = 10m, Date = _clock.Today.AddDays(1) }).Error);
        Assert.Equal(LendingError.PaymentBeforeLoanStart,
            _service.RecordPayment(new Payment { LoanId = loan, Amount = 10m, Date = new DateOnly(2026, 5, 31) }).Error);

        Assert.True(_service.RecordPayment(new Payment { LoanId = loan, Amount = 1100m, Date = _clock.Today }).Ok);
        var snap = _service.Snapshot();
        Assert.Equal(LoanStatus.Paid, snap.Loans[0].Standing.Status);
        Assert.Equal(BorrowerStatus.Settled, snap.Borrowers[0].Status);
        Assert.Equal(1100m, snap.Totals.CollectedThisMonth);
    }

    [Fact]
    public void Loan_with_payments_needs_consent_and_takes_them_along()
    {
        long loan = AddLoan(AddBorrower());
        Assert.True(_service.RecordPayment(new Payment { LoanId = loan, Amount = 100m, Date = _clock.Today }).Ok);

        Assert.Equal(LendingError.LoanHasPayments, _service.DeleteLoan(loan, withPayments: false).Error);
        Assert.True(_service.DeleteLoan(loan, withPayments: true).Ok);
        Assert.Empty(_service.Snapshot().Payments);
    }

    [Fact]
    public void Editing_a_loan_below_what_was_paid_is_refused()
    {
        long b = AddBorrower();
        long loan = AddLoan(b);
        Assert.True(_service.RecordPayment(new Payment { LoanId = loan, Amount = 600m, Date = _clock.Today }).Ok);

        var edited = _service.Snapshot().Loans[0].Loan with { Principal = 500m, InterestPercent = 0m };
        Assert.Equal(LendingError.TotalBelowPaid, _service.SaveLoan(edited).Error);
    }

    [Fact]
    public void Totals_and_due_list_follow_the_clock()
    {
        long loan = AddLoan(AddBorrower());   // 550 due 1 Jul, 550 due 1 Aug
        _clock.Today = new DateOnly(2026, 7, 5);
        var snap = _service.Snapshot();

        Assert.Equal(1100m, snap.Totals.StillOwed);
        Assert.Equal(550m, snap.Totals.Overdue);
        Assert.Equal(1, snap.Totals.OverdueLoans);
        var due = Assert.Single(snap.DueWithin(14));
        Assert.Equal(loan, due.Loan.Loan.Id);
        Assert.Equal(InstallmentState.Overdue, due.Installment.State);
    }

    [Fact]
    public void Changed_fires_only_after_a_successful_change()
    {
        int count = 0;
        _service.Changed += (_, _) => count++;
        _service.SaveBorrower(new Borrower { Name = "" });
        Assert.Equal(0, count);
        AddBorrower();
        Assert.Equal(1, count);
    }

    [Fact]
    public void Settings_store_and_replace_values()
    {
        Assert.Equal("Light", _settings.Get("Theme", "Light"));
        _settings.Set("Theme", "Dark");
        _settings.Set("Theme", "Dark");
        Assert.Equal("Dark", _settings.Get("Theme", "Light"));
    }

    [Fact]
    public void Opening_an_existing_file_again_keeps_the_data()
    {
        AddBorrower("Kept");
        var again = new LendingService(new LendingStore(new Database(_file)), _clock);
        Assert.Equal("Kept", Assert.Single(again.Snapshot().Borrowers).Borrower.Name);
    }
}
