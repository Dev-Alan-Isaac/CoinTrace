using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CoinTrace.WPF.Models;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Owns the collateral list (items left as security for loans) and their photos.
    /// Same pattern as the other managers: every change is saved straight away and
    /// rolled back in memory if saving fails.
    ///
    /// Photos are copied into the Photos folder next to the data, under a random
    /// name (e.g. 3f2b...e1.jpg), so a photo is never lost when the original is
    /// moved or deleted, and backups can include them. Removing an item (or its
    /// photo) deletes the copy.
    ///
    /// Storage: %AppData%\CoinTrace\collateral.json and %AppData%\CoinTrace\Photos\
    /// </summary>
    public class CollateralManager
    {
        public const string FileName = "collateral.json";
        public const string PhotosFolderName = "Photos";
        public const int MaxDescriptionLength = 200;
        public const int MaxNotesLength = 500;

        /// <summary>Photo types accepted (the view converts anything else to .jpg first).</summary>
        public static readonly string[] PhotoExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };

        /// <summary>The only file names the app itself creates in the Photos folder (and a restore will write).</summary>
        public static readonly Regex PhotoNamePattern = new Regex(@"^[0-9a-f]{32}\.(jpg|jpeg|png|bmp|gif)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static CollateralManager Instance { get; } = new CollateralManager(LoanManager.Instance);

        private readonly LoanManager _loans;
        private int _nextId = 1;
        private bool _isLoaded;

        public ObservableCollection<Collateral> Items { get; } = new ObservableCollection<Collateral>();

        public string FilePath { get; }
        public string PhotosFolder { get; }

        public CollateralManager(LoanManager loans)
            : this(loans, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"))
        {
        }

        public CollateralManager(LoanManager loans, string dataFolder)
        {
            _loans = loans ?? throw new ArgumentNullException(nameof(loans));
            if (dataFolder == null) throw new ArgumentNullException(nameof(dataFolder));
            FilePath = Path.Combine(dataFolder, FileName);
            PhotosFolder = Path.Combine(dataFolder, PhotosFolderName);
        }

        // ================================================================ load / save

        public void EnsureLoaded()
        {
            _loans.EnsureLoaded();
            if (_isLoaded) return;
            Load();
        }

        public void Load()
        {
            _isLoaded = true;
            Items.Clear();
            _nextId = 1;

            var result = JsonDataFile.ReadRecords(FilePath, "Items");
            if (result.Format == JsonDataFile.FileFormat.Missing) return;

            var seen = new HashSet<int>();
            var loaded = result.Records.Select(FromRecord).ToList();
            int next = loaded.Count == 0 ? 1 : Math.Max(1, loaded.Max(c => c.Id) + 1);
            foreach (var item in loaded)
            {
                if (item.Id <= 0 || !seen.Add(item.Id)) { item.Id = next++; seen.Add(item.Id); }
            }

            foreach (var item in loaded.OrderBy(c => c.Id))
            {
                item.Loan = _loans.FindById(item.LoanId);
                item.PhotoPath = PhotoPathFor(item.PhotoFile);
                Items.Add(item);
            }

            _nextId = Math.Max(result.NextId, (Items.Count == 0 ? 0 : Items.Max(c => c.Id)) + 1);
        }

        private static Collateral FromRecord(JObject record)
        {
            var status = JsonDataFile.Str(record, "Status");
            return new Collateral
            {
                Id = JsonDataFile.Int(record, "Id") ?? 0,
                LoanId = JsonDataFile.Int(record, "LoanId") ?? 0,
                Description = JsonDataFile.Str(record, "Description", "Item", "Name"),
                EstimatedValue = JsonDataFile.Dec(record, "EstimatedValue", "Value"),
                ReceivedDate = (JsonDataFile.Date(record, "ReceivedDate", "Date") ?? DateTime.Today).Date,
                Status = Enum.TryParse(status, true, out CollateralStatus s) && Enum.IsDefined(typeof(CollateralStatus), s) ? s : CollateralStatus.Held,
                ReturnedDate = JsonDataFile.Date(record, "ReturnedDate")?.Date,
                // Only a plain file name of the app's own pattern is trusted - never a path.
                PhotoFile = SafePhotoName(JsonDataFile.Str(record, "PhotoFile")),
                Notes = JsonDataFile.Str(record, "Notes", "Note")
            };
        }

        private static string SafePhotoName(string name)
            => !string.IsNullOrEmpty(name) && PhotoNamePattern.IsMatch(name) ? name : string.Empty;

        private string PhotoPathFor(string photoFile)
        {
            if (string.IsNullOrEmpty(photoFile)) return null;
            var path = Path.Combine(PhotosFolder, photoFile);
            return File.Exists(path) ? path : null;
        }

        public void Save()
        {
            JsonDataFile.WriteAtomic(FilePath, new CollateralStore { NextId = _nextId, Items = Items.ToList() });
        }

        // ================================================================ CRUD

        /// <summary>Adds an item. <paramref name="photoSource"/> (optional) is copied into the Photos folder.</summary>
        public Collateral Add(Collateral details, string photoSource = null)
        {
            if (details == null) throw new ArgumentNullException(nameof(details));
            ThrowIfInvalid(details);

            var item = new Collateral { Id = _nextId };
            item.CopyDetailsFrom(Normalize(details));
            item.PhotoFile = string.Empty;
            item.PhotoPath = null;

            string newPhoto = null;
            if (!string.IsNullOrEmpty(photoSource))
            {
                newPhoto = ImportPhoto(photoSource);
                item.PhotoFile = newPhoto;
                item.PhotoPath = Path.Combine(PhotosFolder, newPhoto);
            }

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
                DeletePhotoFile(newPhoto);
                throw;
            }
            return item;
        }

        /// <summary>
        /// Saves changes. <paramref name="newPhotoSource"/> replaces the photo;
        /// <paramref name="removePhoto"/> removes it. The old photo file is deleted
        /// only after the save worked.
        /// </summary>
        public void Update(Collateral target, Collateral details, string newPhotoSource = null, bool removePhoto = false)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (details == null) throw new ArgumentNullException(nameof(details));
            if (!Items.Contains(target)) throw new InvalidOperationException("That item no longer exists.");
            ThrowIfInvalid(details);

            var backup = target.Clone();
            string oldPhoto = target.PhotoFile;
            string newPhoto = string.IsNullOrEmpty(newPhotoSource) ? null : ImportPhoto(newPhotoSource);

            var normalized = Normalize(details);
            normalized.PhotoFile = newPhoto ?? (removePhoto ? string.Empty : oldPhoto);
            normalized.PhotoPath = PhotoPathFor(normalized.PhotoFile);
            target.CopyDetailsFrom(normalized);

            try
            {
                Save();
            }
            catch
            {
                target.CopyDetailsFrom(backup);
                DeletePhotoFile(newPhoto);
                throw;
            }

            if (!string.Equals(oldPhoto, target.PhotoFile, StringComparison.OrdinalIgnoreCase))
                DeletePhotoFile(oldPhoto);
        }

        public void Delete(Collateral item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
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
            DeletePhotoFile(item.PhotoFile);
        }

        /// <summary>Removes every item of a deleted loan (and their photos).</summary>
        public void DeleteForLoan(Loan loan)
        {
            if (loan == null) return;
            EnsureLoaded();
            var removed = Items.Where(c => c.LoanId == loan.Id).ToList();
            if (removed.Count == 0) return;

            foreach (var item in removed) Items.Remove(item);
            try
            {
                Save();
            }
            catch
            {
                foreach (var item in removed) Items.Add(item);
                throw;
            }
            foreach (var item in removed) DeletePhotoFile(item.PhotoFile);
        }

        /// <summary>Points every item of one loan at another loan (used when a deleted loan is restored with Undo, which gives it a new id).</summary>
        public void MoveToLoan(int fromLoanId, int toLoanId)
        {
            EnsureLoaded();
            var moved = Items.Where(c => c.LoanId == fromLoanId).ToList();
            if (moved.Count == 0) return;
            foreach (var item in moved) item.LoanId = toLoanId;
            try
            {
                Save();
            }
            catch
            {
                foreach (var item in moved) item.LoanId = fromLoanId;
                throw;
            }
        }

        /// <summary>Marks an item returned (or kept) today - or back to held.</summary>
        public void SetStatus(Collateral item, CollateralStatus status, DateTime? when = null)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            var details = item.Clone();
            details.Status = status;
            details.ReturnedDate = status == CollateralStatus.Held ? (DateTime?)null : (when ?? DateTime.Today).Date;
            Update(item, details);
        }

        // ================================================================ queries

        public IEnumerable<Collateral> ForLoan(Loan loan)
            => loan == null ? Enumerable.Empty<Collateral>() : Items.Where(c => c.LoanId == loan.Id);

        public IEnumerable<Collateral> ForBorrower(Borrower borrower)
            => borrower == null ? Enumerable.Empty<Collateral>() : Items.Where(c => c.Loan != null && c.Loan.BorrowerId == borrower.Id);

        /// <summary>Items still held on loans that are fully paid - ready to hand back.</summary>
        public IEnumerable<Collateral> ReadyToReturn()
            => Items.Where(c => c.Status == CollateralStatus.Held && c.Loan != null && c.Loan.Status == LoanStatus.Paid);

        // ================================================================ validation

        public string Validate(Collateral details)
        {
            if (details == null) return "Nothing to save.";
            if (_loans.FindById(details.LoanId) == null) return "Pick a loan.";
            var text = (details.Description ?? string.Empty).Trim();
            if (text.Length == 0) return "Describe the item (e.g. \"Phone, iPhone 13\").";
            if (text.Length > MaxDescriptionLength) return $"Description can be at most {MaxDescriptionLength} characters.";
            if (details.EstimatedValue < 0m) return "Value can't be negative.";
            if ((details.Notes ?? string.Empty).Trim().Length > MaxNotesLength) return $"Notes can be at most {MaxNotesLength} characters.";
            if (details.ReceivedDate == default) return "Pick the date you received it.";
            if (details.Status != CollateralStatus.Held && details.ReturnedDate.HasValue && details.ReturnedDate.Value < details.ReceivedDate)
                return "It can't be returned before it was received.";
            return null;
        }

        private void ThrowIfInvalid(Collateral details)
        {
            var error = Validate(details);
            if (error != null) throw new ArgumentException(error);
        }

        private Collateral Normalize(Collateral details) => new Collateral
        {
            LoanId = details.LoanId,
            Loan = _loans.FindById(details.LoanId),
            Description = (details.Description ?? string.Empty).Trim(),
            EstimatedValue = Math.Round(details.EstimatedValue, 2),
            ReceivedDate = details.ReceivedDate.Date,
            Status = details.Status,
            ReturnedDate = details.Status == CollateralStatus.Held ? null : (details.ReturnedDate ?? DateTime.Today),
            PhotoFile = details.PhotoFile,
            PhotoPath = details.PhotoPath,
            Notes = (details.Notes ?? string.Empty).Trim()
        };

        // ================================================================ photos

        /// <summary>Copies a picture into the Photos folder under a new random name and returns that name.</summary>
        public string ImportPhoto(string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                throw new ArgumentException("That photo file can't be found.");

            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (!PhotoExtensions.Contains(ext))
                throw new ArgumentException("Use a JPG, PNG, BMP or GIF picture.");
            if (ext == ".jpeg") ext = ".jpg";

            Directory.CreateDirectory(PhotosFolder);
            var name = Guid.NewGuid().ToString("N") + ext;
            File.Copy(sourcePath, Path.Combine(PhotosFolder, name));
            return name;
        }

        private void DeletePhotoFile(string photoFile)
        {
            if (string.IsNullOrEmpty(photoFile) || !PhotoNamePattern.IsMatch(photoFile)) return;
            // Another item could share it only if the file was edited by hand - keep it then.
            if (Items.Any(c => string.Equals(c.PhotoFile, photoFile, StringComparison.OrdinalIgnoreCase))) return;
            try { File.Delete(Path.Combine(PhotosFolder, photoFile)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private class CollateralStore
        {
            public int NextId { get; set; } = 1;
            public List<Collateral> Items { get; set; } = new List<Collateral>();
        }
    }
}
