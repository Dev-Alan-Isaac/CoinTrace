namespace CoinTrace.Tests;

[TestClass]
public class AccountTests : SandboxTest
{
    [TestMethod]
    public void TakingMoneyOutNeedsAReason()
    {
        var account = S.Account();
        Assert.AreEqual("Str_Movement_WhyRequired", S.Accounts.SaveMovement(null, MovementKind.Out, account.Id, "", Sandbox.Today, 5, 0, "  "));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Out, account.Id, "", Sandbox.Today, 5, 0, "Taxi"));
    }

    [TestMethod]
    public void MoneyInOutAndTransfer()
    {
        var bank = S.Account("Bank", 1000);
        var cash = S.Account("Cash", 0, type: "Cash");
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.In, bank.Id, "", Today, 500, 0, ""));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Out, bank.Id, "", Today, 100, 0, "Groceries"));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Transfer, bank.Id, cash.Id, Today, 300, 0, ""));
        Assert.AreEqual(1100m, S.Balance(bank.Id));
        Assert.AreEqual(300m, S.Balance(cash.Id));
    }

    [TestMethod]
    public void TransferBetweenCurrenciesNeedsTheAmountReceived()
    {
        var usd = S.Account("USD");
        var mxn = S.Account("MXN", 0, "MXN");
        Assert.AreEqual("Str_Movement_ToAmountInvalid", S.Accounts.SaveMovement(null, MovementKind.Transfer, usd.Id, mxn.Id, Today, 10, 0, ""));
        Assert.IsNull(S.Accounts.SaveMovement(null, MovementKind.Transfer, usd.Id, mxn.Id, Today, 10, 170, ""));
        Assert.AreEqual(170m, S.Balance(mxn.Id));
    }

    [TestMethod]
    public void TransferToItselfIsRefused()
    {
        var a = S.Account();
        Assert.AreEqual("Str_Movement_ToRequired", S.Accounts.SaveMovement(null, MovementKind.Transfer, a.Id, a.Id, Today, 1, 0, ""));
    }

    [TestMethod]
    public void LoansDepositsAndPaidExpensesMoveTheBalance()
    {
        var a = S.Account("Bank", 5000);
        var loan = S.Loan(S.Borrower().Id, accountId: a.Id);
        S.Deposits.Add(loan.Id, Today, 200, "", out _, a.Id);
        S.Expenses.Add("Wifi", 100, Today, ExpenseRepeat.None, ExpenseStatus.Paid, "", out _, a.Id);
        Assert.AreEqual(4100m, S.Balance(a.Id));
        Assert.IsNotNull(S.Accounts.Delete(a.Id), "an account with history stays");
    }

    [TestMethod]
    public void TypeInUseStaysAndRenamingKeepsAccounts()
    {
        var a = S.Account(type: "Savings");
        Assert.AreEqual("Str_Type_InUse", S.AccountTypes.Delete("Savings"));
        Assert.IsNull(S.AccountTypes.Save("Savings", "Piggy bank", "PiggyBankOutline"));
        Assert.AreEqual("Savings", S.Accounts.Get(a.Id)!.Type);
        Assert.AreEqual("Piggy bank", S.AccountTypes.Items().Single(t => t.Id == "Savings").Name);
    }

    [TestMethod]
    public void OwnAccountTypes()
    {
        Assert.IsNull(S.AccountTypes.Save(null, "Crypto", "Bitcoin"));
        Assert.AreEqual("Str_Type_Duplicate", S.AccountTypes.Save(null, "crypto", "Cash"));
        var own = S.AccountTypes.Items().Single(t => t.Name == "Crypto");
        Assert.AreEqual(own.Id, S.Account(type: own.Id).Type);
    }
}

[TestClass]
public class DebtTests : SandboxTest
{
    [TestMethod]
    public void MoreThanWhatIsOwedCanBePaid()
    {
        Assert.IsNull(S.Debts.Save(null, "Car", 100, 0, 0, Today));
        string id = S.Debts.All[0].Id;
        Assert.IsNull(S.Debts.SavePayment(id, null, Today, 130, "", ""));
        Assert.AreEqual(0m, S.Debts.Get(id)!.Balance);
        Assert.AreEqual(130m, S.Debts.Get(id)!.TotalPaid);
        Assert.AreEqual(DebtState.Paid, S.Debts.Get(id)!.StateOn(Today));
    }

    [TestMethod]
    public void PaymentsMoveTheNextDueAndCanBeUndone()
    {
        var due = Today.AddDays(5);
        Assert.IsNull(S.Debts.Save(null, "Car", 2000, 5, 0, due));
        string id = S.Debts.All[0].Id;
        Assert.IsNull(S.Debts.SavePayment(id, null, Today, 100, "", ""));
        var debt = S.Debts.Get(id)!;
        Assert.AreEqual(2000m, debt.Balance);
        Assert.AreEqual(due.AddMonths(1), debt.NextDue);
        Assert.IsNotNull(S.Debts.Delete(id), "a debt with payments stays");
        Assert.IsNull(S.Debts.DeletePayment(id, debt.Payments[0].Id));
        Assert.AreEqual(due, S.Debts.Get(id)!.NextDue);
    }
}

[TestClass]
public class GoalTests : SandboxTest
{
    [TestMethod]
    public void ProgressFollowsTheAccount()
    {
        var a = S.Account("Savings", 500);
        Assert.IsNull(S.Goals.Save(null, "Holiday", 1000, "USD", a.Id, LoanPriority.Medium, null, ""));
        var goal = S.Goals.All[0];
        Assert.AreEqual(50, GoalProgress.Of(goal, S.Balance(a.Id), Today).Percent);
        S.Accounts.SaveMovement(null, MovementKind.In, a.Id, "", Today, 500, 0, "");
        Assert.AreEqual(GoalState.Reached, GoalProgress.Of(goal, S.Balance(a.Id), Today).State);
        Assert.IsNotNull(S.Goals.Save(null, "Second", 10, "USD", a.Id, LoanPriority.Low, null, ""), "one goal per account");
    }
}
