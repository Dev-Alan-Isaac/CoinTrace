using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Modules;

/// <summary>The dates of a payday. A payday on a Saturday or Sunday is paid the Friday before.</summary>
public static class PaySchedule
{
    /// <summary>One payday: <c>Date</c> is the one on the calendar (15th...), <c>Paid</c> the day the money arrives.</summary>
    public readonly record struct Day(DateOnly Date, DateOnly Paid);

    public static DateOnly Workday(DateOnly date) => date.DayOfWeek switch
    {
        DayOfWeek.Saturday => date.AddDays(-1),
        DayOfWeek.Sunday => date.AddDays(-2),
        _ => date,
    };

    /// <summary>The paydays that have arrived and were neither confirmed nor skipped, oldest first.</summary>
    public static List<Day> Pending(Payday payday, DateOnly today)
        => Days(payday).TakeWhile(d => d.Paid <= today).Where(d => d.Date > (payday.Handled ?? DateOnly.MinValue)).ToList();

    /// <summary>The first payday still to come.</summary>
    public static Day Next(Payday payday, DateOnly today) => Days(payday).First(d => d.Paid > today);

    /// <summary>Every payday from the start, without end.</summary>
    private static IEnumerable<Day> Days(Payday p)
    {
        foreach (var date in Dates(p))
            yield return new Day(date, Workday(date));
    }

    private static IEnumerable<DateOnly> Dates(Payday p)
    {
        if (p.Repeat is PayRepeat.Weekly or PayRepeat.EveryTwoWeeks)
        {
            for (var date = p.Start; ; date = date.AddDays(p.Repeat == PayRepeat.Weekly ? 7 : 14))
                yield return date;
        }

        int[] days = p.Repeat == PayRepeat.Monthly ? [p.Start.Day] : [Math.Min(p.Day1, p.Day2), Math.Max(p.Day1, p.Day2)];
        for (var month = new DateOnly(p.Start.Year, p.Start.Month, 1); ; month = month.AddMonths(1))
        {
            // a day the month does not have (the 30th of February) is its last day
            foreach (var date in days.Select(d => new DateOnly(month.Year, month.Month, Math.Min(d, DateTime.DaysInMonth(month.Year, month.Month)))).Distinct())
                if (date >= p.Start)
                    yield return date;
        }
    }
}
