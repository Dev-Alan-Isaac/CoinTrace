namespace CoinTrace.WPF.Modules;

/// <summary>
/// Metric and imperial (US) measures. Everything is kept and worked out in metric; only what is shown and typed is converted, so changing the
/// setting never changes a saved drawing or a total.
/// </summary>
public static class Units
{
    public const decimal FeetPerMetre = 3.280839895m, InchesPerMetre = 39.37007874m, MilesPerKm = 0.6213711922m;
    public const decimal LitresPerGallon = 3.785411784m, KmPerMile = 1.609344m;

    public static bool IsImperial => Preferences.Units == Preferences.Imperial;

    /// <summary>The unit to show for a metric one, and how many of it one metric unit makes. Pieces, bags and sheets stay as they are.</summary>
    public static (string Unit, decimal Factor) Show(string metric, bool imperial) => !imperial ? (metric, 1m) : metric switch
    {
        "m" => ("ft", FeetPerMetre),
        "m²" => ("ft²", 10.76391042m),
        "m³" => ("yd³", 1.307950619m),
        "L" => ("gal", 0.2641720524m),
        "kg" => ("lb", 2.204622622m),
        "km" => ("mi", MilesPerKm),
        _ => (metric, 1m),
    };
}
