using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// The card with the details of one loan. It shows the records as they are when it opens; recording a payment or editing the loan is done by the
/// Lent page (the two actions given to it), which shows the dialog in place of this card.
/// </summary>
public partial class LoanDetailsView : UserControl
{
    private sealed record ScheduleRow(int Number, string DueText, string AmountText, string PaidText, InstalmentState State)
    {
        public string StateText => Loc.T($"Str_Details_State_{State}");
    }

    private sealed record PaymentRow(Deposit Payment, string DateText, string AmountText)
    {
        public string Id => Payment.Id;
        public string Note => Payment.Note.ReplaceLineEndings(" ");
    }

    private readonly Loan _loan;
    private readonly string _borrower;
    private readonly IReadOnlyList<Deposit> _payments;
    private readonly Action _deposit, _edit;

    public LoanDetailsView(Loan loan, string borrowerName, IEnumerable<Deposit> deposits, Action deposit, Action edit, Action close)
    {
        InitializeComponent();
        _loan = loan;
        _borrower = borrowerName;
        _deposit = deposit;
        _edit = edit;
        _payments = deposits.Where(d => d.LoanId == loan.Id).OrderByDescending(d => d.Date).ThenByDescending(d => d.Created).ToList();

        var ci = CultureInfo.CurrentUICulture;
        var today = DateOnly.FromDateTime(DateTime.Today);
        string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", ci);

        TxtName.Text = loan.Name.Length > 0 ? loan.Name : "—";
        TxtSub.Text = $"{loan.Id}  ·  {borrowerName}";
        var state = loan.StateOn(today);
        TxtState.Text = Loc.T($"Str_Loan_State_{state}") + (loan.Extra > 0 ? "  ·  " + Loc.F("Str_Details_Extra", Money(loan.Extra)) : "");
        TxtState.SetResourceReference(TextBlock.ForegroundProperty,
            state == LoanState.Paid ? "StatusSuccessFg" : state == LoanState.Overdue ? "StatusErrorFg" : "StatusWarningFg");
        TxtTotal.Text = Money(loan.TotalToPay);
        TxtPaid.Text = Money(loan.TotalPaid);
        TxtOwes.Text = Money(loan.Outstanding);

        GridSchedule.ItemsSource = LoanSchedule.Of(loan, today)
            .Select(i => new ScheduleRow(i.Number, i.Due.ToString("d", ci), Money(i.Amount), Money(i.Paid), i.State)).ToList();
        GridPayments.ItemsSource = _payments.Select(p => new PaymentRow(p, p.Date.ToString("d", ci), Money(p.Amount))).ToList();

        // what was typed on the loan as already paid has no date, so no receipt
        TxtBefore.Text = loan.Paid > 0 ? Loc.F("Str_Details_Before", Money(loan.Paid)) : "";
        TxtBefore.Visibility = loan.Paid > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtNoPayments.Visibility = _payments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GridPayments.Visibility = _payments.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        BtnDeposit.Visibility = loan.Outstanding > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnClose.Click += (_, _) => close();
    }

    private void BtnDeposit_Click(object sender, RoutedEventArgs e) => _deposit();

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => _edit();

    private void BtnReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not PaymentRow row) return;
        var lines = PaymentReceipt.Lines(_loan, row.Payment, _payments, _borrower);
        bool saved = ReportPdf.AskAndSave($"{Loc.T("Str_Receipt_Title")} {row.Id}", path => ReportPdf.SaveReceipt($"{row.Id}", lines, path));
        TxtProblem.Text = saved ? "" : Loc.T("Str_Report_PdfFailed");
    }
}
