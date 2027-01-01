using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one deposit. <c>save</c> gets loan id, date, amount and note, and returns the key of the text that says what
/// is wrong, or null when it worked; on null the card closes. The loan of a deposit cannot be changed once it exists.
/// </summary>
public partial class DepositDialogView : UserControl
{
    public delegate string? SaveDeposit(string loanId, DateOnly date, decimal amount, string note, string accountId);

    private readonly SaveDeposit _save;
    private readonly Action _close;
    private readonly Dictionary<string, Loan> _loans = [];
    private readonly Deposit? _existing;

    /// <param name="presetLoanId">For a new deposit: the loan to choose already (from the Lent page); the amount starts at 0.00.</param>
    public DepositDialogView(Deposit? existing, SaveDeposit save, Action close, string? presetLoanId = null)
    {
        InitializeComponent();
        _save = save;
        _close = close;
        _existing = existing;
        string symbol = Preferences.CurrencySymbol;
        var today = DateOnly.FromDateTime(DateTime.Today);

        // a new deposit goes to a loan that still owes something; an old one keeps its loan
        foreach (var loan in LoanStore.Instance.All
            .Where(l => existing != null ? l.Id == existing.LoanId : l.Outstanding > 0)
            .OrderByDescending(l => l.StateOn(today) == LoanState.Overdue).ThenBy(l => l.Id))
        {
            _loans[loan.Id] = loan;
            string who = BorrowerStore.Instance.Get(loan.BorrowerId)?.Name ?? loan.BorrowerId;
            CmbLoan.Items.Add(new ComboBoxItem { Tag = loan.Id, Content = Loc.F("Str_Deposit_LoanItem", loan.Id, loan.Name.Length > 0 ? loan.Name : "—", who, Money(loan.Outstanding)) });
        }

        LblAmount.Text = Loc.F("Str_Deposit_AmountField", symbol);
        TxtTitle.Text = Loc.T(existing == null ? "Str_Deposit_NewTitle" : "Str_Deposit_EditTitle");
        IdRow.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        TxtId.Text = existing?.Id ?? "";
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtNote.Text = existing?.Note ?? "";
        DpDate.SelectedDate = (existing?.Date ?? today).ToDateTime(TimeOnly.MinValue);
        DpDate.DisplayDateEnd = DateTime.Today;
        CmbLoan.SelectedIndex = CmbLoan.Items.Count > 0 && existing != null ? 0 : -1;
        bool preset = false;
        if (existing == null && presetLoanId != null && _loans.TryGetValue(presetLoanId, out var chosen))
        {
            CmbLoan.SelectedIndex = CmbLoan.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == presetLoanId);
            TxtAmount.Text = 0m.ToString("0.00", CultureInfo.CurrentCulture);
            preset = true;
        }
        CmbLoan.IsEnabled = existing == null;
        ShowLoanInfo();
        AccountPicker.Fill(CmbAccount, existing?.AccountId);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => 
        {
            Keyboard.Focus(existing == null && !preset ? CmbLoan : TxtAmount);
            if (preset) TxtAmount.SelectAll();   // typing replaces the 0.00
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static string Money(decimal v) => Preferences.CurrencySymbol + v.ToString("N2", CultureInfo.CurrentUICulture);

    private string SelectedLoanId => CmbLoan.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";

    private void Loan_Changed(object sender, SelectionChangedEventArgs e)
    {
        Field_Changed(sender, e);
    }

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError != null) TxtError.Visibility = Visibility.Collapsed;
        ShowLoanInfo();
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    /// <summary>The borrower of the chosen loan and what it still owes (the deposit being edited counts as not paid yet).</summary>
    private void ShowLoanInfo()
    {
        if (TxtLoanInfo == null) return;
        if (!_loans.TryGetValue(SelectedLoanId, out var loan))
        {
            TxtLoanInfo.Text = Loc.T("Str_Deposit_ChooseLoan");
            return;
        }
        string who = BorrowerStore.Instance.Get(loan.BorrowerId)?.Name ?? loan.BorrowerId;
        decimal owes = Math.Max(0, loan.TotalToPay - loan.TotalPaid + (_existing?.Amount ?? 0));
        TxtLoanInfo.Text = Loc.F("Str_Deposit_LoanInfo", who, Money(loan.TotalToPay), Money(owes));
        if (decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount) && amount > owes)
            TxtLoanInfo.Text += "\n" + Loc.F("Str_Deposit_Extra", Money(amount - owes));
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem = null;
        decimal amount = 0;
        DateOnly date = default;
        if (!decimal.TryParse(TxtAmount.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out amount)) problem = "Str_Deposit_AmountInvalid";
        else if (DpDate.SelectedDate is not { } picked) problem = "Str_Deposit_DateInvalid";
        else date = DateOnly.FromDateTime(picked);
        problem ??= _save(SelectedLoanId, date, amount, TxtNote.Text, AccountPicker.Selected(CmbAccount));
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, LoanStore.MaxAmount.ToString("N0", CultureInfo.CurrentUICulture), DepositStore.MaxNoteLength);
        TxtError.Visibility = Visibility.Visible;
    }
}
