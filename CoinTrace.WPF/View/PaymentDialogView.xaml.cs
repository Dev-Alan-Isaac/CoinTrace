using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Record a payment on a debt, or correct one (existing). The debt of a payment cannot be changed.</summary>
public partial class PaymentDialogView : UserControl
{
    private readonly DebtPayment? _existing;
    private readonly Action _close;
    private readonly IReadOnlyList<Debt> _debts = DebtStore.Instance.All;

    public PaymentDialogView(string? debtId, DebtPayment? existing, Action close)
    {
        InitializeComponent();
        _existing = existing;
        _close = close;

        TxtTitle.Text = Loc.T(existing == null ? "Str_Debt_PayTitle" : "Str_Debt_PayEditTitle");
        LblAmount.Text = Loc.F("Str_Deposit_AmountField", Preferences.CurrencySymbol);
        foreach (var d in _debts.Where(d => existing != null ? d.Id == debtId : d.Balance > 0).OrderBy(d => d.NextDue))
            CmbDebt.Items.Add(new ComboBoxItem { Tag = d.Id, Content = d.Name });
        CmbDebt.SelectedItem = CmbDebt.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == debtId);
        if (CmbDebt.SelectedItem == null && CmbDebt.Items.Count == 1) CmbDebt.SelectedIndex = 0;
        CmbDebt.IsEnabled = existing == null;
        DpDate.DisplayDateEnd = DateTime.Today;
        DpDate.SelectedDate = (existing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtNote.Text = existing?.Note ?? "";
        AccountPicker.Fill(CmbAccount, existing?.AccountId);
        ShowInfo();

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(CmbDebt.SelectedItem == null ? CmbDebt : TxtAmount), System.Windows.Threading.DispatcherPriority.Input);
    }

    private string DebtId => CmbDebt.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";

    private void ShowInfo()
    {
        if (TxtInfo == null) return;
        if (_debts.FirstOrDefault(d => d.Id == DebtId) is not { } debt)
        {
            TxtInfo.Text = Loc.T("Str_Debt_Required");
            return;
        }
        string Money(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);
        decimal owed = Math.Max(0, debt.TotalToPay - debt.TotalPaid + (_existing?.Amount ?? 0));
        TxtInfo.Text = Loc.F("Str_Debt_PayInfo", Money(owed), debt.NextDue.ToString("d", CultureInfo.CurrentUICulture));
        if (decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount) && amount > owed)
            TxtInfo.Text += "\n" + Loc.F("Str_Deposit_Extra", Money(amount - owed));
    }

    private void Debt_Changed(object sender, SelectionChangedEventArgs e)
    {
        Field_Changed(sender, e);
    }

    private void Account_Changed(object sender, SelectionChangedEventArgs e) => Field_Changed(sender, e);

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
        ShowInfo();
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem;
        if (!decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount)) problem = "Str_Debt_PaymentInvalid";
        else if (DpDate.SelectedDate is not { } date) problem = "Str_Debt_PaymentDateInvalid";
        else problem = DebtStore.Instance.SavePayment(DebtId, _existing?.Id, DateOnly.FromDateTime(date), amount, AccountPicker.Selected(CmbAccount), TxtNote.Text);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.T(problem);
        TxtError.Visibility = Visibility.Visible;
    }
}
