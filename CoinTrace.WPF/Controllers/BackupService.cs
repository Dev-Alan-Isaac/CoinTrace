using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Zip backups of the Coin Trace data files.
    ///
    ///   Back up now      -> CoinTrace-backup-20260924-101500.zip   (kept until you delete it)
    ///   Automatic daily  -> CoinTrace-auto-20260924-080000.zip     (only the newest N are kept)
    ///   Before restore   -> CoinTrace-before-restore-....zip       (safety copy, kept)
    ///
    /// Each zip holds the data files (borrowers, loans, deposits, expenses,
    /// savings) plus a small manifest. Settings (theme, PIN...) are NOT part
    /// of a restore, so restoring an old backup can't lock you out with an
    /// old PIN or move your backup folder.
    ///
    /// Restore only ever writes files from a fixed list of names, so a zip
    /// can't write anywhere else on your computer.
    /// </summary>
    public class BackupService
    {
        public const string ManifestName = "coin-trace-backup.json";

        /// <summary>The data files that make up a backup (and the only names a restore will write).</summary>
        public static readonly string[] DataFiles =
        {
            "borrowers.json",
            "loans.json",
            "deposits.json",
            "expenses.json",
            "savings.json",
            "savings-entries.json",
            CollateralManager.FileName,
            IncomeManager.FileName,
            AccountManager.AccountsFile,
            AccountManager.TransfersFile,
            BudgetManager.FileName,
            DebtManager.DebtsFile,
            "debt-entries.json",
            NetWorthHistory.FileName,
            ProjectManager.FileName
        };

        /// <summary>Collateral photos go in the zip as "Photos/&lt;name&gt;" (only names the app itself creates).</summary>
        public const string PhotoPrefix = CollateralManager.PhotosFolderName + "/";

        public static bool IsPhotoEntry(string entryName)
            => entryName != null
               && entryName.StartsWith(PhotoPrefix, StringComparison.OrdinalIgnoreCase)
               && CollateralManager.PhotoNamePattern.IsMatch(entryName.Substring(PhotoPrefix.Length));

        private string PhotosFolder => Path.Combine(DataFolder, CollateralManager.PhotosFolderName);

        /// <summary>Photo file names currently in the Photos folder.</summary>
        private List<string> PhotosOnDisk()
            => Directory.Exists(PhotosFolder)
                ? Directory.GetFiles(PhotosFolder).Select(Path.GetFileName).Where(n => CollateralManager.PhotoNamePattern.IsMatch(n)).ToList()
                : new List<string>();

        public enum BackupKind { Manual, Auto, BeforeRestore }

        public sealed class BackupInfo
        {
            public string Path { get; set; } = string.Empty;
            public string FileName => System.IO.Path.GetFileName(Path);
            public DateTime Created { get; set; }
            public BackupKind Kind { get; set; }
            public long SizeBytes { get; set; }

            public string KindLabel => Loc.Get(Kind == BackupKind.Auto ? "Str_Settings_BkKindAuto" : Kind == BackupKind.BeforeRestore ? "Str_Settings_BkKindBefore" : "Str_Settings_BkKindManual");
            public string SizeText => SizeBytes < 1024 ? $"{SizeBytes} B" : SizeBytes < 1024 * 1024 ? $"{SizeBytes / 1024.0:0.#} KB" : $"{SizeBytes / 1024.0 / 1024.0:0.#} MB";
            public string CreatedText => $"{Fmt.Date(Created)} {Created:HH:mm}";
        }

        private sealed class Manifest
        {
            public string App { get; set; } = "Coin Trace";
            public int FormatVersion { get; set; } = 1;
            public DateTime Created { get; set; }
            public string Kind { get; set; } = string.Empty;
            public List<string> Files { get; set; } = new List<string>();
        }

        public static BackupService Instance { get; } = new BackupService();

        public string DataFolder { get; }

        public BackupService()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"))
        {
        }

        public BackupService(string dataFolder)
        {
            DataFolder = dataFolder ?? throw new ArgumentNullException(nameof(dataFolder));
        }

        /// <summary>The folder backups go to: the one set in Settings, or DataFolder\Backups.</summary>
        public string BackupFolder
        {
            get
            {
                var custom = AppSettingsStore.BackupFolder;
                return string.IsNullOrWhiteSpace(custom) ? Path.Combine(DataFolder, "Backups") : custom;
            }
        }

        // ================================================================ create

        /// <summary>Makes a backup in the backup folder and returns its path.</summary>
        public string CreateBackup(BackupKind kind = BackupKind.Manual)
        {
            Directory.CreateDirectory(BackupFolder);
            string prefix = kind == BackupKind.Auto ? "auto" : kind == BackupKind.BeforeRestore ? "before-restore" : "backup";
            string path = UniquePath(Path.Combine(BackupFolder, $"CoinTrace-{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}.zip"));
            WriteZip(path, kind);
            return path;
        }

        /// <summary>Writes a backup straight to <paramref name="zipPath"/> (e.g. a USB stick or cloud folder picked in a Save dialog).</summary>
        public void SaveCopyTo(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath)) throw new ArgumentException(Loc.Get("Str_Settings_BkPickWhere"));
            var folder = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            WriteZip(zipPath, BackupKind.Manual);
        }

        private void WriteZip(string zipPath, BackupKind kind)
        {
            var present = DataFiles.Where(f => File.Exists(Path.Combine(DataFolder, f))).ToList();
            if (present.Count == 0)
                throw new InvalidOperationException(Loc.Get("Str_Settings_BkNoData"));

            // Build in a temp file, then move into place - a failed backup never leaves a broken zip behind.
            string temp = zipPath + ".tmp";
            if (File.Exists(temp)) File.Delete(temp);

            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                foreach (var name in present)
                {
                    // Open with sharing so a file being saved at the same moment doesn't block the backup.
                    using (var source = new FileStream(Path.Combine(DataFolder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open())
                        source.CopyTo(entry);
                }

                // Collateral photos (already compressed - stored as they are).
                var photos = PhotosOnDisk();
                foreach (var photo in photos)
                {
                    using (var source = new FileStream(Path.Combine(PhotosFolder, photo), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var entry = zip.CreateEntry(PhotoPrefix + photo, CompressionLevel.NoCompression).Open())
                        source.CopyTo(entry);
                }

                var manifest = new Manifest { Created = DateTime.Now, Kind = kind.ToString(), Files = present.Concat(photos.Select(p => PhotoPrefix + p)).ToList() };
                using (var writer = new StreamWriter(zip.CreateEntry(ManifestName).Open()))
                    writer.Write(JsonConvert.SerializeObject(manifest, Formatting.Indented));
            }

            File.Move(temp, zipPath, true);
        }

        /// <summary>
        /// Once a day (on app start): makes an automatic backup if there isn't one for
        /// today yet, then deletes automatic backups beyond the "keep" count.
        /// Returns the new backup's path, or null if nothing was needed. Never throws -
        /// a failed automatic backup must not stop the app from opening.
        /// </summary>
        public string RunAutoBackupIfDue(DateTime? now = null)
        {
            try
            {
                var today = (now ?? DateTime.Now).Date;
                if (!AppSettingsStore.AutoBackup) return null;
                if (AppSettingsStore.LastAutoBackup.HasValue && AppSettingsStore.LastAutoBackup.Value.Date >= today) return null;
                if (!DataFiles.Any(f => File.Exists(Path.Combine(DataFolder, f)))) return null;   // nothing to protect yet

                var path = CreateBackup(BackupKind.Auto);
                AppSettingsStore.LastAutoBackup = today;
                AppSettingsStore.Save();
                PruneAutoBackups(AppSettingsStore.BackupKeepCount);
                return path;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BackupService] Automatic backup failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// For the Home nudge: is the newest backup (of any kind) older than <paramref name="staleDays"/> days, or are there none,
        /// while there is data to protect? <c>DaysAgo</c> is null when there is no backup at all. Never throws.
        /// </summary>
        public (bool NeedsBackup, int? DaysAgo) BackupStatus(DateTime today, int staleDays = 7)
        {
            try
            {
                if (!DataFiles.Any(f => File.Exists(Path.Combine(DataFolder, f)))) return (false, null);

                var newest = ListBackups().OrderByDescending(b => b.Created).FirstOrDefault();
                int? days = newest == null ? (int?)null : Math.Max(0, (int)(today.Date - newest.Created.Date).TotalDays);
                return (days == null || days.Value >= staleDays, days);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[BackupService] BackupStatus: {ex.Message}");
                return (false, null);
            }
        }

        /// <summary>Deletes automatic backups beyond the newest <paramref name="keep"/>. Manual ones are never touched.</summary>
        public int PruneAutoBackups(int keep)
        {
            var old = ListBackups().Where(b => b.Kind == BackupKind.Auto).OrderByDescending(b => b.Created).Skip(Math.Max(1, keep)).ToList();
            int deleted = 0;
            foreach (var backup in old)
            {
                try { File.Delete(backup.Path); deleted++; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return deleted;
        }

        // ================================================================ list

        /// <summary>Backups in the backup folder, newest first.</summary>
        public List<BackupInfo> ListBackups()
        {
            if (!Directory.Exists(BackupFolder)) return new List<BackupInfo>();

            return Directory.GetFiles(BackupFolder, "CoinTrace-*.zip")
                .Select(path =>
                {
                    var file = new FileInfo(path);
                    var name = file.Name;
                    return new BackupInfo
                    {
                        Path = path,
                        Created = ParseStamp(name) ?? file.LastWriteTime,
                        Kind = name.StartsWith("CoinTrace-auto-", StringComparison.OrdinalIgnoreCase) ? BackupKind.Auto
                             : name.StartsWith("CoinTrace-before-restore-", StringComparison.OrdinalIgnoreCase) ? BackupKind.BeforeRestore
                             : BackupKind.Manual,
                        SizeBytes = file.Length
                    };
                })
                .OrderByDescending(b => b.Created)
                .ToList();
        }

        private static DateTime? ParseStamp(string fileName)
        {
            // CoinTrace-<kind>-yyyyMMdd-HHmmss[-n].zip
            var match = System.Text.RegularExpressions.Regex.Match(fileName, @"(\d{8}-\d{6})");
            return match.Success && DateTime.TryParseExact(match.Value, "yyyyMMdd-HHmmss",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var stamp)
                ? stamp : (DateTime?)null;
        }

        // ================================================================ restore

        /// <summary>
        /// Checks a zip before restoring: it must contain at least one Coin Trace data
        /// file and every one of those must be valid JSON. Returns the files it would
        /// restore; throws InvalidDataException with a readable message otherwise.
        /// </summary>
        public List<string> Inspect(string zipPath)
        {
            if (!File.Exists(zipPath)) throw new InvalidDataException(Loc.Get("Str_Settings_BkMissing"));

            try
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    var found = new List<string>();
                    foreach (var name in DataFiles)
                    {
                        var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, name, StringComparison.OrdinalIgnoreCase));
                        if (entry == null) continue;

                        using (var reader = new StreamReader(entry.Open()))
                        {
                            var text = reader.ReadToEnd();
                            if (!string.IsNullOrWhiteSpace(text))
                                Newtonsoft.Json.Linq.JToken.Parse(text);   // throws on a damaged file
                        }
                        found.Add(name);
                    }

                    if (found.Count == 0)
                        throw new InvalidDataException(Loc.Get("Str_Settings_BkNotBackup"));

                    // Photos: only entries named the way the app names them.
                    found.AddRange(zip.Entries.Select(e => e.FullName.Replace('\\', '/')).Where(IsPhotoEntry).Distinct(StringComparer.OrdinalIgnoreCase));
                    return found;
                }
            }
            catch (InvalidDataException) { throw; }
            catch (JsonException ex) { throw new InvalidDataException(Loc.Format("Str_Settings_BkDamaged", ex.Message)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                throw new InvalidDataException(Loc.Format("Str_Settings_BkUnreadable", ex.Message));
            }
        }

        /// <summary>
        /// Replaces the current data with the backup's. First makes a "before-restore"
        /// backup of the current data (returned), so a restore can always be undone.
        /// Data files that aren't in the backup are removed, so the result matches
        /// the backup exactly. The app should restart afterwards to load the data.
        /// </summary>
        public string Restore(string zipPath)
        {
            var files = Inspect(zipPath);

            string safety = null;
            if (DataFiles.Any(f => File.Exists(Path.Combine(DataFolder, f))))
                safety = CreateBackup(BackupKind.BeforeRestore);

            Directory.CreateDirectory(DataFolder);
            string staging = Path.Combine(DataFolder, ".restore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

            try
            {
                // 1. Extract everything to a staging folder first (only known names).
                Directory.CreateDirectory(Path.Combine(staging, CollateralManager.PhotosFolderName));
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var name in files)
                    {
                        var entry = zip.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase));
                        var target = IsPhotoEntry(name)
                            ? Path.Combine(staging, CollateralManager.PhotosFolderName, name.Substring(PhotoPrefix.Length))
                            : Path.Combine(staging, name);
                        using (var input = entry.Open())
                        using (var output = File.Create(target))
                            input.CopyTo(output);
                    }
                }

                // 2. Then swap them in, and remove data files the backup didn't have.
                foreach (var name in DataFiles)
                {
                    var target = Path.Combine(DataFolder, name);
                    var staged = Path.Combine(staging, name);
                    if (File.Exists(staged))
                        File.Move(staged, target, true);
                    else if (File.Exists(target))
                        File.Delete(target);
                }

                // 3. Photos: the backup's set replaces the current one.
                var stagedPhotos = Path.Combine(staging, CollateralManager.PhotosFolderName);
                foreach (var photo in PhotosOnDisk())
                {
                    if (!File.Exists(Path.Combine(stagedPhotos, photo)))
                        File.Delete(Path.Combine(PhotosFolder, photo));
                }
                var incoming = Directory.GetFiles(stagedPhotos);
                if (incoming.Length > 0) Directory.CreateDirectory(PhotosFolder);
                foreach (var photo in incoming)
                    File.Move(photo, Path.Combine(PhotosFolder, Path.GetFileName(photo)), true);
            }
            finally
            {
                try { Directory.Delete(staging, true); } catch { /* best effort */ }
            }

            return safety;
        }

        public void Delete(BackupInfo backup)
        {
            if (backup == null) throw new ArgumentNullException(nameof(backup));
            File.Delete(backup.Path);
        }

        private static string UniquePath(string path)
        {
            if (!File.Exists(path)) return path;
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(path);
            for (int i = 2; ; i++)
            {
                var candidate = Path.Combine(folder, $"{name}-{i}.zip");
                if (!File.Exists(candidate)) return candidate;
            }
        }
    }
}
