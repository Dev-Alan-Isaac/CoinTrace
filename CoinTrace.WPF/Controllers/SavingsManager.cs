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

        /// <param name="editing">The goal being changed (null for a new one) - an existing past date may stay.</param>
        public string ValidateGoal(SavingsGoal details, SavingsGoal editing = null)
        {
            if (details == null) return "Nothing to save.";
            var name = (details.Name ?? string.Empty).Trim();
            if (name.Length == 0) return "Give the goal a name, e.g. \"Japan trip\" or \"Emergency fund\".";
            if (name.Length > MaxNameLength) return $"Name can be at most {MaxNameLength} characters.";
            if (details.TargetAmount <= 0m) return "Target amount must be more than 0.";
            bool keptOldDate = editing != null && editing.TargetDate == details.TargetDate?.Date;
            if (details.TargetDate.HasValue && details.TargetDate.Value.Date < DateTime.Today && !keptOldDate)
                return "The target date can't be in the past.";
            if ((details.Notes ?? string.Empty).Trim().Length > MaxNoteLength)
                return $"Notes can be at most {MaxNoteLength} characters.";
            return null;
        }

        public string ValidateEntry(SavingsEntry details, SavingsEntry editing)
        {
            if (details == null) return "Nothing to save.";
            var goal = FindGoal(details.GoalId);
            if (goal == null) return "Pick a goal.";
            if (details.Amount <= 0m) return "Amount must be more than 0.";
            if (details.Date == default) return "Pick the date.";
            if (details.Date.Date > DateTime.Today) return "The date can't be in the future.";

            // Moving a deposit to another goal mustn't leave the old goal below zero.
            if (editing != null && editing.GoalId != details.GoalId && editing.Kind == SavingsEntryKind.Deposit)
            {
                var oldGoal = FindGoal(editing.GoalId);
                if (oldGoal != null && SavedExcluding(oldGoal, editing) < 0m)
                    return $"Moving this would leave {oldGoal.Name} below zero (money was already withdrawn from it).";
            }

            if (details.Kind == SavingsEntryKind.Withdrawal)
            {
                var available = SavedExcluding(goal, editing);
                if (details.Amount > available)
                    return available <= 0m
                        ? $"There's nothing saved in {goal.Name} to withdraw."
                        : $"You can withdraw at most {available.ToMoney()} from {goal.Name}.";
            }
            else if (editing != null && editing.GoalId == goal.Id && editing.Kind == SavingsEntryKind.Deposit)
            {
                // Lowering a deposit mustn't push the goal below zero (withdrawals already made).
                var withoutThis = SavedExcluding(goal, editing);
                if (withoutThis + details.Amount < 0m)
                    return "That's less than has already been withdrawn from this goal.";
            }

            if ((details.Note ?? string.Empty).Trim().Length > MaxNoteLength)
                return $"Note can be at most {MaxNoteLength} characters.";
            return null;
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
