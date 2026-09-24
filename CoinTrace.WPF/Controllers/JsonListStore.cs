using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// The load / save / rollback plumbing every data file shares, for the newer
    /// managers (income, accounts, debts). Same rules as the older managers:
    ///   - the file is { "NextId": n, "&lt;ListName&gt;": [ ... ] }
    ///   - records are read one field at a time (tolerant of older / hand-edited files)
    ///   - IDs are repaired if missing or duplicated; a deleted ID is never reused
    ///   - every change is saved at once; if saving fails, memory is put back
    /// </summary>
    public sealed class JsonListStore<T> where T : class
    {
        private readonly string _listName;
        private readonly Func<JObject, T> _fromRecord;
        private readonly Func<T, int> _getId;
        private readonly Action<T, int> _setId;
        private int _nextId = 1;

        public ObservableCollection<T> Items { get; } = new ObservableCollection<T>();
        public string FilePath { get; }
        public bool IsLoaded { get; private set; }

        public JsonListStore(string filePath, string listName, Func<JObject, T> fromRecord, Func<T, int> getId, Action<T, int> setId)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            _listName = listName;
            _fromRecord = fromRecord;
            _getId = getId;
            _setId = setId;
        }

        public void EnsureLoaded()
        {
            if (!IsLoaded) Load();
        }

        public void Load()
        {
            IsLoaded = true;
            Items.Clear();
            _nextId = 1;

            var result = JsonDataFile.ReadRecords(FilePath, _listName);
            if (result.Format == JsonDataFile.FileFormat.Missing) return;

            var loaded = result.Records.Select(_fromRecord).Where(x => x != null).ToList();

            // Missing / duplicate IDs get fresh numbers.
            var seen = new HashSet<int>();
            int next = loaded.Count == 0 ? 1 : Math.Max(1, loaded.Max(_getId) + 1);
            bool repaired = false;
            foreach (var item in loaded)
            {
                int id = _getId(item);
                if (id <= 0 || !seen.Add(id))
                {
                    _setId(item, next);
                    seen.Add(next++);
                    repaired = true;
                }
            }

            foreach (var item in loaded.OrderBy(_getId))
                Items.Add(item);

            _nextId = Math.Max(result.NextId, (Items.Count == 0 ? 0 : Items.Max(_getId)) + 1);

            if (result.Format == JsonDataFile.FileFormat.Legacy || repaired)
            {
                try
                {
                    JsonDataFile.BackUp(FilePath, "before-upgrade");
                    Save();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[JsonListStore] Couldn't upgrade {FilePath}: {ex.Message}");
                }
            }
        }

        public void Save()
        {
            JsonDataFile.WriteAtomic(FilePath, new Dictionary<string, object>
            {
                ["NextId"] = _nextId,
                [_listName] = Items.ToList()
            });
        }

        /// <summary>Gives <paramref name="item"/> the next ID, adds it and saves (undone if saving fails).</summary>
        public T Add(T item)
        {
            _setId(item, _nextId);
            Items.Add(item);
            _nextId++;
            try
            {
                Save();
            }
            catch
            {
                Items.Remove(item);
                _nextId--;
                throw;
            }
            return item;
        }

        /// <summary>Runs <paramref name="change"/>, saves, and runs <paramref name="undo"/> if saving fails.</summary>
        public void Commit(Action change, Action undo)
        {
            change();
            try
            {
                Save();
            }
            catch
            {
                undo();
                throw;
            }
        }

        public void Remove(T item)
        {
            int index = Items.IndexOf(item);
            if (index < 0) return;
            Items.RemoveAt(index);
            try
            {
                Save();
            }
            catch
            {
                Items.Insert(index, item);
                throw;
            }
        }

        public T Find(int id) => id <= 0 ? null : Items.FirstOrDefault(x => _getId(x) == id);
    }

    /// <summary>Small tolerant parsers shared by the newer managers.</summary>
    internal static class RecordParse
    {
        /// <summary>Enum by name ("SideJob", "side job", "side_job") or number; fallback if unknown.</summary>
        public static TEnum Enum<TEnum>(JToken token, TEnum fallback) where TEnum : struct, System.Enum
        {
            var number = JsonDataFile.AsInt(token);
            if (number.HasValue)
                return System.Enum.IsDefined(typeof(TEnum), number.Value) ? (TEnum)System.Enum.ToObject(typeof(TEnum), number.Value) : fallback;

            var text = JsonDataFile.AsString(token).Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);
            return System.Enum.TryParse(text, ignoreCase: true, out TEnum parsed) && System.Enum.IsDefined(typeof(TEnum), parsed) ? parsed : fallback;
        }

        public static int? PositiveInt(JObject record, params string[] names)
            => JsonDataFile.Int(record, names) is int v && v > 0 ? v : (int?)null;
    }
}
