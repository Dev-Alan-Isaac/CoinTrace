namespace CoinTrace.Tests;

[TestClass]
public class DashboardTests : SandboxTest
{
    private static readonly DateOnly Today = Sandbox.Today;

    private ReportData Data() => new(S.Borrowers.All, S.Loans.All, S.Deposits.All, S.Expenses.All, S.Budgets.All, S.Accounts.All, S.Accounts.Movements, S.Debts.All, S.Goals.All);

    [TestMethod]
    public void NetWorthAddsAccountsAndMoneyLentAndTakesOffDebtsWithoutCountingGoalsTwice()
    {
        var bank = S.Account("Bank", 1000);
        var card = S.Account("Card", -200);
        Assert.IsNull(S.Goals.Save(null, "Trip", 5000, "USD", bank.Id, LoanPriority.Low, null, ""));
        var loan = S.Loan(S.Borrower().Id);
        Assert.IsNull(S.Debts.Save(null, "Car", 300, 0, 0, Today));

        var w = Dashboard.WorthOverTime(Data(), Today, "USD")[^1];
        Assert.AreEqual(1000m, w.Accounts);
        Assert.AreEqual(S.Loans.Get(loan.Id)!.Outstanding, w.LentOut);
        Assert.AreEqual(200m, w.Overdrawn);
        Assert.AreEqual(300m, w.Debts);
        Assert.AreEqual(1000m, w.InGoals);
        Assert.AreEqual(1000m + w.LentOut - 500m, w.Net);
        Assert.IsNotNull(card);
    }

    [TestMethod]
    public void SpentIncludesMoneyTakenOutAndSavedIsWhatTheGoalAccountGrew()
    {
        var bank = S.Account("Bank", 1000);
        var savings = S.Account("Savings", 100);
        Assert.IsNull(S.Goals.Save(null, "Trip", 5000, "USD", savings.Id, LoanPriority.Low, null, ""));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.In, bank.Id, "", Today, 500, 0, ""));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Out, bank.Id, "", Today, 40, 0, "Taxi"));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Transfer, bank.Id, savings.Id, Today, 60, 0, ""));

        var p = Dashboard.ForPersonal(Data(), Today, Today, "USD");
        Assert.AreEqual(40m, p.Spent);
        Assert.AreEqual(60m, p.Saved);
        Assert.AreEqual(500m, p.MoneyIn);
        Assert.AreEqual(400m, p.LeftOver);
        Assert.AreEqual(160m, p.TotalSaved);
        Assert.AreEqual(12, p.SpentAndSaved.Count);
    }
}
