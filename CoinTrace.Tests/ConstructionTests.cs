namespace CoinTrace.Tests;

[TestClass]
public class ConstructionTests : SandboxTest
{
    private static Element Wall(string core = "chb", int plaster = 0, int doors = 0)
        => new("w", ElementKind.Wall, [new(0, 0), new(5, 0)], false, 2, 0.15, core, plaster, 0, 0, doors);

    private static Element Floor() => new("f", ElementKind.Floor, [new(0, 0), new(4, 0), new(4, 3), new(0, 3)], true, 0.1, 0.15, "concrete", 0, 0, 0);

    [TestMethod]
    public void DoorsComeOffTheWallAndPlasterCountsEachFace()
    {
        var work = Construction.WorkQuantities([Wall(plaster: 2, doors: 1)]);
        Assert.AreEqual(8.2m, work["chb"]);   // a door is never taller than the wall
        Assert.AreEqual(16.4m, work["plaster"]);
    }

    [TestMethod]
    public void TheEstimateRoundsUpAndAddsMaterialsAndLabor()
    {
        var prices = new Dictionary<string, decimal> { ["price:chb"] = 10, ["price:cement"] = 200, ["labor:chb"] = 100, ["waste"] = 0 };
        var e = Construction.Estimate([Wall()], k => prices.TryGetValue(k, out var v) ? v : null);
        Assert.AreEqual(10m, e.WallArea);
        Assert.AreEqual(125m, e.Materials.Single(n => n.Item == "chb").Quantity);
        Assert.AreEqual(2m, e.Materials.Single(n => n.Item == "cement").Quantity);
        Assert.AreEqual(125 * 10m + 2 * 200m + 10 * 100m, e.Total);
        Assert.AreEqual(1, e.Unpriced);   // the sand
    }

    [TestMethod]
    public void ConcreteIsCountedByVolume()
    {
        Assert.AreEqual(1.2m, Construction.WorkQuantities([Floor()])["concrete"]);
        Assert.AreEqual(12m, Construction.Estimate([Floor()], _ => null).FloorArea);
    }

    [TestMethod]
    public void CrossingFloorsAndUnknownMaterialsAreRefused()
    {
        Assert.IsTrue(Construction.Crosses([new(0, 0), new(1, 1), new(1, 0), new(0, 1)]));
        Assert.AreEqual("", Construction.Sanitize(Wall(core: "gold"))!.Core);
        Assert.IsNull(Construction.Sanitize(Wall() with { Points = [new(0, 0)] }));
    }

    [TestMethod]
    public void ProjectsAndPricesAreKept()
    {
        var store = new ConstructionStore(S.Folder);
        Assert.IsNull(store.Save(new("p", "Back room", [Wall(), Floor()])));
        Assert.IsNull(store.Set("price:chb", 12));
        var again = new ConstructionStore(S.Folder);
        Assert.AreEqual(2, again.Projects.Single().Elements.Count);
        Assert.AreEqual(12m, again.Setting("price:chb"));
        Assert.IsNotNull(again.Save(new("q", "  ", [])));
    }

    [TestMethod]
    public void TilesAreBoughtByTheBoxWithExtraForCuts()
    {
        var floor = Floor() with { Tile = 1 };
        var prices = new Dictionary<string, decimal> { ["tile:floor:price"] = 300 };
        var line = Construction.Estimate([floor], k => prices.TryGetValue(k, out var v) ? v : null).Materials.Single(n => n.Item == "floortile");
        Assert.AreEqual(37m, line.Tiles);     // 12 m² + 10% in 60 × 60
        Assert.AreEqual(10m, line.Quantity);  // boxes of 4
        Assert.AreEqual(3000m, line.Cost);
    }

    [TestMethod]
    public void EveryKindOfWindowComesOffTheWall()
    {
        var wall = Wall() with { Points = [new(0, 0), new(10, 0)], Height = 2.4, Wide = 1, Tall = 1 };
        Assert.AreEqual(24 - 2.4 * 1.2 - 1.5 * 2.4, Construction.NetArea(wall), 1e-9);
    }

    [TestMethod]
    public void DoorsAndWindowsArePricedEach()
    {
        var prices = new Dictionary<string, decimal> { ["price:door"] = 1500, ["price:windowtall"] = 4000 };
        var lines = Construction.Estimate([Wall(doors: 2) with { Tall = 1 }], k => prices.TryGetValue(k, out var v) ? v : null).Materials;
        Assert.AreEqual(3000m, lines.Single(n => n.Item == "door").Cost);
        Assert.AreEqual(4000m, lines.Single(n => n.Item == "windowtall").Cost);
        Assert.IsFalse(lines.Any(n => n.Item == "window"));
    }

    private static Element Flight(int steps) => new("s", ElementKind.Stairs, [new(0, 0), new(1, 0)], false, 1, 1.2, "concrete", 0, 0, 1,
        Tread: 0.3, Riser: 0.17, Steps: steps);

    [TestMethod]
    public void AFlightIsAsLongAsItsTreadsAndCountsBothFacesOfAStep()
    {
        var flight = Construction.Sanitize(Flight(10))!;
        Assert.AreEqual(3, flight.Points[1].X, 1e-9);
        Assert.AreEqual(3.6, Stairs.Treads(flight), 1e-9);
        Assert.AreEqual(2.04, Stairs.Risers(flight), 1e-9);
        Assert.AreEqual(1.7, Stairs.Top(flight), 1e-9);
        Assert.AreEqual(5.64, Construction.NetArea(flight), 1e-9);
    }

    [TestMethod]
    public void ABreakOfAnyShapeIsCountedAndTiled()
    {
        var landing = new Element("l", ElementKind.Landing, [new(0, 0), new(2, 0), new(2, 1), new(1, 2), new(0, 2)], true, 0.12, 0.15, "concrete", 0, 0, 1, Base: 1.7);
        var work = Construction.WorkQuantities([landing]);
        Assert.AreEqual(3.5m, work["tile"]);
        Assert.AreEqual(0.42m, work["concrete"]);
        Assert.IsNotNull(Construction.Estimate([landing], _ => null).Materials.SingleOrDefault(n => n.Item == "floortile"));
    }

    [TestMethod]
    public void ImperialOnlyChangesWhatIsShown()
    {
        Assert.AreEqual(("m", 1m), Units.Show("m", false));
        Assert.AreEqual(32.81m, Math.Round(10 * Units.Show("m", true).Factor, 2));
        Assert.AreEqual(("bag", 1m), Units.Show("bag", true));
    }
}
