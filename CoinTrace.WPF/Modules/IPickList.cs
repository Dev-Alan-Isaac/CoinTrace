namespace CoinTrace.WPF.Modules;

/// <summary>One item of a drop-down with icons. <see cref="Id"/> is what the records keep.</summary>
public sealed record PickItem(string Id, string Name, string Icon, string Color);

/// <summary>A list of drop-down items managed in Settings (categories, account types).</summary>
public interface IPickList
{
    /// <summary>The icons that can be picked (names of MaterialDesign's PackIconKind); the first is the plain one.</summary>
    IReadOnlyList<string> IconChoices { get; }

    /// <summary>The key of the text that says why an item in use cannot be deleted.</summary>
    string InUseKey { get; }

    event EventHandler? Changed;

    List<PickItem> Items();

    int UseCount(string id);

    /// <summary>Adds an item (<paramref name="id"/> null) or changes one. Null when it worked, else the key of the text that says why not.</summary>
    /// <remarks><paramref name="color"/> null keeps the one it has.</remarks>
    string? Save(string? id, string name, string icon, string? color = null);

    string? Delete(string id);
}
