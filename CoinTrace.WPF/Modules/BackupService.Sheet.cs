using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The spreadsheet backup: one .xlsx chosen by the user, usually in a folder that OneDrive, Google Drive or Dropbox keeps in the cloud
/// (that program uploads it; Coin Trace never signs in anywhere). See <see cref="XlsxBackup"/> for what is inside.
/// A file is only replaced by itself when it still holds what this PC last wrote. Anything else there (another PC's backup, the user's own
/// workbook) needs the user's yes, so connecting a new PC to the file can never wipe the good copy.
/// Where the file is, is kept encrypted for the Windows account.
/// </summary>
public sealed partial class BackupService
{
    /// <summary>What is in the chosen file now.</summary>
    public enum SheetContent
    {
        /// <summary>No file yet (or an empty one).</summary>
        Nothing,
        /// <summary>What this PC last wrote.</summary>
        Ours,
        /// <summary>A Coin Trace backup this PC did not write last.</summary>
        OtherBackup,
        /// <summary>Something that is not a Coin Trace backup.</summary>
        Foreign,
        /// <summary>Open in another program, offline, or no permission.</summary>
        Unreadable,
    }

    private static readonly byte[] PathPurpose = Encoding.UTF8.GetBytes("CoinTrace.SheetPath");

    /// <summary>The chosen file; null when there is none.</summary>
    public string? SheetPath
    {
        get
        {
            if (string.IsNullOrEmpty(_options.SheetPathProtected)) return null;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(_options.SheetPathProtected), PathPurpose, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return null;   // saved by another Windows account: choose the file again
            }
        }
    }

    public DateTime? SheetUpdated => _options.SheetUpdated;

    /// <summary>The key of the text that says why the last automatic update did not happen; null when all is well.</summary>
    public string? SheetProblem { get; private set; }

    /// <summary>Update the file a few seconds after information changes.</summary>
    public bool SheetAuto
    {
        get => _options.SheetAuto;
        set { _options.SheetAuto = value; SaveOptions(); }
    }

    /// <summary>Remembers the file and says what is in it. Writes nothing.</summary>
    public SheetContent ConnectSheet(string path)
    {
        lock (_gate)
        {
            _options.SheetPathProtected = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(path), PathPurpose, DataProtectionScope.CurrentUser));
            _options.SheetUpdated = null;
            _options.SheetPayloadHash = _options.SheetDataHash = "";
            SheetProblem = null;
            SaveOptions();
            return Inspect(path, out _);
        }
    }

    /// <summary>Forgets the file, which stays where it is.</summary>
    public void DisconnectSheet()
    {
        lock (_gate)
        {
            _options.SheetPathProtected = _options.SheetPayloadHash = _options.SheetDataHash = "";
            _options.SheetUpdated = null;
            SheetProblem = null;
            SaveOptions();
        }
    }

    public SheetContent InspectSheet()
    {
        lock (_gate) return SheetPath is { } path ? Inspect(path, out _) : SheetContent.Nothing;
    }

    private SheetContent Inspect(string path, out byte[]? payload)
    {
        payload = null;
        try
        {
            if (!File.Exists(path)) return SheetContent.Nothing;
            byte[] bytes = ReadShared(path);
            if (bytes.Length == 0) return SheetContent.Nothing;
            payload = XlsxBackup.ReadBackup(bytes);
            if (payload == null) return SheetContent.Foreign;
            return Convert.ToHexString(SHA256.HashData(payload)) == _options.SheetPayloadHash ? SheetContent.Ours : SheetContent.OtherBackup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SheetContent.Unreadable;
        }
    }

    /// <summary>
    /// Writes all the information to the file. Returns null when it worked, or the key of the text that says why not.
    /// With <paramref name="replaceOther"/> false, a file that holds anything but this PC's last copy is left alone.
    /// </summary>
    public string? UpdateSheet(bool replaceOther)
    {
        string? problem;
        lock (_gate) problem = SheetProblem = UpdateSheetCore(replaceOther);
        Changed?.Invoke(this, EventArgs.Empty);
        return problem;
    }

    private string? UpdateSheetCore(bool replaceOther)
    {
        if (SheetPath is not { } path) return "Str_Sheet_NoFile";
        if (!HasData()) return "Str_Backup_NoData";
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(path))) return "Str_Sheet_NoFolder";   // the cloud folder is not there: do not make another
            var content = Inspect(path, out _);
            if (content == SheetContent.Unreadable) return "Str_Sheet_InUse";
            if (content is SheetContent.OtherBackup or SheetContent.Foreign && !replaceOther) return "Str_Sheet_Different";

            string dataHash = ComputeHash();
            using var zip = new MemoryStream();
            WriteZip(zip, "manual", out var counts);
            byte[] payload = zip.ToArray();
            string[] cover =
            [
                Loc.T("Str_App_Title"),
                DateTime.Now.ToString("g", CultureInfo.CurrentUICulture),
                string.Join(", ", DataSets.Where(d => counts.GetValueOrDefault(d.File) > 0).Select(d => Loc.F(counts[d.File] == 1 ? d.OneKey : d.ManyKey, counts[d.File]))),
                Loc.T("Str_Sheet_Cover"),
            ];
            // written from the zip that was just made, so what people read and what is restored are the same
            var tables = new List<(string, byte[])>();
            zip.Position = 0;
            using (var made = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                foreach (var d in DataSets)
                {
                    if (made.GetEntry(d.File) is not { } entry) continue;
                    using var s = entry.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    string name = Loc.F(d.ManyKey, "").Trim();
                    tables.Add((name.Length == 0 ? d.File : char.ToUpper(name[0], CultureInfo.CurrentCulture) + name[1..], ms.ToArray()));
                }
            }
            byte[] workbook = XlsxBackup.Write(Loc.T("Str_App_Title"), cover, tables, payload);

            // written into the same file (not moved over it), so the cloud keeps its version history and its sharing
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) file.Write(workbook);

            _options.SheetPayloadHash = Convert.ToHexString(SHA256.HashData(payload));
            _options.SheetDataHash = dataHash;
            _options.SheetUpdated = DateTime.Now;
            SaveOptions();
            return null;
        }
        catch (JsonException)
        {
            return "Str_Sheet_BadData";   // a damaged data file must not replace a good copy
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Str_Sheet_InUse";
        }
    }

    /// <summary>The automatic update: after a change, and once at start for a change that could not be written before.</summary>
    private void AutoSheet()
    {
        lock (_gate)
        {
            if (!_options.SheetAuto || SheetPath is not { } path || !HasData()) return;
            try
            {
                if (File.Exists(path) && ComputeHash() == _options.SheetDataHash) return;   // it already has this
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;   // a data file is being saved: the next change tries again
            }
        }
        UpdateSheet(replaceOther: false);
    }

    /// <summary>The backup inside the file (its date and counts), or null when there is none or it cannot be read.</summary>
    public BackupInfo? ReadSheet()
    {
        lock (_gate)
        {
            if (SheetPath is not { } path) return null;
            Inspect(path, out var payload);
            return payload == null ? null : InfoOf(path, payload);
        }
    }

    private static BackupInfo? InfoOf(string path, byte[] payload)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(payload), ZipArchiveMode.Read);
            if (zip.GetEntry(ManifestName) is not { } entry) return null;
            using var s = entry.Open();
            return JsonSerializer.Deserialize<Manifest>(s) is { } m ? new BackupInfo(path, m.Created, BackupKind.Manual, payload.Length, m.Counts) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Puts the information of the file back, the same way as <see cref="Restore"/> (checked first, and a safety copy is made).</summary>
    public string? RestoreSheet()
    {
        string temp = Path.Combine(BackupFolder, $"sheet-{Guid.NewGuid():N}.tmp");
        try
        {
            byte[]? payload;
            lock (_gate)
            {
                if (SheetPath is not { } path) return "Str_Sheet_NoFile";
                if (Inspect(path, out payload) == SheetContent.Unreadable) return "Str_Sheet_InUse";
            }
            if (payload == null || InfoOf(temp, payload) is not { } info) return "Str_Sheet_NoBackup";
            Directory.CreateDirectory(BackupFolder);
            File.WriteAllBytes(temp, payload);
            if (Restore(info) is { } problem) return problem;
            lock (_gate)
            {
                // this PC now has what the file has, so it may go on updating it
                _options.SheetPayloadHash = Convert.ToHexString(SHA256.HashData(payload));
                _options.SheetDataHash = ComputeHash();
                _options.SheetUpdated = info.Created;
                SheetProblem = null;
                SaveOptions();
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Str_Backup_RestoreFailed";
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static byte[] ReadShared(string path)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        source.CopyTo(ms);
        return ms.ToArray();
    }
}
