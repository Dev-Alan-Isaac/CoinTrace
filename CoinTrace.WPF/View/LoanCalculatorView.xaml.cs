using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

public partial class LoanCalculatorView : UserControl
{
    public LoanCalculatorView() => InitializeComponent();

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (TypeHeader == null) return;   // fires while the page is being built
        var (titleKey, icon) = sender == TabVehicle ? ("Str_Loan_Vehicle", PackIconKind.CarOutline)
            : sender == TabHome ? ("Str_Loan_Home", PackIconKind.HomeOutline)
            : sender == TabOther ? ("Str_Loan_Other", PackIconKind.DotsHorizontalCircleOutline)
            : ("Str_Loan_Personal", PackIconKind.AccountOutline);
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
    }

    /// <summary>Opens the "Save in" menu under its button.</summary>
    private void BtnSaveIn_Click(object sender, RoutedEventArgs e)
    {
        SaveInMenu.PlacementTarget = BtnSaveIn;
        SaveInMenu.IsOpen = true;
    }

    // Like "Lend this", nothing is passed on until the layout is decided: each choice only opens that page.
    private static void Open(string titleKey) => ((MainWindow)Application.Current.MainWindow).OpenPage(titleKey);

    private void SaveInGoals_Click(object sender, RoutedEventArgs e) => Open("Str_Nav_Goals");

    private void SaveInExpenses_Click(object sender, RoutedEventArgs e) => Open("Str_Nav_Expenses");

    private void SaveInDebts_Click(object sender, RoutedEventArgs e) => Open("Str_Nav_Debts");

    /// <summary>For now it only opens the Debts page; nothing is passed on until the layout is decided.</summary>
    private void BtnLendThis_Click(object sender, RoutedEventArgs e) => ((MainWindow)Application.Current.MainWindow).OpenPage("Str_Nav_Debts");
}
