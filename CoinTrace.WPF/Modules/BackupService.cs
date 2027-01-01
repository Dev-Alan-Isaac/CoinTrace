using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Zip backups of the data files of Coin Trace, in %AppData%\CoinTrace\Backup (a new folder: the older "Backups" folder is never touched).
///   Back up now      -> CoinTrace-manual-20261221-101500.zip        (kept until you delete it)
///   Automatic        -> CoinTrace-auto-...zip                      (made a few seconds after a data file changes; by default one a day: later changes of the same day replace that day's copy; only the newest N / the last D days are kept)
///   Before a restore -> CoinTrace-before-restore-...zip            (safety copy of what you had, kept until you delete it)
/// Each zip holds the data files plus a manifest with how many records each one has ("1 borrower, 3 loans, 0 deposits ...").
/// Only the files named in <see cref="DataSets"/> are ever read or written, so a zip can't write anywhere else on the PC,
/// and the settings files (password, theme, ...) are not part of a backup, so a restore can never lock you out with an old password.
/// The automatic backup watches the data folder, so the pages need no extra code: when one saves its file, the backup follows.
/// </summary>
public sealed partial class BackupService : IDisposable
{
    /// <summary>
    /// The data files: file name and the texts for "1 borrower" / "3 borrowers".
    /// When a new page keeps its own file, add it here: it is then backed up, counted and restored.
    /// </summary>
    public static readonly (string File, string OneKey, string ManyKey)[] DataSets =
    [
        ("borrowers.json", "Str_Data_Borrower_One", "Str_Data_Borrower_Many"),
        ("loans.json", "Str_Data_Loan_One", "Str_Data_Loan_Many"),
        ("deposits.json", "Str_Data_Deposit_One", "Str_Data_Deposit_Many"),
        ("expenses.json", "Str_Data_Expense_One", "Str_Data_Expense_Many"),
        ("budgets.json", "Str_Data_Budget_One", "Str_Data_Budget_Many"),
        ("accounts.json", "Str_Data_Account_One", "Str_Data_Account_Many"),
        ("movements.json", "Str_Data_Movement_One", "Str_Data_Movement_Many"),
        ("goals.json", "Str_Data_Goal_One", "Str_Data_Goal_Many"),
        ("debts.json", "Str_Data_Debt_One", "Str_Data_Debt_Many"),
        ("categories.json", "Str_Data_Category_One", "Str_Data_Category_Many"),
        ("accounttypes.json", "Str_Data_Type_One", "Str_Data_Type_Many"),
        ("construction.json", "Str_Data_Build_One", "Str_Data_Build_Many"),
        ("constructionprices.json", "Str_Data_BuildPrice_One", "Str_Data_BuildPrice_Many"),
    ];

    public static readonly int[] KeepCountChoices = [5, 10, 20, 50, 100];
    public static readonly int[] KeepDaysChoices = [0, 7, 30, 90, 365];   // 0 = no limit

    public const string ManifestName = "coin-trace-backup.json";
    private const long MaxEntryBytes = 200L * 1024 * 1024;

