using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

public enum GoalState
{
    /// <summary>The account has the target amount or more.</summary>
    Reached,

    /// <summary>The target date has passed and it was not reached.</summary>
    Overdue,

    /// <summary>More than 10% short of where a steady saving would be today.</summary>
    Behind,

    OnTrack,

    /// <summary>No target date, so there is nothing to be late for.</summary>
    NoDate,

    /// <summary>Its account no longer exists.</summary>
    NoAccount,
}

/// <param name="PerMonth">What has to be added each month to get there in time; null when there is no date, it passed, or it is reached.</param>
public readonly record struct GoalStatus(decimal Saved, decimal Remaining, int Percent, GoalState State, decimal? PerMonth);

public static class GoalProgress
{
    public const decimal Tolerance = 0.10m;

    public static GoalStatus Of(Goal goal, decimal? balance, DateOnly today)
    {
        if (balance is not { } saved) return new(0, goal.Target, 0, GoalState.NoAccount, null);
        decimal remaining = Math.Max(0, goal.Target - saved);
        int percent = (int)Math.Clamp(Math.Floor(saved / goal.Target * 100), 0, 100);
        if (remaining == 0) return new(saved, 0, 100, GoalState.Reached, null);
        if (goal.TargetDate is not { } end) return new(saved, remaining, percent, GoalState.NoDate, null);
        if (end < today) return new(saved, remaining, percent, GoalState.Overdue, null);

        // a steady saving goes from what there was at the start to the target on the target date
        int total = end.DayNumber - goal.Start.DayNumber, passed = Math.Clamp(today.DayNumber - goal.Start.DayNumber, 0, Math.Max(0, total));
        bool alreadyThere = goal.StartBalance >= goal.Target;   // reached from the start and spent since: it should still be there
        decimal climb = alreadyThere ? goal.Target : goal.Target - goal.StartBalance;
        decimal expected = alreadyThere || total <= 0 ? goal.Target : goal.StartBalance + climb * passed / total;
        var state = saved < expected - climb * Tolerance ? GoalState.Behind : GoalState.OnTrack;

        // months still to come, counting a started one, at least one
        int months = (end.Year - today.Year) * 12 + end.Month - today.Month + (end.Day > today.Day ? 1 : 0);
        return new(saved, remaining, percent, state, Math.Round(remaining / Math.Max(1, months), 2, MidpointRounding.AwayFromZero));
    }
}
