using System.Globalization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>One reminder to show: which payment it is about (<see cref="StateKey"/>, to not repeat it), and its texts.</summary>
public sealed record LoanNotice(string StateKey, bool Overdue, string TitleKey, string TextKey, object[] Args);

/// <summary>
/// Works out which lent payments need a reminder today (it only decides, <see cref="LoanReminders"/> shows them).
///   Paid in full: the payment is the finish date.
///   In instalments: the payment is the first instalment not paid yet (instalment j is due at the start plus j months and counts as paid once
///   what has been paid reaches j/N of the total); if it was started but not finished, the reminder says it was paid only partly.
/// A payment due within <c>daysBefore</c> days (or today) is reminded once. A payment that is overdue is reminded when it first is, and again every
/// <c>repeatEvery</c> days (0 = never again). Loans that are paid get nothing.
/// </summary>
public static class LoanReminderPlanner
{
    public static List<LoanNotice> Plan(IEnumerable<Loan> loans, Func<Loan, string> borrowerName, Func<decimal, string> money,
        DateOnly today, int daysBefore, int repeatEvery, IReadOnlyDictionary<string, DateOnly> sent)
    {
        var result = new List<LoanNotice>();
        foreach (var loan in loans.OrderBy(l => l.End))
        {
            if (loan.Outstanding <= 0) continue;
            var due = NextPayment(loan, out int number, out decimal stillToPay, out decimal paidOfThis, out decimal thisTotal);
            int days = due.DayNumber - today.DayNumber;
            string name = loan.Name.Length > 0 ? loan.Name : loan.Id;
            string who = borrowerName(loan);
            bool partial = paidOfThis > 0;
            bool instalment = loan.InInstallments;

            if (days < 0)
            {
                string key = $"o|{loan.Id}|{due:yyyyMMdd}";
                if (sent.TryGetValue(key, out var last) && (repeatEvery <= 0 || today.DayNumber - last.DayNumber < repeatEvery)) continue;
                result.Add(new LoanNotice(key, true, "Str_Rem_TitleOverdue",
                    instalment ? (partial ? "Str_Rem_InstOverduePartial" : "Str_Rem_InstOverdue") : (partial ? "Str_Rem_FullOverduePartial" : "Str_Rem_FullOverdue"),
                    instalment
                        ? [number, loan.Installments, name, who, -days, money(stillToPay), money(paidOfThis), money(thisTotal)]
                        : [name, who, -days, money(stillToPay), money(paidOfThis), money(thisTotal)]));
            }
            else if (days <= daysBefore)
            {
                string key = $"s|{loan.Id}|{due:yyyyMMdd}";
                if (sent.ContainsKey(key)) continue;
                string when = days == 0 ? Loc.T("Str_Rem_Today") : Loc.F("Str_Rem_InDays", days);
                result.Add(new LoanNotice(key, false, "Str_Rem_TitleSoon",
                    instalment ? (partial ? "Str_Rem_InstSoonPartial" : "Str_Rem_InstSoon") : (partial ? "Str_Rem_FullSoonPartial" : "Str_Rem_FullSoon"),
                    instalment
                        ? [number, loan.Installments, name, who, when, money(stillToPay), money(paidOfThis), money(thisTotal)]
                        : [name, who, when, money(stillToPay), money(paidOfThis), money(thisTotal)]));
            }
        }
        return result;
    }

    /// <summary>
    /// The payment the borrower has to make next: its due date, which instalment it is (1 when paid in full), what is still to pay of it,
    /// what was already paid of it, and how much it is in all.
    /// </summary>
    public static DateOnly NextPayment(Loan loan, out int number, out decimal stillToPay, out decimal paidOfThis, out decimal thisTotal)
    {
        if (!loan.InInstallments)
        {
            number = 1;
            thisTotal = loan.TotalToPay;
            paidOfThis = Math.Min(loan.TotalPaid, thisTotal);
            stillToPay = loan.Outstanding;
            return loan.End;
        }

        int n = loan.Installments;
        decimal Cumulative(int j) => j >= n ? loan.TotalToPay : Math.Round(loan.TotalToPay * j / n, 2, MidpointRounding.AwayFromZero);
        int first = n;
        for (int j = 1; j <= n; j++)
            if (loan.TotalPaid + 0.005m < Cumulative(j)) { first = j; break; }
        number = first;
        decimal before = Cumulative(first - 1);
        thisTotal = Cumulative(first) - before;
        paidOfThis = Math.Max(0, loan.TotalPaid - before);
        stillToPay = Cumulative(first) - loan.TotalPaid;
        return loan.Start.AddMonths(first);
    }
}
