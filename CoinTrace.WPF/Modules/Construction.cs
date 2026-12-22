namespace CoinTrace.WPF.Modules;

public enum ElementKind { Wall, Floor, Stairs, Landing }

/// <summary>A point of the plan, in metres: X to the right, Z down the page.</summary>
public readonly record struct PlanPoint(double X, double Z);

/// <summary>
/// One drawn wall or floor with what it is made of. <see cref="Height"/> is a wall's height or a floor slab's thickness, in metres.
/// <see cref="Core"/> is "brick", "chb", "drywall" or "" for a wall, "concrete" or "" for a floor. <see cref="Plaster"/>, <see cref="Paint"/> and
/// <see cref="Tile"/> are how many faces get that finish (walls 0-2, floors 0-1).
/// </summary>
public sealed record Element(string Id, ElementKind Kind, IReadOnlyList<PlanPoint> Points, bool Closed, double Height, double Thickness,
    string Core, int Plaster, int Paint, int Tile, int Doors = 0, int Windows = 0, int Wide = 0, int Tall = 0, double Tread = 0, double Riser = 0, int Steps = 0, double Base = 0);

/// <summary>The openings a wall gets with one choice.</summary>
public sealed record OpeningPreset(string Key, int Doors, int Windows, int Wide, int Tall);

/// <summary>The tile of the floors or of the walls: size in cm, how many come in a box, the box price and the extra bought for cuts.</summary>
public sealed record TileSpec(decimal Width, decimal Length, decimal PerBox, decimal BoxPrice, decimal Cuts)
{
    /// <summary>Whole tiles and whole boxes for an area in m²; zero while the size or the box is not set.</summary>
    public (decimal Tiles, decimal Boxes) For(decimal area)
    {
        if (area <= 0 || Width <= 0 || Length <= 0 || PerBox < 1) return (0, 0);
        decimal tiles = Math.Ceiling(Math.Round(area * (1 + Cuts / 100) / (Width * Length / 10_000), 4));
        return (tiles, Math.Ceiling(tiles / Math.Floor(PerBox)));
    }
}

public sealed record Project(string Id, string Name, IReadOnlyList<Element> Elements);

/// <summary>A material or a labor line of the estimate. <see cref="Unit"/> is "pcs", "bag", "m³", "L", "kg", "m", "sheet", "box" or "m²".</summary>
/// <param name="Tiles">For a box line: how many tiles are needed.</param>
public sealed record Need(string Item, string Unit, decimal Quantity, decimal Price, decimal Tiles = 0)
{
    public decimal Cost => Math.Round(Quantity * Price, 2, MidpointRounding.AwayFromZero);
}

public sealed record Estimate(
    decimal WallArea, decimal FloorArea, IReadOnlyList<Need> Materials, IReadOnlyList<Need> Labor)
{
    public decimal MaterialCost => Materials.Sum(n => n.Cost);
    public decimal LaborCost => Labor.Sum(n => n.Cost);
    public decimal Total => MaterialCost + LaborCost;
    public int Unpriced => Materials.Concat(Labor).Count(n => n.Price == 0);
}

/// <summary>The geometry and the quantities of a construction project. Pure.</summary>
public static class Construction
{
    public const double DoorWidth = 0.9, DoorHeight = 2.1, WindowWidth = 1.2, WindowHeight = 1.2;
    public const double WideWidth = 2.4, TallWidth = 1.5;   // a large window is as high as a standard one; a tall one as high as the wall

    public static readonly OpeningPreset[] Presets =
    [
        new("Plain", 0, 0, 0, 0), new("Door", 1, 0, 0, 0), new("Window", 0, 1, 0, 0), new("DoorWindow", 1, 1, 0, 0),
        new("Wide", 0, 0, 1, 0), new("Tall", 0, 0, 0, 1),
    ];

    public const int MaxElements = 300, MaxPoints = 100;
    public const double MaxCoordinate = 10_000, MaxHeight = 100, MaxThickness = 2;

