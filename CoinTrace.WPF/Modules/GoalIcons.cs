namespace CoinTrace.WPF.Modules;

/// <summary>The icons a savings goal can have, each with its own colour (from <see cref="PickColors"/>).</summary>
public static class GoalIcons
{
    public const string Plain = "FlagOutline";

    public static readonly IReadOnlyList<(string Icon, string Color)> All =
    [
        (Plain, "#2563EB"), ("Beach", "#0891B2"), ("Airplane", "#4F46E5"), ("Motorbike", "#EA580C"), ("CarOutline", "#64748B"),
        ("Bicycle", "#65A30D"), ("Wrench", "#A16207"), ("DesktopClassic", "#7C3AED"), ("Laptop", "#7C3AED"), ("Cellphone", "#4F46E5"),
        ("Chip", "#059669"), ("Television", "#2563EB"), ("GamepadVariantOutline", "#DB2777"), ("CameraOutline", "#64748B"),
        ("Headphones", "#DB2777"), ("GuitarAcoustic", "#A16207"), ("HomeOutline", "#059669"), ("SofaOutline", "#CA8A04"),
        ("SchoolOutline", "#65A30D"), ("Ring", "#CA8A04"), ("BabyCarriage", "#DB2777"), ("PawOutline", "#EA580C"), ("Dumbbell", "#DC2626"),
        ("MedicalBag", "#DC2626"), ("GiftOutline", "#DB2777"), ("Umbrella", "#0891B2"), ("PiggyBankOutline", "#DB2777"),
    ];

    /// <summary>The icon and colour to show; an unknown or missing icon is the plain one.</summary>
    public static (string Icon, string Color) Of(string? icon)
        => All.FirstOrDefault(i => i.Icon == icon) is { Icon: not null } found ? found : All[0];
}
