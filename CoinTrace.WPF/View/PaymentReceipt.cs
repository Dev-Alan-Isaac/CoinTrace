using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CoinTrace.WPF.Models;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>The receipt of one payment of a loan, to print or save as PDF. It is made from the records each time and not stored.</summary>
internal static class PaymentReceipt
{
    private static string Money(decimal value) => Preferences.CurrencySymbol + value.ToString("N2", CultureInfo.CurrentUICulture);

    /// <summary>What had been paid once this payment was in: what was paid before the deposits, and every deposit up to and including it.</summary>
    public static decimal PaidUpTo(Loan loan, Deposit payment, IEnumerable<Deposit> deposits)
        => loan.Paid + deposits.Where(d => d.LoanId == loan.Id)
            .Where(d => d.Date < payment.Date || (d.Date == payment.Date && (d.Created < payment.Created || d.Id == payment.Id)))
            .Sum(d => d.Amount);

    public static FlowDocument Build(Loan loan, Deposit payment, IEnumerable<Deposit> deposits, string borrowerName)
    {
        var ci = CultureInfo.CurrentUICulture;
        decimal paid = PaidUpTo(loan, payment, deposits);
        var doc = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, TextAlignment = TextAlignment.Left, Foreground = Brushes.Black };

        doc.Blocks.Add(new Paragraph(new Run(Loc.T("Str_Receipt_Title"))) { FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new(0) });
        doc.Blocks.Add(new Paragraph(new Run($"Coin Trace  ·  {payment.Id}")) { Foreground = Brushes.DimGray, Margin = new(0, 2, 0, 24) });

        var table = new Table { CellSpacing = 0 };
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(2, GridUnitType.Star) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        void Line(string key, string value, bool strong = false)
        {
            var row = new TableRow();
            foreach (var (text, muted) in new[] { (Loc.T(key), true), (value, false) })
                row.Cells.Add(new TableCell(new Paragraph(new Run(text)) { Margin = new(0) })
                {
                    Padding = new(0, 6, 8, 6),
                    BorderBrush = Brushes.LightGray,
                    BorderThickness = new(0, 0, 0, 1),
                    Foreground = muted ? Brushes.DimGray : Brushes.Black,
                    FontWeight = strong && !muted ? FontWeights.Bold : FontWeights.Normal,
                });
            group.Rows.Add(row);
        }

        Line("Str_Deposit_Date", payment.Date.ToString("d", ci));
        Line("Str_Receipt_From", borrowerName);
        Line("Str_Receipt_Amount", Money(payment.Amount), strong: true);
        Line("Str_Deposit_Loan", loan.Name.Length > 0 ? $"{loan.Name}  ({loan.Id})" : loan.Id);
        Line("Str_Loan_Total", Money(loan.TotalToPay));
        Line("Str_Receipt_PaidSoFar", Money(paid));
        Line("Str_Receipt_Owes", Money(Math.Max(0, loan.TotalToPay - paid)), strong: true);
        if (payment.Note.Length > 0) Line("Str_Deposit_Note", payment.Note);
        doc.Blocks.Add(table);

        doc.Blocks.Add(new Paragraph(new Run("______________________________")) { Margin = new(0, 56, 0, 0) });
        doc.Blocks.Add(new Paragraph(new Run(Loc.T("Str_Receipt_Signature"))) { Foreground = Brushes.DimGray, Margin = new(0) });
        return doc;
    }

    /// <summary>Asks where to print (Microsoft Print to PDF saves a file). False when it could not be printed.</summary>
    public static bool Print(FlowDocument doc, string title)
    {
        try
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true) return true;
            doc.PageWidth = dialog.PrintableAreaWidth;
            doc.PageHeight = dialog.PrintableAreaHeight;
            doc.PagePadding = new Thickness(48);
            doc.ColumnWidth = dialog.PrintableAreaWidth;   // one column
            dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, title);
            return true;
        }
        catch (Exception ex) when (ex is PrintSystemException or System.IO.IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