    /// <summary>The works, in the order they are listed. A work's quantity is in m², except concrete, in m³.</summary>
    public static readonly string[] Works = ["brick", "chb", "drywall", "concrete", "plaster", "paint", "tile"];

    /// <summary>
    /// How much of each item one unit of a work takes: usual rules of thumb, which the price list lets the user correct.
    /// (brick 7×14×28 cm laid on its side; CHB 15×20×40 cm; drywall with a sheet 1.22×2.44 m on both sides; plaster 1.5 cm;
    /// two coats of paint and one of sealer.)
    /// </summary>
    public static readonly (string Work, string Item, decimal PerUnit)[] Recipes =
    [
        ("brick", "brick", 40m), ("brick", "cement", 0.25m), ("brick", "sand", 0.04m),
        ("chb", "chb", 12.5m), ("chb", "cement", 0.2m), ("chb", "sand", 0.02m),
        ("drywall", "sheet", 0.67m), ("drywall", "stud", 0.6m), ("drywall", "track", 0.25m), ("drywall", "screw", 30m), ("drywall", "compound", 0.8m),
        ("concrete", "cement", 7m), ("concrete", "sand", 0.55m), ("concrete", "gravel", 0.7m), ("concrete", "water", 200m),
        ("plaster", "cement", 0.12m), ("plaster", "sand", 0.018m),
        ("paint", "paint", 0.2m), ("paint", "sealer", 0.1m),
        ("tile", "adhesive", 0.22m), ("tile", "grout", 0.4m),
    ];

    public static readonly (string Item, string Unit)[] Items =
    [
        ("brick", "pcs"), ("chb", "pcs"), ("sheet", "sheet"), ("stud", "pcs"), ("track", "pcs"), ("screw", "pcs"), ("compound", "kg"),
        ("cement", "bag"), ("sand", "m³"), ("gravel", "m³"), ("water", "L"), ("paint", "L"), ("sealer", "L"),
        ("adhesive", "bag"), ("grout", "kg"),
    ];

    public static string UnitOf(string item) => Items.First(i => i.Item == item).Unit;

    public static string LaborUnit(string work) => work == "concrete" ? "m³" : "m²";

