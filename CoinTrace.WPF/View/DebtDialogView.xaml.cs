using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Create (existing is null) or edit one debt.</summary>
public partial class DebtDialogView : UserControl
{
    private readonly Debt? _existing;
    private readonly Action _close;

    public DebtDialogView(Debt? existing, Action close)
    {
        InitializeComponent();
        _existing = existing;
        _close = close;

        TxtTitle.Text = Loc.T(existing == null ? "Str_Debt_NewTitle" : "Str_Debt_EditTitle");
        LblAmount.Text = Loc.F("Str_Debt_BorrowedField", Preferences.CurrencySymbol);
        LblPaid.Text = Loc.F("Str_Debt_PaidField", Preferences.CurrencySymbol);
        TxtName.Text = existing?.Name ?? "";
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtInterest.Text = (existing?.InterestPercent ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        TxtPaid.Text = (existing?.Paid ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        DpDue.SelectedDate = (existing?.NextDue ?? DateOnly.FromDateTime(DateTime.Today).AddMonths(1)).ToDateTime(TimeOnly.MinValue);
        Preview();
        CategoryPicker.Fill(CmbCategory, DebtCategories.Items(), DebtCategories.Of(existing?.Category).Key);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => { Keyboard.Focus(TxtName); TxtName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Fills a new debt from the calculator; nothing is saved until Save.</summary>
    public void Prefill(string name, decimal amount, decimal interest, DateOnly nextDue, string category)
    {
        TxtName.Text = name;
        TxtAmount.Text = amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtInterest.Text = interest.ToString("0.##", CultureInfo.CurrentCulture);
        DpDue.SelectedDate = nextDue.ToDateTime(TimeOnly.MinValue);
        CategoryPicker.Fill(CmbCategory, DebtCategories.Items(), category);
    }

    private static bool Number(TextBox box, out decimal value)
    {
        value = 0;
        return box.Text.Trim().Length == 0 || decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value);
    }

    /// <summary>The total and what would be left, from what is typed so far.</summary>
    private void Preview()
    {
        if (TxtPreview == null || TxtPaid == null) return;
        if (!Number(TxtAmount, out decimal amount) || amount <= 0 || !Number(TxtInterest, out decimal interest) || !Number(TxtPaid, out decimal paid))
        {
            TxtPreview.Text = Loc.T("Str_Loan_PreviewEmpty");
            return;
        }
        var debt = new Debt { Amount = amount, InterestPercent = interest, Paid = paid, Payments = _existing?.Payments ?? [] };
        string Text(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);
        TxtPreview.Text = Loc.F("Str_Debt_Preview", Text(debt.TotalToPay), Text(debt.Balance));
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError == null) return;
        TxtError.Visibility = Visibility.Collapsed;
        Preview();
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem;
        if (!Number(TxtAmount, out decimal amount)) problem = "Str_Debt_AmountInvalid";
        else if (!Number(TxtInterest, out decimal interest)) problem = "Str_Debt_InterestInvalid";
        else if (!Number(TxtPaid, out decimal paid)) problem = "Str_Debt_PaidInvalid";
        else if (DpDue.SelectedDate is not { } due) problem = "Str_Debt_DateInvalid";
        else problem = DebtStore.Instance.Save(_existing?.Id, TxtName.Text, amount, interest, paid, DateOnly.FromDateTime(due), CategoryPicker.Selected(CmbCategory));
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
