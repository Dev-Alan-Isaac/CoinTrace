namespace CoinTrace.Tests;

[TestClass]
public class BorrowerTests : SandboxTest
{
    [TestMethod]
    public void AddEditDelete()
    {
        var b = S.Borrower();
        Assert.AreEqual("BR-0001", b.Id);
        Assert.IsNull(S.Borrowers.Update(b.Id, "New name", BorrowerStatus.Inactive, "note"));
        Assert.AreEqual("New name", S.Borrowers.Get(b.Id)!.Name);
        Assert.IsNull(S.Borrowers.Delete(b.Id));
        Assert.AreEqual(0, S.Borrowers.All.Count);
    }

    [TestMethod]
    public void HomonymsGetDifferentIds() => Assert.AreNotEqual(S.Borrower("Alex").Id, S.Borrower("Alex").Id);

    [TestMethod]
    public void NameIsRequired() => Assert.AreEqual("Str_Borrower_NameRequired", S.Borrowers.Add("  ", BorrowerStatus.Active, "", out _));

    [TestMethod]
    public void CannotDeleteWithLoans()
    {
        var b = S.Borrower();
        S.Loan(b.Id);
        Assert.AreEqual("Str_Borrower_HasLoans", S.Borrowers.Delete(b.Id));
    }

    [TestMethod]
    public void BlockedBorrowerGetsNoLoan()
    {
        var b = S.Borrower();
        S.Borrowers.Update(b.Id, b.Name, BorrowerStatus.Blocked, "");
        Assert.IsNotNull(S.Loans.Add("x", b.Id, LoanPriority.Low, 10, 0, 0, Today, Today.AddMonths(1), 1, out _));
    }

    [TestMethod]
    public void LateLoanNeedsAttention()
    {
        var b = S.Borrower();
        S.Loan(b.Id, start: Today.AddMonths(-6));
        var stats = LoanAnalysis.Analyze(S.Loans.All.ToList(), Today, 60, 10);
        Assert.AreEqual(Attention.Overdue, stats.Attention);
        Assert.AreEqual(1200m, stats.Balance);
    }
}

[TestClass]
public class LoanAndDepositTests : SandboxTest
{
    [TestMethod]
    public void InterestIsForTheWholeLoan() => Assert.AreEqual(1200m, S.Loan(S.Borrower().Id).TotalToPay);

    [TestMethod]
    public void DepositsReduceWhatIsOwed()
    {
        var loan = S.Loan(S.Borrower().Id);
        Assert.IsNull(S.Deposits.Add(loan.Id, Today, 500, "", out _));
        Assert.AreEqual(700m, S.Loans.Get(loan.Id)!.Outstanding);
        Assert.AreEqual(LoanState.Active, S.Loans.Get(loan.Id)!.StateOn(Today));
        Assert.IsNull(S.Deposits.Add(loan.Id, Today, 700, "", out _));
        Assert.AreEqual(LoanState.Paid, S.Loans.Get(loan.Id)!.StateOn(Today));
    }

    [TestMethod]
    public void MoreThanWhatIsOwedCanBePaid()
    {
        var loan = S.Loan(S.Borrower().Id, start: Today);   // 1,200 to pay, 200 of it interest
        Assert.IsNull(S.Deposits.Add(loan.Id, Today, 1500, "", out var deposit));
        var paid = S.Loans.Get(loan.Id)!;
        Assert.AreEqual(0m, paid.Outstanding);
        Assert.AreEqual(300m, paid.Extra);
        Assert.AreEqual(LoanState.Paid, paid.StateOn(Today));
        Assert.IsTrue(LoanSchedule.Of(paid, Today).All(i => i.State == InstalmentState.Paid && i.Paid == i.Amount));

        var data = new ReportData(S.Borrowers.All, S.Loans.All, S.Deposits.All, [], [], [], [], [], []);
        var month = Dashboard.ForLent(data, Today, Today);
        Assert.AreEqual(1500m, month.Collected);
        Assert.AreEqual(200m, month.InterestEarned, "the extra is not interest");
        Assert.AreEqual(0m, month.Outstanding);

        Assert.IsNull(S.Deposits.Update(deposit!.Id, Today, 1600, ""));
        Assert.AreEqual(400m, S.Loans.Get(loan.Id)!.Extra);
        Assert.IsNull(S.Deposits.Update(deposit.Id, Today, 1000, ""));   // corrected down: it owes again
        Assert.AreEqual(200m, S.Loans.Get(loan.Id)!.Outstanding);
        Assert.AreEqual(0m, S.Loans.Get(loan.Id)!.Extra);
        Assert.IsNull(S.Loans.Add("x", loan.BorrowerId, LoanPriority.Low, 10, 0, 15, Today, Today.AddMonths(1), 1, out var before));   // typed on the loan itself
        Assert.AreEqual(5m, before!.Extra);
    }

    [TestMethod]
    public void DepositRules()
    {
        var loan = S.Loan(S.Borrower().Id);
        Assert.IsNotNull(S.Deposits.Add(loan.Id, Today.AddDays(1), 10, "", out _), "in the future");
        Assert.IsNotNull(S.Deposits.Add(loan.Id, loan.Start.AddDays(-1), 10, "", out _), "before the loan");
        S.Deposits.Add(loan.Id, Today, 10, "", out _);
        Assert.AreEqual("Str_Loan_HasDeposits", S.Loans.Delete(loan.Id));
    }

    [TestMethod]
    public void ScheduleCoversOldestInstalmentFirst()
    {
        var loan = S.Loan(S.Borrower().Id, start: Today.AddMonths(-3).AddDays(-1), installments: 6);
        S.Deposits.Add(loan.Id, Today, 450, "", out _);
        var rows = LoanSchedule.Of(S.Loans.Get(loan.Id)!, Today);
        Assert.AreEqual(6, rows.Count);
        Assert.AreEqual(1200m, rows.Sum(r => r.Amount));
        CollectionAssert.AreEqual(
            new[] { InstalmentState.Paid, InstalmentState.Paid, InstalmentState.Overdue, InstalmentState.Pending },
            rows.Take(4).Select(r => r.State).ToArray());
        Assert.AreEqual(50m, rows[2].Paid);
    }

    [TestMethod]
    public void ReceiptCountsOnlyUpToItsPayment()
    {
        var loan = S.Loan(S.Borrower().Id);
        S.Deposits.Add(loan.Id, Today.AddDays(-2), 200, "", out var first);
        S.Deposits.Add(loan.Id, Today, 300, "", out var second);
        var saved = S.Loans.Get(loan.Id)!;
        Assert.AreEqual(200m, CoinTrace.WPF.View.PaymentReceipt.PaidUpTo(saved, first!, S.Deposits.All));
        Assert.AreEqual(500m, CoinTrace.WPF.View.PaymentReceipt.PaidUpTo(saved, second!, S.Deposits.All));
    }

    [TestMethod]
    public void ReminderForAnOverdueLoanIsNotRepeatedTheSameDay()
    {
        S.Loan(S.Borrower().Id, start: Today.AddMonths(-6));
        var sent = new Dictionary<string, DateOnly>();
        var first = LoanReminderPlanner.Plan(S.Loans.All, _ => "Sam", v => v.ToString(), Today, 3, 7, sent);
        Assert.AreEqual(1, first.Count);
        Assert.IsTrue(first[0].Overdue);
        sent[first[0].StateKey] = Today;
        Assert.AreEqual(0, LoanReminderPlanner.Plan(S.Loans.All, _ => "Sam", v => v.ToString(), Today, 3, 7, sent).Count);
    }
}
