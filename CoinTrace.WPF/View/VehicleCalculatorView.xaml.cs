using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

public partial class VehicleCalculatorView : UserControl
{
    public VehicleCalculatorView()
    {
        InitializeComponent();
        Show("Str_Veh_Trip", PackIconKind.MapMarkerDistance);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (TypeHeader == null) return;   // fires while the page is being built
        if (sender == TabTrip) Show("Str_Veh_Trip", PackIconKind.MapMarkerDistance);
        if (sender == TabFuel) Show("Str_Veh_Fuel", PackIconKind.GasStationOutline);
        if (sender == TabOwnership) Show("Str_Veh_Ownership", PackIconKind.CarWrench);
    }

    private void Show(string titleKey, PackIconKind icon)
    {
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
    }
}
