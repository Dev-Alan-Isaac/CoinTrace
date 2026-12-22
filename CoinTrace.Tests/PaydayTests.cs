namespace CoinTrace.Tests;

[TestClass]
public class PaydayTests : SandboxTest
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static Payday Twice(DateOnly start) => new() { Repeat = PayRepeat.TwiceMonth, Amount = 500, Start = start, Day1 = 15, Day2 = 30 };

    [TestMethod]
    public void TwiceAMonthMovesWeekendsToFridayAndShortensFebruary()
    {
        var paid = PaySchedule.Pending(Twice(D(2, 1)), D(3, 31)).Select(d => d.Paid).ToList();
        // 15 Feb 2026 is a Sunday, 28 Feb a Saturday, 15 Mar a Sunday
        CollectionAssert.AreEqual(new[] { D(2, 13), D(2, 27), D(3, 13), D(3, 30) }, paid);
    }

    [TestMethod]
    public void WeeklyTwoWeeksAndMonthlyCountFromTheStart()
    {
        var p = new Payday { Repeat = PayRepeat.Weekly, Amount = 1, Start = D(12, 4) };
        Assert.AreEqual(3, PaySchedule.Pending(p, D(12, 18)).Count);
        p.Repeat = PayRepeat.EveryTwoWeeks;
        Assert.AreEqual(2, PaySchedule.Pending(p, D(12, 18)).Count);
        p.Repeat = PayRepeat.Monthly;
        Assert.AreEqual(new DateOnly(2027, 1, 4), PaySchedule.Next(p, D(12, 18)).Paid);
    }

    [TestMethod]
    public void NothingIsAddedUntilConfirmedAndEachPaydayOnlyOnce()
    {
        var start = Sandbox.Today.AddDays(-14);
        Assert.IsNull(S.Accounts.Add("Pay", "Bank", "USD", 100, "", "", out var account, new Payday { Repeat = PayRepeat.Weekly, Amount = 50, Start = start }));
        string id = account!.Id;
        int waiting = PaySchedule.Pending(S.Accounts.Get(id)!.Payday!, Sandbox.Today).Count;
        Assert.IsTrue(waiting >= 2);
        Assert.AreEqual(100m, S.Balance(id));

        Assert.IsNull(S.Accounts.ConfirmPayday(id, 60));
        Assert.AreEqual(160m, S.Balance(id));
        Assert.IsNull(S.Accounts.SkipPayday(id));
        Assert.AreEqual(160m, S.Balance(id));
        Assert.AreEqual(waiting - 2, PaySchedule.Pending(S.Accounts.Get(id)!.Payday!, Sandbox.Today).Count);

        // editing the account keeps what was already handled; no payday removes it
        var handled = S.Accounts.Get(id)!.Payday!.Handled;
        Assert.IsNull(S.Accounts.Update(id, "Pay", "Bank", "USD", 100, "", "", S.Accounts.Get(id)!.Payday));
        Assert.AreEqual(handled, S.Accounts.Get(id)!.Payday!.Handled);
        Assert.IsNull(S.Accounts.Update(id, "Pay", "Bank", "USD", 100, "", ""));
        Assert.IsNull(S.Accounts.Get(id)!.Payday);
        Assert.AreEqual("Str_Pay_NothingPending", S.Accounts.ConfirmPayday(id, 50));
    }

    [TestMethod]
    public void BadPaydaysAreRefused()
    {
        var p = Twice(Sandbox.Today);
        p.Day2 = 15;
        Assert.AreEqual("Str_Pay_DaysInvalid", S.Accounts.Add("A", "Bank", "USD", 0, "", "", out _, p));
        p.Day2 = 30;
        p.Amount = 0;
        Assert.AreEqual("Str_Pay_AmountInvalid", S.Accounts.Add("A", "Bank", "USD", 0, "", "", out _, p));
    }
}
