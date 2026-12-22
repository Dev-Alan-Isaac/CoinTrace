namespace CoinTrace.Tests;

[TestClass]
public class UtilityBillTests : SandboxTest
{
    private static BillInput Cfe(decimal units, decimal average = 0) => new(units, 2, average,
        [new(75, 1m), new(65, 2m), new(0, 4m)], 250, 6m, 0, 100m, 25, 0, 16, 0);

    [TestMethod]
    public void BlocksAreDoubledOnATwoMonthBill()
    {
        var bill = UtilityBill.Of(Cfe(300))!;
        Assert.IsFalse(bill.OverLimit);
        Assert.AreEqual(150m + 260m + 80m, bill.Paid.Energy);   // 150 at 1, 130 at 2, 20 at 4
        Assert.AreEqual(568.40m, bill.Paid.Total);
        Assert.AreEqual(100m, bill.LeftBeforeLimit);
    }

    [TestMethod]
    public void OverTheLimitEveryUnitCostsTheHighPrice()
    {
        var bill = UtilityBill.Of(Cfe(300, average: 260))!;
        Assert.IsTrue(bill.OverLimit);
        Assert.AreEqual(1800m, bill.Paid.Energy);
        Assert.AreEqual(200m, bill.Paid.Fixed);
        Assert.AreEqual(2320m, bill.Paid.Total);
        Assert.AreEqual(568.40m, bill.Other!.Total);
    }

    [TestMethod]
    public void TheMinimumIsBilledAndMissingPricesGiveNothing()
    {
        Assert.AreEqual(50m, UtilityBill.Of(Cfe(10))!.Paid.Lines.Sum(l => l.Units));
        Assert.IsNull(UtilityBill.Of(Cfe(10) with { Blocks = [] }));
    }

    [TestMethod]
    public void RatesAreRememberedPerTab()
    {
        new HouseholdRates(S.Folder).Save("Water", new() { ["TxtPrice1"] = "12" });
        var again = new HouseholdRates(S.Folder);
        Assert.AreEqual("12", again.Of("Water")!["TxtPrice1"]);
        Assert.IsNull(again.Of("Electricity"));
    }
}
