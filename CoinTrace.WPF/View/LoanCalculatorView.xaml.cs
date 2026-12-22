using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View;

/// <summary>
/// The loan calculator: what a personal loan, a vehicle, a house (mortgage) or another loan costs, payment by payment (<see cref="LoanQuote"/>).
/// "Lend this" opens a new loan on Lent with it filled in; "Save in > Debts" does the same with a new debt. Nothing is stored until that card is saved.
/// </summary>
public partial class LoanCalculatorView : UserControl
{
    private enum Kind { Personal, Vehicle, Home, Other }

    private sealed record Row(string Number, string Due, string Payment, string Principal, string Interest, string Insurance, string Balance);

    private Quote? _quote;
    private bool _ready;

    public LoanCalculatorView()
    {
        InitializeComponent();
        foreach (string key in new[] { "Str_Quote_WholeLoan", "Str_Quote_PerYear" }) CmbRate.Items.Add(Option(key));
        foreach (string key in new[] { "Str_Quote_Monthly", "Str_Quote_Single" }) CmbPlan.Items.Add(Option(key));
        CmbPlan.SelectedIndex = 0;
        DpStart.SelectedDate = DateTime.Today;
        _ready = true;
        ApplyKind();
    }

    private static ComboBoxItem Option(string key)
    {
        var item = new ComboBoxItem();
        item.SetResourceReference(ContentControl.ContentProperty, key);
        return item;
    }

    private Kind Chosen => TabVehicle.IsChecked == true ? Kind.Vehicle : TabHome.IsChecked == true ? Kind.Home : TabOther.IsChecked == true ? Kind.Other : Kind.Personal;

