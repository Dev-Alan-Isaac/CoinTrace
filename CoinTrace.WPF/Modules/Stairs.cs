namespace CoinTrace.WPF.Modules;

/// <summary>
/// Stairs are flights of equal steps and, between them, breaks (landings) of any shape. A flight keeps its step (tread = huella, riser =
/// contrahuella, and <see cref="Element.Thickness"/> = width) and how many; it runs from its first point towards its second and is as long as
/// its treads add up to. <see cref="Element.Base"/> is the height at the foot of a flight, or of the surface of a break.
/// </summary>
public static class Stairs
{
    public const double Slab = 0.12, MaxRiser = 0.18, MinTread = 0.25;
    public const int MaxSteps = 100;

    public static double Run(Element e) => e.Steps * e.Tread;

    /// <summary>The height a flight arrives at, or a break sits at.</summary>
    public static double Top(Element e) => e.Kind == ElementKind.Stairs ? e.Base + e.Steps * e.Riser : e.Base;

    private static double Slope(Element e) => Math.Sqrt(Run(e) * Run(e) + e.Steps * e.Riser * e.Steps * e.Riser);

    public static double Treads(Element e) => Run(e) * e.Thickness;

    public static double Risers(Element e) => e.Steps * e.Riser * e.Thickness;

    /// <summary>The sloped slab and the steps on it, in m³.</summary>
    public static double Concrete(Element e) => e.Thickness * (Slope(e) * Slab + e.Steps * e.Tread * e.Riser / 2);

    /// <summary>What is seen from below a flight, in m².</summary>
    public static double Under(Element e) => e.Thickness * Slope(e);
}
