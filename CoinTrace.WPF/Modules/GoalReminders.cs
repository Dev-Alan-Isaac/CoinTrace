using System.Globalization;
using System.IO;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Reminders about the savings goals, shown through <see cref="Reminders"/> (so they also follow its on/off switch). Checked a few seconds after the
/// app starts and every half hour. Settings and what was already reminded are kept in %AppData%\CoinTrace\goalreminders.json.
/// </summary>
public static class GoalReminders
{
    public static readonly int[] DaysBeforeChoices = [3, 7, 14, 30, 60];
    public static readonly int[] RepeatChoices = [0, 1, 3, 7, 14, 30];   // 0 = only once

    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "goalreminders.json");

    private sealed class Data
    {
        public bool Enabled { get; set; } = true;
        public int DaysBefore { get; set; } = 14;
        public int RepeatEvery { get; set; } = 7;
        public Dictionary<string, string> Sent { get; set; } = [];
    }

    private const int MaxShownAtOnce = 3;
    private static readonly object Gate = new();
    private static Data? _data;
    private static Timer? _timer;

    public static bool Enabled { get => Current.Enabled; set { Current.Enabled = value; Save(); } }

    public static int DaysBefore
    {
        get => Current.DaysBefore;
        set { Current.DaysBefore = DaysBeforeChoices.Contains(value) ? value : 14; Save(); }
    }

    public static int RepeatEvery
    {
        get => Current.RepeatEvery;
        set { Current.RepeatEvery = RepeatChoices.Contains(value) ? value : 7; Save(); }
    }

    /// <summary>Starts the checks: the first one soon after the app starts, then every half hour.</summary>
    public static void Start()
    {
        _timer ??= new Timer(_ => Check(force: false), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(30));
    }

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// Looks at the goals and shows what needs a reminder. <paramref name="force"/> (the "Check now" button) ignores what was already reminded and the on/off
    /// switches, and does not remember anything. Returns how many goals needed a reminder.
    /// </summary>
    public static int Check(bool force)
    {
        try
        {
            lock (Gate)
            {
                if (!force && (!Enabled || !Reminders.Enabled)) return 0;
                var goals = GoalStore.Instance;
                var balances = AccountLedger.CurrentBalances();
                if (goals.LoadError != null || balances == null) return 0;

                var today = DateOnly.FromDateTime(DateTime.Today);
                var sent = force ? [] : ParseSent();
                var notices = GoalReminderPlanner.Plan(goals.All, id => balances.TryGetValue(id, out var v) ? v : null,
                    (g, v) => Preferences.SymbolOf(g.Currency) + v.ToString("N2", CultureInfo.CurrentUICulture), today, DaysBefore, RepeatEvery, sent);
                if (notices.Count == 0) return 0;

                // a few are shown one by one; the rest in one notification, so a busy day does not flood the screen
                var single = notices.Take(notices.Count <= MaxShownAtOnce ? notices.Count : MaxShownAtOnce - 1).ToList();
                var rest = notices.Skip(single.Count).ToList();
                bool shownAll = true;
                foreach (var n in single)
                    if (Show(n.TitleKey, Loc.F(n.TextKey, n.Args))) Remember(n.StateKey, today, force); else shownAll = false;
                if (rest.Count > 0)
                {
                    if (Show("Str_GoalRem_TitleMany", Loc.F("Str_GoalRem_Many", rest.Count)))
                        foreach (var n in rest) Remember(n.StateKey, today, force);
                    else shownAll = false;
                }
                if (!force && shownAll) Prune(today);
                if (!force) Save();
                return notices.Count;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return 0;   // a reminder that cannot be worked out is not worth an error: the next check tries again
        }
    }

    private static bool Show(string titleKey, string body) => Reminders.Show(Loc.T(titleKey), body);

    private static void Remember(string key, DateOnly today, bool force)
    {
        if (!force) Current.Sent[key] = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static Dictionary<string, DateOnly> ParseSent()
    {
        var result = new Dictionary<string, DateOnly>();
        foreach (var (k, v) in Current.Sent)
            if (DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) result[k] = d;
        return result;
    }

    /// <summary>Forgets reminders older than 120 days, so the file does not grow for ever.</summary>
    private static void Prune(DateOnly today)
    {
        foreach (var (k, v) in Current.Sent.ToList())
            if (!DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || today.DayNumber - d.DayNumber > 120)
                Current.Sent.Remove(k);
    }

    private static Data Current
    {
        get
        {
            if (_data != null) return _data;
            try
            {
                if (File.Exists(SettingsFile) && JsonSerializer.Deserialize<Data>(File.ReadAllText(SettingsFile)) is { } d)
                {
                    if (!DaysBeforeChoices.Contains(d.DaysBefore)) d.DaysBefore = 14;
                    if (!RepeatChoices.Contains(d.RepeatEvery)) d.RepeatEvery = 7;
                    d.Sent ??= [];
                    return _data = d;
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
            return _data = new Data();
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Current));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
