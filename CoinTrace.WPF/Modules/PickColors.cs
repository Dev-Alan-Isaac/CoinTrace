namespace CoinTrace.WPF.Modules;

/// <summary>The colours of the categories and account types. Mid tones, so they read on the light and on the dark theme.</summary>
public static class PickColors
{
    public static readonly string[] All =
        ["#2563EB", "#EA580C", "#059669", "#CA8A04", "#DB2777", "#7C3AED", "#DC2626", "#0891B2", "#65A30D", "#A16207", "#4F46E5", "#64748B"];

    /// <summary>The colour chosen, or one worked out from <paramref name="seed"/> (the same every time) when none is.</summary>
    public static string Or(string? chosen, string seed)
        => All.Contains(chosen) ? chosen! : All[seed.ToUpperInvariant().Sum(c => c) % All.Length];
}