    private bool HasAsset => Chosen is Kind.Vehicle or Kind.Home;

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplyKind();
    }

    /// <summary>Shows the fields the chosen kind of loan has, with its usual kind of rate.</summary>
    private void ApplyKind()
    {
        var kind = Chosen;
        var (titleKey, icon, hintKey) = kind switch
        {
            Kind.Vehicle => ("Str_Loan_Vehicle", PackIconKind.CarOutline, "Str_Quote_HintVehicle"),
            Kind.Home => ("Str_Loan_Home", PackIconKind.HomeOutline, "Str_Quote_HintHome"),
            Kind.Other => ("Str_Loan_Other", PackIconKind.DotsHorizontalCircleOutline, "Str_Quote_HintPersonal"),
            _ => ("Str_Loan_Personal", PackIconKind.AccountOutline, "Str_Quote_HintPersonal"),
        };
        TypeHeader.SetResourceReference(ContentControl.ContentProperty, titleKey);
        TypeHeader.Tag = icon;
        TxtHint.SetResourceReference(TextBlock.TextProperty, hintKey);

        string symbol = Preferences.CurrencySymbol;
        LblPrice.Text = Loc.F(kind == Kind.Vehicle ? "Str_Quote_VehiclePrice" : kind == Kind.Home ? "Str_Quote_HomePrice" : "Str_Quote_Amount", symbol);
        LblDown.Text = Loc.F("Str_Quote_Down", symbol);
        LblTerm.Text = Loc.T(kind == Kind.Home ? "Str_Quote_Years" : "Str_Quote_Months");
        LblLife.Text = Loc.F("Str_Quote_Life", symbol);
        LblInsurance.Text = Loc.F(kind == Kind.Home ? "Str_Quote_HomeInsurance" : "Str_Quote_VehicleInsurance", symbol);
        LblFees.Text = Loc.F("Str_Quote_Fees", symbol);

        DownPanel.Visibility = ExtrasPanel.Visibility = HasAsset ? Visibility.Visible : Visibility.Collapsed;
        FeesPanel.Visibility = kind == Kind.Home ? Visibility.Visible : Visibility.Collapsed;
        PlanPanel.Visibility = HasAsset ? Visibility.Collapsed : Visibility.Visible;   // vehicles and houses are paid monthly

        _ready = false;
        CmbRate.SelectedIndex = HasAsset ? 1 : 0;
        TxtTerm.Text = kind == Kind.Home ? "20" : kind == Kind.Vehicle ? "48" : "6";
        _ready = true;
        Calculate();
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (_ready) Calculate();
    }

    private void Choice_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_ready) Calculate();
    }

    /// <summary>An empty field is 0; text that is not a number is -1, which the quote refuses.</summary>
    private static decimal Number(TextBox box)
        => box.Text.Trim().Length == 0 ? 0 : decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var v) ? v : -1;

    private static string Money(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);

    private void Calculate()
    {
        var kind = Chosen;
        bool single = !HasAsset && CmbPlan.SelectedIndex == 1;
        int term = int.TryParse(TxtTerm.Text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int t) && t <= 1000 ? t : 0;
        var input = new QuoteInput(
            Number(TxtPrice), HasAsset ? Number(TxtDown) : 0, Number(TxtRate), CmbRate.SelectedIndex == 1,
            kind == Kind.Home ? term * 12 : term, single, DateOnly.FromDateTime(DpStart.SelectedDate ?? DateTime.Today),
            HasAsset ? Number(TxtLife) : 0, HasAsset ? Number(TxtInsurance) : 0, kind == Kind.Home ? Number(TxtFees) : 0);
        _quote = LoanQuote.Of(input, out string? problem);
        // nothing typed yet is not an error
        TxtProblem.Text = problem == null || TxtPrice.Text.Trim().Length == 0 ? "" : Loc.T(problem);
        BtnLend.IsEnabled = BtnSaveIn.IsEnabled = _quote != null;

        bool insured = _quote is { Insurance: > 0 };
        ColInsurance.Visibility = insured ? Visibility.Visible : Visibility.Collapsed;
        if (_quote is not { } q)
        {
            foreach (var text in new[] { SumPayment, SumBorrowed, SumInterest, SumInsurance, SumTotal, SumTime }) text.Text = "—";
            foreach (var text in new[] { NotePayment, NoteBorrowed, NoteInterest, NoteInsurance, NoteTotal, NoteTime }) text.Text = "";
            GridRows.ItemsSource = null;
            return;
        }

        var first = q.Rows[0];
        SumPayment.Text = Money(first.Payment);
        NotePayment.Text = q.Input.Single ? Loc.T("Str_Quote_Single") : Loc.F("Str_Quote_Payments", q.Rows.Count);
        SumBorrowed.Text = Money(q.Borrowed);
        NoteBorrowed.Text = q.Input.Down > 0 ? Loc.F("Str_Quote_DownNote", Money(q.Input.Down)) : "";
        SumInterest.Text = Money(q.Interest);
        NoteInterest.Text = Loc.F("Str_Quote_OfBorrowed", q.WholeLoanPercent.ToString("0.##", CultureInfo.CurrentUICulture));
        SumInsurance.Text = Money(q.Insurance);
        NoteInsurance.Text = insured ? Loc.F("Str_Quote_EachPayment", Money(first.Insurance)) : Loc.T("Str_Quote_NoInsurance");
        SumTotal.Text = Money(q.Total);
        NoteTotal.Text = Loc.T(q.Input.Fees > 0 || q.Input.Down > 0 || insured ? "Str_Quote_TotalAll" : "Str_Quote_TotalLoan");
        int months = q.Input.Months;
        SumTime.Text = months % 12 == 0 ? Loc.F("Str_Quote_YearsValue", months / 12) : months > 12 ? Loc.F("Str_Quote_YearsMonths", months / 12, months % 12) : Loc.F("Str_Quote_MonthsValue", months);
        NoteTime.Text = Loc.F("Str_Quote_Last", q.LastDue.ToString("d", CultureInfo.CurrentUICulture));

        GridRows.ItemsSource = q.Rows.Select(r => new Row(r.Number.ToString(CultureInfo.CurrentUICulture), r.Due.ToString("d", CultureInfo.CurrentUICulture),
            Money(r.Payment), Money(r.Principal), Money(r.Interest), Money(r.Insurance), Money(r.Balance))).ToList();
    }

    // =================================================================
    //  Passing it on
    // =================================================================

    private static MainWindow Window => (MainWindow)Application.Current.MainWindow;

    private string LoanName => TxtName.Text.Trim().Length > 0 ? TxtName.Text.Trim() : Loc.T(Chosen switch
    {
        Kind.Vehicle => "Str_Loan_Vehicle",
        Kind.Home => "Str_Loan_Home",
        Kind.Other => "Str_Loan_Other",
        _ => "Str_Loan_Personal",
    });

    /// <summary>Opens the "Save in" menu under its button.</summary>
    private void BtnSaveIn_Click(object sender, RoutedEventArgs e)
    {
        SaveInMenu.PlacementTarget = BtnSaveIn;
        SaveInMenu.IsOpen = true;
    }

    // Goals and expenses only open their page: only Lent and Debts take the figures.
    private void SaveInGoals_Click(object sender, RoutedEventArgs e) => Window.OpenPage("Str_Nav_Goals");

    private void SaveInExpenses_Click(object sender, RoutedEventArgs e) => Window.OpenPage("Str_Nav_Expenses");

    private void SaveInDebts_Click(object sender, RoutedEventArgs e)
    {
        if (_quote is not { } q) return;
        string category = Chosen switch { Kind.Vehicle => "Car", Kind.Home => "Home", Kind.Other => DebtCategories.Plain, _ => "Bank" };
        Window.ShowModalCard(close =>
        {
            var card = new DebtDialogView(null, close);
            card.Prefill(LoanName, q.Borrowed, q.WholeLoanPercent, q.Rows[0].Due, category);
            return card;
        });
    }

    private void BtnLendThis_Click(object sender, RoutedEventArgs e)
    {
        if (_quote is not { } q) return;
        Window.ShowModalCard(close =>
        {
            var card = new LoanDialogView(null, (name, borrower, priority, amount, interest, paid, start, end, installments, account) =>
            {
                string? problem = LoanStore.Instance.Add(name, borrower, priority, amount, interest, paid, start, end, installments, out _, account);
                if (problem == null) Dispatcher.BeginInvoke(() => Window.OpenPage("Str_Nav_Lent"));
                return problem;
            }, close);
            card.Prefill(LoanName, q.Borrowed, q.WholeLoanPercent, q.Input.Start, q.LastDue, q.Rows.Count);
            return card;
        });
    }
}
