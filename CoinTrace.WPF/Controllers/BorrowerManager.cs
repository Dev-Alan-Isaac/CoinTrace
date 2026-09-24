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

            // Raw records first (never fails on a field's type), then built into
            // Borrowers one field at a time. If the file isn't JSON at all this
            // throws AFTER copying it to a backup, so the empty list we're left
            // with can't overwrite anyone's data.
            var result = JsonDataFile.ReadRecords(FilePath, "Borrowers");
            if (result.Format == JsonDataFile.FileFormat.Missing)
                return;

            var loaded = result.Records.Select(FromRecord).ToList();

            // GUID/text IDs from an old file come through as Id 0 (with the old
            // value kept in LegacyId) and get fresh numbers here, in file order.
            bool idsRepaired = RepairIds(loaded);

            foreach (var borrower in loaded.OrderBy(b => b.Id))
                Borrowers.Add(borrower);

            int maxId = Borrowers.Count == 0 ? 0 : Borrowers.Max(b => b.Id);
            _nextId = Math.Max(result.NextId, maxId + 1);

            // Old format, text IDs or broken IDs: rewrite once in the current format.
            if (result.Format == JsonDataFile.FileFormat.Legacy || idsRepaired)
                UpgradeFile();
        }

        /// <summary>
        /// Builds a Borrower from one raw record, accepting the field names an
        /// older version (or another tool) may have used. Never throws - a
        /// missing or unreadable field just keeps its default.
        /// </summary>
        private static Borrower FromRecord(JObject record)
        {
            var borrower = new Borrower
            {
                Name = JsonDataFile.Str(record, "Name", "FullName", "BorrowerName", "ClientName", "CustomerName"),
                Address = JsonDataFile.Str(record, "Address", "HomeAddress", "Location"),
                Contact = JsonDataFile.Str(record, "Contact", "ContactNumber", "Phone", "PhoneNumber", "Mobile", "MobileNumber", "Email"),
                Status = ParseStatus(JsonDataFile.Find(record, "Status", "State")),
                Notes = JsonDataFile.Str(record, "Notes", "Note", "Remarks", "Comment", "Comments", "Description"),
                CreatedAt = JsonDataFile.Date(record, "CreatedAt", "DateCreated", "Created", "DateAdded", "RegisteredAt", "DateRegistered")
                            ?? DateTime.Now
            };

            // "First"/"Last" name split, if there was no single name field.
            if (borrower.Name.Length == 0)
                borrower.Name = $"{JsonDataFile.Str(record, "FirstName", "GivenName")} {JsonDataFile.Str(record, "LastName", "Surname", "FamilyName")}".Trim();

            // Id: a whole number is used as-is. Anything else (a GUID like
            // "3f2b8c1e-...") is kept as LegacyId and replaced by a number in
            // RepairIds, so loans that still point at the GUID can be matched.
            var idToken = JsonDataFile.Find(record, "Id", "BorrowerId");
            var numericId = JsonDataFile.AsInt(idToken);
            if (numericId > 0)
                borrower.Id = numericId.Value;
            else if (idToken != null)
                borrower.LegacyId = JsonDataFile.AsString(idToken);

            // Current-format files carry LegacyId themselves once upgraded.
            var savedLegacyId = JsonDataFile.Str(record, "LegacyId");
            if (savedLegacyId.Length > 0)
                borrower.LegacyId = savedLegacyId;

            return borrower;
        }

        /// <summary>"Active"/"active"/0, plus common synonyms from other versions; anything unknown = Active.</summary>
        private static BorrowerStatus ParseStatus(JToken token)
        {
            var number = JsonDataFile.AsInt(token);
            if (number.HasValue)
                return Enum.IsDefined(typeof(BorrowerStatus), number.Value) ? (BorrowerStatus)number.Value : BorrowerStatus.Active;

            var text = JsonDataFile.AsString(token);
            if (Enum.TryParse(text, ignoreCase: true, out BorrowerStatus parsed) && Enum.IsDefined(typeof(BorrowerStatus), parsed))
                return parsed;

            switch (text.Trim().ToLowerInvariant())
            {
                case "late":
                case "delinquent":
                case "pastdue":
                case "past due":
                    return BorrowerStatus.Overdue;
                case "paid":
                case "cleared":
                case "closed":
                case "completed":
                case "done":
                    return BorrowerStatus.Settled;
                case "disabled":
                case "archived":
                case "blocked":
                    return BorrowerStatus.Inactive;
                default:
                    return BorrowerStatus.Active;
            }
        }

        /// <summary>
        /// Gives a proper ID to any borrower whose ID is missing (0), negative
        /// or already used by someone else. Returns true if anything changed.
        /// </summary>
        private static bool RepairIds(List<Borrower> borrowers)
        {
            var seen = new HashSet<int>();
            int next = borrowers.Count == 0 ? 1 : Math.Max(1, borrowers.Max(b => b.Id) + 1);
            bool changed = false;

            foreach (var borrower in borrowers)
            {
                if (borrower.Id <= 0 || !seen.Add(borrower.Id))
                {
                    borrower.Id = next++;
                    seen.Add(borrower.Id);
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// Saves the just-loaded data in the current format, keeping a copy of
        /// the old file first. If this fails the data is still fine in memory
        /// and the upgrade simply happens on the next normal save.
        /// </summary>
        private void UpgradeFile()
        {
            try
            {
                JsonDataFile.BackUp(FilePath, "before-upgrade");
                Save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BorrowerManager] Couldn't upgrade {FilePath}: {ex.Message}");
            }
        }

        public void Save()
        {
            // Temp file + swap inside WriteAtomic - a crash mid-write can't leave
            // a half-written borrowers.json behind.
            JsonDataFile.WriteAtomic(FilePath, new BorrowerStore
            {
                NextId = _nextId,
                Borrowers = Borrowers.ToList()
            });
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

        /// <summary>Finds a borrower by the text/GUID ID they had in an older file (see Borrower.LegacyId).</summary>
        public Borrower FindByLegacyId(string legacyId)
        {
            if (string.IsNullOrWhiteSpace(legacyId)) return null;
            var key = legacyId.Trim();
            return Borrowers.FirstOrDefault(b => string.Equals(b.LegacyId, key, StringComparison.OrdinalIgnoreCase));
        }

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
