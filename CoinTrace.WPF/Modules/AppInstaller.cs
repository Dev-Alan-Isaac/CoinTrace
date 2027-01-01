using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The app installing, updating and uninstalling itself (taken from Smart Tools), for this user only, so no administrator is needed:
/// the files go to %LocalAppData%\Programs\Coin Trace, with a Start menu shortcut and an entry in Windows' installed apps.
/// Only the files named in install-files.txt are copied (publishing writes that list), never whatever else is in the folder.
/// The user's data (%AppData%\CoinTrace) is never touched, not even by an uninstall.
/// </summary>
public static class AppInstaller
{
    public const string ProductName = "Coin Trace";
    public const string ExeName = "CoinTrace.WPF.exe";
    public const string ListName = "install-files.txt";
    public const string UninstallArgument = "--uninstall";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CoinTrace";

    public static string InstallFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName);

    private static string RunningFolder => AppContext.BaseDirectory;
    private static string InstalledExe => Path.Combine(InstallFolder, ExeName);
    private static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductName + ".lnk");
    private static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ProductName + ".lnk");

    // =================================================================
    //  What is running, what is installed
    // =================================================================

    /// <summary>This is the installed copy.</summary>
    public static bool IsInstalledCopy => SameFolder(RunningFolder, InstallFolder);

    /// <summary>This copy came from a release (it has its file list); a Visual Studio build has none and cannot be installed.</summary>
    public static bool IsReleaseCopy => File.Exists(Path.Combine(RunningFolder, ListName));

    /// <summary>The version of the installed copy, or null when none is installed.</summary>
    public static string? InstalledVersion()
    {
        if (!File.Exists(InstalledExe)) return null;
        string text = FileVersionInfo.GetVersionInfo(InstalledExe).ProductVersion ?? "";
        int plus = text.IndexOf('+');
        return plus >= 0 ? text[..plus] : text;
    }

    /// <summary>Offer to update the installed copy: there is one, it is not this copy, and this copy is a newer version.</summary>
    public static bool ShouldOfferUpdate(string? installed, string running, bool sameFolder) =>
        !sameFolder && UpdateCheck.IsNewer(running, installed);

    public static bool CanUpdateInstalled =>
        IsReleaseCopy && ShouldOfferUpdate(InstalledVersion(), UpdateCheck.CurrentVersion, IsInstalledCopy);

    public static bool HasDesktopShortcut => File.Exists(DesktopShortcut);

    /// <summary>The installed copy is open in another process (one whose path cannot be read counts as open).</summary>
    public static bool IsInstalledCopyRunning()
    {
        using var me = Process.GetCurrentProcess();
        bool running = false;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            using (p)
            {
                try
                {
                    if (p.Id == me.Id || p.SessionId != me.SessionId) continue;
                    running |= p.MainModule?.FileName is not { } path || SameFolder(Path.GetDirectoryName(path)!, InstallFolder);
                }
                catch (Win32Exception) { running = true; }
                catch (InvalidOperationException) { /* it has just closed */ }
            }
        }
        return running;
    }

    private static bool SameFolder(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    // =================================================================
    //  Install / update
    // =================================================================

    /// <summary>
    /// Installs this copy, or replaces an older installed one. Returns the installed exe. Throws <see cref="IOException"/>,
    /// <see cref="UnauthorizedAccessException"/>, <see cref="SecurityException"/> or <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<string> InstallAsync(bool desktopShortcut, IProgress<double>? progress, CancellationToken token)
    {
        if (IsInstalledCopyRunning()) throw new IOException(Loc.T("Str_Install_CloseFirst"));
        await Task.Run(() => InstallFiles(RunningFolder, InstallFolder, progress, token), token);

        MakeShortcut(StartMenuShortcut, InstalledExe);
        if (desktopShortcut) MakeShortcut(DesktopShortcut, InstalledExe);
        WriteUninstallEntry();
        return InstalledExe;
    }

    /// <summary>
    /// Copies the listed files beside <paramref name="target"/> first and swaps the folders at the end, so a copy that fails or is
    /// cancelled leaves the installed version as it was, and an update leaves no files of the old version behind.
    /// </summary>
    internal static void InstallFiles(string source, string target, IProgress<double>? progress, CancellationToken token)
    {
        var files = ReadList(File.ReadAllText(Path.Combine(source, ListName)));
        if (!files.Contains(ExeName, StringComparer.OrdinalIgnoreCase)) throw new IOException($"{ListName}: {ExeName}?");

        // a folder with something else in it is not ours to replace
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()
            && !File.Exists(Path.Combine(target, ExeName)) && !File.Exists(Path.Combine(target, ListName)))
            throw new IOException(Loc.F("Str_Install_FolderInUse", target));

        string staging = target + ".new", old = target + ".old";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            long total = files.Sum(f => new FileInfo(Path.Combine(source, f)).Length), done = 0;   // also finds a missing file before anything is copied
            foreach (string file in files.Append(ListName))
            {
                token.ThrowIfCancellationRequested();
                string to = Path.Combine(staging, file);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using var input = File.OpenRead(Path.Combine(source, file));
                using var output = File.Create(to);
                input.CopyTo(output);
                done += input.Length;
                progress?.Report(Math.Min(1, (double)done / total));
            }
            token.ThrowIfCancellationRequested();

            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            bool update = Directory.Exists(target);
            if (update) Directory.Move(target, old);   // fails, changing nothing, while one of its files is open
            try { Directory.Move(staging, target); }
            catch
            {
                if (update) Directory.Move(old, target);
                throw;
            }
        }
        finally
        {
            TryDelete(staging);
            if (Directory.Exists(target)) TryDelete(old);   // never the only copy left
        }
    }

    /// <summary>The relative paths in a file list. Lines that are empty, rooted or climb out of the folder are dropped.</summary>
    internal static IReadOnlyList<string> ReadList(string text) => text.Split('\n')
        .Select(l => l.Trim().Replace('/', '\\'))
        .Where(l => l.Length > 0 && !l.StartsWith('\\') && !l.Contains(':') && !l.Split('\\').Contains("..")
                    && !l.Equals(ListName, StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next install removes it */ }
    }

    /// <summary>Makes a .lnk through Windows Script Host. Without it the app still works, so a failure is not an error.</summary>
    internal static void MakeShortcut(string path, string exe)
    {
        try
        {
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.IconLocation = exe + ",0";
            link.Description = ProductName;
            link.Save();
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Trace.WriteLine($"Shortcut not made ({path}): {ex.Message}");
        }
    }

    private static void WriteUninstallEntry()
    {
        long size = new DirectoryInfo(InstallFolder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", ProductName);
        key.SetValue("DisplayVersion", UpdateCheck.CurrentVersion);
        key.SetValue("Publisher", "Sheep");
        key.SetValue("InstallLocation", InstallFolder);
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallArgument}");
        key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void Launch(string exe)
    {
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose(); }
        catch (Win32Exception ex) { Trace.WriteLine($"Could not start {exe}: {ex.Message}"); }
    }

    // =================================================================
    //  Uninstall
    // =================================================================

    /// <summary>
    /// The installed copy removing itself, as the last thing it does: shortcuts, the installed-apps entry and the notification
    /// registration now, the install folder a few seconds later (its files are open until this process ends). The data stays.
    /// </summary>
    public static void Uninstall()
    {
        if (!IsInstalledCopy) return;
        try
        {
            File.Delete(StartMenuShortcut);
            File.Delete(DesktopShortcut);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            Microsoft.Toolkit.Uwp.Notifications.ToastNotificationManagerCompat.Uninstall();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or COMException)
        {
            Trace.WriteLine($"Uninstall: {ex.Message}");
        }

        // ping waits a few seconds. The command must not start inside the folder it removes.
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{InstallFolder}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory,
            })?.Dispose();
        }
        catch (Win32Exception ex) { Trace.WriteLine($"Install folder not removed: {ex.Message}"); }
    }
}
