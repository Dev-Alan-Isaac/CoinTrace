using CoinTrace.Core.Data;

namespace CoinTrace.Core.Lending;

public sealed record BorrowerSummary(Borrower Borrower, int LoanCount, decimal Lent, decimal Owed, decimal Overdue, BorrowerStatus Status);

public sealed record LoanSummary(Loan Loan, string BorrowerName, LoanStanding Standing, IReadOnlyList<Payment> Payments);

public sealed record PaymentRow(Payment Payment, LoanSummary Loan);

/// <summary>An instalment that is overdue or due soon, for the Home page.</summary>
public sealed record DueItem(LoanSummary Loan, InstallmentStanding Installment);

public sealed record LendingTotals(decimal StillOwed, decimal Overdue, decimal LentOut, decimal CollectedThisMonth, int ActiveLoans, int OverdueLoans);

/// <summary>Everything about lending on one day, worked out once from the stored records.</summary>
public sealed class LendingSnapshot
{
    public DateOnly Today { get; }
    public IReadOnlyList<BorrowerSummary> Borrowers { get; }
    public IReadOnlyList<LoanSummary> Loans { get; }
    public IReadOnlyList<PaymentRow> Payments { get; }
    public LendingTotals Totals { get; }

    internal LendingSnapshot(DateOnly today, List<Borrower> borrowers, List<Loan> loans, List<Payment> payments)
    {
        Today = today;
        var names = borrowers.ToDictionary(b => b.Id, b => b.Name);
        var byLoan = payments.GroupBy(p => p.LoanId).ToDictionary(g => g.Key, g => (IReadOnlyList<Payment>)g.OrderBy(p => p.Date).ThenBy(p => p.Id).ToList());

        Loans = loans.Select(l =>
        {
            var paid = byLoan.TryGetValue(l.Id, out var ps) ? ps : Array.Empty<Payment>();
            return new LoanSummary(l, names.GetValueOrDefault(l.BorrowerId, "?"), LoanSchedule.Evaluate(l, paid, today), paid);
        }).ToList();

        var loansByBorrower = Loans.ToLookup(s => s.Loan.BorrowerId);
        Borrowers = borrowers.Select(b =>
        {
            var mine = loansByBorrower[b.Id].ToList();
            return new BorrowerSummary(
                b,
                mine.Count,
                mine.Sum(s => s.Loan.Principal),
                mine.Sum(s => s.Standing.Balance),
                mine.Sum(s => s.Standing.OverdueAmount),
                LoanSchedule.BorrowerStatusOf(mine.Select(s => s.Standing.Status).ToList()));
        }).ToList();

        var loanById = Loans.ToDictionary(s => s.Loan.Id);
        Payments = payments
            .Where(p => loanById.ContainsKey(p.LoanId))
            .OrderByDescending(p => p.Date).ThenByDescending(p => p.Id)
            .Select(p => new PaymentRow(p, loanById[p.LoanId]))
            .ToList();

        var open = Loans.Where(s => s.Standing.Status != LoanStatus.Paid).ToList();
        Totals = new LendingTotals(
            open.Sum(s => s.Standing.Balance),
            open.Sum(s => s.Standing.OverdueAmount),
            open.Sum(s => s.Loan.Principal),
            payments.Where(p => p.Date.Year == today.Year && p.Date.Month == today.Month).Sum(p => p.Amount),
            open.Count,
            open.Count(s => s.Standing.Status == LoanStatus.Overdue));
    }

    /// <summary>Unpaid instalments that are overdue or due within <paramref name="days"/> days, oldest first.</summary>
    public IReadOnlyList<DueItem> DueWithin(int days)
    {
        var limit = Today.AddDays(days);
        return Loans
            .SelectMany(s => s.Standing.Installments
                .Where(i => i.State != InstallmentState.Paid && i.DueDate <= limit)
                .Select(i => new DueItem(s, i)))
            .OrderBy(d => d.Installment.DueDate)
            .ToList();
    }
}

/// <summary>The only way the app changes lending records: checks the rules, then stores.</summary>
public sealed class LendingService
{
    private readonly LendingStore _store;
    private readonly IClock _clock;

