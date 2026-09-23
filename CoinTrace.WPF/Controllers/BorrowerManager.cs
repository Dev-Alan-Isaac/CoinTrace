using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoinTrace.WPF.Models;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Owns the borrower list: loading, adding, editing, deleting and saving.
    /// The view binds straight to <see cref="Borrowers"/>; every change is
    /// written to disk immediately, and rolled back in memory if that write
    /// fails, so the grid never shows something that isn't actually saved.
    ///
    /// Storage: %AppData%\CoinTrace\borrowers.json
    /// </summary>
    public class BorrowerManager
    {
        public const int MaxNameLength = 100;

        /// <summary>
        /// The one list every page shares. BorrowerView and LoansView both use
        /// this, so a borrower registered on one page is immediately
        /// pickable on the other, with no reload and no second copy.
        /// </summary>
        public static BorrowerManager Instance { get; } = new BorrowerManager();

        private bool _isLoaded;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        // Next ID is persisted (not derived from Max(Id)+1) so a deleted
        // borrower's ID is never handed out again to someone else.
        private int _nextId = 1;

        public ObservableCollection<Borrower> Borrowers { get; } = new ObservableCollection<Borrower>();

        public string FilePath { get; }

        public BorrowerManager()
            : this(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "CoinTrace",
                "borrowers.json"))
        {
        }

        public BorrowerManager(string filePath)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        }

        // ---------------------------------------------------------------- load / save

        /// <summary>Loads from disk the first time only; later calls are no-ops.</summary>
        public void EnsureLoaded()
        {
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            // Marked loaded even if reading fails, so a broken file isn't
            // re-read (and re-reported) on every page switch.
            _isLoaded = true;

            Borrowers.Clear();
            _nextId = 1;

            if (!File.Exists(FilePath))
                return;

            var json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json))
                return;

            var store = JsonSerializer.Deserialize<BorrowerStore>(json, JsonOptions) ?? new BorrowerStore();

            foreach (var borrower in store.Borrowers.OrderBy(b => b.Id))
                Borrowers.Add(borrower);

            int maxId = Borrowers.Count == 0 ? 0 : Borrowers.Max(b => b.Id);
            _nextId = Math.Max(store.NextId, maxId + 1);
        }

        public void Save()
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var store = new BorrowerStore
            {
                NextId = _nextId,
                Borrowers = Borrowers.ToList()
            };

            // Write to a temp file first, then swap it in - a crash mid-write
            // can't leave a half-written borrowers.json behind.
            var tempPath = FilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(store, JsonOptions));
            File.Move(tempPath, FilePath, true);
        }

        // ---------------------------------------------------------------- CRUD

        /// <summary>Adds a new borrower built from <paramref name="details"/> and saves.</summary>
        public Borrower Add(Borrower details)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIfInvalid(details.Name);

            var borrower = new Borrower
            {
                Id = _nextId,
                CreatedAt = DateTime.Now
            };
            borrower.CopyDetailsFrom(Normalize(details));

            Borrowers.Add(borrower);
            _nextId++;

            try
            {
                Save();
            }
            catch
            {
                Borrowers.Remove(borrower);
                _nextId--;
                throw;
            }

            return borrower;
        }

        /// <summary>Copies <paramref name="details"/> onto an existing borrower and saves.</summary>
        public void Update(Borrower target, Borrower details)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Borrowers.Contains(target))
                throw new InvalidOperationException("That borrower no longer exists.");
            ThrowIfInvalid(details.Name);

            var backup = target.Clone();
            target.CopyDetailsFrom(Normalize(details));

            try
            {
                Save();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                throw;
            }
        }

        public void Delete(Borrower borrower)
        {
            if (borrower == null) throw new ArgumentNullException(nameof(borrower));

            int index = Borrowers.IndexOf(borrower);
            if (index < 0) return;

            Borrowers.RemoveAt(index);

            try
            {
                Save();
            }
            catch
            {
                Borrowers.Insert(index, borrower);
                throw;
            }
        }

        // ---------------------------------------------------------------- queries / validation

        public int CountByStatus(BorrowerStatus status) => Borrowers.Count(b => b.Status == status);

        public Borrower FindById(int id) => Borrowers.FirstOrDefault(b => b.Id == id);

        /// <summary>
        /// Returns a user-facing error message, or null when the name is OK.
        /// Used by the dialog to enable/disable its confirm button live.
        /// </summary>
        public static string ValidateName(string name)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
                return "Name is required.";
            if (trimmed.Length > MaxNameLength)
                return $"Name can be at most {MaxNameLength} characters.";
            return null;
        }

        /// <summary>
        /// Soft check (not enforced): another borrower already uses this name.
        /// Two real people can share a name, so the dialog only warns.
        /// </summary>
        public bool HasDuplicateName(string name, Borrower exclude = null)
        {
            var trimmed = (name ?? string.Empty).Trim();
            return Borrowers.Any(b => !ReferenceEquals(b, exclude)
                && string.Equals(b.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        private static void ThrowIfInvalid(string name)
        {
            var error = ValidateName(name);
            if (error != null)
                throw new ArgumentException(error, nameof(name));
        }

        private static Borrower Normalize(Borrower details) => new Borrower
        {
            Name = (details.Name ?? string.Empty).Trim(),
            Address = (details.Address ?? string.Empty).Trim(),
            Contact = (details.Contact ?? string.Empty).Trim(),
            Status = details.Status,
            Notes = (details.Notes ?? string.Empty).Trim()
        };

        /// <summary>On-disk shape of borrowers.json.</summary>
        private class BorrowerStore
        {
            public int NextId { get; set; } = 1;
            public List<Borrower> Borrowers { get; set; } = new List<Borrower>();
        }
    }
}
