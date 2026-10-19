using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    // =====================================================================
    //  Quantities and units
    // =====================================================================

    /// <summary>
    /// What a number means, so it can be shown in metric or imperial. Every
    /// calculator works in METRIC internally; <see cref="Units"/> converts what
    /// the user types (and what's shown) according to Settings > Units.
    /// </summary>
    public enum Qty
    {
        Plain,          // a plain number
        Count,          // whole things: tiles, bags, people
        Money,
        Percent,
        Length,         // m  | ft
        SmallLength,    // cm | in
        Area,           // m² | ft²
        Volume,         // m³ | yd³   (concrete, sand, gravel)
        Liquid,         // L  | gal   (paint, fuel)
        WaterVolume,    // m³ | gal   (water bills)
        Distance,       // km | mi
        Mass,           // kg | lb
        FuelEconomy,    // km/L | mpg
        AreaPerLiquid,  // m²/L | ft²/gal  (paint coverage)
        PricePerArea,   // per m² | per ft²
        PricePerVolume, // per m³ | per yd³
        PricePerLiquid, // per L  | per gal
        PricePerWater,  // per m³ | per gal
        PricePerDistance, // per km | per mi
        Power,          // W
        Energy,         // kWh
        Hours,
        Days,
        Months,
        Years,
        Choice,         // pick one of Choices
        Toggle          // yes / no
    }

    public static class Units
    {
        private static string Per(string unit) => Loc.Format("Str_Units_Per", unit);

        public static bool Imperial => AppSettingsStore.IsImperial;

        /// <summary>How many metric units one imperial display unit is (1 ft = 0.3048 m). 1 for unit-free quantities.</summary>
        public static double Factor(Qty q)
        {
            switch (q)
            {
                case Qty.Length: return 0.3048;
                case Qty.SmallLength: return 2.54;
                case Qty.Area: return 0.09290304;
                case Qty.Volume: return 0.764554857984;
                case Qty.Liquid: return 3.785411784;
                case Qty.WaterVolume: return 0.003785411784;
                case Qty.Distance: return 1.609344;
                case Qty.Mass: return 0.45359237;
                case Qty.FuelEconomy: return 1.609344 / 3.785411784;          // km/L per mpg
                case Qty.AreaPerLiquid: return 0.09290304 / 3.785411784;      // (m²/L) per (ft²/gal)
                // prices "per unit" convert the other way round
                case Qty.PricePerArea: return 1 / 0.09290304;
                case Qty.PricePerVolume: return 1 / 0.764554857984;
                case Qty.PricePerLiquid: return 1 / 3.785411784;
                case Qty.PricePerWater: return 1 / 0.003785411784;
                case Qty.PricePerDistance: return 1 / 1.609344;
                default: return 1;
            }
        }

        /// <summary>What the user typed (display units) -> metric.</summary>
        public static double ToMetric(Qty q, double display) => Imperial ? display * Factor(q) : display;

        /// <summary>Metric -> display units.</summary>
        public static double FromMetric(Qty q, double metric) => Imperial ? metric / Factor(q) : metric;

        /// <summary>Unit shown next to an input or result ("m²", "ft²", "per m²"...). Empty for money and plain numbers.</summary>
        public static string Symbol(Qty q)
        {
            bool i = Imperial;
            switch (q)
            {
                case Qty.Percent: return "%";
                case Qty.Length: return i ? "ft" : "m";
                case Qty.SmallLength: return i ? "in" : "cm";
                case Qty.Area: return i ? "ft²" : "m²";
                case Qty.Volume: return i ? "yd³" : "m³";
                case Qty.Liquid: return i ? "gal" : "L";
                case Qty.WaterVolume: return i ? "gal" : "m³";
                case Qty.Distance: return i ? "mi" : "km";
                case Qty.Mass: return i ? "lb" : "kg";
                case Qty.FuelEconomy: return i ? "mpg" : "km/L";
                case Qty.AreaPerLiquid: return i ? "ft²/gal" : "m²/L";
                case Qty.PricePerArea: return i ? Per("ft²") : Per("m²");
                case Qty.PricePerVolume: return i ? Per("yd³") : Per("m³");
                case Qty.PricePerLiquid: return i ? Per("gal") : Per("L");
                case Qty.PricePerWater: return i ? Per("gal") : Per("m³");
                case Qty.PricePerDistance: return i ? Per("mi") : Per("km");
                case Qty.Power: return "W";
                case Qty.Energy: return "kWh";
                case Qty.Hours: return Loc.Get("Str_Units_Hours");
                case Qty.Days: return Loc.Get("Str_Units_Days");
                case Qty.Months: return Loc.Get("Str_Units_Months");
                case Qty.Years: return Loc.Get("Str_Units_Years");
                default: return string.Empty;
            }
        }

        public static bool IsMoney(Qty q) => q == Qty.Money || q.ToString().StartsWith("PricePer", StringComparison.Ordinal);

        /// <summary>A metric value as the user should see it: "₱12,500.00", "34", "30.5 m²", "12.4%".</summary>
        public static string Format(double metric, Qty q)
        {
            double v = FromMetric(q, metric);
            if (double.IsNaN(v) || double.IsInfinity(v)) return "-";
            if (IsMoney(q))
            {
                var money = Fmt.Money(ToDecimal(v));
                var unit = Symbol(q);
                return unit.Length == 0 ? money : $"{money} {unit}";
            }
            switch (q)
            {
                case Qty.Count: return Math.Round(v).ToString("#,##0", CultureInfo.CurrentCulture);
                case Qty.Percent: return v.ToString("#,##0.#", CultureInfo.CurrentCulture) + "%";
                default:
                    var number = Number(v);
                    var sym = Symbol(q);
                    return sym.Length == 0 ? number : $"{number} {sym}";
            }
        }

        /// <summary>1,234.5 / 0.25 / 0.004 - enough digits to be useful, trailing zeros dropped.</summary>
        public static string Number(double v)
        {
            double a = Math.Abs(v);
            string pattern = a >= 100 ? "#,##0.#" : a >= 1 ? "#,##0.##" : a >= 0.01 ? "0.###" : "0.####";
            return v.ToString(pattern, CultureInfo.CurrentCulture);
        }

        public static decimal ToDecimal(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? 0m : (decimal)Math.Round(Math.Max(Math.Min(v, 7.9e27), -7.9e27), 2);
    }

    // =====================================================================
    //  Calculator definitions
    // =====================================================================

    public sealed class CalcInput
    {
        public string Key { get; set; }
        // Label / Hint / Choices may be Str_ keys: they are looked up each time they are read,
        // so the form follows the language even though calculators are created once.
        private string _label, _hint;
        private string[] _choices;
        public string Label { get => Text(_label); set => _label = value; }
        public Qty Qty { get; set; }
        /// <summary>Starting value in METRIC units (or the choice index / 1 for "on").</summary>
        public double Default { get; set; }
        /// <summary>Nicer starting value when imperial is on (in imperial units); null = convert Default.</summary>
        public double? DefaultImperial { get; set; }
        public double Min { get; set; } = 0;
        public double Max { get; set; } = double.MaxValue;
        public string Hint { get => Text(_hint); set => _hint = value; }
        public string[] Choices { get => _choices?.Select(Text).ToArray(); set => _choices = value; }

        private static string Text(string s) => s != null && s.StartsWith("Str_", StringComparison.Ordinal) ? Loc.Get(s) : s;
        /// <summary>Only shown when another (choice) input has one of these values.</summary>
        public string ShowWhenKey { get; set; }
        public int[] ShowWhenValues { get; set; }

        /// <summary>The starting value as it should appear in the box (display units).</summary>
        public double DisplayDefault => Units.Imperial && DefaultImperial.HasValue ? DefaultImperial.Value : Units.FromMetric(Qty, Default);

        public bool IsVisible(CalcValues values)
            => ShowWhenKey == null || (ShowWhenValues ?? Array.Empty<int>()).Contains(values.Choice(ShowWhenKey));
    }

    /// <summary>The numbers a calculator is run with (metric), keyed by input.</summary>
    public sealed class CalcValues
    {
        private readonly Dictionary<string, double> _values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        public double this[string key]
        {
            get => _values.TryGetValue(key, out var v) ? v : 0;
            set => _values[key] = value;
        }

        public int Choice(string key) => (int)Math.Round(this[key]);
        public bool On(string key) => this[key] >= 0.5;
        public bool Has(string key) => _values.ContainsKey(key);

        /// <summary>Everything at its default (metric).</summary>
        public static CalcValues Defaults(Calculator calc)
        {
            var v = new CalcValues();
            foreach (var input in calc.Inputs)
                v[input.Key] = input.DefaultImperial.HasValue && Units.Imperial ? Units.ToMetric(input.Qty, input.DefaultImperial.Value) : input.Default;
            return v;
        }
    }

    public sealed class CalcResultLine
    {
        public string Label { get; set; }
        public double Value { get; set; }      // metric
        public Qty Qty { get; set; }
        /// <summary>The headline number(s) - shown big.</summary>
        public bool Main { get; set; }
        public string Note { get; set; }
        public string Text => Units.Format(Value, Qty);
    }

    public enum ProjectLineCategory { Material, Labor, Equipment, Other }

    /// <summary>A line a result can add to a project, already in display units.</summary>
    public sealed class ProjectLineSuggestion
    {
        public ProjectLineCategory Category { get; set; } = ProjectLineCategory.Material;
        public string Description { get; set; }
        public double Quantity { get; set; }
        public string Unit { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Total => Math.Round((decimal)Quantity * UnitCost, 2);
        /// <summary>"23 box @ ₱1,200.00"</summary>
        public string QuantityText => $"{Units.Number(Quantity)} {Unit} @ {Fmt.Money(UnitCost)}".Replace("  ", " ");

        /// <summary>From a metric quantity: converts it and its unit price to display units.</summary>
        public static ProjectLineSuggestion Of(ProjectLineCategory category, string description, double metricQty, Qty qty, double pricePerMetricUnit)
        {
            double shown = Units.FromMetric(qty, metricQty);
            shown = qty == Qty.Count ? Math.Ceiling(shown - 1e-9) : Math.Round(shown, 2);
            double unitPrice = shown == 0 ? 0 : metricQty * pricePerMetricUnit / shown;   // same total in either unit system
            return new ProjectLineSuggestion
            {
                Category = category,
                Description = description,
                Quantity = shown,
                Unit = qty == Qty.Count ? "pc" : Units.Symbol(qty),
                UnitCost = Units.ToDecimal(unitPrice)
            };
        }

        /// <summary>A counted item: "34 box @ ₱1,200".</summary>
        public static ProjectLineSuggestion Items(ProjectLineCategory category, string description, double count, string unit, double unitPrice)
            => new ProjectLineSuggestion { Category = category, Description = description, Quantity = count, Unit = unit, UnitCost = Units.ToDecimal(unitPrice) };

        /// <summary>A lump sum: 1 lot.</summary>
        public static ProjectLineSuggestion Lump(ProjectLineCategory category, string description, double amount)
            => new ProjectLineSuggestion { Category = category, Description = description, Quantity = 1, Unit = "lot", UnitCost = Units.ToDecimal(amount) };
    }

    /// <summary>A debt the loan calculators can create on the Debts page.</summary>
    public sealed class DebtSuggestion
    {
        public string Name { get; set; }
        public DebtKind Kind { get; set; }
        public decimal Balance { get; set; }
        public decimal InterestRate { get; set; }
        public decimal MinimumPayment { get; set; }
    }

    /// <summary>A savings goal a result can create on the Savings page.</summary>
    public sealed class GoalSuggestion
    {
        public string Name { get; set; }
        public SavingsGoalType Type { get; set; } = SavingsGoalType.Other;
        public decimal Target { get; set; }
        public DateTime? TargetDate { get; set; }
    }

    public sealed class CalcOutput
    {
        public List<CalcResultLine> Lines { get; } = new List<CalcResultLine>();
        public List<ProjectLineSuggestion> ProjectLines { get; } = new List<ProjectLineSuggestion>();
        /// <summary>A sentence explaining the result, or advice.</summary>
        public string Summary { get; set; }
        /// <summary>Something to watch out for (shown in amber).</summary>
        public string Warning { get; set; }
        public DebtSuggestion Debt { get; set; }
        public GoalSuggestion Goal { get; set; }

        public CalcOutput Main(string label, double metric, Qty qty, string note = null)
        {
            Lines.Add(new CalcResultLine { Label = label, Value = metric, Qty = qty, Main = true, Note = note });
            return this;
        }

        public CalcOutput Add(string label, double metric, Qty qty, string note = null)
        {
            Lines.Add(new CalcResultLine { Label = label, Value = metric, Qty = qty, Note = note });
            return this;
        }
    }

    public enum CalcGroup
    {
        HomeConstruction,
        LoansMoney,
        Vehicles,
        Household
    }

    public abstract class Calculator
    {
        public abstract string Id { get; }
        public abstract string Name { get; }
        public abstract CalcGroup Group { get; }
        public abstract string Icon { get; }
        public abstract string Description { get; }
        public List<CalcInput> Inputs { get; } = new List<CalcInput>();

        /// <summary>Runs the math (all values metric). Never throws for odd input - returns a Warning instead.</summary>
        public abstract CalcOutput Compute(CalcValues v);

        /// <summary>True for calculators that can fill themselves from your own records (budget analyzer).</summary>
        public virtual bool CanUseMyData => false;

        public string GroupLabel => CalcCatalog.GroupLabel(Group);

        protected CalcInput In(string key, string label, Qty qty, double def, string hint = null, double? imperial = null, double min = 0, double max = double.MaxValue)
        {
            var input = new CalcInput { Key = key, Label = label, Qty = qty, Default = def, DefaultImperial = imperial, Hint = hint, Min = min, Max = max };
            Inputs.Add(input);
            return input;
        }

        protected CalcInput Pick(string key, string label, int def, params string[] choices)
        {
            var input = new CalcInput { Key = key, Label = label, Qty = Qty.Choice, Default = def, Choices = choices, Max = choices.Length - 1 };
            Inputs.Add(input);
            return input;
        }

        protected CalcInput Flag(string key, string label, bool def, string hint = null)
        {
            var input = new CalcInput { Key = key, Label = label, Qty = Qty.Toggle, Default = def ? 1 : 0, Hint = hint, Max = 1 };
            Inputs.Add(input);
            return input;
        }

        /// <summary>Makes the last-added inputs only show for some values of a choice.</summary>
        protected static CalcInput When(CalcInput input, string choiceKey, params int[] values)
        {
            input.ShowWhenKey = choiceKey;
            input.ShowWhenValues = values;
            return input;
        }

        protected static double Ceil(double v) => Math.Ceiling(v - 1e-9);
        protected static string U(Qty q) => Units.Symbol(q);
        protected static string Show(double metric, Qty q) => Units.Format(metric, q);
    }

    // =====================================================================
    //  Finance math shared by the loan calculators
    // =====================================================================

    public static class LoanMath
    {
        /// <summary>Monthly payment on an amortized loan (reducing balance). 0% -> principal / months.</summary>
        public static double Payment(double principal, double yearlyRatePercent, int months)
        {
            if (months <= 0) return 0;
            double r = yearlyRatePercent / 100 / 12;
            return r <= 0 ? principal / months : principal * r / (1 - Math.Pow(1 + r, -months));
        }

        /// <summary>How much can be borrowed for a monthly payment (inverse of Payment).</summary>
        public static double Principal(double payment, double yearlyRatePercent, int months)
        {
            if (months <= 0) return 0;
            double r = yearlyRatePercent / 100 / 12;
            return r <= 0 ? payment * months : payment * (1 - Math.Pow(1 + r, -months)) / r;
        }

        /// <summary>Yearly rate (%) of an amortized loan with this payment - used to show the true cost of add-on loans.</summary>
        public static double ImpliedYearlyRate(double principal, double payment, int months)
        {
            if (principal <= 0 || months <= 0 || payment * months <= principal) return 0;
            double lo = 0, hi = 1000;   // % per year
            for (int i = 0; i < 200; i++)
            {
                double mid = (lo + hi) / 2;
                if (Payment(principal, mid, months) > payment) hi = mid; else lo = mid;
            }
            return (lo + hi) / 2;
        }

        /// <summary>Monthly saving needed to reach a goal, with interest compounding monthly.</summary>
        public static double MonthlySaving(double goal, double alreadySaved, double yearlyRatePercent, int months)
        {
            if (months <= 0) return Math.Max(0, goal - alreadySaved);
            double r = yearlyRatePercent / 100 / 12;
            double grown = alreadySaved * Math.Pow(1 + r, months);
            double gap = goal - grown;
            if (gap <= 0) return 0;
            return r <= 0 ? gap / months : gap * r / (Math.Pow(1 + r, months) - 1);
        }
    }
}
