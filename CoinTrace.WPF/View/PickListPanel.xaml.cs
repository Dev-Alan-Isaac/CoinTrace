using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

public partial class PickListPanel : UserControl
{
    /// <summary>Which of the app's lists this panel manages, unless a store is given before it is shown: "Categories" or "AccountTypes".</summary>
    public string List { get; set; } = "Categories";

    public IPickList? Store { get; set; }

    private bool Types => List == "AccountTypes";

    private string? _editing;   // the id of the item being edited; null when adding

    public PickListPanel()
    {
        InitializeComponent();
        foreach (string color in PickColors.All)
            LstColors.Items.Add(new ListBoxItem { Tag = Brush(color), ToolTip = color });

        Loaded += (_, _) =>
        {
            Store ??= Types ? AccountTypeStore.Instance : CategoryStore.Instance;
            Header.SetResourceReference(ContentProperty, Types ? "Str_Settings_NavAccountTypes" : "Str_Settings_NavCategories");
            TxtIntro.SetResourceReference(TextBlock.TextProperty, Types ? "Str_Type_Intro" : "Str_Cat_Intro");
            LstIcons.Items.Clear();
            foreach (string icon in Store.IconChoices)
                LstIcons.Items.Add(new ListBoxItem { Tag = icon, ToolTip = icon, Content = new PackIcon { Kind = CategoryPicker.Kind(icon), Width = 19, Height = 19 } });
            Store.Changed += OnChanged;
            ThemeManager.LanguageChanged += OnChanged;
            StartAdding();
            Reload();
        };
        Unloaded += (_, _) =>
        {
            if (Store != null) Store.Changed -= OnChanged;
            ThemeManager.LanguageChanged -= OnChanged;
        };
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => { StartAdding(); Reload(); });

    private void StartAdding() => Edit(null);

    private void Edit(PickItem? item)
    {
        _editing = item?.Id;
        TxtFormTitle.Text = item == null ? Loc.T(Types ? "Str_Type_New" : "Str_Cat_New") : Loc.F("Str_Cat_Editing", item.Name);
        BtnSave.Content = Loc.T(item == null ? "Str_Cat_Add" : "Str_Common_Save");
        BtnCancel.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        TxtName.Text = item?.Name ?? "";
        LstIcons.SelectedIndex = Math.Max(0, Store!.IconChoices.ToList().IndexOf(item?.Icon ?? ""));
        LstColors.SelectedIndex = Math.Max(0, Array.IndexOf(PickColors.All, item?.Color));
        TxtError.Visibility = Visibility.Collapsed;
    }

    private static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    private void Reload()
    {
        Rows.Children.Clear();
        foreach (var category in Store!.Items())
        {
            int uses = Store.UseCount(category.Id);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            var delete = new Button { Content = Loc.T("Str_Cat_Delete"), Height = 28, Padding = new Thickness(10, 0, 10, 0), IsEnabled = uses == 0, ToolTip = uses > 0 ? Loc.T(Store.InUseKey) : null };
            delete.SetResourceReference(StyleProperty, "DangerButtonStyle");
            ToolTipService.SetShowOnDisabled(delete, true);
            delete.Click += (_, _) => Show(Store.Delete(category.Id));
            var edit = new Button { Content = Loc.T("Str_Cat_Edit"), Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 6, 0) };
            edit.Click += (_, _) => { Edit(category); TxtName.Focus(); TxtName.SelectAll(); BringIntoView(); };
            DockPanel.SetDock(delete, Dock.Right);
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(delete);
            row.Children.Add(edit);

            var tint = Brush(category.Color).Clone();
            tint.Opacity = 0.18;
            var badge = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = tint, Margin = new Thickness(0, 0, 10, 0),
                Child = new PackIcon
                {
                    Kind = CategoryPicker.Kind(category.Icon), Width = 19, Height = 19, Foreground = Brush(category.Color),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var name = new TextBlock { Text = category.Name, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var count = new TextBlock { Text = uses > 0 ? Loc.F("Str_Cat_Used", uses) : Loc.T("Str_Cat_Unused"), FontSize = 11 };
            count.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(name);
            lines.Children.Add(count);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(badge);
            left.Children.Add(lines);
            row.Children.Add(left);
            Rows.Children.Add(row);
        }
    }

    private void Show(string? problem)
    {
        TxtError.Text = problem == null ? "" : Loc.T(problem);
        TxtError.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
        => Show(Store!.Save(_editing, TxtName.Text, (LstIcons.SelectedItem as ListBoxItem)?.Tag as string ?? "",
            PickColors.All[Math.Max(0, LstColors.SelectedIndex)]));

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => StartAdding();
}
