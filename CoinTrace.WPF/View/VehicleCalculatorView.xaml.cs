using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>Trip cost, fuel mileage and cost of ownership, worked out as you type (<see cref="VehicleCost"/>). Nothing is stored.</summary>
public partial class VehicleCalculatorView : UserControl
{
    private bool _ready;

    public VehicleCalculatorView()
    {
        InitializeComponent();
        string symbol = Preferences.CurrencySymbol;
        foreach (var (label, key) in new[]
        {
            (LblDistance, "Distance"), (LblTripMileage, "Mileage"), (LblTripPrice, "Price"), (LblTolls, "Tolls"), (LblTripOther, "OtherCosts"),
            (LblPeople, "People"), (LblKm, "Km"), (LblLitres, "Litres"), (LblFuelPrice, "Price"), (LblKmMonth, "KmMonth"),
            (LblLoan, "LoanField"), (LblInsurance, "InsuranceField"), (LblTaxes, "TaxesField"), (LblMaintenance, "MaintenanceField"),
            (LblTyres, "TyresField"), (LblParking, "ParkingField"), (LblKmYear, "KmYear"), (LblOwnMileage, "Mileage"), (LblOwnPrice, "Price"),
            (LblValue, "Value"), (LblLaterValue, "LaterValue"), (LblYears, "Years"),
        })
            label.Text = Loc.F($"Str_Veh_{key}", symbol);
        TxtPeople.Text = "1";
        TxtYears.Text = "3";
        _ready = true;
        ApplyTab();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplyTab();
    }

    private void ApplyTab()
    {
        var (titleKey, icon, hintKey) = TabFuel.IsChecked == true ? ("Str_Veh_Fuel", PackIconKind.GasStationOutline, "Str_Veh_HintFuel")
            : TabOwnership.IsChecked == true ? ("Str_Veh_Ownership", PackIconKind.CarWrench, "Str_Veh_HintOwnership")
            : ("Str_Veh_Trip", PackIconKind.MapMarkerDistance, "Str_Veh_HintTrip");
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
        TxtHint.SetResourceReference(TextBlock.TextProperty, hintKey);
        TripPanel.Visibility = TabTrip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        FuelPanel.Visibility = TabFuel.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        OwnPanel.Visibility = TabOwnership.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Calculate();
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (_ready) Calculate();
    }

    private void Check_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) Calculate();
    }

    /// <summary>An empty field is 0; text that is not a number is -1, which gives no result.</summary>
    private static decimal Number(TextBox box)
        => box.Text.Trim().Length == 0 ? 0 : decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var v) ? v : -1;

    private static int Whole(TextBox box) => int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int v) ? v : 0;

    private static string Money(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);

    private static string Plain(decimal v) => v.ToString("#,0.##", CultureInfo.CurrentUICulture);

    private void Calculate()
    {
        Stats.Children.Clear();
        Breakdown.Children.Clear();
        if (TabFuel.IsChecked == true) ShowFuel();
        else if (TabOwnership.IsChecked == true) ShowOwnership();
        else ShowTrip();
        TxtEmpty.Visibility = Stats.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BreakdownCard.Visibility = Breakdown.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTrip()
    {
        var trip = VehicleCost.ForTrip(Number(TxtDistance), ChkRound.IsChecked == true, Number(TxtTripMileage), Number(TxtTripPrice),
            Number(TxtTolls), Number(TxtTripOther), Whole(TxtPeople));
        if (trip == null) return;
        Stat("Str_Veh_TripTotal", Money(trip.Total), "AccentColor");
        Stat("Str_Veh_PerPerson", Money(trip.PerPerson));
        Stat("Str_Veh_PerKm", Money(trip.PerKm));
        Stat("Str_Veh_DistanceTotal", Plain(trip.Distance) + " km");
        Stat("Str_Veh_LitresNeeded", Plain(trip.Litres) + " L");
        Stat("Str_Veh_FuelCost", Money(trip.Fuel), "StatusWarningFg");
        Share([("Str_Veh_FuelCost", trip.Fuel), ("Str_Veh_TollsName", trip.Tolls), ("Str_Veh_OtherName", trip.Other)], trip.Total);
    }

    private void ShowFuel()
    {
        var m = VehicleCost.ForFuel(Number(TxtKm), Number(TxtLitres), Number(TxtFuelPrice), Number(TxtKmMonth));
        if (m == null) return;
        Stat("Str_Veh_KmPerLitre", Plain(m.KmPerLitre) + " km/L", "AccentColor");
        Stat("Str_Veh_LitresPer100", Plain(m.LitresPer100) + " L");
        Stat("Str_Veh_FillCost", Money(m.Paid), "StatusWarningFg");
        Stat("Str_Veh_PerKm", Money(m.PerKm));
        if (m.PerMonth is { } month)
        {
            Stat("Str_Veh_FuelMonth", Money(month));
            Stat("Str_Veh_FuelYear", Money(month * 12));
        }
    }

    private void ShowOwnership()
    {
        var o = VehicleCost.ForOwnership(Number(TxtLoan), Number(TxtInsurance), Number(TxtTaxes), Number(TxtMaintenance), Number(TxtTyres),
            Number(TxtParking), Number(TxtKmYear), Number(TxtOwnMileage), Number(TxtOwnPrice), Number(TxtValue), Number(TxtLaterValue), Whole(TxtYears));
        if (o == null) return;
        Stat("Str_Veh_PerMonth", Money(o.PerMonth), "AccentColor");
        Stat("Str_Veh_PerYear", Money(o.PerYear), "StatusErrorFg");
        Stat("Str_Veh_PerKm", o.PerKm is { } km ? Money(km) : "—");
        Share(o.Costs.Select(c => (c.NameKey, c.PerYear)).ToList(), o.PerYear);
    }

    // ============================================================ pieces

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

    /// <summary>Each part of a total with its amount and a bar for its share.</summary>
    private void Share(IReadOnlyList<(string NameKey, decimal Amount)> parts, decimal total)
    {
        foreach (var (key, amount) in parts.Where(p => p.Amount > 0))
        {
            var right = new TextBlock { Text = $"{Money(amount)}  ·  {(amount * 100 / total).ToString("0", CultureInfo.CurrentUICulture)}%", FontWeight = FontWeights.SemiBold };
            right.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            var name = new TextBlock { Text = Loc.T(key) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            DockPanel.SetDock(right, Dock.Right);
            var line = new DockPanel();
            line.Children.Add(right);
            line.Children.Add(name);
            var bar = new ProgressBar { Value = (double)(amount * 100 / total), Margin = new Thickness(0, 5, 0, 0) };
            bar.SetResourceReference(StyleProperty, "MeterBarStyle");
            var row = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(line);
            row.Children.Add(bar);
            Breakdown.Children.Add(row);
        }
    }
}
