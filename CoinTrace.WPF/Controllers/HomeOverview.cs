using System;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// The numbers on the Home overview and in the daily reminder: what is overdue, what is due this week,
    /// what is still owed to you and what this month's bills add up to. Worked out from the managers' lists,
    /// never saved.
    /// </summary>
    public sealed record HomeOverview(
        int OverdueLoans, decimal OverdueAmount,
        int DueSoonLoans, decimal DueSoonAmount,
        int ActiveLoans, decimal Outstanding,
        decimal MonthExpenses, int OverdueBills)
    {
        public static HomeOverview Empty { get; } = new HomeOverview(0, 0m, 0, 0m, 0, 0m, 0m, 0);

        /// <summary>Loads what is needed (no-op after the first time) and counts. Never throws: a failed load gives <see cref="Empty"/>.</summary>
        public static HomeOverview Build()
        {
            try
            {
                var deposits = DepositManager.Instance;
                deposits.EnsureLoaded();          // borrowers + loans + deposits
                deposits.RefreshIfDayChanged();   // after midnight payments can turn late
                var expenses = ExpenseManager.Instance;
                expenses.EnsureLoaded();

                var today = DateTime.Today;
                var open = LoanManager.Instance.Loans.Where(l => !l.IsCompleted).ToList();
                var overdue = open.Where(l => l.Status == LoanStatus.Overdue).ToList();
                var soon = open.Where(l => l.Status != LoanStatus.Overdue && l.IsDueSoon).ToList();

                return new HomeOverview(
                    overdue.Count, overdue.Sum(l => l.LateAmount),
                    soon.Count, soon.Sum(l => l.NextAmountDue),
                    open.Count, open.Sum(l => l.Remaining),
                    expenses.Expenses.Where(x => x.DueDate.Year == today.Year && x.DueDate.Month == today.Month).Sum(x => x.Amount),
                    expenses.Expenses.Count(x => x.Status == ExpenseStatus.Overdue));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[HomeOverview] {ex.Message}");
                return Empty;
            }
        }
    }

    /// <summary>
    /// One desktop notification a day when something is due or overdue. Only counts are shown - no names or
    /// amounts - because a notification can be read on a locked-looking screen.
    /// </summary>
    public static class ReminderService
    {
        public static void NotifyIfDue()
        {
            try
            {
                if (!AppSettingsStore.RemindersEnabled || AppSettingsStore.LastReminderDate == DateTime.Today) return;

                var overview = HomeOverview.Build();
                var parts = new System.Collections.Generic.List<string>();
                if (overview.OverdueLoans > 0) parts.Add(Loc.Format("Str_Remind_OverdueLoans", overview.OverdueLoans));
                if (overview.DueSoonLoans > 0) parts.Add(Loc.Format("Str_Remind_DueSoonLoans", overview.DueSoonLoans));
                if (overview.OverdueBills > 0) parts.Add(Loc.Format("Str_Remind_OverdueBills", overview.OverdueBills));
                if (parts.Count == 0) return;   // nothing to say: leave the day free in case something falls due later

                Smart_Tools.WPF.Controllers.ToastNotificationManager.ShowToast(Loc.Get("Str_Remind_Title"), string.Join("  ·  ", parts));

                AppSettingsStore.LastReminderDate = DateTime.Today;
                AppSettingsStore.Save();
            }
            catch (Exception ex)
            {
                // A notification must never break start-up (e.g. toasts unavailable for this install).
                System.Diagnostics.Debug.WriteLine($"[ReminderService] {ex.Message}");
            }
        }
    }

    /// <summary>
    /// "Deleted X - Undo": a page offers how to put a deleted record back, the main window shows the bar for a few
    /// seconds. Restoring adds the record again through its manager, so it gets a new id.
    /// </summary>
    public static class UndoService
    {
        public static event Action<string, Action, Action> Offered;

        /// <param name="undo">Puts the record back.</param>
        /// <param name="discard">Optional: runs when the offer ends WITHOUT an undo (timeout, closed, replaced by a newer one) - e.g. to delete a receipt file kept for the undo.</param>
        public static void Offer(string message, Action undo, Action discard = null) => Offered?.Invoke(message, undo, discard);
    }
}