    private static readonly Regex BackupName = new(@"^CoinTrace-(manual|auto|before-restore)-\d{8}-\d{6}(-\d+)?\.zip$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public enum BackupKind { Manual, Auto, BeforeRestore }

    public sealed record BackupInfo(string Path, DateTime Created, BackupKind Kind, long SizeBytes, IReadOnlyDictionary<string, int> Counts)
    {
        public string FileName => System.IO.Path.GetFileName(Path);

        /// <summary>"1 borrower, 3 loans, 0 deposits, ..." in the language of the app.</summary>
        public string Summary => string.Join(", ", DataSets.Select(d =>
        {
            int n = Counts.TryGetValue(d.File, out int c) ? c : 0;
            return n == 1 ? Loc.F(d.OneKey, n) : Loc.F(d.ManyKey, n);
        }));
    }

    /// <summary>What <see cref="RecoverDataFile"/> did: the backup the file came from (null when a new empty one was started) and where the damaged file was kept.</summary>
    public sealed record DataRecovery(string? BackupName, DateTime? BackupDate, string DamagedCopy);

    /// <summary>The text for the page's notice: <c>{prefix}_Recovered</c> ({0} backup date, {1} damaged copy) or <c>{prefix}_RecoveredNew</c> ({0} damaged copy).</summary>
    public static string RecoveryText(string keyPrefix, DataRecovery r)
        => r.BackupDate is { } date
            ? Loc.F(keyPrefix + "_Recovered", date.ToString("g", CultureInfo.CurrentUICulture), r.DamagedCopy)
            : Loc.F(keyPrefix + "_RecoveredNew", r.DamagedCopy);

    private sealed class Manifest
    {
        public string App { get; set; } = "Coin Trace";
        public int FormatVersion { get; set; } = 1;
        public DateTime Created { get; set; }
        public string Kind { get; set; } = "";
        public string Hash { get; set; } = "";
        public Dictionary<string, int> Counts { get; set; } = [];
    }

    private sealed class Options
    {
        public bool AutoOnChange { get; set; } = true;
        public bool OncePerDay { get; set; } = true;
        public int KeepCount { get; set; } = 20;
        public int KeepDays { get; set; }

        // the spreadsheet backup (BackupService.Sheet.cs)
        public string SheetPathProtected { get; set; } = "";
        public bool SheetAuto { get; set; } = true;
        public DateTime? SheetUpdated { get; set; }
        public string SheetPayloadHash { get; set; } = "";
        public string SheetDataHash { get; set; } = "";
    }

    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<BackupService> _instance = new(() => new BackupService());

    public static BackupService Instance => _instance.Value;

    public string DataFolder { get; }
    public string BackupFolder => Path.Combine(DataFolder, "Backup");
    private string OptionsFile => Path.Combine(DataFolder, "backup.json");

    private readonly object _gate = new();
    private readonly Options _options;
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private bool _paused;

    /// <summary>A backup was made, deleted or restored (raised on a background thread: marshal to the UI thread).</summary>
    public event EventHandler? Changed;

    /// <summary>The data files were replaced by a restore: pages showing data should load it again.</summary>
    public event EventHandler? Restored;

    public BackupService() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace"))
    {
    }

    public BackupService(string dataFolder)
    {
        DataFolder = dataFolder;
        _options = ReadOptions();
    }

    // ============================================================ options

    public bool AutoOnChange
    {
        get => _options.AutoOnChange;
        set { _options.AutoOnChange = value; SaveOptions(); }
    }

    /// <summary>One automatic backup a day: a change made later the same day replaces that day's automatic copy instead of adding another.</summary>
    public bool OncePerDay
    {
        get => _options.OncePerDay;
        set { _options.OncePerDay = value; SaveOptions(); }
    }

    public int KeepCount
    {
        get => _options.KeepCount;
        set { _options.KeepCount = KeepCountChoices.Contains(value) ? value : 20; SaveOptions(); Prune(); }
    }

    public int KeepDays
    {
        get => _options.KeepDays;
        set { _options.KeepDays = KeepDaysChoices.Contains(value) ? value : 0; SaveOptions(); Prune(); }
    }

    private Options ReadOptions()
    {
        try
        {
            if (File.Exists(OptionsFile))
            {
                var o = JsonSerializer.Deserialize<Options>(File.ReadAllText(OptionsFile));
                if (o != null)
                {
                    if (!KeepCountChoices.Contains(o.KeepCount)) o.KeepCount = 20;
                    if (!KeepDaysChoices.Contains(o.KeepDays)) o.KeepDays = 0;
                    return o;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a bad file just means the defaults
        }
        return new Options();
    }

    private void SaveOptions()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(OptionsFile, JsonSerializer.Serialize(_options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
    }

    // ============================================================ watching (the automatic backup)

    /// <summary>Starts watching the data folder: a few seconds after a data file changes, an automatic backup is made (if it is on and something really changed).</summary>
    public void StartWatching()
    {
        if (_watcher != null) return;
        try
        {
            Directory.CreateDirectory(DataFolder);
            _watcher = new FileSystemWatcher(DataFolder, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnDataFileEvent;
            _watcher.Created += OnDataFileEvent;
            _watcher.Deleted += OnDataFileEvent;
            _watcher.Renamed += (s, e) => OnDataFileEvent(s, e);
            _debounce = new Timer(_ => { AutoBackup(); AutoSheet(); }, null, Timeout.Infinite, Timeout.Infinite);
            if (SheetPath != null) Task.Delay(10_000).ContinueWith(_ => AutoSheet());   // a change the file could not take last time
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _watcher = null;   // no automatic backup, the buttons still work
        }
    }

    private void OnDataFileEvent(object sender, FileSystemEventArgs e)
    {
        if (_paused || !(_options.AutoOnChange || (_options.SheetAuto && _options.SheetPathProtected.Length > 0))) return;
        if (!DataSets.Any(d => string.Equals(d.File, e.Name, StringComparison.OrdinalIgnoreCase))) return;
        _debounce?.Change(3000, Timeout.Infinite);   // wait until the saving is over (several files can change together)
    }

    private void AutoBackup()
    {
        if (!_options.AutoOnChange) return;
        try
        {
            lock (_gate)
            {
                if (!HasData()) return;
                if (ComputeHash() == List().FirstOrDefault()?.Hash()) return;   // nothing really changed since the last backup
                var todays = _options.OncePerDay
                    ? List().Where(b => b.Info.Kind == BackupKind.Auto && b.Info.Created.Date == DateTime.Today).ToList()
                    : [];
                CreateBackupCore(BackupKind.Auto);   // the new copy is made first, so there is never a moment without one
                foreach (var old in todays)
                {
                    try { File.Delete(old.Info.Path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use: the prune gets it later */ }
                }
                PruneCore();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // a file was in use at that moment: the next change tries again
        }
    }

    // ============================================================ create

    private bool HasData() => DataSets.Any(d => File.Exists(Path.Combine(DataFolder, d.File)));

    /// <summary>Makes a backup now (the "Back up now" button). Throws InvalidOperationException when there is no data yet.</summary>
    public BackupInfo CreateBackup(BackupKind kind = BackupKind.Manual)
    {
        BackupInfo info;
        lock (_gate)
        {
            info = CreateBackupCore(kind);
            PruneCore();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return info;
    }

    private BackupInfo CreateBackupCore(BackupKind kind)
    {
        var present = DataSets.Where(d => File.Exists(Path.Combine(DataFolder, d.File))).Select(d => d.File).ToList();
        if (present.Count == 0) throw new InvalidOperationException("no data");

        Directory.CreateDirectory(BackupFolder);
        string label = kind switch { BackupKind.Auto => "auto", BackupKind.BeforeRestore => "before-restore", _ => "manual" };
        string path = UniquePath(Path.Combine(BackupFolder, $"CoinTrace-{label}-{DateTime.Now:yyyyMMdd-HHmmss}.zip"));

        string temp = path + ".tmp";   // built aside, then moved, so a failed backup never leaves a broken zip
        if (File.Exists(temp)) File.Delete(temp);
        Dictionary<string, int> counts;
        using (var file = File.Create(temp)) WriteZip(file, label, out counts);
        File.Move(temp, path, overwrite: true);
        return new BackupInfo(path, DateTime.Now, kind, new FileInfo(path).Length, counts);
    }

    /// <summary>The backup itself: the data files there are, and the manifest.</summary>
    private void WriteZip(Stream target, string label, out Dictionary<string, int> counts)
    {
        counts = [];
        using (var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string name in DataSets.Select(d => d.File).Where(f => File.Exists(Path.Combine(DataFolder, f))))
            {
                byte[] bytes;
                using (var source = new FileStream(Path.Combine(DataFolder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var ms = new MemoryStream())
                {
                    source.CopyTo(ms);   // opened shared: a file being saved at that moment does not block the backup
                    bytes = ms.ToArray();
                }
                counts[name] = CountRecords(bytes);
                using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(bytes);
            }
            var manifest = new Manifest { Created = DateTime.Now, Kind = label, Hash = ComputeHash(), Counts = counts };
            using var m = zip.CreateEntry(ManifestName).Open();
            m.Write(JsonSerializer.SerializeToUtf8Bytes(manifest));
        }
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
            if (!File.Exists(Path.Combine(dir, $"{stem}-{i}{ext}"))) return Path.Combine(dir, $"{stem}-{i}{ext}");
    }

    /// <summary>How many records a data file holds: the items of its list (or of the first list inside it).</summary>
    public static int CountRecords(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array) return root.GetArrayLength();
            if (root.ValueKind == JsonValueKind.Object)
                foreach (var p in root.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array) return p.Value.GetArrayLength();
        }
        catch (JsonException)
        {
            // a damaged file counts as empty
        }
        return 0;
    }

    /// <summary>A fingerprint of all the data files, to know if anything changed since the last backup.</summary>
    private string ComputeHash()
    {
        using var sha = SHA256.Create();
        foreach (var d in DataSets)
        {
            string path = Path.Combine(DataFolder, d.File);
            if (!File.Exists(path)) continue;
            byte[] name = Encoding.UTF8.GetBytes(d.File);
            sha.TransformBlock(name, 0, name.Length, null, 0);
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] content = new byte[f.Length];
            f.ReadExactly(content);
            sha.TransformBlock(content, 0, content.Length, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    // ============================================================ list / delete / prune

    private IEnumerable<BackupInfoWithHash> List()
    {
        if (!Directory.Exists(BackupFolder)) return [];
        var result = new List<BackupInfoWithHash>();
        foreach (string path in Directory.GetFiles(BackupFolder, "CoinTrace-*.zip"))
        {
            if (!BackupName.IsMatch(Path.GetFileName(path))) continue;   // only the files this class made
            try
            {
                using var zip = ZipFile.OpenRead(path);
                var entry = zip.GetEntry(ManifestName);
                if (entry == null) continue;
                using var s = entry.Open();
                var m = JsonSerializer.Deserialize<Manifest>(s);
                if (m == null) continue;
                var kind = m.Kind switch { "auto" => BackupKind.Auto, "before-restore" => BackupKind.BeforeRestore, _ => BackupKind.Manual };
                result.Add(new BackupInfoWithHash(new BackupInfo(path, m.Created, kind, new FileInfo(path).Length, m.Counts), m.Hash));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                // a damaged zip is left alone and not listed
            }
        }
        return result.OrderByDescending(b => b.Info.Created);
    }

    private sealed record BackupInfoWithHash(BackupInfo Info, string HashValue)
    {
        public string Hash() => HashValue;
    }

    /// <summary>The backups, newest first.</summary>
    public IReadOnlyList<BackupInfo> GetBackups()
    {
        lock (_gate) return List().Select(b => b.Info).ToList();
    }

    public void Delete(BackupInfo backup)
    {
        lock (_gate)
        {
            if (BackupName.IsMatch(backup.FileName) && string.Equals(Path.GetDirectoryName(backup.Path), BackupFolder, StringComparison.OrdinalIgnoreCase))
                File.Delete(backup.Path);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Prune()
    {
        lock (_gate) PruneCore();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes the automatic backups beyond the newest N, and the ones older than D days. Manual and before-restore copies are never removed here.</summary>
    private void PruneCore()
    {
        var autos = List().Where(b => b.Info.Kind == BackupKind.Auto).ToList();   // newest first
        for (int i = 0; i < autos.Count; i++)
        {
            bool tooMany = i >= _options.KeepCount;
            bool tooOld = _options.KeepDays > 0 && autos[i].Info.Created < DateTime.Now.AddDays(-_options.KeepDays);
            if (!tooMany && !tooOld) continue;
            try { File.Delete(autos[i].Info.Path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use: the next prune gets it */ }
        }
    }

    // ============================================================ recover one damaged data file

    /// <summary>
    /// For a data file that cannot be read: the damaged file is moved aside (kept, never deleted, as "name.json.bad-yyyyMMdd-HHmmss"), then the newest
    /// backup that holds a version of it that <paramref name="isValid"/> accepts is put in its place. When no backup has a good one, nothing is put
    /// there: the page starts with a new empty list and the file is created again at the next save.
    /// Returns what was done, or null when the damaged file could not be moved aside (it is then left exactly as it was).
    /// Only this one file is touched; the other data files and the settings are not.
    /// </summary>
    public DataRecovery? RecoverDataFile(string fileName, Func<string, bool> isValid)
    {
        if (!DataSets.Any(d => string.Equals(d.File, fileName, StringComparison.OrdinalIgnoreCase))) return null;
        lock (_gate)
        {
            string path = Path.Combine(DataFolder, fileName);
            string damaged = UniquePath(Path.Combine(DataFolder, $"{fileName}.bad-{DateTime.Now:yyyyMMdd-HHmmss}"));
            _paused = true;   // moving and restoring this file must not start an automatic backup that replaces the good copy
            try
            {
                try { File.Move(path, damaged); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

                foreach (var b in List())   // newest first
                {
                    try
                    {
                        using var zip = ZipFile.OpenRead(b.Info.Path);
                        var entry = zip.GetEntry(fileName);
                        if (entry == null || entry.Length > MaxEntryBytes) continue;
                        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                        string text = reader.ReadToEnd();
                        if (!isValid(text)) continue;
                        string temp = path + ".restoring";
                        File.WriteAllText(temp, text);
                        File.Move(temp, path, overwrite: true);
                        return new DataRecovery(b.Info.FileName, b.Info.Created, Path.GetFileName(damaged));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                    {
                        // this backup cannot be used: try the next one
                    }
                }
                return new DataRecovery(null, null, Path.GetFileName(damaged));
            }
            finally
            {
                Task.Delay(1500).ContinueWith(_ => _paused = false);
            }
        }
    }

    // ============================================================ restore

    /// <summary>
    /// Puts the data files of a backup back. First a "before restore" copy of what you have now is made (kept), then each file of the
    /// backup is checked to be valid JSON, and only then are files replaced; a data file that is not in the backup is removed
    /// (it is in the safety copy). Returns null when it worked, or the key of the text that says why not.
    /// </summary>
    public string? Restore(BackupInfo backup)
    {
        lock (_gate)
        {
            var incoming = new Dictionary<string, byte[]>();
            try
            {
                if (!File.Exists(backup.Path)) return "Str_Backup_Missing";
                using var zip = ZipFile.OpenRead(backup.Path);
                foreach (var d in DataSets)
                {
                    var entry = zip.GetEntry(d.File);
                    if (entry == null) continue;
                    if (entry.Length > MaxEntryBytes) return "Str_Backup_Damaged";
                    using var s = entry.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    byte[] bytes = ms.ToArray();
                    using (JsonDocument.Parse(bytes)) { }   // must be valid JSON, or nothing is touched
                    incoming[d.File] = bytes;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
            {
                return "Str_Backup_Damaged";
            }

            try
            {
                _paused = true;   // the restore's own writes must not start an automatic backup
                if (HasData()) CreateBackupCore(BackupKind.BeforeRestore);
                foreach (var d in DataSets)
                {
                    string path = Path.Combine(DataFolder, d.File);
                    if (incoming.TryGetValue(d.File, out byte[]? bytes))
                    {
                        string temp = path + ".restoring";
                        File.WriteAllBytes(temp, bytes);
                        File.Move(temp, path, overwrite: true);
                    }
                    else if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "Str_Backup_RestoreFailed";
            }
            finally
            {
                Task.Delay(1500).ContinueWith(_ => _paused = false);   // the watcher reports a little late
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
        Restored?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
    }
}
