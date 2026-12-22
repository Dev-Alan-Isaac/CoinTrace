using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>A drop-down whose items are an icon and a name (categories, account types).</summary>
internal static class CategoryPicker
{
    public static PackIconKind Kind(string icon) => Enum.TryParse(icon, out PackIconKind kind) ? kind : PackIconKind.TagOutline;

    private sealed record Item(string Id, string Name, PackIconKind Kind, string Color)
    {
        public override string ToString() => Name;   // what typing in the closed drop-down searches
    }

    public static void Fill(ComboBox combo, IEnumerable<PickItem> list, string? current)
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var icon = new FrameworkElementFactory(typeof(PackIcon));
        icon.SetBinding(PackIcon.KindProperty, new Binding(nameof(Item.Kind)));
        icon.SetBinding(Control.ForegroundProperty, new Binding(nameof(Item.Color)));
        icon.SetValue(FrameworkElement.WidthProperty, 17.0);
        icon.SetValue(FrameworkElement.HeightProperty, 17.0);
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(icon);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(Item.Name)));
        name.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(name);
        combo.ItemTemplate = new DataTemplate { VisualTree = row };

        var items = list.Select(c => new Item(c.Id, c.Name, Kind(c.Icon), c.Color)).ToList();
        combo.ItemsSource = items;
        combo.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Id, current, StringComparison.CurrentCultureIgnoreCase));
    }

    public static string Selected(ComboBox combo) => (combo.SelectedItem as Item)?.Id ?? "";
}
