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

        public static Calculator Find(string id) => All.FirstOrDefault(c => c.Id == id);

        public static string GroupLabel(CalcGroup g)
        {
            switch (g)
            {
                case CalcGroup.HomeConstruction: return "Home & Construction";
                case CalcGroup.LoansMoney: return "Loans & Money";
                case CalcGroup.Vehicles: return "Vehicles";
                default: return "Household";
            }
        }
    }

    // =====================================================================
    //  Home & construction
    // =====================================================================

    public sealed class AreaCalc : Calculator
    {
        public override string Id => "area";
        public override string Name => "Wall / Floor Area";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "RulerSquare";
        public override string Description => "Floor, ceiling and wall area of a room, minus doors and windows.";

        public AreaCalc()
        {
            In("length", "Room length", Qty.Length, 5, imperial: 16);
            In("width", "Room width", Qty.Length, 4, imperial: 13);
            In("height", "Wall height", Qty.Length, 2.7, imperial: 9);
            In("doors", "Doors", Qty.Count, 1);
            In("doorArea", "Size of one door", Qty.Area, 1.89, "About 0.9 x 2.1 m", imperial: 21);
            In("windows", "Windows", Qty.Count, 1);
            In("windowArea", "Size of one window", Qty.Area, 1.44, "About 1.2 x 1.2 m", imperial: 16);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double floor = v["length"] * v["width"];
            double perimeter = 2 * (v["length"] + v["width"]);
            double gross = perimeter * v["height"];
            double openings = v["doors"] * v["doorArea"] + v["windows"] * v["windowArea"];
            double net = Math.Max(0, gross - openings);
            var o = new CalcOutput()
                .Main("Floor area", floor, Qty.Area)
                .Main("Wall area (to paint / plaster)", net, Qty.Area, "doors and windows taken out")
                .Add("Ceiling area", floor, Qty.Area)
                .Add("Walls before openings", gross, Qty.Area)
                .Add("Doors and windows", openings, Qty.Area)
                .Add("Perimeter (for skirting)", perimeter, Qty.Length);
            o.Summary = $"Use {Show(floor, Qty.Area)} in the Tile calculator and {Show(net, Qty.Area)} in the Paint or Plaster calculator.";
            if (openings > gross) o.Warning = "The doors and windows are bigger than the walls - check the sizes.";
            return o;
        }
    }

    public sealed class TileCalc : Calculator
    {
        public override string Id => "tile";
        public override string Name => "Floor Tile";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "ViewGridOutline";
        public override string Description => "How many tiles and boxes to buy for an area, with waste for cuts and breakage.";

        public TileCalc()
        {
            In("area", "Area to tile", Qty.Area, 30, imperial: 320);
            In("tileL", "Tile length", Qty.SmallLength, 60, imperial: 24);
            In("tileW", "Tile width", Qty.SmallLength, 60, imperial: 24);
            In("waste", "Extra for cuts and breakage", Qty.Percent, 10, "10% for straight layouts, 15% for diagonal", max: 100);
            In("perBox", "Tiles per box", Qty.Count, 4);
            In("price", "Price per box", Qty.Money, 1200);
            In("adhesive", "Tile adhesive per bag covers", Qty.Area, 4, "A 25 kg bag covers about 4 m² (0 = don't count adhesive)", imperial: 45);
            In("adhesivePrice", "Price per adhesive bag", Qty.Money, 350);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double tileArea = v["tileL"] * v["tileW"] / 10000.0;   // cm x cm -> m²
            if (tileArea <= 0 || v["area"] <= 0) { o.Warning = "Enter the area and the tile size."; return o; }

            double tiles = Ceil(v["area"] * (1 + v["waste"] / 100) / tileArea);
            double boxes = v["perBox"] >= 1 ? Ceil(tiles / v["perBox"]) : tiles;
            double tileCost = boxes * v["price"];
            double bags = v["adhesive"] > 0 ? Ceil(v["area"] / v["adhesive"]) : 0;
            double adhesiveCost = bags * v["adhesivePrice"];

            o.Main("Boxes to buy", boxes, Qty.Count, $"{Units.Number(tiles)} tiles")
             .Main("Material cost", tileCost + adhesiveCost, Qty.Money)
             .Add("Tiles", tiles, Qty.Count)
             .Add("Tile cost", tileCost, Qty.Money)
             .Add("Adhesive bags", bags, Qty.Count)
             .Add("Adhesive cost", adhesiveCost, Qty.Money)
             .Add("Cost per area", tileCost / v["area"], Qty.PricePerArea);
            string size = $"{Units.Number(Units.FromMetric(Qty.SmallLength, v["tileL"]))}x{Units.Number(Units.FromMetric(Qty.SmallLength, v["tileW"]))} {U(Qty.SmallLength)}";
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, $"Floor tiles {size}", boxes, "box", v["price"]));
            if (bags > 0) o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, "Tile adhesive", bags, "bag", v["adhesivePrice"]));
            o.Summary = $"{Show(v["area"], Qty.Area)} with {v["waste"]:0}% extra = {Units.Number(tiles)} tiles in {Units.Number(boxes)} boxes.";
            return o;
        }
    }

    public sealed class ConcreteCalc : Calculator
    {
        public override string Id => "concrete";
        public override string Name => "Concrete";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "CubeOutline";
        public override string Description => "Cement, sand and gravel for a slab, footing or column, by mix class.";

        // Per m³ of concrete, using 40 kg bags (common Philippine factors): cement kg, sand m³, gravel m³.
        internal static readonly (string Name, double CementKg, double Sand, double Gravel)[] Mixes =
        {
            ("Class AA 1:1.5:3 (strong - columns, beams)", 480, 0.50, 1.00),
            ("Class A 1:2:4 (slabs, footings)", 360, 0.50, 1.00),
            ("Class B 1:2.5:5 (walkways, light slabs)", 300, 0.50, 1.00),
            ("Class C 1:3:6 (fill, lean concrete)", 240, 0.50, 1.00)
        };

        public ConcreteCalc()
        {
            Pick("shape", "Shape", 0, "Slab / footing (length x width x thickness)", "Round column / post");
            When(In("length", "Length", Qty.Length, 4, imperial: 13), "shape", 0);
            When(In("width", "Width", Qty.Length, 3, imperial: 10), "shape", 0);
            When(In("thick", "Thickness", Qty.SmallLength, 10, "Slabs are usually 10 cm", imperial: 4), "shape", 0);
            When(In("diameter", "Diameter", Qty.SmallLength, 30, imperial: 12), "shape", 1);
            When(In("height", "Height", Qty.Length, 3, imperial: 10), "shape", 1);
            In("pieces", "How many", Qty.Count, 1);
            Pick("mix", "Mix", 1, Mixes.Select(m => m.Name).ToArray());
            In("waste", "Extra for waste", Qty.Percent, 5, max: 100);
            In("bag", "Cement bag size", Qty.Mass, 40, imperial: 94);
            In("bagPrice", "Price per cement bag", Qty.Money, 260);
            In("sandPrice", "Sand price", Qty.PricePerVolume, 1300, imperial: 1000);
            In("gravelPrice", "Gravel price", Qty.PricePerVolume, 1600, imperial: 1200);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double each = v.Choice("shape") == 1
                ? Math.PI * Math.Pow(v["diameter"] / 100 / 2, 2) * v["height"]
                : v["length"] * v["width"] * v["thick"] / 100;
            double volume = each * Math.Max(1, v["pieces"]) * (1 + v["waste"] / 100);
            if (volume <= 0) { o.Warning = "Enter the size."; return o; }

            var mix = Mixes[Math.Max(0, Math.Min(Mixes.Length - 1, v.Choice("mix")))];
            double bagKg = v["bag"] > 0 ? v["bag"] : 40;
            double bags = Ceil(volume * mix.CementKg / bagKg);
            double sand = volume * mix.Sand;
            double gravel = volume * mix.Gravel;
            double cost = bags * v["bagPrice"] + sand * v["sandPrice"] + gravel * v["gravelPrice"];

            o.Main("Concrete volume", volume, Qty.Volume, $"incl. {v["waste"]:0}% extra")
             .Main("Material cost", cost, Qty.Money)
             .Add("Cement", bags, Qty.Count, $"bags of {Show(bagKg, Qty.Mass)}")
             .Add("Sand", sand, Qty.Volume)
             .Add("Gravel", gravel, Qty.Volume)
             .Add("Cost per volume", cost / volume, Qty.PricePerVolume);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, $"Cement {Show(bagKg, Qty.Mass)} ({mix.Name.Split(' ')[0]} {mix.Name.Split(' ')[1]})", bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, "Sand", sand, Qty.Volume, v["sandPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, "Gravel", gravel, Qty.Volume, v["gravelPrice"]));
            o.Summary = $"{Show(volume, Qty.Volume)} of {mix.Name.Split('(')[0].Trim()} concrete: {Units.Number(bags)} bags of cement, {Show(sand, Qty.Volume)} sand, {Show(gravel, Qty.Volume)} gravel.";
            return o;
        }
    }

    public sealed class HollowBlockCalc : Calculator
    {
        public override string Id => "chb";
        public override string Name => "Hollow Block Wall (CHB)";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "Wall";
        public override string Description => "Concrete hollow blocks plus cement and sand to lay them.";

        // Per m² of wall: 12.5 blocks (40 x 20 cm face). Laying mortar per m² (Class B): cement bags (40 kg), sand m³.
        private static readonly (string Name, double Bags, double Sand)[] Sizes =
        {
            ("4-inch block (10 cm) - partitions", 0.522, 0.0435),
            ("6-inch block (15 cm) - exterior / load walls", 1.018, 0.0844)
        };

        public HollowBlockCalc()
        {
            In("area", "Wall area", Qty.Area, 20, "Use the Wall / Floor Area calculator if you only know the room size", imperial: 215);
            Pick("size", "Block size", 0, Sizes.Select(s => s.Name).ToArray());
            In("waste", "Extra for breakage", Qty.Percent, 5, max: 100);
            In("blockPrice", "Price per block", Qty.Money, 16);
            In("bagPrice", "Price per cement bag (40 kg)", Qty.Money, 260);
            In("sandPrice", "Sand price", Qty.PricePerVolume, 1300, imperial: 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double area = v["area"];
            if (area <= 0) { o.Warning = "Enter the wall area."; return o; }
            var size = Sizes[Math.Max(0, Math.Min(1, v.Choice("size")))];
            double blocks = Ceil(area * 12.5 * (1 + v["waste"] / 100));
            double bags = Ceil(area * size.Bags);
            double sand = area * size.Sand;
            double cost = blocks * v["blockPrice"] + bags * v["bagPrice"] + sand * v["sandPrice"];

            o.Main("Blocks", blocks, Qty.Count, "12.5 per m² + extra")
             .Main("Material cost", cost, Qty.Money)
             .Add("Cement for laying", bags, Qty.Count, "bags")
             .Add("Sand for laying", sand, Qty.Volume);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, $"Hollow blocks {size.Name.Split(' ')[0]}", blocks, "pc", v["blockPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, "Cement (block laying)", bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, "Sand (block laying)", sand, Qty.Volume, v["sandPrice"]));
            o.Summary = "Plastering both faces is separate - use the Mortar / Plaster calculator with twice the wall area.";
            return o;
        }
    }

    public sealed class PlasterCalc : Calculator
    {
        public override string Id => "plaster";
        public override string Name => "Mortar / Plaster";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "FormatPaint";
        public override string Description => "Cement and sand to plaster walls, by thickness and mix.";

        // Per m³ of mortar (40 kg bags): cement kg; sand 1.0 m³.
        private static readonly (string Name, double CementKg)[] Mixes =
        {
            ("Class A 1:2 (strong, waterproofing)", 720),
            ("Class B 1:3 (normal plastering)", 480),
            ("Class C 1:4 (interior)", 360),
            ("Class D 1:5 (light)", 300)
        };

        public PlasterCalc()
        {
            In("area", "Area to plaster", Qty.Area, 20, imperial: 215);
            Pick("faces", "Faces", 0, "One side", "Both sides");
            In("thick", "Thickness", Qty.SmallLength, 1.6, "Usually 1.6 - 2.5 cm", imperial: 0.625);
            Pick("mix", "Mix", 1, Mixes.Select(m => m.Name).ToArray());
            In("waste", "Extra for waste", Qty.Percent, 10, max: 100);
            In("bagPrice", "Price per cement bag (40 kg)", Qty.Money, 260);
            In("sandPrice", "Sand price", Qty.PricePerVolume, 1300, imperial: 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double faces = v.Choice("faces") == 1 ? 2 : 1;
            double volume = v["area"] * faces * v["thick"] / 100 * (1 + v["waste"] / 100);
            if (volume <= 0) { o.Warning = "Enter the area and thickness."; return o; }
            var mix = Mixes[Math.Max(0, Math.Min(Mixes.Length - 1, v.Choice("mix")))];
            double bags = Ceil(volume * mix.CementKg / 40);
            double sand = volume * 1.0;
            double cost = bags * v["bagPrice"] + sand * v["sandPrice"];

            o.Main("Cement", bags, Qty.Count, "bags of 40 kg")
             .Main("Material cost", cost, Qty.Money)
             .Add("Sand", sand, Qty.Volume)
             .Add("Mortar volume", volume, Qty.Volume)
             .Add("Area plastered", v["area"] * faces, Qty.Area);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, "Cement (plaster)", bags, "bag", v["bagPrice"]));
            o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Material, "Sand (plaster)", sand, Qty.Volume, v["sandPrice"]));
            return o;
        }
    }

    public sealed class PaintCalc : Calculator
    {
        public override string Id => "paint";
        public override string Name => "Paint";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "FormatPaint";
        public override string Description => "How much paint (and primer) for walls or ceilings, in cans.";

        public PaintCalc()
        {
            In("area", "Area to paint", Qty.Area, 45, "Walls minus doors and windows", imperial: 480);
            In("coats", "Coats", Qty.Count, 2);
            In("coverage", "Coverage per coat", Qty.AreaPerLiquid, 10, "On the label - usually 8 to 12 m² per liter", imperial: 400);
            In("can", "Can size", Qty.Liquid, 4, "A 'gallon' can in PH stores is about 4 L", imperial: 1);
            In("price", "Price per can", Qty.Money, 850);
            Flag("primer", "Add one coat of primer", true);
            When(In("primerPrice", "Primer price per can", Qty.Money, 700), "primer", 1);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["area"] <= 0 || v["coverage"] <= 0 || v["can"] <= 0) { o.Warning = "Enter the area, coverage and can size."; return o; }
            double liters = v["area"] * Math.Max(1, v["coats"]) / v["coverage"] * 1.10;   // 10% for touch-ups and rough walls
            double cans = Ceil(liters / v["can"]);
            double primerLiters = v.On("primer") ? v["area"] / v["coverage"] * 1.10 : 0;
            double primerCans = primerLiters > 0 ? Ceil(primerLiters / v["can"]) : 0;
            double cost = cans * v["price"] + primerCans * v["primerPrice"];

            o.Main("Paint to buy", cans, Qty.Count, $"cans of {Show(v["can"], Qty.Liquid)}")
             .Main("Material cost", cost, Qty.Money)
             .Add("Paint needed", liters, Qty.Liquid, "incl. 10% extra")
             .Add("Primer cans", primerCans, Qty.Count);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, $"Paint ({Units.Number(v["coats"])} coats)", cans, "can", v["price"]));
            if (primerCans > 0) o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Material, "Primer", primerCans, "can", v["primerPrice"]));
            return o;
        }
    }

    public sealed class LaborCalc : Calculator
    {
        public override string Id => "labor";
        public override string Name => "Labor Cost";
        public override CalcGroup Group => CalcGroup.HomeConstruction;
        public override string Icon => "AccountHardHat";
        public override string Description => "Workers x days, a rate per area, or a share of the material cost.";

        public LaborCalc()
        {
            Pick("method", "Pay by", 0, "Day rate (workers x days)", "Rate per area (pakyaw)", "Percent of materials");
            When(In("workers", "Workers", Qty.Count, 2), "method", 0);
            When(In("days", "Days", Qty.Days, 5), "method", 0);
            When(In("rate", "Daily rate per worker", Qty.Money, 800), "method", 0);
            When(In("area", "Area", Qty.Area, 30, imperial: 320), "method", 1);
            When(In("areaRate", "Rate", Qty.PricePerArea, 350, imperial: 30), "method", 1);
            When(In("materials", "Material cost", Qty.Money, 12500), "method", 2);
            When(In("percent", "Labor as % of materials", Qty.Percent, 35, "Often 30-40% for finishing work", max: 500), "method", 2);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            switch (v.Choice("method"))
            {
                case 1:
                {
                    double cost = v["area"] * v["areaRate"];
                    o.Main("Labor cost", cost, Qty.Money);
                    o.ProjectLines.Add(ProjectLineSuggestion.Of(ProjectLineCategory.Labor, "Labor (per area)", v["area"], Qty.Area, v["areaRate"]));
                    break;
                }
                case 2:
                {
                    double cost = v["materials"] * v["percent"] / 100;
                    o.Main("Labor cost", cost, Qty.Money);
                    o.ProjectLines.Add(ProjectLineSuggestion.Lump(ProjectLineCategory.Labor, $"Labor ({v["percent"]:0}% of materials)", cost));
                    break;
                }
                default:
                {
                    double manDays = v["workers"] * v["days"];
                    double cost = manDays * v["rate"];
                    o.Main("Labor cost", cost, Qty.Money).Add("Man-days", manDays, Qty.Plain);
                    o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Labor, $"Labor: {Units.Number(v["workers"])} workers x {Units.Number(v["days"])} days", manDays, "man-day", v["rate"]));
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
        public override string Name => "Mortgage / House Loan";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "HomeCity";
        public override string Description => "Monthly amortization, total interest and the income banks look for.";

        public MortgageCalc()
        {
            In("price", "Property price", Qty.Money, 3_500_000);
            In("down", "Down payment", Qty.Percent, 20, max: 100);
            In("rate", "Interest per year", Qty.Percent, 6.5, max: 100);
            In("years", "Loan term", Qty.Years, 20, max: 40);
            In("fees", "Monthly insurance / fees", Qty.Money, 0, "Fire / life insurance added to each payment (optional)");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double down = v["price"] * v["down"] / 100;
            double loan = v["price"] - down;
            int months = (int)Math.Round(v["years"] * 12);
            if (loan <= 0 || months <= 0) { o.Warning = "Enter the price, down payment and term."; return o; }
            double payment = LoanMath.Payment(loan, v["rate"], months);
            double total = payment * months;

            o.Main("Monthly amortization", payment + v["fees"], Qty.Money, v["fees"] > 0 ? $"{Show(payment, Qty.Money)} + {Show(v["fees"], Qty.Money)} fees" : null)
             .Main("Total interest", total - loan, Qty.Money)
             .Add("Loan amount", loan, Qty.Money)
             .Add("Down payment", down, Qty.Money)
             .Add("Total of payments", total, Qty.Money)
             .Add("Income needed (payment ≤ 35%)", (payment + v["fees"]) / 0.35, Qty.Money, "per month - what most banks ask for");
            o.Summary = $"Borrowing {Show(loan, Qty.Money)} for {Units.Number(v["years"])} years at {v["rate"]:0.##}% costs {Show(total - loan, Qty.Money)} in interest.";
            o.Debt = new DebtSuggestion { Name = "House loan", Kind = DebtKind.BankLoan, Balance = Units.ToDecimal(loan), InterestRate = Units.ToDecimal(v["rate"]), MinimumPayment = Units.ToDecimal(payment + v["fees"]) };
            o.Goal = new GoalSuggestion { Name = "House down payment", Type = SavingsGoalType.House, Target = Units.ToDecimal(down) };
            return o;
        }
    }

    public sealed class PersonalLoanCalc : Calculator
    {
        public override string Id => "personalloan";
        public override string Name => "Personal Loan";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "CashMultiple";
        public override string Description => "Monthly payment and the real yearly rate - including 'add-on' rates quoted per month.";

        public PersonalLoanCalc()
        {
            In("amount", "Amount borrowed", Qty.Money, 100_000);
            Pick("type", "How the rate is quoted", 0, "Per year, on the remaining balance (banks)", "Per month, add-on / flat (lending apps, cooperatives)");
            In("rate", "Rate", Qty.Percent, 24, "Per year for banks; e.g. 1.5 for 1.5% a month add-on", max: 1000);
            In("months", "Term", Qty.Months, 12, max: 600);
            In("fee", "Processing fee (deducted)", Qty.Percent, 0, "Some lenders deduct a fee from the amount you receive", max: 100);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            int months = (int)Math.Round(v["months"]);
            double amount = v["amount"];
            if (amount <= 0 || months <= 0) { o.Warning = "Enter the amount and term."; return o; }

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

            o.Main("Monthly payment", payment, Qty.Money)
             .Main("Total interest", interest, Qty.Money)
             .Add("Total to pay", payment * months, Qty.Money)
             .Add("Cash you receive", received, Qty.Money)
             .Add("True yearly rate", trueRate, Qty.Percent, "what it really costs, fees included");
            if (v.Choice("type") == 1)
                o.Summary = $"A {v["rate"]:0.##}% a month add-on rate is really about {trueRate:0.#}% a year on the reducing balance.";
            if (trueRate > 60) o.Warning = "That's a very expensive loan - compare with a bank or cooperative first.";
            o.Debt = new DebtSuggestion { Name = "Personal loan", Kind = DebtKind.PersonalLoan, Balance = Units.ToDecimal(amount + interest), InterestRate = 0m, MinimumPayment = Units.ToDecimal(payment) };
            return o;
        }
    }

    public sealed class SavingsPlanCalc : Calculator
    {
        public override string Id => "savingsplan";
        public override string Name => "Savings Goal Planner";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "PiggyBankOutline";
        public override string Description => "How much to put aside each month to reach an amount by a date.";

        public SavingsPlanCalc()
        {
            In("goal", "Goal amount", Qty.Money, 100_000);
            In("saved", "Already saved", Qty.Money, 10_000);
            In("months", "Months to reach it", Qty.Months, 12, max: 600);
            In("rate", "Interest earned per year", Qty.Percent, 0, "e.g. 4 for a digital bank; 0 if cash", max: 100);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            int months = (int)Math.Round(v["months"]);
            double monthly = LoanMath.MonthlySaving(v["goal"], v["saved"], v["rate"], months);
            o.Main("Save each month", monthly, Qty.Money)
             .Add("Save each week", monthly * 12 / 52, Qty.Money)
             .Add("Save each day", monthly * 12 / 365, Qty.Money)
             .Add("Still to save", Math.Max(0, v["goal"] - v["saved"]), Qty.Money);
            if (months > 0 && monthly <= 0) o.Summary = "You already have enough - the goal is reached.";
            o.Goal = new GoalSuggestion { Name = "Savings goal", Target = Units.ToDecimal(v["goal"]), TargetDate = months > 0 ? DateTime.Today.AddMonths(months) : (DateTime?)null };
            return o;
        }
    }

    public sealed class BudgetAnalyzerCalc : Calculator
    {
        public override string Id => "budget";
        public override string Name => "Budget Analyzer (50/30/20)";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "ChartDonut";
        public override string Description => "Compares your spending to 50% needs, 30% wants, 20% savings - can read your own records.";
        public override bool CanUseMyData => true;

        public BudgetAnalyzerCalc()
        {
            In("income", "Monthly income (take-home)", Qty.Money, 40_000);
            In("needs", "Needs: rent, bills, food, transport", Qty.Money, 22_000);
            In("wants", "Wants: eating out, shopping, subscriptions", Qty.Money, 10_000);
            In("saving", "Savings and extra debt payments", Qty.Money, 6_000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double income = v["income"];
            if (income <= 0) { o.Warning = "Enter your monthly income."; return o; }
            double needs = v["needs"], wants = v["wants"], saving = v["saving"];
            double left = income - needs - wants - saving;

            o.Main("Needs", needs / income * 100, Qty.Percent, $"{Show(needs, Qty.Money)} · target 50% = {Show(income * 0.5, Qty.Money)}")
             .Main("Wants", wants / income * 100, Qty.Percent, $"{Show(wants, Qty.Money)} · target 30% = {Show(income * 0.3, Qty.Money)}")
             .Main("Savings", saving / income * 100, Qty.Percent, $"{Show(saving, Qty.Money)} · target 20% = {Show(income * 0.2, Qty.Money)}")
             .Add(left >= 0 ? "Not yet assigned" : "Short by", Math.Abs(left), Qty.Money);

            var tips = new List<string>();
            if (needs > income * 0.5) tips.Add($"needs are {needs / income * 100:0}% - look at rent, utilities or transport");
            if (wants > income * 0.3) tips.Add($"wants could drop by {Show(wants - income * 0.3, Qty.Money)}");
            if (saving < income * 0.2) tips.Add($"saving {Show(income * 0.2 - saving, Qty.Money)} more a month reaches 20%");
            if (left > 0 && saving < income * 0.2) tips.Add($"the unassigned {Show(left, Qty.Money)} could go to savings");
            o.Summary = tips.Count == 0 ? "Balanced: needs, wants and savings are all within the 50/30/20 guide." : "Tip: " + string.Join("; ", tips) + ".";
            if (left < 0) o.Warning = $"You're spending {Show(-left, Qty.Money)} more than you earn each month.";
            o.Goal = new GoalSuggestion { Name = "Emergency fund (3 months of needs)", Type = SavingsGoalType.EmergencyFund, Target = Units.ToDecimal(needs * 3) };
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
        public override string Name => "Discount & VAT";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "TagOutline";
        public override string Description => "Sale price after a discount, and the VAT inside (or on top of) a price.";

        public DiscountVatCalc()
        {
            In("price", "Price", Qty.Money, 1000);
            In("discount", "Discount", Qty.Percent, 20, max: 100);
            In("vat", "VAT", Qty.Percent, 12, "12% in the Philippines", max: 100);
            Pick("vatMode", "The price", 0, "Already includes VAT", "Is before VAT (add it)");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double sale = v["price"] * (1 - v["discount"] / 100);
            double vatRate = v["vat"] / 100;
            bool inclusive = v.Choice("vatMode") == 0;
            double total = inclusive ? sale : sale * (1 + vatRate);
            double vat = inclusive ? sale - sale / (1 + vatRate) : sale * vatRate;
            return new CalcOutput()
                .Main("You pay", total, Qty.Money)
                .Add("You save", v["price"] - sale, Qty.Money)
                .Add("VAT in it", vat, Qty.Money)
                .Add("Price without VAT", total - vat, Qty.Money);
        }
    }

    public sealed class SplitBillCalc : Calculator
    {
        public override string Id => "split";
        public override string Name => "Split the Bill";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "AccountGroupOutline";
        public override string Description => "Share a bill (plus tip or service charge) between people.";

        public SplitBillCalc()
        {
            In("bill", "Bill total", Qty.Money, 3500);
            In("tip", "Tip / service charge", Qty.Percent, 10, max: 100);
            In("people", "People", Qty.Count, 4);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double total = v["bill"] * (1 + v["tip"] / 100);
            double people = Math.Max(1, Math.Round(v["people"]));
            double each = Math.Ceiling(total / people * 100) / 100;
            return new CalcOutput()
                .Main("Each person pays", each, Qty.Money)
                .Add("Total with tip", total, Qty.Money)
                .Add("Tip", total - v["bill"], Qty.Money);
        }
    }

    public sealed class UnitPriceCalc : Calculator
    {
        public override string Id => "unitprice";
        public override string Name => "Which Is Cheaper?";
        public override CalcGroup Group => CalcGroup.LoansMoney;
        public override string Icon => "ScaleBalance";
        public override string Description => "Compare two pack sizes by price per gram / ml / piece.";

        public UnitPriceCalc()
        {
            In("priceA", "Pack A price", Qty.Money, 120);
            In("sizeA", "Pack A size (g, ml or pieces)", Qty.Plain, 500);
            In("priceB", "Pack B price", Qty.Money, 215);
            In("sizeB", "Pack B size (same unit)", Qty.Plain, 1000);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["sizeA"] <= 0 || v["sizeB"] <= 0) { o.Warning = "Enter both sizes."; return o; }
            double a = v["priceA"] / v["sizeA"], b = v["priceB"] / v["sizeB"];
            bool aCheaper = a < b;
            double saving = Math.Abs(a - b) / Math.Max(a, b) * 100;
            o.Main(aCheaper ? "Pack A is cheaper by" : b < a ? "Pack B is cheaper by" : "Same price", a == b ? 0 : saving, Qty.Percent)
             .Add("Pack A per 100 units", a * 100, Qty.Money)
             .Add("Pack B per 100 units", b * 100, Qty.Money);
            return o;
        }
    }

    // =====================================================================
    //  Vehicles
    // =====================================================================

    public sealed class VehicleAffordabilityCalc : Calculator
    {
        public override string Id => "vehicle";
        public override string Name => "Vehicle Affordability";
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "CarSearch";
        public override string Description => "The most you can spend on a car or motorcycle for your income.";

        public VehicleAffordabilityCalc()
        {
            In("income", "Monthly take-home income", Qty.Money, 50_000);
            In("otherDebt", "Other loan payments per month", Qty.Money, 0);
            In("share", "Max share of income for the vehicle loan", Qty.Percent, 15, "10-15% is comfortable; above 20% is tight", max: 100);
            In("down", "Down payment you have", Qty.Money, 150_000);
            In("rate", "Interest per year", Qty.Percent, 8, "Car loans in PH are often quoted as add-on; use the Personal Loan calculator to convert", max: 100);
            In("years", "Loan term", Qty.Years, 4, max: 10);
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

            o.Main("Vehicle price you can afford", price, Qty.Money)
             .Main("Monthly payment", payment, Qty.Money)
             .Add("Loan amount", loan, Qty.Money)
             .Add("Down payment", v["down"], Qty.Money)
             .Add("Total interest", payment * months - loan, Qty.Money);
            if (byTotal < byShare) o.Warning = "Your other loans limit this - all loan payments together should stay under 40% of income.";
            if (v["down"] < recommendedDown)
            {
                o.Summary = $"Aim for at least 20% down ({Show(recommendedDown, Qty.Money)}) to keep the loan small.";
                o.Goal = new GoalSuggestion { Name = "Vehicle down payment", Type = SavingsGoalType.Car, Target = Units.ToDecimal(recommendedDown) };
            }
            else
            {
                o.Summary = "Remember fuel, insurance, registration and maintenance - see Vehicle Ownership Cost.";
            }
            o.Debt = new DebtSuggestion { Name = "Vehicle loan", Kind = DebtKind.BankLoan, Balance = Units.ToDecimal(loan), InterestRate = Units.ToDecimal(v["rate"]), MinimumPayment = Units.ToDecimal(payment) };
            return o;
        }
    }

    public sealed class FuelCostCalc : Calculator
    {
        public override string Id => "fuel";
        public override string Name => "Fuel Cost";
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "GasStationOutline";
        public override string Description => "Fuel used and its cost for a distance - per week, month or year.";

        public FuelCostCalc()
        {
            In("distance", "Distance", Qty.Distance, 25, "e.g. your daily commute (both ways)", imperial: 15);
            Pick("period", "How often", 1, "Once", "Every working day (22 a month)", "Every day (30 a month)");
            In("economy", "Fuel economy", Qty.FuelEconomy, 12, "Cars ~10-14 km/L, motorcycles ~35-50 km/L", imperial: 28);
            In("price", "Fuel price", Qty.PricePerLiquid, 65, imperial: 3.5);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["economy"] <= 0) { o.Warning = "Enter the fuel economy."; return o; }
            double times = v.Choice("period") == 1 ? 22 : v.Choice("period") == 2 ? 30 : 1;
            double liters = v["distance"] / v["economy"];
            double cost = liters * v["price"];
            if (times > 1)
                o.Main("Per month", cost * times, Qty.Money).Main("Per year", cost * times * 12, Qty.Money).Add("Per trip", cost, Qty.Money);
            else
                o.Main("Fuel cost", cost, Qty.Money);
            o.Add("Fuel per trip", liters, Qty.Liquid)
             .Add("Cost per distance", v["price"] / v["economy"], Qty.PricePerDistance);
            return o;
        }
    }

    public sealed class TripCostCalc : Calculator
    {
        public override string Id => "trip";
        public override string Name => "Trip Cost";
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "MapMarkerDistance";
        public override string Description => "Fuel, tolls and parking for a trip - and each person's share.";

        public TripCostCalc()
        {
            In("distance", "Distance one way", Qty.Distance, 250, imperial: 155);
            Flag("round", "Round trip", true);
            In("economy", "Fuel economy", Qty.FuelEconomy, 12, imperial: 28);
            In("price", "Fuel price", Qty.PricePerLiquid, 65, imperial: 3.5);
            In("tolls", "Tolls (total)", Qty.Money, 1200);
            In("parking", "Parking", Qty.Money, 300);
            In("other", "Food and other costs", Qty.Money, 2000);
            In("people", "People sharing", Qty.Count, 4);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            if (v["economy"] <= 0) { o.Warning = "Enter the fuel economy."; return o; }
            double km = v["distance"] * (v.On("round") ? 2 : 1);
            double liters = km / v["economy"];
            double fuel = liters * v["price"];
            double total = fuel + v["tolls"] + v["parking"] + v["other"];
            o.Main("Trip total", total, Qty.Money)
             .Main("Per person", total / Math.Max(1, Math.Round(v["people"])), Qty.Money)
             .Add("Fuel cost", fuel, Qty.Money)
             .Add("Fuel needed", liters, Qty.Liquid)
             .Add("Total distance", km, Qty.Distance);
            return o;
        }
    }

    public sealed class OwnershipCostCalc : Calculator
    {
        public override string Id => "ownership";
        public override string Name => "Vehicle Ownership Cost";
        public override CalcGroup Group => CalcGroup.Vehicles;
        public override string Icon => "CarCog";
        public override string Description => "What a vehicle really costs per month and per km: loss in value, fuel, insurance, upkeep.";

        public OwnershipCostCalc()
        {
            In("price", "Purchase price", Qty.Money, 1_200_000);
            In("years", "Years you'll keep it", Qty.Years, 5, max: 30);
            In("resale", "Resale value after that", Qty.Percent, 45, "Share of the price you'll sell it for", max: 100);
            In("distance", "Distance per year", Qty.Distance, 15000, imperial: 9000);
            In("economy", "Fuel economy", Qty.FuelEconomy, 12, imperial: 28);
            In("fuelPrice", "Fuel price", Qty.PricePerLiquid, 65, imperial: 3.5);
            In("insurance", "Insurance per year", Qty.Money, 25000);
            In("registration", "Registration per year", Qty.Money, 2500);
            In("maintenance", "Maintenance / repairs per year", Qty.Money, 20000);
            In("parking", "Parking / tolls per month", Qty.Money, 2000);
            In("interest", "Loan interest (total, if financed)", Qty.Money, 0);
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double years = Math.Max(1, v["years"]);
            double depreciation = v["price"] * (1 - v["resale"] / 100) / years;
            double fuel = v["economy"] > 0 ? v["distance"] / v["economy"] * v["fuelPrice"] : 0;
            double yearly = depreciation + fuel + v["insurance"] + v["registration"] + v["maintenance"] + v["parking"] * 12 + v["interest"] / years;
            o.Main("Per month", yearly / 12, Qty.Money)
             .Main("Per year", yearly, Qty.Money)
             .Add("Per distance", v["distance"] > 0 ? yearly / v["distance"] : 0, Qty.PricePerDistance)
             .Add("Loss in value per year", depreciation, Qty.Money)
             .Add("Fuel per year", fuel, Qty.Money)
             .Add($"Total over {Units.Number(years)} years", yearly * years, Qty.Money);
            o.Summary = $"Loss in value is {depreciation / yearly * 100:0}% of the cost - the part most people forget.";
            return o;
        }
    }

    // =====================================================================
    //  Household
    // =====================================================================

    public sealed class ElectricityCalc : Calculator
    {
        public override string Id => "electricity";
        public override string Name => "Electricity Consumption";
        public override CalcGroup Group => CalcGroup.Household;
        public override string Icon => "FlashOutline";
        public override string Description => "What an appliance costs to run per month. Add each one to a project to total your house.";

        public ElectricityCalc()
        {
            In("watts", "Appliance power", Qty.Power, 1000, "On the label, e.g. aircon 750-1500 W, ref 150 W, TV 100 W");
            In("count", "How many", Qty.Count, 1);
            In("hours", "Hours used per day", Qty.Hours, 8, max: 24);
            In("days", "Days per month", Qty.Days, 30, max: 31);
            In("rate", "Rate per kWh", Qty.Money, 12, "On your electric bill (Meralco ~₱11-13 per kWh)");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            double kwhDay = v["watts"] * Math.Max(1, v["count"]) * v["hours"] / 1000;
            double kwhMonth = kwhDay * v["days"];
            double cost = kwhMonth * v["rate"];
            var o = new CalcOutput()
                .Main("Per month", cost, Qty.Money)
                .Add("Per year", cost * 12, Qty.Money)
                .Add("Energy per month", kwhMonth, Qty.Energy)
                .Add("Energy per day", kwhDay, Qty.Energy)
                .Add("Cost per hour", v["watts"] * Math.Max(1, v["count"]) / 1000 * v["rate"], Qty.Money);
            o.ProjectLines.Add(ProjectLineSuggestion.Items(ProjectLineCategory.Other,
                $"Electricity: {Units.Number(v["watts"])} W x {Units.Number(v["count"])} x {Units.Number(v["hours"])} h/day", Math.Round(kwhMonth, 2), "kWh/month", v["rate"]));
            return o;
        }
    }

    public sealed class WaterCalc : Calculator
    {
        public override string Id => "water";
        public override string Name => "Water Consumption Cost";
        public override CalcGroup Group => CalcGroup.Household;
        public override string Icon => "WaterOutline";
        public override string Description => "Monthly water use and cost - from your household size or your meter readings.";

        public WaterCalc()
        {
            Pick("method", "Work it out from", 0, "Household size", "Meter readings");
            When(In("people", "People in the house", Qty.Count, 4), "method", 0);
            When(In("perPerson", "Water per person per day", Qty.Liquid, 150, "About 100-200 L (25-50 gal) per person per day", imperial: 40), "method", 0);
            When(In("previous", "Previous reading", Qty.WaterVolume, 1250, imperial: 330000), "method", 1);
            When(In("current", "Current reading", Qty.WaterVolume, 1268, imperial: 334750), "method", 1);
            In("rate", "Rate", Qty.PricePerWater, 35, "Average per cubic meter on your bill", imperial: 0.13);
            In("fixed", "Fixed monthly charges", Qty.Money, 150, "Basic / environmental / maintenance charges");
        }

        public override CalcOutput Compute(CalcValues v)
        {
            var o = new CalcOutput();
            double m3;
            if (v.Choice("method") == 1)
            {
                m3 = v["current"] - v["previous"];
                if (m3 < 0) { o.Warning = "The current reading is lower than the previous one."; return o; }
            }
            else
            {
                m3 = v["people"] * v["perPerson"] * 30 / 1000;   // perPerson is liters (converted from gallons by Units)
            }
            double cost = m3 * v["rate"] + v["fixed"];
            o.Main("Per month", cost, Qty.Money)
             .Add("Water used", m3, Qty.WaterVolume)
             .Add("Per year", cost * 12, Qty.Money);
            return o;
        }
    }
}