    public static double Distance(PlanPoint a, PlanPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    public static IEnumerable<(PlanPoint A, PlanPoint B)> Segments(Element e)
    {
        for (int i = 0; i + 1 < e.Points.Count; i++) yield return (e.Points[i], e.Points[i + 1]);
        if (e.Closed && e.Points.Count > 2) yield return (e.Points[^1], e.Points[0]);
    }

    public static double Length(Element e) => Segments(e).Sum(s => Distance(s.A, s.B));

    public static double Area(IReadOnlyList<PlanPoint> p)
        => Math.Abs(Enumerable.Range(0, p.Count).Sum(i => p[i].X * p[(i + 1) % p.Count].Z - p[(i + 1) % p.Count].X * p[i].Z)) / 2;

    /// <summary>A wall's one face without its doors and windows, or a floor's surface, in m².</summary>
    public static double NetArea(Element e)
    {
        if (e.Kind is ElementKind.Floor or ElementKind.Landing) return Area(e.Points);
        if (e.Kind == ElementKind.Stairs) return Stairs.Treads(e) + Stairs.Risers(e);
        double window = Math.Min(WindowHeight, e.Height);
        double openings = e.Doors * DoorWidth * Math.Min(DoorHeight, e.Height) + (e.Windows * WindowWidth + e.Wide * WideWidth) * window
            + e.Tall * TallWidth * e.Height;
        return Math.Max(0, Length(e) * e.Height - openings);
    }

    /// <summary>Whether two sides of the outline cross, which makes its area meaningless.</summary>
    public static bool Crosses(IReadOnlyList<PlanPoint> p)
    {
        static double Side(PlanPoint a, PlanPoint b, PlanPoint c) => (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
        for (int i = 0; i < p.Count; i++)
            for (int j = i + 2; j < p.Count; j++)
            {
                if (i == 0 && j == p.Count - 1) continue;   // neighbours
                PlanPoint a = p[i], b = p[(i + 1) % p.Count], c = p[j], d = p[(j + 1) % p.Count];
                if (Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0) return true;
            }
        return false;
    }

    /// <summary>The element made safe, or null when too little of it is left.</summary>
    public static Element? Sanitize(Element? e)
    {
        if (e?.Points == null || string.IsNullOrWhiteSpace(e.Id) || !Enum.IsDefined(e.Kind)) return null;
        var points = new List<PlanPoint>();
        foreach (var p in e.Points)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Z)) continue;
            var q = new PlanPoint(Math.Clamp(p.X, -MaxCoordinate, MaxCoordinate), Math.Clamp(p.Z, -MaxCoordinate, MaxCoordinate));
            if (points.Count == 0 || Distance(points[^1], q) > 1e-6) points.Add(q);
            if (points.Count >= MaxPoints) break;
        }
        bool floor = e.Kind is ElementKind.Floor or ElementKind.Landing, stairs = e.Kind == ElementKind.Stairs;
        if (points.Count < (floor ? 3 : 2)) return null;
        static double Safe(double v, double min, double max, double fallback) => double.IsFinite(v) && v > 0 ? Math.Clamp(v, min, max) : fallback;
        int faces = floor || stairs ? 1 : 2;
        string core = e.Core ?? "";
        bool known = floor || stairs ? core == "concrete" : core is "brick" or "chb" or "drywall";
        e = e with
        {
            Points = points,
            Closed = floor || (!stairs && e.Closed && points.Count >= 3),
            Height = Safe(e.Height, 0.01, MaxHeight, floor ? 0.1 : 2.4),
            Thickness = Safe(e.Thickness, stairs ? 0.3 : 0.01, stairs ? 5 : MaxThickness, stairs ? 1 : 0.15),
            Core = known ? core : "",
            Plaster = Math.Clamp(e.Plaster, 0, faces),
            Paint = Math.Clamp(e.Paint, 0, faces),
            Tile = Math.Clamp(e.Tile, 0, faces),
            Doors = floor || stairs ? 0 : Math.Clamp(e.Doors, 0, 100),
            Windows = floor || stairs ? 0 : Math.Clamp(e.Windows, 0, 100),
            Wide = floor || stairs ? 0 : Math.Clamp(e.Wide, 0, 100),
            Tall = floor || stairs ? 0 : Math.Clamp(e.Tall, 0, 100),
            Base = double.IsFinite(e.Base) ? Math.Clamp(e.Base, 0, MaxHeight) : 0,
        };
        if (!stairs) return e with { Tread = 0, Riser = 0, Steps = 0 };

