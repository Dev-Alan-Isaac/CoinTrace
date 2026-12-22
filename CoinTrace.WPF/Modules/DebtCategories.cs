namespace CoinTrace.WPF.Modules;

/// <summary>What kind of debt it is. A fixed list; a debt keeps the key.</summary>
public static class DebtCategories
{
    public const string Plain = "Other";

    public static readonly IReadOnlyList<(string Key, string Icon, string Color)> All =
    [
        ("CreditCard", "CreditCardOutline", "#7C3AED"), ("Family", "AccountGroupOutline", "#DB2777"), ("Friend", "AccountHeartOutline", "#EA580C"),
        ("Bank", "BankOutline", "#2563EB"), ("Car", "CarOutline", "#0891B2"), ("Home", "HomeOutline", "#059669"),
        ("School", "SchoolOutline", "#65A30D"), ("Medical", "MedicalBag", "#DC2626"), ("Store", "StoreOutline", "#CA8A04"),
        ("Work", "BriefcaseOutline", "#A16207"), (Plain, "DotsHorizontal", "#64748B"),
    ];

    /// <summary>An unknown or missing category is "Other".</summary>
    public static (string Key, string Icon, string Color) Of(string? key)
        => All.FirstOrDefault(c => c.Key == key) is { Key: not null } found ? found : All[^1];

    public static string NameOf(string? key) => Loc.T($"Str_Debt_Cat_{Of(key).Key}");

    public static List<PickItem> Items() => All.Select(c => new PickItem(c.Key, NameOf(c.Key), c.Icon, c.Color)).ToList();
}
