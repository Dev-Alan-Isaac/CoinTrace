using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

public partial class HouseholdCalculatorView : UserControl
{
    public HouseholdCalculatorView()
    {
        InitializeComponent();
        Show("Str_Home_Electricity", PackIconKind.LightningBoltOutline);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (TypeHeader == null) return;   // fires while the page is being built
        if (sender == TabElectricity) Show("Str_Home_Electricity", PackIconKind.LightningBoltOutline);
        if (sender == TabWater) Show("Str_Home_Water", PackIconKind.WaterOutline);
        if (sender == TabOther) Show("Str_Home_Other", PackIconKind.DotsHorizontalCircleOutline);
    }

    private void Show(string titleKey, PackIconKind icon)
    {
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
    }
}
