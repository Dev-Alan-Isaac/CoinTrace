using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>One reminder to show: which goal and moment it is about (<see cref="StateKey"/>, to not repeat it), and its texts.</summary>
public sealed record GoalNotice(string StateKey, string TitleKey, string TextKey, object[] Args);

/// <summary>
/// Works out which goals need a reminder today (it only decides, <see cref="GoalReminders"/> shows them). Only goals with a target date.
///   Date near (within <c>daysBefore</c> days) and not reached: once.
///   Behind, or the date passed: when it first is, and again every <c>repeatEvery</c> days (0 = never again).
/// </summary>
public static class GoalReminderPlanner
{
    public static List<GoalNotice> Plan(IEnumerable<Goal> goals, Func<string, decimal?> balanceOf, Func<Goal, decimal, string> money,
        DateOnly today, int daysBefore, int repeatEvery, IReadOnlyDictionary<string, DateOnly> sent)
    {
        var result = new List<GoalNotice>();
        foreach (var goal in goals.Where(g => g.TargetDate != null).OrderBy(g => g.TargetDate))
        {
            var status = GoalProgress.Of(goal, balanceOf(goal.AccountId), today);
            if (status.State is GoalState.Reached or GoalState.NoAccount) continue;
            var end = goal.TargetDate!.Value;
            int days = end.DayNumber - today.DayNumber;
            string left = money(goal, status.Remaining);

            string soon = $"s|{goal.Id}|{end:yyyyMMdd}";
            if (days >= 0 && days <= daysBefore && !sent.ContainsKey(soon))
            {
                string when = days == 0 ? Loc.T("Str_Rem_Today") : Loc.F("Str_Rem_InDays", days);
                result.Add(new(soon, "Str_GoalRem_TitleSoon", "Str_GoalRem_Soon", [goal.Name, when, left, status.Percent]));
                continue;
            }
            if (status.State is not (GoalState.Behind or GoalState.Overdue)) continue;
            bool overdue = status.State == GoalState.Overdue;
            string key = $"{(overdue ? "o" : "b")}|{goal.Id}|{end:yyyyMMdd}";
            if (sent.TryGetValue(key, out var last) && (repeatEvery <= 0 || today.DayNumber - last.DayNumber < repeatEvery)) continue;
            result.Add(overdue
                ? new(key, "Str_GoalRem_TitleOverdue", "Str_GoalRem_Overdue", [goal.Name, -days, left, status.Percent])
                : new(key, "Str_GoalRem_TitleBehind", "Str_GoalRem_Behind", [goal.Name, money(goal, status.PerMonth ?? status.Remaining), left, status.Percent]));
        }
        return result;
    }
}
