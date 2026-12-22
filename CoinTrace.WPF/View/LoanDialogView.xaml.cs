using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Create (existing is null) or edit one loan. <c>save</c> gets name, borrower id, priority, amount, interest %, paid, start, end and the number of instalments (1 = in full), and returns the
/// key of the text that says what is wrong, or null when it worked; on null the card closes.
/// </summary>
public partial class LoanDialogView : UserControl
{
    public delegate string? SaveLoan(string name, string borrowerId, LoanPriority priority, decimal amount, decimal interest, decimal paid, DateOnly start, DateOnly end, int installments, string accountId);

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
        TxtName.Text = existing?.Name ?? "";

        var today = DateOnly.FromDateTime(DateTime.Today);
        CmbBorrower.SelectedIndex = existing == null ? -1 : Math.Max(-1, CmbBorrower.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == existing.BorrowerId));
        CmbPriority.SelectedIndex = (int)(existing?.Priority ?? LoanPriority.Medium);
        TxtAmount.Text = existing == null ? "" : existing.Amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtInterest.Text = (existing?.InterestPercent ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        TxtPaid.Text = (existing?.Paid ?? 0).ToString("0.##", CultureInfo.CurrentCulture);
        DpStart.SelectedDate = (existing?.Start ?? today).ToDateTime(TimeOnly.MinValue);
        DpEnd.SelectedDate = (existing?.End ?? today.AddMonths(6)).ToDateTime(TimeOnly.MinValue);

        // the plan: in full, or monthly instalments (the finish date then follows the start and the months)
        if (existing is { InInstallments: true })
        {
            RdoInstallments.IsChecked = true;
            var chip = new[] { Chip1, Chip3, Chip6, Chip12, Chip15 }.FirstOrDefault(c => (string)c.Tag == existing.Installments.ToString(CultureInfo.InvariantCulture));
            if (chip != null) chip.IsChecked = true;
            else { ChipCustom.IsChecked = true; TxtMonths.Text = existing.Installments.ToString(CultureInfo.CurrentCulture); }
        }
        else
        {
            Chip6.IsChecked = true;
        }
        ApplyPlan();
        AccountPicker.Fill(CmbAccount, existing?.AccountId);

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            Keyboard.Focus(TxtName);
            UpdatePreview();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Fills a new loan from the calculator; the borrower is still picked on the card. One payment = paid in full on <paramref name="end"/>.</summary>
    public void Prefill(string name, decimal amount, decimal interest, DateOnly start, DateOnly end, int installments)
    {
        TxtName.Text = name.Length > LoanStore.MaxNameLength ? name[..LoanStore.MaxNameLength] : name;
        TxtAmount.Text = amount.ToString("0.##", CultureInfo.CurrentCulture);
        TxtInterest.Text = interest.ToString("0.##", CultureInfo.CurrentCulture);
        DpStart.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
        DpEnd.SelectedDate = end.ToDateTime(TimeOnly.MinValue);
        if (installments > 1)
        {
            RdoInstallments.IsChecked = true;
            var chip = new[] { Chip1, Chip3, Chip6, Chip12, Chip15 }.FirstOrDefault(c => (string)c.Tag == installments.ToString(CultureInfo.InvariantCulture));
            if (chip != null) chip.IsChecked = true;
            else { ChipCustom.IsChecked = true; TxtMonths.Text = installments.ToString(CultureInfo.CurrentCulture); }
        }
        ApplyPlan();
    }

    private static bool TryNumber(string text, out decimal value)
        => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value);

    private void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtError == null) return;
        TxtError.Visibility = Visibility.Collapsed;
        UpdatePreview();
    }

    private void Date_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (DpEnd != null) ApplyPlan();   // with instalments the finish date follows the start
        Field_Changed(this, e);
    }

    private void Plan_Checked(object sender, RoutedEventArgs e)
    {
        if (InstallmentsPanel == null) return;
        ApplyPlan();
        Field_Changed(sender, e);
    }

    private void Months_Checked(object sender, RoutedEventArgs e)
    {
        if (TxtMonths == null) return;
        TxtMonths.Visibility = ChipCustom.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (ChipCustom.IsChecked == true && IsLoaded) TxtMonths.Focus();
        ApplyPlan();
        Field_Changed(sender, e);
    }

    /// <summary>The number of instalments chosen (1 when paid in full), or 0 when the custom months are not a valid number.</summary>
    private int ChosenInstallments()
    {
        if (RdoInstallments.IsChecked != true) return 1;
        foreach (var chip in new[] { Chip1, Chip3, Chip6, Chip12, Chip15 })
            if (chip.IsChecked == true) return int.Parse((string)chip.Tag, CultureInfo.InvariantCulture);
        return int.TryParse(TxtMonths.Text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int m) && m is >= 1 and <= LoanStore.MaxInstallments ? m : 0;
    }

    /// <summary>Shows or hides the months, and with instalments sets the finish date (start plus the months) and locks it.</summary>
    private void ApplyPlan()
    {
        bool inst = RdoInstallments.IsChecked == true;
        InstallmentsPanel.Visibility = inst ? Visibility.Visible : Visibility.Collapsed;
        DpEnd.IsEnabled = !inst;
        int months = ChosenInstallments();
        if (inst && months > 0 && DpStart.SelectedDate is { } start)
            DpEnd.SelectedDate = start.AddMonths(months);
        UpdatePreview();
    }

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
        int n = ChosenInstallments();
        string plan = n > 1 ? " " + Loc.F("Str_Loan_PreviewPlan", n, N(Math.Round(loan.TotalToPay / n, 2, MidpointRounding.AwayFromZero))) : "";
        TxtPreview.Text = Loc.F("Str_Loan_Preview", N(loan.TotalToPay), N(loan.Interest)) + plan;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        string? problem = Read(out string borrower, out var priority, out decimal amount, out decimal interest, out decimal paid, out var start, out var end, out int installments)
            ?? _save(TxtName.Text, borrower, priority, amount, interest, paid, start, end, installments, AccountPicker.Selected(CmbAccount));
        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = Loc.F(problem, LoanStore.MaxAmount.ToString("N0", CultureInfo.CurrentUICulture), LoanStore.MaxInterest.ToString("N0", CultureInfo.CurrentUICulture), LoanStore.MaxNameLength);
        TxtError.Visibility = Visibility.Visible;
    }

    /// <summary>Reads the fields; returns the key of the text that says what is wrong with them, or null.</summary>
    private string? Read(out string borrower, out LoanPriority priority, out decimal amount, out decimal interest, out decimal paid, out DateOnly start, out DateOnly end, out int installments)
    {
        installments = ChosenInstallments();
        borrower = CmbBorrower.SelectedItem is ComboBoxItem { Tag: string id } ? id : "";
        priority = CmbPriority.SelectedItem is ComboBoxItem { Tag: LoanPriority p } ? p : LoanPriority.Medium;
        start = default;
        end = default;
        paid = 0;
        interest = 0;
        if (!TryNumber(TxtAmount.Text, out amount)) return "Str_Loan_AmountInvalid";
        if (TxtInterest.Text.Trim().Length > 0 && !TryNumber(TxtInterest.Text, out interest)) return "Str_Loan_InterestInvalid";
        if (TxtPaid.Text.Trim().Length > 0 && !TryNumber(TxtPaid.Text, out paid)) return "Str_Loan_PaidInvalid";
        if (installments == 0) return "Str_Loan_MonthsInvalid";
        if (DpStart.SelectedDate is not { } s || DpEnd.SelectedDate is not { } e) return "Str_Loan_DatesInvalid";
        start = DateOnly.FromDateTime(s);
        end = DateOnly.FromDateTime(e);
        return null;
    }
}
