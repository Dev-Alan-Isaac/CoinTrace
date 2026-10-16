using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CoinTrace.WPF.Models;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Owns savings goals and their history (money added / withdrawn).
    ///
    /// Two files, like loans + deposits:
    ///   %AppData%\CoinTrace\savings.json          - the goals
    ///   %AppData%\CoinTrace\savings-entries.json  - every add / withdraw
    ///
    /// A goal's Saved is always recomputed from its entries - never stored -
    /// so the history and the totals can't disagree. Every change is saved
    /// immediately and rolled back in memory if the save fails.
    /// </summary>
    public class SavingsManager
    {
        public const int MaxNameLength = 100;
        public const int MaxNoteLength = 500;

        public static SavingsManager Instance { get; } = new SavingsManager();

        private int _nextGoalId = 1;
        private int _nextEntryId = 1;
        private bool _isLoaded;

        public ObservableCollection<SavingsGoal> Goals { get; } = new ObservableCollection<SavingsGoal>();
        public ObservableCollection<SavingsEntry> Entries { get; } = new ObservableCollection<SavingsEntry>();

        public string GoalsFilePath { get; }
        public string EntriesFilePath { get; }

        public SavingsManager()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"))
        {
        }

        public SavingsManager(string folder)
        {
            if (folder == null) throw new ArgumentNullException(nameof(folder));
            GoalsFilePath = Path.Combine(folder, "savings.json");
            EntriesFilePath = Path.Combine(folder, "savings-entries.json");
        }

        // ================================================================ load / save

        public void EnsureLoaded()
        {
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            _isLoaded = true;

            Goals.Clear();
            Entries.Clear();
            _nextGoalId = 1;
            _nextEntryId = 1;

            // Goals first (entries link to them).
            var goalsResult = JsonDataFile.ReadRecords(GoalsFilePath, "Goals");
            var goals = goalsResult.Records.Select(GoalFromRecord).ToList();
            bool goalIdsRepaired = RepairIds(goals, g => g.Id, (g, id) => g.Id = id);
            foreach (var goal in goals.OrderBy(g => g.Id))
                Goals.Add(goal);
            _nextGoalId = Math.Max(goalsResult.NextId, (Goals.Count == 0 ? 0 : Goals.Max(g => g.Id)) + 1);

            var entriesResult = JsonDataFile.ReadRecords(EntriesFilePath, "Entries");
            var entries = entriesResult.Records.Select(EntryFromRecord).ToList();
            bool entryIdsRepaired = RepairIds(entries, e => e.Id, (e, id) => e.Id = id);
            foreach (var entry in entries.OrderBy(e => e.Date).ThenBy(e => e.Id))
            {
                entry.Goal = FindGoal(entry.GoalId);
                Entries.Add(entry);
            }
            _nextEntryId = Math.Max(entriesResult.NextId, (Entries.Count == 0 ? 0 : Entries.Max(e => e.Id)) + 1);

            RecalculateAll();

            if (goalsResult.Format == JsonDataFile.FileFormat.Legacy || goalIdsRepaired)
                TryUpgrade(GoalsFilePath, SaveGoals);
            if (entriesResult.Format == JsonDataFile.FileFormat.Legacy || entryIdsRepaired)
                TryUpgrade(EntriesFilePath, SaveEntries);
        }

        public void SaveGoals()
            => JsonDataFile.WriteAtomic(GoalsFilePath, new GoalStore { NextId = _nextGoalId, Goals = Goals.ToList() });

        public void SaveEntries()
            => JsonDataFile.WriteAtomic(EntriesFilePath, new EntryStore { NextId = _nextEntryId, Entries = Entries.ToList() });

        private static void TryUpgrade(string path, Action save)
        {
            try
            {
                JsonDataFile.BackUp(path, "before-upgrade");
                save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SavingsManager] Couldn't upgrade {path}: {ex.Message}");
            }
        }

        private static SavingsGoal GoalFromRecord(JObject record) => new SavingsGoal
        {
            Id = JsonDataFile.Int(record, "Id", "GoalId") is int id && id > 0 ? id : 0,
            Name = JsonDataFile.Str(record, "Name", "Title", "Goal"),
            Type = ParseEnum(JsonDataFile.Find(record, "Type", "Category"), SavingsGoalType.Other),
            TargetAmount = JsonDataFile.Dec(record, "TargetAmount", "Target", "Goal", "Amount"),
            TargetDate = JsonDataFile.Date(record, "TargetDate", "Deadline", "DueDate", "By")?.Date,
            CreatedAt = (JsonDataFile.Date(record, "CreatedAt", "StartDate", "Created") ?? DateTime.Today).Date,
            Notes = JsonDataFile.Str(record, "Notes", "Note", "Description")
        };

        private static SavingsEntry EntryFromRecord(JObject record)
        {
            var amount = JsonDataFile.Dec(record, "Amount", "Value");
            var kind = ParseEnum(JsonDataFile.Find(record, "Kind", "Type"), SavingsEntryKind.Deposit);

            // A negative amount from another tool = a withdrawal.
            if (amount < 0m)
            {
                amount = -amount;
                kind = SavingsEntryKind.Withdrawal;
            }

            return new SavingsEntry
            {
                Id = JsonDataFile.Int(record, "Id", "EntryId") is int id && id > 0 ? id : 0,
                GoalId = JsonDataFile.Int(record, "GoalId", "SavingsGoalId") ?? 0,
                Kind = kind,
                Amount = amount,
                Date = (JsonDataFile.Date(record, "Date", "CreatedAt") ?? DateTime.Today).Date,
                Note = JsonDataFile.Str(record, "Note", "Notes", "Description"),
                AccountId = JsonDataFile.Int(record, "AccountId")
            };
        }

        private static T ParseEnum<T>(JToken token, T fallback) where T : struct, Enum
        {
            var number = JsonDataFile.AsInt(token);
            if (number.HasValue)
                return Enum.IsDefined(typeof(T), number.Value) ? (T)Enum.ToObject(typeof(T), number.Value) : fallback;

            var text = JsonDataFile.AsString(token).Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);
            if (text.Equals("withdraw", StringComparison.OrdinalIgnoreCase) && typeof(T) == typeof(SavingsEntryKind))
                return (T)(object)SavingsEntryKind.Withdrawal;
            return Enum.TryParse(text, ignoreCase: true, out T parsed) && Enum.IsDefined(typeof(T), parsed) ? parsed : fallback;
        }

        private static bool RepairIds<T>(List<T> items, Func<T, int> getId, Action<T, int> setId)
        {
            var seen = new HashSet<int>();
            int next = items.Count == 0 ? 1 : Math.Max(1, items.Max(getId) + 1);
            bool changed = false;

            foreach (var item in items)
            {
                if (getId(item) <= 0 || !seen.Add(getId(item)))
                {
                    setId(item, next++);
                    seen.Add(getId(item));
                    changed = true;
                }
            }

            return changed;
        }

        // ================================================================ goals

        public SavingsGoal AddGoal(SavingsGoal details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIf(ValidateGoal(details));

            var goal = new SavingsGoal { Id = _nextGoalId };
            goal.CopyDetailsFrom(NormalizeGoal(details));
            if (details.CreatedAt == default) goal.CreatedAt = DateTime.Today;

            Goals.Add(goal);
            _nextGoalId++;

            try
            {
                SaveGoals();
            }
            catch
            {
                Goals.Remove(goal);
                _nextGoalId--;
                throw;
            }

            return goal;
        }

        public void UpdateGoal(SavingsGoal target, SavingsGoal details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Goals.Contains(target)) throw new InvalidOperationException("That goal no longer exists.");
            ThrowIf(ValidateGoal(details, target));

            var backup = target.Clone();
            var normalized = NormalizeGoal(details);
            normalized.CreatedAt = target.CreatedAt;   // start date stays - it anchors "on track"
            target.CopyDetailsFrom(normalized);

            try
            {
                SaveGoals();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                throw;
            }
        }

        /// <summary>Deletes a goal together with its whole history.</summary>
        public void DeleteGoal(SavingsGoal goal)
        {
            if (goal == null) throw new ArgumentNullException(nameof(goal));

            int index = Goals.IndexOf(goal);
            if (index < 0) return;

            var removedEntries = Entries.Where(e => e.GoalId == goal.Id).ToList();
            foreach (var entry in removedEntries) Entries.Remove(entry);
            Goals.RemoveAt(index);

            try
            {
                SaveEntries();
                SaveGoals();
            }
            catch
            {
                Goals.Insert(index, goal);
                foreach (var entry in removedEntries) Entries.Add(entry);
                TryResaveBoth();
                throw;
            }
        }

        // ================================================================ entries

        public SavingsEntry AddEntry(SavingsEntry details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIf(ValidateEntry(details, editing: null));

            var entry = new SavingsEntry { Id = _nextEntryId };
            entry.CopyDetailsFrom(NormalizeEntry(details));

            Entries.Add(entry);
            _nextEntryId++;
            Recalculate(entry.Goal);

            try
            {
                SaveEntries();
            }
            catch
            {
                Entries.Remove(entry);
                _nextEntryId--;
                Recalculate(entry.Goal);
                throw;
            }

            return entry;
        }

        public void UpdateEntry(SavingsEntry target, SavingsEntry details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Entries.Contains(target)) throw new InvalidOperationException("That entry no longer exists.");
            ThrowIf(ValidateEntry(details, editing: target));

            var backup = target.Clone();
            var oldGoal = target.Goal;
            target.CopyDetailsFrom(NormalizeEntry(details));
            Recalculate(oldGoal);
            Recalculate(target.Goal);

            try
            {
                SaveEntries();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                Recalculate(oldGoal);
                Recalculate(target.Goal);
                throw;
            }
        }

        public void DeleteEntry(SavingsEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            int index = Entries.IndexOf(entry);
            if (index < 0) return;

            // Taking back a deposit can't leave the goal below zero.
            var goal = entry.Goal;
            if (goal != null && entry.Kind == SavingsEntryKind.Deposit && goal.Saved - entry.Amount < 0m)
                throw new InvalidOperationException(
                    $"Removing this would leave {goal.Name} below zero - remove the withdrawals after it first.");

            Entries.RemoveAt(index);
            Recalculate(goal);

            try
            {
                SaveEntries();
            }
            catch
            {
                Entries.Insert(index, entry);
                Recalculate(goal);
                throw;
            }
        }

        // ================================================================ queries

        public SavingsGoal FindGoal(int id) => Goals.FirstOrDefault(g => g.Id == id);

        public IEnumerable<SavingsEntry> EntriesFor(SavingsGoal goal)
            => goal == null ? Enumerable.Empty<SavingsEntry>() : Entries.Where(e => e.GoalId == goal.Id);

        public decimal TotalSaved => Goals.Sum(g => g.Saved);
        public decimal TotalTarget => Goals.Sum(g => g.TargetAmount);

        /// <summary>
        /// What a goal would have saved without <paramref name="editing"/> - the
        /// base a new or edited entry is checked against.
        /// </summary>
        public decimal SavedExcluding(SavingsGoal goal, SavingsEntry editing)
        {
            if (goal == null) return 0m;
            return EntriesFor(goal).Where(e => !ReferenceEquals(e, editing)).Sum(e => e.SignedAmount);
        }

        // ================================================================ validation

        /// <summary>Checks the goal form and says what is wrong (code + values), or <see cref="SavingsError.None"/>.</summary>
        /// <param name="editing">The goal being changed (null for a new one) - an existing past date may stay.</param>
        public SavingsIssue CheckGoal(SavingsGoal details, SavingsGoal editing = null)
        {
            if (details == null) return new SavingsIssue(SavingsError.NothingToSave);
            var name = (details.Name ?? string.Empty).Trim();
            if (name.Length == 0) return new SavingsIssue(SavingsError.NameRequired);
            if (name.Length > MaxNameLength) return new SavingsIssue(SavingsError.NameTooLong, MaxNameLength);
            if (details.TargetAmount <= 0m) return new SavingsIssue(SavingsError.TargetRequired);
            bool keptOldDate = editing != null && editing.TargetDate == details.TargetDate?.Date;
            if (details.TargetDate.HasValue && details.TargetDate.Value.Date < DateTime.Today && !keptOldDate)
                return new SavingsIssue(SavingsError.DatePast);
            if ((details.Notes ?? string.Empty).Trim().Length > MaxNoteLength)
                return new SavingsIssue(SavingsError.NotesTooLong, MaxNoteLength);
            return default;
        }

        /// <summary>Checks the money form and says what is wrong, or <see cref="SavingsError.None"/>.</summary>
        public SavingsIssue CheckEntry(SavingsEntry details, SavingsEntry editing)
        {
            if (details == null) return new SavingsIssue(SavingsError.NothingToSave);
            var goal = FindGoal(details.GoalId);
            if (goal == null) return new SavingsIssue(SavingsError.PickGoal);
            if (details.Amount <= 0m) return new SavingsIssue(SavingsError.AmountRequired);
            if (details.Date == default) return new SavingsIssue(SavingsError.DateMissing);
            if (details.Date.Date > DateTime.Today) return new SavingsIssue(SavingsError.DateFuture);

            // Moving a deposit to another goal mustn't leave the old goal below zero.
            if (editing != null && editing.GoalId != details.GoalId && editing.Kind == SavingsEntryKind.Deposit)
            {
                var oldGoal = FindGoal(editing.GoalId);
                if (oldGoal != null && SavedExcluding(oldGoal, editing) < 0m)
                    return new SavingsIssue(SavingsError.MoveBelowZero, oldGoal.Name);
            }

            if (details.Kind == SavingsEntryKind.Withdrawal)
            {
                var available = SavedExcluding(goal, editing);
                if (details.Amount > available)
                    return available <= 0m
                        ? new SavingsIssue(SavingsError.NothingToWithdraw, goal.Name)
                        : new SavingsIssue(SavingsError.WithdrawAtMost, available, goal.Name);
            }
            else if (editing != null && editing.GoalId == goal.Id && editing.Kind == SavingsEntryKind.Deposit)
            {
                // Lowering a deposit mustn't push the goal below zero (withdrawals already made).
                var withoutThis = SavedExcluding(goal, editing);
                if (withoutThis + details.Amount < 0m)
                    return new SavingsIssue(SavingsError.LessThanWithdrawn);
            }

            if ((details.Note ?? string.Empty).Trim().Length > MaxNoteLength)
                return new SavingsIssue(SavingsError.NoteTooLong, MaxNoteLength);
            return default;
        }

        /// <summary>Developer-facing English text for an issue (used by the exceptions the Add/Update methods throw).</summary>
        public static string Describe(SavingsIssue i)
        {
            switch (i.Error)
            {
                case SavingsError.None: return null;
                case SavingsError.NothingToSave: return "Nothing to save.";
                case SavingsError.NameRequired: return "Give the goal a name, e.g. \"Japan trip\" or \"Emergency fund\".";
                case SavingsError.NameTooLong: return $"Name can be at most {i.Arg1} characters.";
                case SavingsError.TargetRequired: return "Target amount must be more than 0.";
                case SavingsError.DatePast: return "The target date can't be in the past.";
                case SavingsError.NotesTooLong: return $"Notes can be at most {i.Arg1} characters.";
                case SavingsError.PickGoal: return "Pick a goal.";
                case SavingsError.AmountRequired: return "Amount must be more than 0.";
                case SavingsError.DateMissing: return "Pick the date.";
                case SavingsError.DateFuture: return "The date can't be in the future.";
                case SavingsError.MoveBelowZero: return $"Moving this would leave {i.Arg1} below zero (money was already withdrawn from it).";
                case SavingsError.NothingToWithdraw: return $"There's nothing saved in {i.Arg1} to withdraw.";
                case SavingsError.WithdrawAtMost: return $"You can withdraw at most {((decimal)i.Arg1).ToMoney()} from {i.Arg2}.";
                case SavingsError.LessThanWithdrawn: return "That's less than has already been withdrawn from this goal.";
                case SavingsError.NoteTooLong: return $"Note can be at most {i.Arg1} characters.";
                default: return "Invalid.";
            }
        }

        public string ValidateGoal(SavingsGoal details, SavingsGoal editing = null) => Describe(CheckGoal(details, editing));

        public string ValidateEntry(SavingsEntry details, SavingsEntry editing) => Describe(CheckEntry(details, editing));

        // ================================================================ find / summary / export

        /// <summary>Does <paramref name="goal"/> pass the Find choices? (The goals grid's filter.)</summary>
        public static bool Matches(SavingsGoal goal, SavingsFilter filter)
        {
            if (goal == null) return false;
            filter ??= SavingsFilter.None;

            switch (filter.Status)
            {
                case SavingsStatusFilter.StillSaving when goal.IsReached: return false;
                case SavingsStatusFilter.OnTrack when goal.Status != SavingsGoalStatus.OnTrack: return false;
                case SavingsStatusFilter.Behind when goal.Status != SavingsGoalStatus.Behind: return false;
                case SavingsStatusFilter.Missed when goal.Status != SavingsGoalStatus.Missed: return false;
                case SavingsStatusFilter.NoDeadline when goal.Status != SavingsGoalStatus.NoDeadline: return false;
                case SavingsStatusFilter.Reached when !goal.IsReached: return false;
            }

            var search = filter.Text?.Trim();
            if (string.IsNullOrEmpty(search)) return true;
            static bool Has(string text, string find) => text != null && text.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(goal.Name, search) || Has(goal.TypeLabel, search) || Has(goal.Notes, search) || Has(goal.DisplayId, search);
        }

        /// <summary>Footer numbers over the goals shown.</summary>
        public SavingsSummary Summarize(IReadOnlyCollection<SavingsGoal> visible)
        {
            decimal target = visible.Sum(g => g.TargetAmount);
            decimal saved = visible.Sum(g => g.Saved);
            return new SavingsSummary(Goals.Count, visible.Count, target, saved, visible.Sum(g => g.Remaining),
                visible.Count(g => g.IsReached), target <= 0m ? 0 : (double)Math.Min(100m, saved / target * 100m));
        }

        /// <summary>The goals grid plus their history as an export document; <paramref name="text"/> translates a <c>Str_Savings_*</c> key.</summary>
        public ExportDocument BuildExport(IReadOnlyList<SavingsGoal> goals, Func<string, string> text)
        {
            var document = new ExportDocument
            {
                Title = text("Str_Savings_ExportTitle"),
                Subtitle = CoinTrace.WPF.View.ExportHelper.ShownText(goals.Count, Goals.Count, text("Str_Savings_ExportNoun"))
            };

            var table = document.AddSection(text("Str_Savings_ExportGoals"));
            table.AddColumn(text("Str_Savings_ExpGoal"), ExportKind.Text, 1.6)
                 .AddColumn(text("Str_Savings_ExpType"), ExportKind.Text, 1)
                 .AddColumn(text("Str_Savings_ExpTarget"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Savings_ExpSaved"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Savings_ExpLeft"), ExportKind.Money, 1.1)
                 .AddColumn(text("Str_Savings_ExpProgress"), ExportKind.Percent, 0.8)
                 .AddColumn(text("Str_Savings_ExpTargetDate"), ExportKind.Date, 0.9)
                 .AddColumn(text("Str_Savings_ExpStatus"), ExportKind.Text, 0.9);
            foreach (var g in goals)
                table.AddRow(g.Name, g.TypeLabel, g.TargetAmount, g.Saved, g.Remaining, g.Percent, g.TargetDate, g.StatusLabel);
            table.Totals = new object[]
            {
                text("Str_Savings_ExportTotal"), null, goals.Sum(g => g.TargetAmount), goals.Sum(g => g.Saved), goals.Sum(g => g.Remaining), null, null, null
            };

            // Every deposit / withdrawal for the goals above, newest first.
            var goalIds = new HashSet<int>(goals.Select(g => g.Id));
            var entries = Entries.Where(en => goalIds.Contains(en.GoalId))
                                 .OrderByDescending(en => en.Date).ThenByDescending(en => en.Id).ToList();
            var history = document.AddSection(text("Str_Savings_ExportHistory"));
            history.AddColumn(text("Str_Savings_ExpId"), ExportKind.Text, 0.6)
                   .AddColumn(text("Str_Savings_ExpDate"), ExportKind.Date, 0.9)
                   .AddColumn(text("Str_Savings_ExpGoal"), ExportKind.Text, 1.6)
                   .AddColumn(text("Str_Savings_ExpType"), ExportKind.Text, 0.8)
                   .AddColumn(text("Str_Savings_ExpAmount"), ExportKind.Money, 1.1)
                   .AddColumn(text("Str_Savings_ExpNote"), ExportKind.Text, 2.4);
            foreach (var en in entries)
                history.AddRow(en.DisplayId, en.Date, en.Goal?.Name ?? string.Empty, en.KindLabel, en.SignedAmount, en.Note);
            history.Totals = new object[] { null, null, text("Str_Savings_ExportNet"), null, entries.Sum(en => en.SignedAmount), null };
            return document;
        }

        private static void ThrowIf(string error)
        {
            if (error != null) throw new ArgumentException(error);
        }

        // ================================================================ helpers

        private void RecalculateAll()
        {
            foreach (var goal in Goals) Recalculate(goal);
        }

        private void Recalculate(SavingsGoal goal)
        {
            if (goal == null) return;
            goal.Saved = EntriesFor(goal).Sum(e => e.SignedAmount);
        }

        private static SavingsGoal NormalizeGoal(SavingsGoal details) => new SavingsGoal
        {
            Name = (details.Name ?? string.Empty).Trim(),
            Type = details.Type,
            TargetAmount = Math.Round(details.TargetAmount, 2),
            TargetDate = details.TargetDate?.Date,
            CreatedAt = details.CreatedAt == default ? DateTime.Today : details.CreatedAt.Date,
            Notes = (details.Notes ?? string.Empty).Trim()
        };

        private SavingsEntry NormalizeEntry(SavingsEntry details) => new SavingsEntry
        {
            GoalId = details.GoalId,
            Goal = FindGoal(details.GoalId),
            Kind = details.Kind,
            Amount = Math.Round(details.Amount, 2),
            Date = details.Date.Date,
            Note = (details.Note ?? string.Empty).Trim(),
            AccountId = details.AccountId
        };

        private void TryResaveBoth()
        {
            try { SaveEntries(); SaveGoals(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[SavingsManager] Re-save after rollback failed: {ex.Message}"); }
        }

        private class GoalStore
        {
            public int NextId { get; set; } = 1;
            public List<SavingsGoal> Goals { get; set; } = new List<SavingsGoal>();
        }

        private class EntryStore
        {
            public int NextId { get; set; } = 1;
            public List<SavingsEntry> Entries { get; set; } = new List<SavingsEntry>();
        }
    }
}
