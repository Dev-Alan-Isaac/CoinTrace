using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one loan. <c>save</c> gets borrower id, priority, amount, interest %, paid, start and end, and returns the
/// key of the text that says what is wrong, or null when it worked; on null the card closes.
/// </summary>
public partial class LoanDialogView : UserControl
{
    public delegate string? SaveLoan(string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end);

    private readonly SaveLoan _save;
    private readonly Action _close;

    public LoanDialogView(Loan? existing, SaveLoan save, Action close)
    {
        InitializeComponent();
        _save = save;
        _close = close;
        string symbol = Preferences.CurrencySymbol;

        // a new loan can only go to a borrower that is not blocked; an old one keeps its borrower even if it was blocked since
        foreach (var b in BorrowerStore.Instance.All
            .Where(b => b.Status != BorrowerStatus.Blocked || b.Id == existing?.BorrowerId)
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase))
            CmbBorrower.Items.Add(new ComboBoxItem { Tag = b.Id, Content = $"{b.Name}  ({b.Id})" });
        foreach (var p in Enum.GetValues<LoanPriority>())
            CmbPriority.Items.Add(new ComboBoxItem { Tag = p, Content = Loc.T($"Str_Loan_Priority_{p}") });

        LblAmount.Text = Loc.F("Str_Loan_AmountField", symbol);
        LblPaid.Text = Loc.F("Str_Loan_PaidField", symbol);
        TxtTitle.Text = Loc.T(existing == null ? "Str_Loan_NewTitle" : "Str_Loan_EditTitle");
        IdRow.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        TxtId.Text = existing?.Id ?? "";

        var today = DateOnly.FromDateTime(DateTime.Today);
        CmbBorrower.SelectedIndex = existing == null ? -1 : Math.Max(-1, CmbBorrower.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == existing.BorrowerId));
        CmbPriority.SelectedIndex = (int)(existing?.Priority ?? LoanPriority.Medium);
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtInterest.Text = (existing?.InterestPercent ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        TxtPaid.Text = (existing?.Paid ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        DpStart.SelectedDate = (existing?.Start ?? today).ToDateTime(TimeOnly.MinValue);
        DpEnd.SelectedDate = (existing?.End ?? today.AddMonths(6)).ToDateTime(TimeOnly.MinValue);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            Keyboard.Focus(existing == null ? CmbBorrower : TxtAmount);
            UpdatePreview();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static bool TryNumber(string text, out decimal value)
        => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value);

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError == null) return;
        TxtError.Visibility = Visibility.Collapsed;
        UpdatePreview();
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e) => Field_Changed(this, e);

    /// <summary>Shows the total to pay and the interest from what is typed so far.</summary>
    private void UpdatePreview()
    {
        if (TxtPreview == null) return;
        if (!TryNumber(TxtAmount.Text, out decimal amount) || amount <= 0 || !TryNumber(TxtInterest.Text, out decimal interest) || interest < 0)
        {
            TxtPreview.Text = Loc.T("Str_Loan_PreviewEmpty");
            return;
        }
        var loan = new Loan { Amount = amount, InterestPercent = interest };
        string symbol = Preferences.CurrencySymbol;
        string N(decimal v) => symbol + v.ToString("N2", CultureInfo.CurrentUICulture);
        TxtPreview.Text = Loc.F("Str_Loan_Preview", N(loan.TotalToPay), N(loan.Interest));
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem = Read(out string borrower, out var priority, out decimal amount, out decimal interest, out decimal paid, out var start, out var end)
            ?? _save(borrower, priority, amount, interest, paid, start, end);
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, LoanStore.MaxAmount.ToString("N0", CultureInfo.CurrentUICulture), LoanStore.MaxInterest.ToString("N0", CultureInfo.CurrentUICulture));
        TxtError.Visibility = Visibility.Visible;
    }

    /// <summary>Reads the fields; returns the key of the text that says what is wrong with them, or null.</summary>
    private string? Read(out string borrower, out LoanPriority priority, out decimal amount, out decimal interest, out decimal paid, out DateOnly start, out DateOnly end)
    {
        borrower = CmbBorrower.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";
        priority = CmbPriority.SelectedItem is ComboBoxItem { Tag: LoanPriority p } ? p : LoanPriority.Medium;
        start = default;
        end = default;
        paid = 0;
        interest = 0;
        if (!TryNumber(TxtAmount.Text, out amount)) return "Str_Loan_AmountInvalid";
        if (TxtInterest.Text.Trim().Length > 0 && !TryNumber(TxtInterest.Text, out interest)) return "Str_Loan_InterestInvalid";
        if (TxtPaid.Text.Trim().Length > 0 && !TryNumber(TxtPaid.Text, out paid)) return "Str_Loan_PaidInvalid";
        if (DpStart.SelectedDate is not { } s || DpEnd.SelectedDate is not { } e) return "Str_Loan_DatesInvalid";
        start = DateOnly.FromDateTime(s);
        end = DateOnly.FromDateTime(e);
        return null;
    }
}