    public LendingService(LendingStore store, IClock clock)
    {
        _store = store;
        _clock = clock;
    }

    /// <summary>Raised after any successful change, so open pages can reload.</summary>
    public event EventHandler? Changed;

    public LendingSnapshot Snapshot() => new(_clock.Today, _store.Borrowers(), _store.Loans(), _store.Payments());

    // ================================================================ borrowers

    public LendingResult SaveBorrower(Borrower input)
    {
        var b = LendingRules.Normalize(input);
        var error = LendingRules.Check(b);
        if (error != LendingError.None) return LendingResult.Fail(error);

        var all = _store.Borrowers();
        if (all.Any(o => o.Id != b.Id && string.Equals(o.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)))
            return LendingResult.Fail(LendingError.NameTaken);

        if (b.Id == 0)
            return Done(_store.Insert(b with { CreatedOn = _clock.Today }));

        var old = all.FirstOrDefault(o => o.Id == b.Id);
        if (old == null) return LendingResult.Fail(LendingError.BorrowerNotFound);
        _store.Update(b with { CreatedOn = old.CreatedOn });
        return Done(b.Id);
    }

    public LendingResult DeleteBorrower(long id)
    {
        if (_store.Loans().Any(l => l.BorrowerId == id)) return LendingResult.Fail(LendingError.BorrowerHasLoans);
        return _store.DeleteBorrower(id) ? Done(id) : LendingResult.Fail(LendingError.BorrowerNotFound);
    }

    // ================================================================ loans

    public LendingResult SaveLoan(Loan input)
    {
        var l = LendingRules.Normalize(input);
        var error = LendingRules.Check(l);
        if (error != LendingError.None) return LendingResult.Fail(error);
        if (!_store.Borrowers().Any(b => b.Id == l.BorrowerId)) return LendingResult.Fail(LendingError.BorrowerNotFound);

        if (l.Id == 0) return Done(_store.Insert(l));

        if (!_store.Loans().Any(o => o.Id == l.Id)) return LendingResult.Fail(LendingError.LoanNotFound);
        var paid = _store.Payments().Where(p => p.LoanId == l.Id).ToList();
        if (paid.Sum(p => p.Amount) > LoanSchedule.TotalToRepay(l.Principal, l.InterestPercent))
            return LendingResult.Fail(LendingError.TotalBelowPaid);
        if (paid.Any(p => p.Date < l.StartDate)) return LendingResult.Fail(LendingError.PaymentBeforeLoanStart);

        _store.Update(l);
        return Done(l.Id);
    }

    /// <summary>Deletes a loan. One with payments is only deleted when <paramref name="withPayments"/> says so.</summary>
    public LendingResult DeleteLoan(long id, bool withPayments)
    {
        if (!withPayments && _store.Payments().Any(p => p.LoanId == id)) return LendingResult.Fail(LendingError.LoanHasPayments);
        return _store.DeleteLoan(id) ? Done(id) : LendingResult.Fail(LendingError.LoanNotFound);
    }

    // ================================================================ payments

    public LendingResult RecordPayment(Payment input)
    {
        var p = input with { Amount = Money.Round(input.Amount), Note = input.Note.Trim() };
        var loan = _store.Loans().FirstOrDefault(l => l.Id == p.LoanId);
        if (loan == null) return LendingResult.Fail(LendingError.LoanNotFound);

        var standing = LoanSchedule.Evaluate(loan, _store.Payments().Where(x => x.LoanId == loan.Id), _clock.Today);
        var error = LendingRules.Check(p, loan, standing.Balance, _clock.Today);
        return error != LendingError.None ? LendingResult.Fail(error) : Done(_store.Insert(p));
    }

    public LendingResult DeletePayment(long id)
        => _store.DeletePayment(id) ? Done(id) : LendingResult.Fail(LendingError.PaymentNotFound);

    private LendingResult Done(long id)
    {
        Changed?.Invoke(this, EventArgs.Empty);
        return LendingResult.Done(id);
    }
}
