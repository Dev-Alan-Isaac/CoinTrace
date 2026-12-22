using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>
/// Electricity, water and other bills charged by blocks (<see cref="UtilityBill"/>), worked out as you type. Each tab keeps its own rates
/// (<see cref="HouseholdRates"/>). The prefilled Mexican values are only a starting point: the bill itself has the current ones.
/// </summary>
public partial class HouseholdCalculatorView : UserControl
{
    private string _tab = "Electricity";
    private bool _ready;

    /// <summary>CFE residential tariffs: the average monthly kWh of the last 12 months above which the DAC tariff applies.</summary>
    private static readonly (string Name, decimal Limit)[] Mexico =
        [("1", 250), ("1A", 300), ("1B", 400), ("1C", 850), ("1D", 1000), ("1E", 2000), ("1F", 2500)];

    public HouseholdCalculatorView()
    {
        InitializeComponent();
        CmbPreset.Items.Add(new ComboBoxItem { Tag = "", Content = Loc.T("Str_Home_MyOwn") });
        foreach (var (name, limit) in Mexico) CmbPreset.Items.Add(new ComboBoxItem { Tag = name, Content = Loc.F("Str_Home_CfeTariff", name) });
        foreach (var (code, symbol) in Preferences.Currencies)
        {
            CmbCurrency.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });
            CmbSecond.Items.Add(new ComboBoxItem { Tag = code, Content = $"{code}  ({symbol})" });
        }
        CmbSecond.Items.Insert(0, new ComboBoxItem { Tag = "", Content = "—" });
        foreach (int months in new[] { 1, 2 }) CmbPeriod.Items.Add(new ComboBoxItem { Tag = months, Content = Loc.T(months == 1 ? "Str_Home_Monthly" : "Str_Home_TwoMonths") });
        Load();
    }

    private IEnumerable<TextBox> Boxes => [TxtUnits, TxtAverage, TxtSize1, TxtPrice1, TxtSize2, TxtPrice2, TxtSize3, TxtPrice3, TxtSize4, TxtPrice4,
        TxtLimitField, TxtHighPrice, TxtHighFixed, TxtFixed, TxtMinimum, TxtSurcharge, TxtTax, TxtOtherFees, TxtExchange];

    private IEnumerable<ComboBox> Combos => [CmbPreset, CmbCurrency, CmbPeriod, CmbSecond];

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _tab = sender == TabWater ? "Water" : sender == TabOther ? "Other" : "Electricity";
        Load();
    }

    /// <summary>Puts the tab's saved values back, or its starting ones.</summary>
    private void Load()
    {
        _ready = false;
        var (titleKey, icon, unit) = _tab switch
        {
            "Water" => ("Str_Home_Water", PackIconKind.WaterOutline, "m³"),
            "Other" => ("Str_Home_Other", PackIconKind.DotsHorizontalCircleOutline, Loc.T("Str_Home_Unit")),
            _ => ("Str_Home_Electricity", PackIconKind.LightningBoltOutline, "kWh"),
        };
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
        TxtHint.Text = Loc.T(_tab == "Electricity" ? "Str_Home_HintElectricity" : "Str_Home_HintOther");
        PresetPanel.Visibility = _tab == "Electricity" ? Visibility.Visible : Visibility.Collapsed;

        LblUnits.Text = Loc.F("Str_Home_Used", unit);
        LblAverage.Text = Loc.F("Str_Home_Average", unit);
        foreach (var label in new[] { LblSize1, LblSize2, LblSize3, LblSize4 }) label.Text = Loc.F("Str_Home_Size", unit);
        foreach (var label in new[] { LblPrice1, LblPrice2, LblPrice3, LblPrice4 }) label.Text = Loc.F("Str_Home_Price", unit);
        LblLimit.Text = Loc.F("Str_Home_Limit", unit);
        LblHighPrice.Text = Loc.F("Str_Home_HighPrice", unit);
        LblHighFixed.Text = Loc.T("Str_Home_HighFixed");
        LblFixed.Text = Loc.T("Str_Home_Fixed");
        LblMinimum.Text = Loc.F("Str_Home_Minimum", unit);
        LblSurcharge.Text = Loc.T(_tab == "Water" ? "Str_Home_Sewer" : "Str_Home_Surcharge");
        LblTax.Text = Loc.T("Str_Home_Tax");
        LblOtherFees.Text = Loc.T("Str_Home_OtherFees");
        LblExchange.Text = Loc.T("Str_Home_Exchange");

        foreach (var box in Boxes) box.Text = "";
        CmbPreset.SelectedIndex = 0;
        Select(CmbCurrency, Preferences.Currency);
        CmbSecond.SelectedIndex = 0;
        CmbPeriod.SelectedIndex = _tab == "Electricity" ? 1 : 0;   // electricity is often billed every two months

        if (HouseholdRates.Instance.Of(_tab) is { } saved)
        {
            foreach (var box in Boxes) box.Text = saved.GetValueOrDefault(box.Name, "");
            foreach (var combo in Combos)
                if (saved.TryGetValue(combo.Name, out var value)) Select(combo, value);
        }
        _ready = true;
        Calculate();
    }

    private static void Select(ComboBox combo, string tag)
    {
        var item = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Convert.ToString(i.Tag, CultureInfo.InvariantCulture) == tag);
        if (item != null) combo.SelectedItem = item;
    }

    private static string Tag(ComboBox combo) => Convert.ToString((combo.SelectedItem as ComboBoxItem)?.Tag, CultureInfo.InvariantCulture) ?? "";

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (_ready) Changed();
    }

    private void Choice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (sender == CmbPreset) ApplyPreset();
        Changed();
    }

    private void Changed()
    {
        var values = Boxes.ToDictionary(b => b.Name, b => b.Text);
        foreach (var combo in Combos) values[combo.Name] = Tag(combo);
        HouseholdRates.Instance.Save(_tab, values);
        Calculate();
    }

    /// <summary>A CFE tariff sets the DAC limit; tariff 1 also its blocks and prices (the summer ones differ by season: copy them from the bill).</summary>
    private void ApplyPreset()
    {
        string name = Tag(CmbPreset);
        if (name.Length == 0) return;
        static string N(decimal v) => v == 0 ? "" : v.ToString("0.###", CultureInfo.CurrentCulture);
        _ready = false;
        Select(CmbCurrency, "MXN");
        CmbPeriod.SelectedIndex = 1;
        bool one = name == "1";
        (TextBox Box, decimal Value)[] values =
        [
            (TxtSize1, one ? 75 : 0), (TxtPrice1, one ? 1.125m : 0), (TxtSize2, one ? 65 : 0), (TxtPrice2, one ? 1.369m : 0),
            (TxtSize3, 0), (TxtPrice3, one ? 4.004m : 0), (TxtSize4, 0), (TxtPrice4, 0),
            (TxtLimitField, Mexico.First(m => m.Name == name).Limit), (TxtHighPrice, 6.5m), (TxtHighFixed, 142.41m), (TxtFixed, 0), (TxtMinimum, 25), (TxtSurcharge, 0), (TxtTax, 16),
        ];
        foreach (var (box, value) in values) box.Text = N(value);
        _ready = true;
    }

    /// <summary>An empty field is 0; text that is not a number is -1, which gives no result.</summary>
    private static decimal Number(TextBox box)
        => box.Text.Trim().Length == 0 ? 0 : decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var v) ? v : -1;

    private void Calculate()
    {
        Stats.Children.Clear();
        Detail.Children.Clear();
        TxtLimit.Text = "";
        var bill = UtilityBill.Of(new BillInput(
            Number(TxtUnits), CmbPeriod.SelectedIndex + 1, Number(TxtAverage),
            [new(Number(TxtSize1), Number(TxtPrice1)), new(Number(TxtSize2), Number(TxtPrice2)), new(Number(TxtSize3), Number(TxtPrice3)), new(Number(TxtSize4), Number(TxtPrice4))],
            Number(TxtLimitField), Number(TxtHighPrice), Number(TxtFixed), Number(TxtHighFixed), Number(TxtMinimum), Number(TxtSurcharge), Number(TxtTax), Number(TxtOtherFees)));
        TxtEmpty.Visibility = bill == null ? Visibility.Visible : Visibility.Collapsed;
        TxtLimit.Visibility = bill?.LeftBeforeLimit == null ? Visibility.Collapsed : Visibility.Visible;
        DetailCard.Visibility = bill == null ? Visibility.Collapsed : Visibility.Visible;
        if (bill == null) return;

        string symbol = Preferences.SymbolOf(Tag(CmbCurrency));
        string Money(decimal v) => symbol + v.ToString("N2", CultureInfo.CurrentUICulture);
        string Plain(decimal v) => v.ToString("#,0.##", CultureInfo.CurrentUICulture);
        string unit = _tab == "Water" ? "m³" : _tab == "Electricity" ? "kWh" : Loc.T("Str_Home_Unit");
        int months = CmbPeriod.SelectedIndex + 1;
        var paid = bill.Paid;

        if (bill.LeftBeforeLimit is { } room)
        {
            TxtLimit.Text = bill.OverLimit ? Loc.F("Str_Home_Over", Plain(bill.Average), Plain(-room), unit) : Loc.F("Str_Home_Under", Plain(bill.Average), Plain(room), unit);
            TxtLimit.SetResourceReference(TextBlock.ForegroundProperty, bill.OverLimit ? "StatusErrorFg" : "StatusSuccessFg");
        }
        Stat("Str_Home_Total", Money(paid.Total), "AccentColor");
        Stat("Str_Home_PerMonth", Money(paid.Total / months));
        Stat("Str_Home_PerUnit", Money(paid.Total / Math.Max(1, paid.Lines.Sum(l => l.Units))));
        if (bill.Other is { } other)
            Stat(bill.OverLimit ? "Str_Home_Lost" : "Str_Home_Saved", Money(Math.Abs(other.Total - paid.Total)), bill.OverLimit ? "StatusErrorFg" : "StatusSuccessFg");

        string second = Tag(CmbSecond);
        decimal exchange = Number(TxtExchange);
        if (second.Length > 0 && exchange > 0)
            Stat("Str_Home_InSecond", Preferences.SymbolOf(second) + (paid.Total * exchange).ToString("N2", CultureInfo.CurrentUICulture) + " " + second);

        foreach (var line in paid.Lines) Line($"{Plain(line.Units)} {unit}  ×  {symbol}{line.Price.ToString("#,0.####", CultureInfo.CurrentUICulture)}", Money(line.Amount));
        if (paid.Fixed > 0) Line(Loc.T("Str_Home_Fixed"), Money(paid.Fixed));
        if (paid.Surcharge > 0) Line(Loc.T(_tab == "Water" ? "Str_Home_Sewer" : "Str_Home_Surcharge"), Money(paid.Surcharge));
        if (paid.Tax > 0) Line(Loc.T("Str_Home_Tax"), Money(paid.Tax));
        if (Number(TxtOtherFees) > 0) Line(Loc.T("Str_Home_OtherFees"), Money(Number(TxtOtherFees)));
        Line(Loc.T("Str_Home_Total"), Money(paid.Total), strong: true);
    }

    private void Stat(string labelKey, string value, string brush = "TextPrimary")
    {
        var label = new TextBlock { Text = Loc.T(labelKey), FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        var number = new TextBlock { Text = value, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        number.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var panel = new StackPanel { Margin = new Thickness(0, 4, 14, 10) };
        panel.Children.Add(label);
        panel.Children.Add(number);
        Stats.Children.Add(panel);
    }

    private void Line(string name, string value, bool strong = false)
    {
        var right = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, FontSize = strong ? 16 : 13 };
        var left = new TextBlock { Text = name, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, FontSize = strong ? 16 : 13 };
        right.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        left.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        DockPanel.SetDock(right, Dock.Right);
        var line = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        line.Children.Add(right);
        line.Children.Add(left);
        Detail.Children.Add(line);
    }
}
