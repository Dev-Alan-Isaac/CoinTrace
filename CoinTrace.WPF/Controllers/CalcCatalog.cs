using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>Every calculator, grouped. Add a new one by writing a class below and listing it here.</summary>
    public static class CalcCatalog
    {
        public static IReadOnlyList<Calculator> All { get; } = new List<Calculator>
        {
            // Home & construction
            new AreaCalc(), new TileCalc(), new ConcreteCalc(), new HollowBlockCalc(), new PlasterCalc(), new PaintCalc(), new LaborCalc(),
            // Loans & money
            new MortgageCalc(), new PersonalLoanCalc(), new SavingsPlanCalc(), new BudgetAnalyzerCalc(), new DiscountVatCalc(), new SplitBillCalc(), new UnitPriceCalc(),
            // Vehicles
            new VehicleAffordabilityCalc(), new FuelCostCalc(), new TripCostCalc(), new OwnershipCostCalc(),
            // Household
            new ElectricityCalc(), new WaterCalc()
        };

        public static IEnumerable<Calculator> ByGroup(CalcGroup g) => All.Where(c => c.Group == g);

        public static Calculator Find(string id) => All.FirstOrDefault(c => c.Id == id);

        /// <summary>Page subtitle shown on that group's calculator page.</summary>
        public static string GroupSubtitle(CalcGroup g)
        {
            switch (g)
            {
                case CalcGroup.HomeConstruction: return Loc.Get("Str_CalcUi_GroupSub_Home");
                case CalcGroup.LoansMoney: return Loc.Get("Str_CalcUi_GroupSub_Loans");
                case CalcGroup.Vehicles: return Loc.Get("Str_CalcUi_GroupSub_Vehicles");
                default: return Loc.Get("Str_CalcUi_GroupSub_Household");
            }
        }

        /// <summary>Material Design icon name for that group's page.</summary>
        public static string GroupIcon(CalcGroup g)
        {
            switch (g)
            {
                case CalcGroup.HomeConstruction: return "Hammer";
                case CalcGroup.LoansMoney: return "CashMultiple";
                case CalcGroup.Vehicles: return "Car";
                default: return "HomeLightningBolt";
            }
        }

        public static string GroupLabel(CalcGroup g)
        {
            switch (g)
            {
                case CalcGroup.HomeConstruction: return Loc.Get("Str_Nav_HomeConstruction");
                case CalcGroup.LoansMoney: return Loc.Get("Str_Nav_LoansMoney");
                case CalcGroup.Vehicles: return Loc.Get("Str_Nav_Vehicles");
                default: return Loc.Get("Str_Nav_Household");
            }
        }
    }

    // =====================================================================
    //  Home & construction
    // =====================================================================

    public sealed class AreaCalc : Calculator
    {
        public override string Id => "area";
        public override string Name => Loc.Get("Str_Calc_WallFloorArea");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "RulerSquare";
        public override string Description => Loc.Get("Str_Calc_FloorCeilingAndWall");

        public AreaCalc()
        {
            In("length", "Str_Calc_RoomLength", Qty.Length, 5, imperial: 16);
            In("width", "Str_Calc_RoomWidth", Qty.Length, 4, imperial: 13);
            In("height", "Str_Calc_WallHeight", Qty.Length, 2.7, imperial: 9);
            In("doors", "Str_Calc_Doors", Qty.Count, 1);
            In("doorArea", "Str_Calc_SizeOfOneDoor", Qty.Area, 1.89, "Str_Calc_About09X", imperial: 21);
            In("windows", "Str_Calc_Windows", Qty.Count, 1);
            In("windowArea", "Str_Calc_SizeOfOneWindow", Qty.Area, 1.44, "Str_Calc_About12X", imperial: 16);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double floor = v["length"] * v["width"];
            double perimeter = 2 * (v["length"] + v["width"]);
            double gross = perimeter * v["height"];
            double openings = v["doors"] * v["doorArea"] + v["windows"] * v["windowArea"];
            double net = Math.Max(0, gross - openings);
            var o = new CalcOutput()
                .Main(Loc.Get("Str_Calc_FloorArea"), floor, Qty.Area)
                .Main(Loc.Get("Str_Calc_WallAreaToPaint"), net, Qty.Area, Loc.Get("Str_Calc_DoorsAndWindowsTaken"))
                .Add(Loc.Get("Str_Calc_CeilingArea"), floor, Qty.Area)
                .Add(Loc.Get("Str_Calc_WallsBeforeOpenings"), gross, Qty.Area)
                .Add(Loc.Get("Str_Calc_DoorsAndWindows"), openings, Qty.Area)
                .Add(Loc.Get("Str_Calc_PerimeterForSkirting"), perimeter, Qty.Length);
            o.Summary = Loc.Format("Str_Calc_Use0InThe", Show(floor, Qty.Area), Show(net, Qty.Area));
            if (openings > gross) o.Warning = Loc.Get("Str_Calc_TheDoorsAndWindows");
            return o;
        }
    }

    public sealed class TileCalc : Calculator
    {
        public override string Id => "tile";
        public override string Name => Loc.Get("Str_Calc_FloorTile");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "ViewGridOutline";
        public override string Description => Loc.Get("Str_Calc_HowManyTilesAnd");

        public TileCalc()
        {
            In("area", "Str_Calc_AreaToTile", Qty.Area, 30, imperial: 320);
            In("tileL", "Str_Calc_TileLength", Qty.SmallLength, 60, imperial: 24);
            In("tileW", "Str_Calc_TileWidth", Qty.SmallLength, 60, imperial: 24);
            In("waste", "Str_Calc_ExtraForCutsAnd", Qty.Percent, 10, "Str_Calc_10ForStraightLayouts", max: 100);
            In("perBox", "Str_Calc_TilesPerBox", Qty.Count, 4);
            In("price", "Str_Calc_PricePerBox", Qty.Money, 1200);
            In("adhesive", "Str_Calc_TileAdhesivePerBag", Qty.Area, 4, "Str_Calc_A25KgBag", imperial: 45);
            In("adhesivePrice", "Str_Calc_PricePerAdhesiveBag", Qty.Money, 350);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double tileArea = v["tileL"] * v["tileW"] / 10000.0;   // cm x cm -> m²
            if (tileArea <= 0 || v["area"] <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheAreaAnd"); return o; }

            double tiles = Ceil(v["area"] * (1 + v["waste"] / 100) / tileArea);
            double boxes = v["perBox"] >= 1 ? Ceil(tiles / v["perBox"]) : tiles;
            double tileCost = boxes * v["price"];
            double bags = v["adhesive"] > 0 ? Ceil(v["area"] / v["adhesive"]) : 0;
            double adhesiveCost = bags * v["adhesivePrice"];

            o.Main(Loc.Get("Str_Calc_BoxesToBuy"), boxes, Qty.Count, Loc.Format("Str_Calc_0Tiles", Units.Number(tiles)))
             .Main(Loc.Get("Str_Calc_MaterialCost"), tileCost + adhesiveCost, Qty.Money)
             .Add(Loc.Get("Str_Calc_Tiles"), tiles, Qty.Count)
             .Add(Loc.Get("Str_Calc_TileCost"), tileCost, Qty.Money)
             .Add(Loc.Get("Str_Calc_AdhesiveBags"), bags, Qty.Count)
             .Add(Loc.Get("Str_Calc_AdhesiveCost"), adhesiveCost, Qty.Money)
             .Add(Loc.Get("Str_Calc_CostPerArea"), tileCost / v["area"], Qty.PricePerArea);
            string size = Loc.Format("Str_Calc_0X12", Units.Number(Units.FromMetric(Qty.SmallLength, v["tileL"])), Units.Number(Units.FromMetric(Qty.SmallLength, v["tileW"])), U(Qty.SmallLength));
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Format("Str_Calc_FloorTiles0", size), boxes, "box", v["price"]));
            if (bags > 0) o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Get("Str_Calc_TileAdhesive"), bags, "bag", v["adhesivePrice"]));
            o.Summary = Loc.Format("Str_Calc_0With10", Show(v["area"], Qty.Area), v["waste"], Units.Number(tiles), Units.Number(boxes));
            return o;
        }
    }

    public sealed class ConcreteCalc : Calculator
    {
        public override string Id => "concrete";
        public override string Name => Loc.Get("Str_Calc_Concrete");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "CubeOutline";
        public override string Description => Loc.Get("Str_Calc_CementSandAndGravel");

        // Per m³ of concrete, using 40 kg bags (common Philippine factors): cement kg, sand m³, gravel m³.
        internal static readonly (string Name, double CementKg, double Sand, double Gravel)[] Mixes =
        {
            ("Str_Calc_ClassAa11", 480, 0.50, 1.00),
            ("Str_Calc_ClassA12", 360, 0.50, 1.00),
            ("Str_Calc_ClassB12", 300, 0.50, 1.00),
            ("Str_Calc_ClassC13", 240, 0.50, 1.00)
        };

        public ConcreteCalc()
        {
            Pick("shape", "Str_Calc_Shape", 0, "Str_Calc_SlabFootingLengthX", "Str_Calc_RoundColumnPost");
            When(In("length", "Str_Calc_Length", Qty.Length, 4, imperial: 13), "shape", 0);
            When(In("width", "Str_Calc_Width", Qty.Length, 3, imperial: 10), "shape", 0);
            When(In("thick", "Str_Calc_Thickness", Qty.SmallLength, 10, "Str_Calc_SlabsAreUsually10", imperial: 4), "shape", 0);
            When(In("diameter", "Str_Calc_Diameter", Qty.SmallLength, 30, imperial: 12), "shape", 1);
            When(In("height", "Str_Calc_Height", Qty.Length, 3, imperial: 10), "shape", 1);
            In("pieces", "Str_Calc_HowMany", Qty.Count, 1);
            Pick("mix", "Str_Calc_Mix", 1, Mixes.Select(m => m.Name).ToArray());
            In("waste", "Str_Calc_ExtraForWaste", Qty.Percent, 5, max: 100);
            In("bag", "Str_Calc_CementBagSize", Qty.Mass, 40, imperial: 94);
            In("bagPrice", "Str_Calc_PricePerCementBag", Qty.Money, 260);
            In("sandPrice", "Str_Calc_SandPrice", Qty.PricePerVolume, 1300, imperial: 1000);
            In("gravelPrice", "Str_Calc_GravelPrice", Qty.PricePerVolume, 1600, imperial: 1200);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double each = v.Choice("shape") == 1
                ? Math.PI * Math.Pow(v["diameter"] / 100 / 2, 2) * v["height"]
                : v["length"] * v["width"] * v["thick"] / 100;
            double volume = each * Math.Max(1, v["pieces"]) * (1 + v["waste"] / 100);
            if (volume <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheSize"); return o; }

            var mix = Mixes[Math.Max(0, Math.Min(Mixes.Length - 1, v.Choice("mix")))];
            double bagKg = v["bag"] > 0 ? v["bag"] : 40;
            double bags = Ceil(volume * mix.CementKg / bagKg);
            double sand = volume * mix.Sand;
            double gravel = volume * mix.Gravel;
            double cost = bags * v["bagPrice"] + sand * v["sandPrice"] + gravel * v["gravelPrice"];

            o.Main(Loc.Get("Str_Calc_ConcreteVolume"), volume, Qty.Volume, Loc.Format("Str_Calc_Incl00Extra", v["waste"]))
             .Main(Loc.Get("Str_Calc_MaterialCost"), cost, Qty.Money)
             .Add(Loc.Get("Str_Calc_Cement"), bags, Qty.Count, Loc.Format("Str_Calc_BagsOf0", Show(bagKg, Qty.Mass)))
             .Add(Loc.Get("Str_Calc_Sand"), sand, Qty.Volume)
             .Add(Loc.Get("Str_Calc_Gravel"), gravel, Qty.Volume)
             .Add(Loc.Get("Str_Calc_CostPerVolume"), cost / volume, Qty.PricePerVolume);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Format("Str_Calc_Cement012", Show(bagKg, Qty.Mass), Loc.Get(mix.Name).Split(' ')[0], Loc.Get(mix.Name).Split(' ')[1]), bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, Loc.Get("Str_Calc_Sand"), sand, Qty.Volume, v["sandPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, Loc.Get("Str_Calc_Gravel"), gravel, Qty.Volume, v["gravelPrice"]));
            o.Summary = Loc.Format("Str_Calc_0Of1Concrete", Show(volume, Qty.Volume), Loc.Get(mix.Name).Split('(')[0].Trim(), Units.Number(bags), Show(sand, Qty.Volume), Show(gravel, Qty.Volume));
            return o;
        }
    }

    public sealed class HollowBlockCalc : Calculator
    {
        public override string Id => "chb";
        public override string Name => Loc.Get("Str_Calc_HollowBlockWallChb");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "Wall";
        public override string Description => Loc.Get("Str_Calc_ConcreteHollowBlocksPlus");

        // Per m² of wall: 12.5 blocks (40 x 20 cm face). Laying mortar per m² (Class B): cement bags (40 kg), sand m³.
        private static readonly (string Name, double Bags, double Sand)[] Sizes =
        {
            ("Str_Calc_4InchBlock10", 0.522, 0.0435),
            ("Str_Calc_6InchBlock15", 1.018, 0.0844)
        };

        public HollowBlockCalc()
        {
            In("area", "Str_Calc_WallArea", Qty.Area, 20, "Str_Calc_UseTheWallFloor", imperial: 215);
            Pick("size", "Str_Calc_BlockSize", 0, Sizes.Select(s => s.Name).ToArray());
            In("waste", "Str_Calc_ExtraForBreakage", Qty.Percent, 5, max: 100);
            In("blockPrice", "Str_Calc_PricePerBlock", Qty.Money, 16);
            In("bagPrice", "Str_Calc_PricePerCementBag_2b7f", Qty.Money, 260);
            In("sandPrice", "Str_Calc_SandPrice", Qty.PricePerVolume, 1300, imperial: 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double area = v["area"];
            if (area <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheWallArea"); return o; }
            var size = Sizes[Math.Max(0, Math.Min(1, v.Choice("size")))];
            double blocks = Ceil(area * 12.5 * (1 + v["waste"] / 100));
            double bags = Ceil(area * size.Bags);
            double sand = area * size.Sand;
            double cost = blocks * v["blockPrice"] + bags * v["bagPrice"] + sand * v["sandPrice"];

            o.Main(Loc.Get("Str_Calc_Blocks"), blocks, Qty.Count, Loc.Get("Str_Calc_125PerM"))
             .Main(Loc.Get("Str_Calc_MaterialCost"), cost, Qty.Money)
             .Add(Loc.Get("Str_Calc_CementForLaying"), bags, Qty.Count, Loc.Get("Str_Calc_Bags"))
             .Add(Loc.Get("Str_Calc_SandForLaying"), sand, Qty.Volume);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Format("Str_Calc_HollowBlocks0", Loc.Get(size.Name).Split(' ')[0]), blocks, "pc", v["blockPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Get("Str_Calc_CementBlockLaying"), bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, Loc.Get("Str_Calc_SandBlockLaying"), sand, Qty.Volume, v["sandPrice"]));
            o.Summary = Loc.Get("Str_Calc_PlasteringBothFacesIs");
            return o;
        }
    }

    public sealed class PlasterCalc : Calculator
    {
        public override string Id => "plaster";
        public override string Name => Loc.Get("Str_Calc_MortarPlaster");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "FormatPaint";
        public override string Description => Loc.Get("Str_Calc_CementAndSandTo");

        // Per m³ of mortar (40 kg bags): cement kg; sand 1.0 m³.
        private static readonly (string Name, double CementKg)[] Mixes =
        {
            ("Str_Calc_ClassA12_9ee3", 720),
            ("Str_Calc_ClassB13", 480),
            ("Str_Calc_ClassC14", 360),
            ("Str_Calc_ClassD15", 300)
        };

        public PlasterCalc()
        {
            In("area", "Str_Calc_AreaToPlaster", Qty.Area, 20, imperial: 215);
            Pick("faces", "Str_Calc_Faces", 0, "Str_Calc_OneSide", "Str_Calc_BothSides");
            In("thick", "Str_Calc_Thickness", Qty.SmallLength, 1.6, "Str_Calc_Usually162", imperial: 0.625);
            Pick("mix", "Str_Calc_Mix", 1, Mixes.Select(m => m.Name).ToArray());
            In("waste", "Str_Calc_ExtraForWaste", Qty.Percent, 10, max: 100);
            In("bagPrice", "Str_Calc_PricePerCementBag_2b7f", Qty.Money, 260);
            In("sandPrice", "Str_Calc_SandPrice", Qty.PricePerVolume, 1300, imperial: 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double faces = v.Choice("faces") == 1 ? 2 : 1;
            double volume = v["area"] * faces * v["thick"] / 100 * (1 + v["waste"] / 100);
            if (volume <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheAreaAnd_8c7a"); return o; }
            var mix = Mixes[Math.Max(0, Math.Min(Mixes.Length - 1, v.Choice("mix")))];
            double bags = Ceil(volume * mix.CementKg / 40);
            double sand = volume * 1.0;
            double cost = bags * v["bagPrice"] + sand * v["sandPrice"];

            o.Main(Loc.Get("Str_Calc_Cement"), bags, Qty.Count, Loc.Get("Str_Calc_BagsOf40Kg"))
             .Main(Loc.Get("Str_Calc_MaterialCost"), cost, Qty.Money)
             .Add(Loc.Get("Str_Calc_Sand"), sand, Qty.Volume)
             .Add(Loc.Get("Str_Calc_MortarVolume"), volume, Qty.Volume)
             .Add(Loc.Get("Str_Calc_AreaPlastered"), v["area"] * faces, Qty.Area);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Get("Str_Calc_CementPlaster"), bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, Loc.Get("Str_Calc_SandPlaster"), sand, Qty.Volume, v["sandPrice"]));
            return o;
        }
    }

    public sealed class PaintCalc : Calculator
    {
        public override string Id => "paint";
        public override string Name => Loc.Get("Str_Calc_Paint");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "FormatPaint";
        public override string Description => Loc.Get("Str_Calc_HowMuchPaintAnd");

        public PaintCalc()
        {
            In("area", "Str_Calc_AreaToPaint", Qty.Area, 45, "Str_Calc_WallsMinusDoorsAnd", imperial: 480);
            In("coats", "Str_Calc_Coats", Qty.Count, 2);
            In("coverage", "Str_Calc_CoveragePerCoat", Qty.AreaPerLiquid, 10, "Str_Calc_OnTheLabelUsually", imperial: 400);
            In("can", "Str_Calc_CanSize", Qty.Liquid, 4, "Str_Calc_AGallonCanIn", imperial: 1);
            In("price", "Str_Calc_PricePerCan", Qty.Money, 850);
            Flag("primer", "Str_Calc_AddOneCoatOf", true);
            When(In("primerPrice", "Str_Calc_PrimerPricePerCan", Qty.Money, 700), "primer", 1);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["area"] <= 0 || v["coverage"] <= 0 || v["can"] <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheAreaCoverage"); return o; }
            double liters = v["area"] * Math.Max(1, v["coats"]) / v["coverage"] * 1.10;   // 10% for touch-ups and rough walls
            double cans = Ceil(liters / v["can"]);
            double primerLiters = v.On("primer") ? v["area"] / v["coverage"] * 1.10 : 0;
            double primerCans = primerLiters > 0 ? Ceil(primerLiters / v["can"]) : 0;
            double cost = cans * v["price"] + primerCans * v["primerPrice"];

            o.Main(Loc.Get("Str_Calc_PaintToBuy"), cans, Qty.Count, Loc.Format("Str_Calc_CansOf0", Show(v["can"], Qty.Liquid)))
             .Main(Loc.Get("Str_Calc_MaterialCost"), cost, Qty.Money)
             .Add(Loc.Get("Str_Calc_PaintNeeded"), liters, Qty.Liquid, Loc.Get("Str_Calc_Incl10Extra"))
             .Add(Loc.Get("Str_Calc_PrimerCans"), primerCans, Qty.Count);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Format("Str_Calc_Paint0Coats", Units.Number(v["coats"])), cans, "can", v["price"]));
            if (primerCans > 0) o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, Loc.Get("Str_Calc_Primer"), primerCans, "can", v["primerPrice"]));
            return o;
        }
    }

    public sealed class LaborCalc : Calculator
    {
        public override string Id => "labor";
        public override string Name => Loc.Get("Str_Calc_LaborCost");
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "AccountHardHat";
        public override string Description => Loc.Get("Str_Calc_WorkersXDaysA");

        public LaborCalc()
        {
            Pick("method", "Str_Calc_PayBy", 0, "Str_Calc_DayRateWorkersX", "Str_Calc_RatePerAreaPakyaw", "Str_Calc_PercentOfMaterials");
            When(In("workers", "Str_Calc_Workers", Qty.Count, 2), "method", 0);
            When(In("days", "Str_Calc_Days", Qty.Days, 5), "method", 0);
            When(In("rate", "Str_Calc_DailyRatePerWorker", Qty.Money, 800), "method", 0);
            When(In("area", "Str_Calc_Area", Qty.Area, 30, imperial: 320), "method", 1);
            When(In("areaRate", "Str_Calc_Rate", Qty.PricePerArea, 350, imperial: 30), "method", 1);
            When(In("materials", "Str_Calc_MaterialCost", Qty.Money, 12500), "method", 2);
            When(In("percent", "Str_Calc_LaborAsOfMaterials", Qty.Percent, 35, "Str_Calc_Often3040For", max: 500), "method", 2);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            switch (v.Choice("method"))
            {
                case 1:
                {
                    double cost = v["area"] * v["areaRate"];
                    o.Main(Loc.Get("Str_Calc_LaborCost_2713"), cost, Qty.Money);
                    o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Labor, Loc.Get("Str_Calc_LaborPerArea"), v["area"], Qty.Area, v["areaRate"]));
                    break;
                }
                case 2:
                {
                    double cost = v["materials"] * v["percent"] / 100;
                    o.Main(Loc.Get("Str_Calc_LaborCost_2713"), cost, Qty.Money);
                    o.ProjectLines.Add(ProjectLineSuggestion.Lump(ProjectLineCategory.Labor, Loc.Format("Str_Calc_Labor00Of", v["percent"]), cost));
                    break;
                }
                default:
                {
                    double manDays = v["workers"] * v["days"];
                    double cost = manDays * v["rate"];
                    o.Main(Loc.Get("Str_Calc_LaborCost_2713"), cost, Qty.Money).Add(Loc.Get("Str_Calc_ManDays"), manDays, Qty.Plain);
                    o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Labor, Loc.Format("Str_Calc_Labor0WorkersX", Units.Number(v["workers"]), Units.Number(v["days"])), manDays, "man-day", v["rate"]));
                    break;
                }
            }
            return o;
        }
    }

    // =====================================================================
    //  Loans & money
    // =====================================================================

    public sealed class MortgageCalc : Calculator
    {
        public override string Id => "mortgage";
        public override string Name => Loc.Get("Str_Calc_MortgageHouseLoan");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "HomeCity";
        public override string Description => Loc.Get("Str_Calc_MonthlyAmortizationTotalInterest");

        public MortgageCalc()
        {
            In("price", "Str_Calc_PropertyPrice", Qty.Money, 3_500_000);
            In("down", "Str_Calc_DownPayment", Qty.Percent, 20, max: 100);
            In("rate", "Str_Calc_InterestPerYear", Qty.Percent, 6.5, max: 100);
            In("years", "Str_Calc_LoanTerm", Qty.Years, 20, max: 40);
            In("fees", "Str_Calc_MonthlyInsuranceFees", Qty.Money, 0, "Str_Calc_FireLifeInsuranceAdded");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double down = v["price"] * v["down"] / 100;
            double loan = v["price"] - down;
            int months = (int)Math.Round(v["years"] * 12);
            if (loan <= 0 || months <= 0) { o.Warning = Loc.Get("Str_Calc_EnterThePriceDown"); return o; }
            double payment = LoanMath.Payment(loan, v["rate"], months);
            double total = payment * months;

            o.Main(Loc.Get("Str_Calc_MonthlyAmortization"), payment + v["fees"], Qty.Money, v["fees"] > 0 ? Loc.Format("Str_Calc_01Fees", Show(payment, Qty.Money), Show(v["fees"], Qty.Money)) : null)
             .Main(Loc.Get("Str_Calc_TotalInterest"), total - loan, Qty.Money)
             .Add(Loc.Get("Str_Calc_LoanAmount"), loan, Qty.Money)
             .Add(Loc.Get("Str_Calc_DownPayment"), down, Qty.Money)
             .Add(Loc.Get("Str_Calc_TotalOfPayments"), total, Qty.Money)
             .Add(Loc.Get("Str_Calc_IncomeNeededPayment35"), (payment + v["fees"]) / 0.35, Qty.Money, Loc.Get("Str_Calc_PerMonthWhatMost"));
            o.Summary = Loc.Format("Str_Calc_Borrowing0For1", Show(loan, Qty.Money), Units.Number(v["years"]), v["rate"], Show(total - loan, Qty.Money));
            o.Debt = new DebtSuggestion { Name = Loc.Get("Str_Calc_HouseLoan"), Kind = DebtKind.BankLoan, Balance = Units.ToDecimal(loan), InterestRate = Units.ToDecimal(v["rate"]), MinimumPayment = Units.ToDecimal(payment + v["fees"]) };
            o.Goal = new GoalSuggestion { Name = Loc.Get("Str_Calc_HouseDownPayment"), Type = SavingsGoalType.House, Target = Units.ToDecimal(down) };
            return o;
        }
    }

    public sealed class PersonalLoanCalc : Calculator
    {
        public override string Id => "personalloan";
        public override string Name => Loc.Get("Str_Calc_PersonalLoan");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "CashMultiple";
        public override string Description => Loc.Get("Str_Calc_MonthlyPaymentAndThe");

        public PersonalLoanCalc()
        {
            In("amount", "Str_Calc_AmountBorrowed", Qty.Money, 100_000);
            Pick("type", "Str_Calc_HowTheRateIs", 0, "Str_Calc_PerYearOnThe", "Str_Calc_PerMonthAddOn");
            In("rate", "Str_Calc_Rate", Qty.Percent, 24, "Str_Calc_PerYearForBanks", max: 1000);
            In("months", "Str_Calc_Term", Qty.Months, 12, max: 600);
            In("fee", "Str_Calc_ProcessingFeeDeducted", Qty.Percent, 0, "Str_Calc_SomeLendersDeductA", max: 100);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            int months = (int)Math.Round(v["months"]);
            double amount = v["amount"];
            if (amount <= 0 || months <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheAmountAnd"); return o; }

            double payment, interest;
            if (v.Choice("type") == 1)
            {
                interest = amount * v["rate"] / 100 * months;
                payment = (amount + interest) / months;
            }
            else
            {
                payment = LoanMath.Payment(amount, v["rate"], months);
                interest = payment * months - amount;
            }
            double received = amount * (1 - v["fee"] / 100);
            double trueRate = LoanMath.ImpliedYearlyRate(received, payment, months);

            o.Main(Loc.Get("Str_Calc_MonthlyPayment"), payment, Qty.Money)
             .Main(Loc.Get("Str_Calc_TotalInterest"), interest, Qty.Money)
             .Add(Loc.Get("Str_Calc_TotalToPay"), payment * months, Qty.Money)
             .Add(Loc.Get("Str_Calc_CashYouReceive"), received, Qty.Money)
             .Add(Loc.Get("Str_Calc_TrueYearlyRate"), trueRate, Qty.Percent, Loc.Get("Str_Calc_WhatItReallyCosts"));
            if (v.Choice("type") == 1)
                o.Summary = Loc.Format("Str_Calc_A00A", v["rate"], trueRate);
            if (trueRate > 60) o.Warning = Loc.Get("Str_Calc_ThatSAVery");
            o.Debt = new DebtSuggestion { Name = Loc.Get("Str_Calc_PersonalLoan_9f7a"), Kind = DebtKind.PersonalLoan, Balance = Units.ToDecimal(amount + interest), InterestRate = 0m, MinimumPayment = Units.ToDecimal(payment) };
            return o;
        }
    }

    public sealed class SavingsPlanCalc : Calculator
    {
        public override string Id => "savingsplan";
        public override string Name => Loc.Get("Str_Calc_SavingsGoalPlanner");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "PiggyBankOutline";
        public override string Description => Loc.Get("Str_Calc_HowMuchToPut");

        public SavingsPlanCalc()
        {
            In("goal", "Str_Calc_GoalAmount", Qty.Money, 100_000);
            In("saved", "Str_Calc_AlreadySaved", Qty.Money, 10_000);
            In("months", "Str_Calc_MonthsToReachIt", Qty.Months, 12, max: 600);
            In("rate", "Str_Calc_InterestEarnedPerYear", Qty.Percent, 0, "Str_Calc_EG4For", max: 100);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            int months = (int)Math.Round(v["months"]);
            double monthly = LoanMath.MonthlySaving(v["goal"], v["saved"], v["rate"], months);
            o.Main(Loc.Get("Str_Calc_SaveEachMonth"), monthly, Qty.Money)
             .Add(Loc.Get("Str_Calc_SaveEachWeek"), monthly * 12 / 52, Qty.Money)
             .Add(Loc.Get("Str_Calc_SaveEachDay"), monthly * 12 / 365, Qty.Money)
             .Add(Loc.Get("Str_Calc_StillToSave"), Math.Max(0, v["goal"] - v["saved"]), Qty.Money);
            if (months > 0 && monthly <= 0) o.Summary = Loc.Get("Str_Calc_YouAlreadyHaveEnough");
            o.Goal = new GoalSuggestion { Name = Loc.Get("Str_Calc_SavingsGoal"), Target = Units.ToDecimal(v["goal"]), TargetDate = months > 0 ? DateTime.Today.AddMonths(months) : (DateTime?)null };
            return o;
        }
    }

    public sealed class BudgetAnalyzerCalc : Calculator
    {
        public override string Id => "budget";
        public override string Name => Loc.Get("Str_Calc_BudgetAnalyzer5030");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "ChartDonut";
        public override string Description => Loc.Get("Str_Calc_ComparesYourSpendingTo");
        public override bool CanUseMyData => true;

        public BudgetAnalyzerCalc()
        {
            In("income", "Str_Calc_MonthlyIncomeTakeHome", Qty.Money, 40_000);
            In("needs", "Str_Calc_NeedsRentBillsFood", Qty.Money, 22_000);
            In("wants", "Str_Calc_WantsEatingOutShopping", Qty.Money, 10_000);
            In("saving", "Str_Calc_SavingsAndExtraDebt", Qty.Money, 6_000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double income = v["income"];
            if (income <= 0) { o.Warning = Loc.Get("Str_Calc_EnterYourMonthlyIncome"); return o; }
            double needs = v["needs"], wants = v["wants"], saving = v["saving"];
            double left = income - needs - wants - saving;

            o.Main(Loc.Get("Str_Calc_Needs"), needs / income * 100, Qty.Percent, Loc.Format("Str_Calc_0Target501", Show(needs, Qty.Money), Show(income * 0.5, Qty.Money)))
             .Main(Loc.Get("Str_Calc_Wants"), wants / income * 100, Qty.Percent, Loc.Format("Str_Calc_0Target301", Show(wants, Qty.Money), Show(income * 0.3, Qty.Money)))
             .Main(Loc.Get("Str_Calc_Savings"), saving / income * 100, Qty.Percent, Loc.Format("Str_Calc_0Target201", Show(saving, Qty.Money), Show(income * 0.2, Qty.Money)))
             .Add(left >= 0 ? Loc.Get("Str_Calc_NotYetAssigned") : Loc.Get("Str_Calc_ShortBy"), Math.Abs(left), Qty.Money);

            var tips = new List<string>();
            if (needs > income * 0.5) tips.Add(Loc.Format("Str_Calc_NeedsAre00", needs / income * 100));
            if (wants > income * 0.3) tips.Add(Loc.Format("Str_Calc_WantsCouldDropBy", Show(wants - income * 0.3, Qty.Money)));
            if (saving < income * 0.2) tips.Add(Loc.Format("Str_Calc_Saving0MoreA", Show(income * 0.2 - saving, Qty.Money)));
            if (left > 0 && saving < income * 0.2) tips.Add(Loc.Format("Str_Calc_TheUnassigned0Could", Show(left, Qty.Money)));
            o.Summary = tips.Count == 0 ? Loc.Get("Str_Calc_BalancedNeedsWantsAnd") : Loc.Get("Str_Calc_Tip") + string.Join("; ", tips) + ".";
            if (left < 0) o.Warning = Loc.Format("Str_Calc_YouReSpending0", Show(-left, Qty.Money));
            o.Goal = new GoalSuggestion { Name = Loc.Get("Str_Calc_EmergencyFund3Months"), Type = SavingsGoalType.EmergencyFund, Target = Units.ToDecimal(needs * 3) };
            return o;
        }

        // Expense categories that are needs; the rest (subscriptions, other) are wants. Credit card bills count as debt payments.
        private static readonly ExpenseCategory[] NeedCategories =
        {
            ExpenseCategory.Rent, ExpenseCategory.Electricity, ExpenseCategory.Water, ExpenseCategory.Internet, ExpenseCategory.Phone,
            ExpenseCategory.Groceries, ExpenseCategory.Transportation, ExpenseCategory.Insurance, ExpenseCategory.Health, ExpenseCategory.Education
        };

        /// <summary>
        /// Monthly averages over the last <paramref name="months"/> full months from your own records:
        /// income (Income page + loan payments received), needs and wants (paid bills by category),
        /// savings (net added to savings goals + debt payments + credit card bills). Returns null if there's nothing.
        /// </summary>
        public static CalcValues FromRecords(IEnumerable<Income> incomes, IEnumerable<Deposit> deposits, IEnumerable<Expense> expenses,
                                             IEnumerable<SavingsEntry> savings, IEnumerable<DebtEntry> debtEntries, DateTime today, int months = 3)
        {
            var end = new DateTime(today.Year, today.Month, 1);          // this month isn't finished - leave it out
            var start = end.AddMonths(-months);
            bool In(DateTime d) => d >= start && d < end;

            double income = (double)((incomes ?? Enumerable.Empty<Income>()).Where(i => In(i.Date)).Sum(i => i.Amount)
                                   + (deposits ?? Enumerable.Empty<Deposit>()).Where(d => In(d.Date)).Sum(d => d.Amount));
            var paid = (expenses ?? Enumerable.Empty<Expense>()).Where(e => e.PaidDate.HasValue && In(e.PaidDate.Value)).ToList();
            double needs = (double)paid.Where(e => NeedCategories.Contains(e.Category)).Sum(e => e.Amount);
            double cards = (double)paid.Where(e => e.Category == ExpenseCategory.CreditCard).Sum(e => e.Amount);
            double wants = (double)paid.Where(e => !NeedCategories.Contains(e.Category) && e.Category != ExpenseCategory.CreditCard).Sum(e => e.Amount);
            double saved = (double)(savings ?? Enumerable.Empty<SavingsEntry>()).Where(s => In(s.Date)).Sum(s => s.SignedAmount)
                         + (double)(debtEntries ?? Enumerable.Empty<DebtEntry>()).Where(e => e.Kind == DebtEntryKind.Payment && In(e.Date)).Sum(e => e.Amount)
                         + cards;

            if (income == 0 && needs == 0 && wants == 0 && saved == 0) return null;
            var v = new CalcValues();
            v["income"] = Math.Round(income / months, 2);
            v["needs"] = Math.Round(needs / months, 2);
            v["wants"] = Math.Round(wants / months, 2);
            v["saving"] = Math.Round(Math.Max(0, saved) / months, 2);
            return v;
        }
    }

    public sealed class DiscountVatCalc : Calculator
    {
        public override string Id => "discount";
        public override string Name => Loc.Get("Str_Calc_DiscountVat");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "TagOutline";
        public override string Description => Loc.Get("Str_Calc_SalePriceAfterA");

        public DiscountVatCalc()
        {
            In("price", "Str_Calc_Price", Qty.Money, 1000);
            In("discount", "Str_Calc_Discount", Qty.Percent, 20, max: 100);
            In("vat", "Str_Calc_Vat", Qty.Percent, 12, "Str_Calc_12InThePhilippines", max: 100);
            Pick("vatMode", "Str_Calc_ThePrice", 0, "Str_Calc_AlreadyIncludesVat", "Str_Calc_IsBeforeVatAdd");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double sale = v["price"] * (1 - v["discount"] / 100);
            double vatRate = v["vat"] / 100;
            bool inclusive = v.Choice("vatMode") == 0;
            double total = inclusive ? sale : sale * (1 + vatRate);
            double vat = inclusive ? sale - sale / (1 + vatRate) : sale * vatRate;
            return new CalcOutput()
                .Main(Loc.Get("Str_Calc_YouPay"), total, Qty.Money)
                .Add(Loc.Get("Str_Calc_YouSave"), v["price"] - sale, Qty.Money)
                .Add(Loc.Get("Str_Calc_VatInIt"), vat, Qty.Money)
                .Add(Loc.Get("Str_Calc_PriceWithoutVat"), total - vat, Qty.Money);
        }
    }

    public sealed class SplitBillCalc : Calculator
    {
        public override string Id => "split";
        public override string Name => Loc.Get("Str_Calc_SplitTheBill");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "AccountGroupOutline";
        public override string Description => Loc.Get("Str_Calc_ShareABillPlus");

        public SplitBillCalc()
        {
            In("bill", "Str_Calc_BillTotal", Qty.Money, 3500);
            In("tip", "Str_Calc_TipServiceCharge", Qty.Percent, 10, max: 100);
            In("people", "Str_Calc_People", Qty.Count, 4);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double total = v["bill"] * (1 + v["tip"] / 100);
            double people = Math.Max(1, Math.Round(v["people"]));
            double each = Math.Ceiling(total / people * 100) / 100;
            return new CalcOutput()
                .Main(Loc.Get("Str_Calc_EachPersonPays"), each, Qty.Money)
                .Add(Loc.Get("Str_Calc_TotalWithTip"), total, Qty.Money)
                .Add(Loc.Get("Str_Calc_Tip_12ae"), total - v["bill"], Qty.Money);
        }
    }

    public sealed class UnitPriceCalc : Calculator
    {
        public override string Id => "unitprice";
        public override string Name => Loc.Get("Str_Calc_WhichIsCheaper");
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "ScaleBalance";
        public override string Description => Loc.Get("Str_Calc_CompareTwoPackSizes");

        public UnitPriceCalc()
        {
            In("priceA", "Str_Calc_PackAPrice", Qty.Money, 120);
            In("sizeA", "Str_Calc_PackASizeG", Qty.Plain, 500);
            In("priceB", "Str_Calc_PackBPrice", Qty.Money, 215);
            In("sizeB", "Str_Calc_PackBSizeSame", Qty.Plain, 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["sizeA"] <= 0 || v["sizeB"] <= 0) { o.Warning = Loc.Get("Str_Calc_EnterBothSizes"); return o; }
            double a = v["priceA"] / v["sizeA"], b = v["priceB"] / v["sizeB"];
            bool aCheaper = a < b;
            double saving = Math.Abs(a - b) / Math.Max(a, b) * 100;
            o.Main(aCheaper ? Loc.Get("Str_Calc_PackAIsCheaper") : b < a ? Loc.Get("Str_Calc_PackBIsCheaper") : Loc.Get("Str_Calc_SamePrice"), a == b ? 0 : saving, Qty.Percent)
             .Add(Loc.Get("Str_Calc_PackAPer100"), a * 100, Qty.Money)
             .Add(Loc.Get("Str_Calc_PackBPer100"), b * 100, Qty.Money);
            return o;
        }
    }

    // =====================================================================
    //  Vehicles
    // =====================================================================

    public sealed class VehicleAffordabilityCalc : Calculator
    {
        public override string Id => "vehicle";
        public override string Name => Loc.Get("Str_Calc_VehicleAffordability");
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "CarSearch";
        public override string Description => Loc.Get("Str_Calc_TheMostYouCan");

        public VehicleAffordabilityCalc()
        {
            In("income", "Str_Calc_MonthlyTakeHomeIncome", Qty.Money, 50_000);
            In("otherDebt", "Str_Calc_OtherLoanPaymentsPer", Qty.Money, 0);
            In("share", "Str_Calc_MaxShareOfIncome", Qty.Percent, 15, "Str_Calc_1015IsComfortable", max: 100);
            In("down", "Str_Calc_DownPaymentYouHave", Qty.Money, 150_000);
            In("rate", "Str_Calc_InterestPerYear", Qty.Percent, 8, "Str_Calc_CarLoansInPh", max: 100);
            In("years", "Str_Calc_LoanTerm", Qty.Years, 4, max: 10);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            int months = (int)Math.Round(v["years"] * 12);
            double byShare = v["income"] * v["share"] / 100;
            double byTotal = v["income"] * 0.40 - v["otherDebt"];   // all loan payments together under 40%
            double payment = Math.Max(0, Math.Min(byShare, byTotal));
            double loan = LoanMath.Principal(payment, v["rate"], months);
            double price = loan + v["down"];
            double recommendedDown = price * 0.20;

            o.Main(Loc.Get("Str_Calc_VehiclePriceYouCan"), price, Qty.Money)
             .Main(Loc.Get("Str_Calc_MonthlyPayment"), payment, Qty.Money)
             .Add(Loc.Get("Str_Calc_LoanAmount"), loan, Qty.Money)
             .Add(Loc.Get("Str_Calc_DownPayment"), v["down"], Qty.Money)
             .Add(Loc.Get("Str_Calc_TotalInterest"), payment * months - loan, Qty.Money);
            if (byTotal < byShare) o.Warning = Loc.Get("Str_Calc_YourOtherLoansLimit");
            if (v["down"] < recommendedDown)
            {
                o.Summary = Loc.Format("Str_Calc_AimForAtLeast", Show(recommendedDown, Qty.Money));
                o.Goal = new GoalSuggestion { Name = Loc.Get("Str_Calc_VehicleDownPayment"), Type = SavingsGoalType.Car, Target = Units.ToDecimal(recommendedDown) };
            }
            else
            {
                o.Summary = Loc.Get("Str_Calc_RememberFuelInsuranceRegistration");
            }
            o.Debt = new DebtSuggestion { Name = Loc.Get("Str_Calc_VehicleLoan"), Kind = DebtKind.BankLoan, Balance = Units.ToDecimal(loan), InterestRate = Units.ToDecimal(v["rate"]), MinimumPayment = Units.ToDecimal(payment) };
            return o;
        }
    }

    public sealed class FuelCostCalc : Calculator
    {
        public override string Id => "fuel";
        public override string Name => Loc.Get("Str_Calc_FuelCost");
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "GasStationOutline";
        public override string Description => Loc.Get("Str_Calc_FuelUsedAndIts");

        public FuelCostCalc()
        {
            In("distance", "Str_Calc_Distance", Qty.Distance, 25, "Str_Calc_EGYourDaily", imperial: 15);
            Pick("period", "Str_Calc_HowOften", 1, "Str_Calc_Once", "Str_Calc_EveryWorkingDay22", "Str_Calc_EveryDay30A");
            In("economy", "Str_Calc_FuelEconomy", Qty.FuelEconomy, 12, "Str_Calc_Cars1014Km", imperial: 28);
            In("price", "Str_Calc_FuelPrice", Qty.PricePerLiquid, 65, imperial: 3.5);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["economy"] <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheFuelEconomy"); return o; }
            double times = v.Choice("period") == 1 ? 22 : v.Choice("period") == 2 ? 30 : 1;
            double liters = v["distance"] / v["economy"];
            double cost = liters * v["price"];
            if (times > 1)
                o.Main(Loc.Get("Str_Calc_PerMonth"), cost * times, Qty.Money).Main(Loc.Get("Str_Calc_PerYear"), cost * times * 12, Qty.Money).Add(Loc.Get("Str_Calc_PerTrip"), cost, Qty.Money);
            else
                o.Main(Loc.Get("Str_Calc_FuelCost_a2be"), cost, Qty.Money);
            o.Add(Loc.Get("Str_Calc_FuelPerTrip"), liters, Qty.Liquid)
             .Add(Loc.Get("Str_Calc_CostPerDistance"), v["price"] / v["economy"], Qty.PricePerDistance);
            return o;
        }
    }

    public sealed class TripCostCalc : Calculator
    {
        public override string Id => "trip";
        public override string Name => Loc.Get("Str_Calc_TripCost");
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "MapMarkerDistance";
        public override string Description => Loc.Get("Str_Calc_FuelTollsAndParking");

        public TripCostCalc()
        {
            In("distance", "Str_Calc_DistanceOneWay", Qty.Distance, 250, imperial: 155);
            Flag("round", "Str_Calc_RoundTrip", true);
            In("economy", "Str_Calc_FuelEconomy", Qty.FuelEconomy, 12, imperial: 28);
            In("price", "Str_Calc_FuelPrice", Qty.PricePerLiquid, 65, imperial: 3.5);
            In("tolls", "Str_Calc_TollsTotal", Qty.Money, 1200);
            In("parking", "Str_Calc_Parking", Qty.Money, 300);
            In("other", "Str_Calc_FoodAndOtherCosts", Qty.Money, 2000);
            In("people", "Str_Calc_PeopleSharing", Qty.Count, 4);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["economy"] <= 0) { o.Warning = Loc.Get("Str_Calc_EnterTheFuelEconomy"); return o; }
            double km = v["distance"] * (v.On("round") ? 2 : 1);
            double liters = km / v["economy"];
            double fuel = liters * v["price"];
            double total = fuel + v["tolls"] + v["parking"] + v["other"];
            o.Main(Loc.Get("Str_Calc_TripTotal"), total, Qty.Money)
             .Main(Loc.Get("Str_Calc_PerPerson"), total / Math.Max(1, Math.Round(v["people"])), Qty.Money)
             .Add(Loc.Get("Str_Calc_FuelCost_a2be"), fuel, Qty.Money)
             .Add(Loc.Get("Str_Calc_FuelNeeded"), liters, Qty.Liquid)
             .Add(Loc.Get("Str_Calc_TotalDistance"), km, Qty.Distance);
            return o;
        }
    }

    public sealed class OwnershipCostCalc : Calculator
    {
        public override string Id => "ownership";
        public override string Name => Loc.Get("Str_Calc_VehicleOwnershipCost");
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "CarCog";
        public override string Description => Loc.Get("Str_Calc_WhatAVehicleReally");

        public OwnershipCostCalc()
        {
            In("price", "Str_Calc_PurchasePrice", Qty.Money, 1_200_000);
            In("years", "Str_Calc_YearsYouLlKeep", Qty.Years, 5, max: 30);
            In("resale", "Str_Calc_ResaleValueAfterThat", Qty.Percent, 45, "Str_Calc_ShareOfThePrice", max: 100);
            In("distance", "Str_Calc_DistancePerYear", Qty.Distance, 15000, imperial: 9000);
            In("economy", "Str_Calc_FuelEconomy", Qty.FuelEconomy, 12, imperial: 28);
            In("fuelPrice", "Str_Calc_FuelPrice", Qty.PricePerLiquid, 65, imperial: 3.5);
            In("insurance", "Str_Calc_InsurancePerYear", Qty.Money, 25000);
            In("registration", "Str_Calc_RegistrationPerYear", Qty.Money, 2500);
            In("maintenance", "Str_Calc_MaintenanceRepairsPerYear", Qty.Money, 20000);
            In("parking", "Str_Calc_ParkingTollsPerMonth", Qty.Money, 2000);
            In("interest", "Str_Calc_LoanInterestTotalIf", Qty.Money, 0);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double years = Math.Max(1, v["years"]);
            double depreciation = v["price"] * (1 - v["resale"] / 100) / years;
            double fuel = v["economy"] > 0 ? v["distance"] / v["economy"] * v["fuelPrice"] : 0;
            double yearly = depreciation + fuel + v["insurance"] + v["registration"] + v["maintenance"] + v["parking"] * 12 + v["interest"] / years;
            o.Main(Loc.Get("Str_Calc_PerMonth"), yearly / 12, Qty.Money)
             .Main(Loc.Get("Str_Calc_PerYear"), yearly, Qty.Money)
             .Add(Loc.Get("Str_Calc_PerDistance"), v["distance"] > 0 ? yearly / v["distance"] : 0, Qty.PricePerDistance)
             .Add(Loc.Get("Str_Calc_LossInValuePer"), depreciation, Qty.Money)
             .Add(Loc.Get("Str_Calc_FuelPerYear"), fuel, Qty.Money)
             .Add(Loc.Format("Str_Calc_TotalOver0Years", Units.Number(years)), yearly * years, Qty.Money);
            o.Summary = Loc.Format("Str_Calc_LossInValueIs", depreciation / yearly * 100);
            return o;
        }
    }

    // =====================================================================
    //  Household
    // =====================================================================

    public sealed class ElectricityCalc : Calculator
    {
        public override string Id => "electricity";
        public override string Name => Loc.Get("Str_Calc_ElectricityConsumption");
        public override CalcGroup Group => CalcGroup.Household;
        public override string Icon => "FlashOutline";
        public override string Description => Loc.Get("Str_Calc_WhatAnApplianceCosts");

        public ElectricityCalc()
        {
            In("watts", "Str_Calc_AppliancePower", Qty.Power, 1000, "Str_Calc_OnTheLabelE");
            In("count", "Str_Calc_HowMany", Qty.Count, 1);
            In("hours", "Str_Calc_HoursUsedPerDay", Qty.Hours, 8, max: 24);
            In("days", "Str_Calc_DaysPerMonth", Qty.Days, 30, max: 31);
            In("rate", "Str_Calc_RatePerKwh", Qty.Money, 12, "Str_Calc_OnYourElectricBill");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double kwhDay = v["watts"] * Math.Max(1, v["count"]) * v["hours"] / 1000;
            double kwhMonth = kwhDay * v["days"];
            double cost = kwhMonth * v["rate"];
            var o = new CalcOutput()
                .Main(Loc.Get("Str_Calc_PerMonth"), cost, Qty.Money)
                .Add(Loc.Get("Str_Calc_PerYear"), cost * 12, Qty.Money)
                .Add(Loc.Get("Str_Calc_EnergyPerMonth"), kwhMonth, Qty.Energy)
                .Add(Loc.Get("Str_Calc_EnergyPerDay"), kwhDay, Qty.Energy)
                .Add(Loc.Get("Str_Calc_CostPerHour"), v["watts"] * Math.Max(1, v["count"]) / 1000 * v["rate"], Qty.Money);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Other,
                Loc.Format("Str_Calc_Electricity0WX", Units.Number(v["watts"]), Units.Number(v["count"]), Units.Number(v["hours"])), Math.Round(kwhMonth, 2), Loc.Get("Str_Calc_KwhMonth"), v["rate"]));
            return o;
        }
    }

    public sealed class WaterCalc : Calculator
    {
        public override string Id => "water";
        public override string Name => Loc.Get("Str_Calc_WaterConsumptionCost");
        public override CalcGroup Group => CalcGroup.Household;
        public override string Icon => "WaterOutline";
        public override string Description => Loc.Get("Str_Calc_MonthlyWaterUseAnd");

        public WaterCalc()
        {
            Pick("method", "Str_Calc_WorkItOutFrom", 0, "Str_Calc_HouseholdSize", "Str_Calc_MeterReadings");
            When(In("people", "Str_Calc_PeopleInTheHouse", Qty.Count, 4), "method", 0);
            When(In("perPerson", "Str_Calc_WaterPerPersonPer", Qty.Liquid, 150, "Str_Calc_About100200L", imperial: 40), "method", 0);
            When(In("previous", "Str_Calc_PreviousReading", Qty.WaterVolume, 1250, imperial: 330000), "method", 1);
            When(In("current", "Str_Calc_CurrentReading", Qty.WaterVolume, 1268, imperial: 334750), "method", 1);
            In("rate", "Str_Calc_Rate", Qty.PricePerWater, 35, "Str_Calc_AveragePerCubicMeter", imperial: 0.13);
            In("fixed", "Str_Calc_FixedMonthlyCharges", Qty.Money, 150, "Str_Calc_BasicEnvironmentalMaintenanceCharges");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double m3;
            if (v.Choice("method") == 1)
            {
                m3 = v["current"] - v["previous"];
                if (m3 < 0) { o.Warning = Loc.Get("Str_Calc_TheCurrentReadingIs"); return o; }
            }
            else
            {
                m3 = v["people"] * v["perPerson"] * 30 / 1000;   // perPerson is liters (converted from gallons by Units)
            }
            double cost = m3 * v["rate"] + v["fixed"];
            o.Main(Loc.Get("Str_Calc_PerMonth"), cost, Qty.Money)
             .Add(Loc.Get("Str_Calc_WaterUsed"), m3, Qty.WaterVolume)
             .Add(Loc.Get("Str_Calc_PerYear"), cost * 12, Qty.Money);
            return o;
        }
    }
}
