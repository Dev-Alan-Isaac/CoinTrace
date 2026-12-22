using System.Globalization;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The receipt of one payment of a loan, saved as PDF by <see cref="ReportPdf"/>. It is made from the records each time and not stored.</summary>
internal static class PaymentReceipt
{
    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    /// <summary>What had been paid once this payment was in: what was paid before the deposits, and every deposit up to and including it.</summary>
    public static decimal PaidUpTo(Loan loan, Deposit payment, IEnumerable<Deposit> deposits)
        => loan.Paid + deposits.Where(d => d.LoanId == loan.Id)
            .Where(d => d.Date < payment.Date || (d.Date == payment.Date && (d.Created < payment.Created || d.Id == payment.Id)))
            .Sum(d => d.Amount);

    /// <summary>The lines of the receipt, in order.</summary>
    public static IReadOnlyList<(string Name, string Value, bool Strong)> Lines(Loan loan, Deposit payment, IEnumerable<Deposit> deposits, string borrowerName)
    {
        decimal paid = PaidUpTo(loan, payment, deposits);
        List<(string, string, bool)> lines =
        [
            (Loc.T("Str_Deposit_Date"), payment.Date.ToString("d", CultureInfo.CurrentUICulture), false),
            (Loc.T("Str_Receipt_From"), borrowerName, false),
            (Loc.T("Str_Receipt_Amount"), Money(payment.Amount), true),
            (Loc.T("Str_Deposit_Loan"), loan.Name.Length > 0 ? $"{loan.Name}  ({loan.Id})" : loan.Id, false),
            (Loc.T("Str_Loan_Total"), Money(loan.TotalToPay), false),
            (Loc.T("Str_Receipt_PaidSoFar"), Money(paid), false),
            (Loc.T("Str_Receipt_Owes"), Money(Math.Max(0, loan.TotalToPay - paid)), true),
        ];
        if (payment.Note.Length > 0) lines.Add((Loc.T("Str_Deposit_Note"), payment.Note.ReplaceLineEndings(" "), false));
        return lines;
    }
}
