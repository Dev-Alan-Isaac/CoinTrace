using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Printable documents for a borrower, built as ExportDocuments (so the same
    /// PdfExporter draws them, on A4 portrait):
    ///   - Statement: all of a borrower's loans, instalments, payments, collateral and balance.
    ///   - Receipt: one payment, what it paid off, and the balance after it.
    /// </summary>
    public static class LoanDocuments
    {
        // ================================================================ statement

        public static ExportDocument Statement(Borrower borrower, IEnumerable<Loan> loanSource, IEnumerable<Deposit> depositSource,
                                               IEnumerable<Collateral> collateralSource, DateTime today)
        {
            if (borrower == null) throw new ArgumentNullException(nameof(borrower));
            today = today.Date;

            var loans = (loanSource ?? Enumerable.Empty<Loan>()).Where(l => l.BorrowerId == borrower.Id).OrderBy(l => l.StartDate).ThenBy(l => l.Id).ToList();
            var loanIds = new HashSet<int>(loans.Select(l => l.Id));
            var deposits = (depositSource ?? Enumerable.Empty<Deposit>()).Where(d => loanIds.Contains(d.LoanId)).OrderBy(d => d.Date).ThenBy(d => d.Id).ToList();
            var collateral = (collateralSource ?? Enumerable.Empty<Collateral>()).Where(c => loanIds.Contains(c.LoanId)).ToList();

            var doc = new ExportDocument
            {
                Title = Loc.Get("Str_Doc_StatementOfAccount"),
                Subtitle = Loc.Format("Str_Doc_0AsOf1", borrower.Name, Fmt.Date(today)),
                Portrait = true,
                FileName = $"Statement-{borrower.Name}-{today:yyyy-MM-dd}"
            };

            // Who it's for
            var who = doc.AddSection();
            who.AddText($"{borrower.Name}  ({borrower.DisplayId})");
            if (!string.IsNullOrWhiteSpace(borrower.Address)) who.AddText(borrower.Address.Trim());
            if (!string.IsNullOrWhiteSpace(borrower.Contact)) who.AddText(borrower.Contact.Trim());

            // Headline numbers
            decimal borrowed = loans.Sum(l => l.Principal);
            decimal toPay = loans.Sum(l => l.TotalDue);
            decimal fees = loans.Sum(l => l.LateFees);
            decimal paid = loans.Sum(l => l.AmountPaid);
            decimal balance = loans.Sum(l => l.Remaining);
            decimal overdue = loans.Sum(l => l.LateAmount);
            var next = loans.Where(l => l.Remaining > 0m && l.NextDueDate.HasValue)
                            .OrderBy(l => l.NextDueDate).FirstOrDefault();

            var facts = doc.AddSection(Loc.Get("Str_Doc_Summary"));
            facts.AddFact(Loc.Get("Str_Doc_Balance"), Fmt.Money(balance))
                 .AddFact(Loc.Get("Str_Doc_OverdueNow"), overdue > 0m ? Fmt.Money(overdue) : Loc.Get("Str_Doc_Nothing"))
                 .AddFact(next == null ? Loc.Get("Str_Doc_NextPayment") : Loc.Format("Str_Doc_NextPaymentDue0", Fmt.Date(next.NextDueDate.Value)),
                          next == null ? Loc.Get("Str_Doc_NothingDue") : Fmt.Money(next.NextAmountDue))
                 .AddFact(Loc.Get("Str_Doc_Borrowed"), Fmt.Money(borrowed))
                 .AddFact(Loc.Get("Str_Doc_TotalToPayWith"), Fmt.Money(toPay))
                 .AddFact(Loc.Get("Str_Doc_PaidSoFar"), Fmt.Money(paid));
            if (fees > 0m) facts.AddFact(Loc.Get("Str_Doc_LateFeesCharged"), Fmt.Money(fees));

            // Loans
            var table = doc.AddSection(Loc.Get("Str_Doc_Loans"));
            table.AddColumn(Loc.Get("Str_Doc_Loan"), ExportKind.Text, 1.5)
                 .AddColumn(Loc.Get("Str_Doc_Start"), ExportKind.Date, 0.9)
                 .AddColumn(Loc.Get("Str_Doc_Total"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_Fees"), ExportKind.Money, 0.8)
                 .AddColumn(Loc.Get("Str_Doc_Paid"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_Balance"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_Status"), ExportKind.Text, 0.8);
            foreach (var l in loans)
                table.AddRow(l.DisplayName, l.StartDate, l.TotalDue, l.LateFees, l.AmountPaid, l.Remaining, l.Status.ToString());
            table.Totals = new object[] { Loc.Get("Str_Doc_Total"), null, toPay, fees, paid, balance, null };

            // Schedules of loans still being paid
            foreach (var l in loans.Where(l => l.Remaining > 0m && l.HasInstallments && l.Schedule != null))
            {
                var s = doc.AddSection($"{l.DisplayName}: {LoanSchedule.DescribePlan(l)}");
                s.AddColumn("#", ExportKind.Number, 0.4)
                 .AddColumn(Loc.Get("Str_Doc_Due"), ExportKind.Date, 0.9)
                 .AddColumn(Loc.Get("Str_Doc_Amount"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_LateFee"), ExportKind.Money, 0.8)
                 .AddColumn(Loc.Get("Str_Doc_Paid"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_Left"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_Status"), ExportKind.Text, 1.3);
                foreach (var i in l.Schedule)
                    s.AddRow(i.Number, i.DueDate, i.Amount, i.Fee, i.Paid, i.Left, i.StateLabel);
            }

            // Payments
            var pays = doc.AddSection(Loc.Get("Str_Doc_PaymentsReceived"));
            pays.AddColumn(Loc.Get("Str_Doc_Date"), ExportKind.Date, 0.9)
                .AddColumn(Loc.Get("Str_Doc_Receipt"), ExportKind.Text, 0.7)
                .AddColumn(Loc.Get("Str_Doc_Loan"), ExportKind.Text, 1.5)
                .AddColumn(Loc.Get("Str_Doc_Amount"), ExportKind.Money, 1)
                .AddColumn(Loc.Get("Str_Doc_Note"), ExportKind.Text, 1.8);
            foreach (var d in deposits)
                pays.AddRow(d.Date, d.DisplayId, d.Loan?.DisplayName ?? string.Empty, d.Amount, d.Note);
            pays.Totals = new object[] { Loc.Get("Str_Doc_Total"), null, null, deposits.Sum(d => d.Amount), null };

            decimal untracked = paid - deposits.Sum(d => d.Amount);
            if (untracked > 0m)
                pays.Totals = new object[] { Loc.Get("Str_Doc_Total"), null, Loc.Format("Str_Doc_0PaidBeforeRecords", Fmt.Money(untracked)), paid, null };

            // Collateral
            if (collateral.Count > 0)
            {
                var c = doc.AddSection(Loc.Get("Str_Doc_ItemsHeldAsSecurity"));
                c.AddColumn(Loc.Get("Str_Doc_Item"), ExportKind.Text, 2)
                 .AddColumn(Loc.Get("Str_Doc_Loan"), ExportKind.Text, 1.3)
                 .AddColumn(Loc.Get("Str_Doc_Received"), ExportKind.Date, 0.9)
                 .AddColumn(Loc.Get("Str_Doc_Status"), ExportKind.Text, 1.1);
                foreach (var item in collateral.OrderBy(i => i.ReceivedDate))
                    c.AddRow(item.Description, item.Loan?.DisplayName ?? string.Empty, item.ReceivedDate, item.StatusLabel);
            }

            doc.AddSection().AddText(Loc.Get("Str_Doc_IfAnythingOnThis"));
            return doc;
        }

        // ================================================================ receipt

        /// <summary>What one payment went toward: each instalment it touched, and the balance before and after it.</summary>
        public sealed class PaymentEffect
        {
            public List<(Installment Installment, decimal Applied)> Applied { get; } = new List<(Installment, decimal)>();
            public decimal BalanceBefore { get; set; }
            public decimal BalanceAfter { get; set; }
            public decimal PaidToDate { get; set; }
        }

        /// <summary>
        /// Replays the loan's payments up to this one (on its date) to see what it
        /// paid off. Fees count as they stood on the payment date.
        /// </summary>
        public static PaymentEffect EffectOf(Deposit deposit, IEnumerable<Deposit> depositSource)
        {
            var loan = deposit?.Loan ?? throw new ArgumentException(Loc.Get("Str_Doc_ThePaymentIsnT"));
            var all = (depositSource ?? Enumerable.Empty<Deposit>()).Where(d => d.LoanId == loan.Id).ToList();
            bool IsBefore(Deposit d) => d.Date < deposit.Date || (d.Date == deposit.Date && d.Id < deposit.Id);

            var before = all.Where(d => IsBefore(d) && !ReferenceEquals(d, deposit)).ToList();
            var upTo = before.Append(deposit).ToList();

            // Money paid before deposits were tracked is part of both.
            decimal untracked = Math.Max(0m, loan.AmountPaid - all.Sum(d => d.Amount));
            var copy = loan.Clone();
            copy.AmountPaid = before.Sum(d => d.Amount) + untracked;
            var rBefore = LoanSchedule.Build(copy, before, deposit.Date);
            copy.AmountPaid = upTo.Sum(d => d.Amount) + untracked;
            var rAfter = LoanSchedule.Build(copy, upTo, deposit.Date);

            var effect = new PaymentEffect
            {
                BalanceBefore = rBefore.Installments.Sum(i => i.Left),
                BalanceAfter = rAfter.Installments.Sum(i => i.Left),
                PaidToDate = copy.AmountPaid
            };
            for (int i = 0; i < rAfter.Installments.Count; i++)
            {
                decimal applied = rAfter.Installments[i].Paid - rBefore.Installments[i].Paid;
                if (applied > 0m) effect.Applied.Add((rAfter.Installments[i], applied));
            }
            return effect;
        }

        public static ExportDocument Receipt(Deposit deposit, IEnumerable<Deposit> depositSource)
        {
            if (deposit == null) throw new ArgumentNullException(nameof(deposit));
            var loan = deposit.Loan ?? throw new ArgumentException(Loc.Get("Str_Doc_ThePaymentIsnT"));
            string name = loan.Borrower?.Name ?? Loc.Get("Str_Doc_UnknownBorrower");
            var effect = EffectOf(deposit, depositSource);

            var doc = new ExportDocument
            {
                Title = Loc.Get("Str_Doc_PaymentReceipt"),
                Subtitle = Loc.Format("Str_Doc_Receipt0", deposit.DisplayId),
                Portrait = true,
                FileName = $"Receipt-{deposit.DisplayId}-{name}"
            };

            doc.AddSection().AddText(
                Loc.Format("Str_Doc_ReceivedFrom0The", name, Fmt.Money(deposit.Amount), Fmt.Date(deposit.Date))
                + Loc.Format("Str_Doc_AsPaymentFor0", loan.DisplayName, loan.DisplayId));

            var facts = doc.AddSection();
            facts.AddFact(Loc.Get("Str_Doc_AmountReceived"), Fmt.Money(deposit.Amount))
                 .AddFact(Loc.Get("Str_Doc_Date"), Fmt.Date(deposit.Date))
                 .AddFact(Loc.Get("Str_Doc_ReceiptNo"), deposit.DisplayId)
                 .AddFact(Loc.Get("Str_Doc_BalanceBefore"), Fmt.Money(effect.BalanceBefore))
                 .AddFact(Loc.Get("Str_Doc_BalanceAfter"), effect.BalanceAfter <= 0m ? Loc.Get("Str_Doc_FullyPaid") : Fmt.Money(effect.BalanceAfter))
                 .AddFact(Loc.Get("Str_Doc_PaidToDate"), Fmt.Money(effect.PaidToDate));

            if (effect.Applied.Count > 0)
            {
                var t = doc.AddSection(Loc.Get("Str_Doc_AppliedTo"));
                t.AddColumn(loan.HasInstallments ? Loc.Get("Str_Doc_Instalment") : Loc.Get("Str_Doc_Payment"), ExportKind.Text, 1.2)
                 .AddColumn(Loc.Get("Str_Doc_Due"), ExportKind.Date, 1)
                 .AddColumn(Loc.Get("Str_Doc_Owed"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_ThisPayment"), ExportKind.Money, 1)
                 .AddColumn(Loc.Get("Str_Doc_StillToPay"), ExportKind.Money, 1);
                foreach (var (inst, applied) in effect.Applied)
                {
                    string label = loan.HasInstallments ? Loc.Format("Str_Doc_0Of1", inst.Number, loan.InstallmentCount) : loan.DisplayName;
                    if (inst.Fee > 0m) label += Loc.Get("Str_Doc_InclLateFee");
                    t.AddRow(label, inst.DueDate, inst.Owed, applied, inst.Left);
                }
            }

            var end = doc.AddSection();
            if (!string.IsNullOrWhiteSpace(deposit.Note)) end.AddText(Loc.Format("Str_Doc_Note0", deposit.Note.Trim()));
            end.AddText(" ");
            end.AddText(Loc.Get("Str_Doc_ReceivedBySignature"));
            return doc;
        }
    }
}