        // a flight runs from its first point towards its second, exactly as long as its treads
        e = e with
        {
            Tread = Safe(e.Tread, 0.1, 1, 0.28),
            Riser = Safe(e.Riser, 0.05, 0.4, 0.18),
            Steps = Math.Clamp(e.Steps > 0 ? e.Steps : (int)Math.Ceiling(e.Height / Stairs.MaxRiser), 1, Stairs.MaxSteps),
        };
        PlanPoint from = points[0], towards = points[1];
        double length = Distance(from, towards), run = Stairs.Run(e);
        var to = new PlanPoint(from.X + (towards.X - from.X) / length * run, from.Z + (towards.Z - from.Z) / length * run);
        return e with { Points = [from, to], Height = e.Steps * e.Riser };
    }

    /// <summary>How much of each work the elements ask for (m², concrete in m³).</summary>
    public static Dictionary<string, decimal> WorkQuantities(IEnumerable<Element> elements)
    {
        var total = Works.ToDictionary(w => w, _ => 0m);
        foreach (var e in elements)
        {
            if (e.Kind == ElementKind.Stairs)
            {
                // tile goes on treads and risers; plaster and paint underneath
                if (e.Core == "concrete") total["concrete"] += (decimal)Stairs.Concrete(e);
                total["tile"] += (decimal)NetArea(e) * e.Tile;
                total["plaster"] += (decimal)Stairs.Under(e) * e.Plaster;
                total["paint"] += (decimal)Stairs.Under(e) * e.Paint;
                continue;
            }
            decimal area = (decimal)NetArea(e);
            if (e.Core.Length > 0) total[e.Core] += e.Core == "concrete" ? area * (decimal)e.Height : area;
            total["plaster"] += area * e.Plaster;
            total["paint"] += area * e.Paint;
            total["tile"] += area * e.Tile;
        }
        return total;
    }

    /// <summary>The user's tile for "floor" or "wall", or the usual one (60 × 60 by 4 on floors, 30 × 60 by 8 on walls, 10% for cuts).</summary>
    public static TileSpec TileOf(string where, Func<string, decimal?> setting)
    {
        bool floor = where == "floor";
        return new(setting($"tile:{where}:width") ?? (floor ? 60 : 30), setting($"tile:{where}:length") ?? 60,
            setting($"tile:{where}:box") ?? (floor ? 4 : 8), setting($"tile:{where}:price") ?? 0, setting($"tile:{where}:cuts") ?? 10);
    }

    /// <summary>
    /// The shopping list and the labor. Waste is added to materials (not to labor), and what is bought whole (pieces, bags, sheets) is rounded up
    /// once, after adding every work that uses it.
    /// </summary>
    /// <param name="setting">The user's value for a key ("price:cement", "labor:paint", "per:paint:sealer", "waste"), or null.</param>
    public static Estimate Estimate(IReadOnlyList<Element> elements, Func<string, decimal?> setting)
    {
        var work = WorkQuantities(elements);
        decimal waste = 1 + (setting("waste") ?? 5) / 100;
        var materials = new List<Need>();
        foreach (var (item, unit) in Items)
        {
            decimal amount = Recipes.Where(r => r.Item == item).Sum(r => work[r.Work] * (setting($"per:{r.Work}:{r.Item}") ?? r.PerUnit)) * waste;
            if (amount <= 0) continue;
            amount = unit is "pcs" or "bag" or "sheet" ? Math.Ceiling(Math.Round(amount, 4)) : Math.Round(amount, 2);
            materials.Add(new(item, unit, amount, setting($"price:{item}") ?? 0));
        }
        foreach (var (where, kind) in new[] { ("floor", ElementKind.Floor), ("wall", ElementKind.Wall) })
        {
            var tile = TileOf(where, setting);
            var (tiles, boxes) = tile.For(elements.Where(e => e.Kind == kind || (where == "floor" && e.Kind is ElementKind.Stairs or ElementKind.Landing)).Sum(e => (decimal)NetArea(e) * e.Tile));
            if (boxes > 0) materials.Add(new($"{where}tile", "box", boxes, tile.BoxPrice, tiles));
        }
        // doors and windows are bought whole, one price each, with no waste
        var walls = elements.Where(e => e.Kind == ElementKind.Wall).ToList();
        foreach (var (item, count) in new[] { ("door", walls.Sum(e => e.Doors)), ("window", walls.Sum(e => e.Windows)), ("windowwide", walls.Sum(e => e.Wide)), ("windowtall", walls.Sum(e => e.Tall)) })
            if (count > 0) materials.Add(new(item, "pcs", count, setting($"price:{item}") ?? 0));
        var labor = Works.Where(w => work[w] > 0).Select(w => new Need(w, LaborUnit(w), Math.Round(work[w], 2), setting($"labor:{w}") ?? 0)).ToList();
        return new(
            Math.Round((decimal)elements.Where(e => e.Kind == ElementKind.Wall).Sum(NetArea), 2),
            Math.Round((decimal)elements.Where(e => e.Kind == ElementKind.Floor).Sum(NetArea), 2),
            materials, labor);
    }
}
