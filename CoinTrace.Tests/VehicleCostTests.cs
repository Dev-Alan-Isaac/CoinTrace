namespace CoinTrace.Tests;

[TestClass]
public class VehicleCostTests
{
    [TestMethod]
    public void ARoundTripDoublesDistanceAndTolls()
    {
        var t = VehicleCost.ForTrip(150, true, 15, 24, 100, 50, 4)!;
        Assert.AreEqual(300m, t.Distance);
        Assert.AreEqual(480m, t.Fuel);
        Assert.AreEqual(730m, t.Total);
        Assert.AreEqual(182.50m, t.PerPerson);
        Assert.IsNull(VehicleCost.ForTrip(150, false, 0, 24, 0, 0, 1));
    }

    [TestMethod]
    public void MileageComesFromAFillUp()
    {
        var m = VehicleCost.ForFuel(420, 35, 24, 1000)!;
        Assert.AreEqual(12m, m.KmPerLitre);
        Assert.AreEqual(8.33m, m.LitresPer100);
        Assert.AreEqual(840m, m.Paid);
        Assert.AreEqual(2000m, m.PerMonth);
    }

    [TestMethod]
    public void OwnershipAddsEveryCostForAYear()
    {
        var o = VehicleCost.ForOwnership(3000, 12000, 2000, 5000, 1000, 500, 12000, 12, 24, 300000, 210000, 3)!;
        Assert.AreEqual(36000m + 24000 + 12000 + 2000 + 5000 + 1000 + 6000 + 30000, o.PerYear);
        Assert.AreEqual(9666.67m, o.PerMonth);
        Assert.AreEqual(9.67m, o.PerKm);
        Assert.IsNull(VehicleCost.ForOwnership(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
    }
}
