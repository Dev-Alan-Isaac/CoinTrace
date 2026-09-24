using System;
using System.Collections.Generic;
using System.Linq;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Works out a loan's instalments, late fees and a borrower's reliability
    /// from the saved loan and its deposits. Pure calculations - no files, no
    /// WPF - so every rule is unit-tested.
    ///
    /// The rules:
    ///   - Plan: TotalDue split into InstallmentCount equal payments (the last one
    ///     takes the rounding difference), the first due on FirstDueDate, then one
    ///     every Frequency. No plan = one payment of TotalDue due on EndDate.
    ///   - Payments fill the oldest unpaid instalment first; extra rolls into the
    ///     next one. Deposits are applied in date order. Money paid before deposits
    ///     were tracked (AmountPaid beyond the deposits) counts as paid on StartDate.
    ///   - Late fee: if an instalment still isn't fully paid when its grace days are
    ///     over (due on the 15th, 3 grace days: from the 19th), LateFee is added to
    ///     it once. The fee then has to be paid like the rest of that instalment.
    ///   - Reliability: every instalment that has fallen due counts. On time =
    ///     fully paid within OnTimeToleranceDays of its due date.
    /// </summary>
    public static class LoanSchedule
    {
        public const int MaxInstallments = 360;
        public const int MaxGraceDays = 60;

        /// <summary>A payment this many days after the due date still counts as on time for reliability.</summary>
        public const int OnTimeToleranceDays = 1;

        // ================================================================ plan

        /// <summary>The due date of instalment <paramref name="index"/> (0 = first).</summary>
        public static DateTime DueDateFor(DateTime firstDue, PaymentFrequency frequency, int index)
        {
            firstDue = firstDue.Date;
            switch (frequency)
            {
                case PaymentFrequency.Weekly: return firstDue.AddDays(7 * index);
                case PaymentFrequency.EveryTwoWeeks: return firstDue.AddDays(14 * index);
                case PaymentFrequency.Daily: return firstDue.AddDays(index);
                case PaymentFrequency.TwiceAMonth:
                {
                    // Two fixed days a month, 15 days apart: 15th + 30th, or 5th + 20th.
                    // Days past the end of a short month move to its last day (Feb 30 -> Feb 28).
                    int firstDay = firstDue.Day <= 15 ? firstDue.Day : firstDue.Day - 15;
                    int secondDay = firstDay + 15;
                    bool startsOnSecond = firstDue.Day > 15;
                    int slot = index + (startsOnSecond ? 1 : 0);
                    var month = new DateTime(firstDue.Year, firstDue.Month, 1).AddMonths(slot / 2);
                    int day = slot % 2 == 0 ? firstDay : secondDay;
                    return new DateTime(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
                }
                default:
                    return firstDue.AddMonths(index);   // Jan 31 -> Feb 28 -> Mar 31
            }
        }

        /// <summary>Instalment amounts: equal shares, the last one absorbs the rounding (19,950 / 6 = 3,325 x 6).</summary>
        public static decimal[] SplitAmount(decimal total, int count)
        {
            if (count <= 1) return new[] { total };
            decimal share = Math.Round(total / count, 2, MidpointRounding.AwayFromZero);
            var amounts = Enumerable.Repeat(share, count).ToArray();
            amounts[count - 1] = total - share * (count - 1);
            return amounts;
        }

        /// <summary>The empty schedule for a loan's plan (nothing paid yet).</summary>
        public static List<Installment> PlanFor(Loan loan, DateTime today)
        {
            var list = new List<Installment>();
            if (loan == null) return list;

            if (loan.HasInstallments && loan.FirstDueDate.HasValue)
            {
                var amounts = SplitAmount(loan.TotalDue, loan.InstallmentCount);
                for (int i = 0; i < amounts.Length; i++)
                {
                    list.Add(new Installment
                    {
                        Number = i + 1,
                        DueDate = DueDateFor(loan.FirstDueDate.Value, loan.Frequency, i),
                        Amount = amounts[i],
                        Today = today
                    });
                }
            }
            else
            {
                list.Add(new Installment { Number = 1, DueDate = loan.EndDate, Amount = loan.TotalDue, Today = today });
            }
            return list;
        }

        /// <summary>The last due date of a plan (for Loan.EndDate), or null without a plan.</summary>
        public static DateTime? LastDueDate(int count, PaymentFrequency frequency, DateTime? firstDue)
            => count > 1 && firstDue.HasValue ? DueDateFor(firstDue.Value, frequency, count - 1) : (DateTime?)null;

        public static string FrequencyLabel(PaymentFrequency frequency, bool plural = false)
        {
            switch (frequency)
            {
                case PaymentFrequency.TwiceAMonth: return "twice a month";
                case PaymentFrequency.EveryTwoWeeks: return "every 2 weeks";
                case PaymentFrequency.Weekly: return plural ? "weekly" : "weekly";
                case PaymentFrequency.Daily: return "daily";
                default: return "monthly";
            }
        }

        /// <summary>"6 monthly payments of ₱3,325.00" / "10 payments of ₱500.00, twice a month" / "One payment".</summary>
        public static string DescribePlan(Loan loan)
        {
            if (loan == null || !loan.HasInstallments || !loan.FirstDueDate.HasValue)
                return loan?.EndDate.HasValue == true ? $"One payment, due {Fmt.Date(loan.EndDate.Value)}" : "One payment, no due date";

            var amounts = SplitAmount(loan.TotalDue, loan.InstallmentCount);
            string each = amounts.Distinct().Count() == 1
                ? Fmt.Money(amounts[0])
                : $"{Fmt.Money(amounts[0])} (last {Fmt.Money(amounts[amounts.Length - 1])})";

            switch (loan.Frequency)
            {
                case PaymentFrequency.Monthly:
                case PaymentFrequency.Weekly:
                case PaymentFrequency.Daily:
                    return $"{loan.InstallmentCount} {FrequencyLabel(loan.Frequency)} payments of {each}";
                default:
                    return $"{loan.InstallmentCount} payments of {each}, {FrequencyLabel(loan.Frequency)}";
            }
        }

        // ================================================================ build

        public sealed class Result
        {
            public List<Installment> Installments { get; set; } = new List<Installment>();
            public decimal LateFees { get; set; }
            /// <summary>Money paid beyond everything owed (shouldn't happen; kept visible rather than lost).</summary>
            public decimal Overpaid { get; set; }
        }

        /// <summary>Applies the loan's payments to its plan, oldest instalment first, charging late fees as they fall due.</summary>
        public static Result Build(Loan loan, IEnumerable<Deposit> deposits, DateTime today)
        {
            today = today.Date;
            var result = new Result { Installments = PlanFor(loan, today) };
            if (loan == null) return result;

            var charged = new bool[result.Installments.Count];

            // Payments in the order they happened. Money paid before deposits were
            // tracked counts as paid on the start date.
            var payments = (deposits ?? Enumerable.Empty<Deposit>())
                .Where(d => d.LoanId == loan.Id && d.Amount > 0m)
                .OrderBy(d => d.Date).ThenBy(d => d.Id)
                .Select(d => (Date: d.Date.Date, Amount: d.Amount))
                .ToList();
            decimal untracked = loan.AmountPaid - payments.Sum(p => p.Amount);
            if (untracked > 0m)
                payments.Insert(0, (loan.StartDate.Date, untracked));

            foreach (var payment in payments)
            {
                ChargeFees(loan, result, charged, payment.Date);

                decimal money = payment.Amount;
                foreach (var inst in result.Installments)
                {
                    if (money <= 0m) break;
                    if (inst.IsPaid) continue;
                    decimal take = Math.Min(money, inst.Left);
                    inst.Paid += take;
                    money -= take;
                    if (inst.IsPaid) inst.PaidOn = payment.Date;
                }
                result.Overpaid += money;
            }

            // Anything still unpaid today and past its grace days gets its fee too.
            ChargeFees(loan, result, charged, today);

            result.LateFees = result.Installments.Sum(i => i.Fee);
            return result;
        }

        /// <summary>
        /// Charges the late fee on every instalment still not fully paid on
        /// <paramref name="asOf"/> whose grace days ended before that day. (A payment
        /// made on the last grace day is applied before any fee.)
        /// </summary>
        private static void ChargeFees(Loan loan, Result result, bool[] charged, DateTime asOf)
        {
            if (loan.LateFee <= 0m) return;
            for (int i = 0; i < result.Installments.Count; i++)
            {
                var inst = result.Installments[i];
                if (charged[i] || inst.IsPaid || !inst.DueDate.HasValue) continue;
                var lastFreeDay = inst.DueDate.Value.AddDays(loan.LateFeeGraceDays);
                if (asOf > lastFreeDay)
                {
                    inst.Fee = loan.LateFee;
                    charged[i] = true;
                }
            }
        }

        // ================================================================ reliability

        /// <summary>
        /// How reliably a borrower pays, from all their loans' instalments that have
        /// fallen due. Pays on time: 90%+ on time. Often late: under 60%, or a payment
        /// that is 30+ days late right now. Otherwise sometimes late.
        /// </summary>
        public static BorrowerReliability Reliability(IEnumerable<Loan> loans, DateTime today)
        {
            today = today.Date;
            var due = (loans ?? Enumerable.Empty<Loan>())
                .Where(l => l.Schedule != null)
                .SelectMany(l => l.Schedule)
                .Where(i => i.DueDate.HasValue && (i.DueDate.Value <= today || i.IsPaid))
                .ToList();

            // An instalment paid early but not due yet still counts (it was on time).
            var counted = due.Where(i => i.DueDate.Value <= today || i.IsPaid).ToList();
            if (counted.Count == 0) return new BorrowerReliability();

            var late = counted.Where(i => i.DaysLate > OnTimeToleranceDays).ToList();
            int onTime = counted.Count - late.Count;
            int currentlyLate = counted.Count(i => i.IsLate && i.DaysLate > OnTimeToleranceDays);
            int worst = late.Count == 0 ? 0 : late.Max(i => i.DaysLate);
            int score = (int)Math.Round(onTime * 100.0 / counted.Count);
            bool badNow = counted.Any(i => i.IsLate && i.DaysLate >= 30);

            return new BorrowerReliability
            {
                DueCount = counted.Count,
                OnTimeCount = onTime,
                LateCount = late.Count,
                CurrentlyLate = currentlyLate,
                AverageDaysLate = late.Count == 0 ? 0 : Math.Round(late.Average(i => i.DaysLate), 1),
                WorstDaysLate = worst,
                Score = score,
                Rating = badNow || score < 60 ? ReliabilityRating.OftenLate
                       : score >= 90 ? ReliabilityRating.OnTime
                       : ReliabilityRating.SometimesLate
            };
        }

        // ================================================================ refresh everything

        /// <summary>Recomputes every loan's schedule and every borrower's reliability.</summary>
        public static void RefreshAll(IEnumerable<Loan> loans, IEnumerable<Deposit> deposits, IEnumerable<Borrower> borrowers, DateTime today)
        {
            var loanList = loans.ToList();
            var byLoan = deposits.ToLookup(d => d.LoanId);

            foreach (var loan in loanList)
            {
                var r = Build(loan, byLoan[loan.Id], today);
                loan.ApplySchedule(r.Installments, r.LateFees);
            }

            var loansByBorrower = loanList.ToLookup(l => l.BorrowerId);
            foreach (var borrower in borrowers)
                borrower.Reliability = Reliability(loansByBorrower[borrower.Id], today);
        }

        // ================================================================ reminder

        public enum ReminderTone { Friendly, Firm }

        /// <summary>
        /// A ready-to-send message for the loan's next payment, e.g.
        /// "Hi Ana, a friendly reminder that your payment of ₱3,325.00 for Motorcycle
        /// (3 of 6) is due on Oct 15. Thank you!" - or, when it's late, the amount
        /// and fee overdue. Null when the loan is fully paid.
        /// </summary>
        public static string ReminderFor(Loan loan, DateTime today, ReminderTone tone = ReminderTone.Friendly)
        {
            if (loan == null || loan.Remaining <= 0m) return null;
            today = today.Date;

            string name = FirstName(loan.Borrower?.Name);
            string hi = string.IsNullOrEmpty(name) ? "Hi" : $"Hi {name}";
            string loanName = string.IsNullOrWhiteSpace(loan.Name) ? "your loan" : loan.Name.Trim();

            var schedule = loan.Schedule ?? Build(loan, Enumerable.Empty<Deposit>(), today).Installments;
            var late = schedule.Where(i => i.IsLate).ToList();
            var next = schedule.FirstOrDefault(i => !i.IsPaid);
            if (next == null) return null;

            string which = loan.HasInstallments ? $" ({next.Number} of {loan.InstallmentCount})" : string.Empty;
            string total = $"Your remaining balance is {Fmt.Money(loan.Remaining)}.";

            if (late.Count > 0)
            {
                decimal lateAmount = late.Sum(i => i.Left);
                decimal fees = late.Sum(i => i.Fee);
                var oldest = late[0];
                string what = late.Count == 1
                    ? $"your payment of {Fmt.Money(lateAmount)} for {loanName}{which} was due on {DayText(oldest.DueDate.Value, today)}"
                    : $"{late.Count} payments for {loanName} are overdue, {Fmt.Money(lateAmount)} in total (the first was due on {DayText(oldest.DueDate.Value, today)})";
                string fee = fees > 0m ? $" This includes {Fmt.Money(fees)} in late fees." : string.Empty;
                string feeWarning = fees <= 0m && loan.LateFee > 0m
                    ? $" A late fee of {Fmt.Money(loan.LateFee)} applies after {Fmt.Date(oldest.DueDate.Value.AddDays(loan.LateFeeGraceDays))}."
                    : string.Empty;

                return tone == ReminderTone.Firm
                    ? $"{hi}, {what} and hasn't been paid yet.{fee}{feeWarning} Please settle it as soon as possible, or let me know when you can pay. {total}"
                    : $"{hi}, just a reminder that {what}.{fee}{feeWarning} Could you let me know when you can pay? {total} Thank you!";
            }

            if (!next.DueDate.HasValue)
                return $"{hi}, just a reminder about {loanName}: {Fmt.Money(loan.Remaining)} is still to be paid. Thank you!";

            int days = (int)(next.DueDate.Value - today).TotalDays;
            string when = days == 0 ? "today" : days == 1 ? "tomorrow" : $"on {DayText(next.DueDate.Value, today)}";
            string feeNote = loan.LateFee > 0m
                ? $" Please note a late fee of {Fmt.Money(loan.LateFee)} applies if it's more than {loan.LateFeeGraceDays} day{(loan.LateFeeGraceDays == 1 ? "" : "s")} late."
                : string.Empty;

            return tone == ReminderTone.Firm
                ? $"{hi}, your payment of {Fmt.Money(next.Left)} for {loanName}{which} is due {when}.{feeNote} Please make sure it's paid on time."
                : $"{hi}, a friendly reminder that your payment of {Fmt.Money(next.Left)} for {loanName}{which} is due {when}.{feeNote} Thank you!";
        }

        /// <summary>"Oct 15" this year, "Oct 15, 2027" otherwise - reads naturally in a message whatever the date format setting.</summary>
        public static string DayText(DateTime date, DateTime today)
            => date.Year == today.Year ? date.ToString("MMM d") : date.ToString("MMM d, yyyy");

        public static string FirstName(string fullName)
        {
            var parts = (fullName ?? string.Empty).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? string.Empty : parts[0];
        }
    }
}
