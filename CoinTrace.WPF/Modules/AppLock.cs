using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The app password and the locking rules, kept in %AppData%\CoinTrace\lock.json (a new file: older data files are never touched).
///
/// The password itself is never stored. What is kept is a random 32-byte salt and the PBKDF2-SHA512 hash of the password
/// (600,000 rounds, 64 bytes), compared in constant time. Passwords are handled as char[] and wiped after use.
///
/// The app locks (covers the window) at start when a password is set, after the chosen time without mouse or keyboard use,
/// when the window is minimized, and when Windows locks or the user signs out (each of the last two can be turned off).
/// If lock.json cannot be read it is set aside as lock.json.bad and the app starts without a password: a damaged file must not
/// lock the owner out of their own data. This lock stops someone sitting at the open app; the files on disk are not encrypted by it.
/// </summary>
public sealed class AppLock
{
    public static readonly int[] AutoLockChoices = { 0, 1, 2, 5, 10, 15, 30, 60 };

    public const int MinPasswordLength = 8;
    private const int SaltSize = 32, HashSize = 64, Rounds = 600_000;

    private sealed class Data
    {
        public string? Salt { get; set; }
        public string? Hash { get; set; }
        public int Rounds { get; set; } = AppLock.Rounds;
        public int AutoLockMinutes { get; set; } = 5;
        public bool LockOnMinimize { get; set; } = true;
        public bool LockOnSessionLock { get; set; } = true;
    }

    private static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "lock.json");

    private readonly string _filePath;

    /// <summary>The app's lock. Declared after <see cref="DefaultPath"/> and <see cref="AutoLockChoices"/> on purpose: static fields are filled in the order they are written, and the constructor needs both.</summary>
    // made on first use only: a plain initializer would also load the real files whenever anything else of this class is used (tests)
    private static readonly Lazy<AppLock> _instance = new(() => new AppLock(DefaultPath));

    public static AppLock Instance => _instance.Value;

    private readonly Data _data;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _lastActivity = DateTime.UtcNow;
    private Window? _window;

    /// <summary>Uses <paramref name="filePath"/> for the settings (the app uses <see cref="Instance"/>; a different file is for tests).</summary>
    public AppLock(string filePath)
    {
        _filePath = filePath;
        _data = Read(filePath);
        IsLocked = HasPassword;   // a password means the app starts locked
        _timer.Tick += (_, _) => CheckIdle();
    }

    public bool HasPassword => !string.IsNullOrEmpty(_data.Hash) && !string.IsNullOrEmpty(_data.Salt);
    public bool IsLocked { get; private set; }

    public int AutoLockMinutes => _data.AutoLockMinutes;
    public bool LockOnMinimize => _data.LockOnMinimize;
    public bool LockOnSessionLock => _data.LockOnSessionLock;

    /// <summary>Raised when the app locks or unlocks, a password is set or removed, or a locking option changes (on the UI thread).</summary>
    public event EventHandler? Changed;

    // =================================================================
    //  Password
    // =================================================================

    /// <summary>True when <paramref name="password"/> is the password. Slow on purpose (about a third of a second).</summary>
    public Task<bool> VerifyAsync(char[] password)
    {
        if (!HasPassword) return Task.FromResult(false);
        byte[] salt = Convert.FromBase64String(_data.Salt!);
        byte[] expected = Convert.FromBase64String(_data.Hash!);
        int rounds = _data.Rounds;
        return Task.Run(() =>
        {
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA512, expected.Length);
            try { return CryptographicOperations.FixedTimeEquals(actual, expected); }
            finally { CryptographicOperations.ZeroMemory(actual); }
        });
    }

    public async Task<bool> UnlockAsync(char[] password)
    {
        if (!await VerifyAsync(password)) return false;
        IsLocked = false;
        _lastActivity = DateTime.UtcNow;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Sets or replaces the password. The caller has already checked the current one when there was one.</summary>
    public async Task SetPasswordAsync(char[] password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(password, salt, Rounds, HashAlgorithmName.SHA512, HashSize));
        _data.Salt = Convert.ToBase64String(salt);
        _data.Hash = Convert.ToBase64String(hash);
        _data.Rounds = Rounds;
        CryptographicOperations.ZeroMemory(hash);
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes the password (the caller has already checked it). The app is then never locked.</summary>
    public void RemovePassword()
    {
        _data.Salt = null;
        _data.Hash = null;
        IsLocked = false;
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // =================================================================
    //  Locking rules
    // =================================================================

    public void Lock()
    {
        if (!HasPassword || IsLocked) return;
        IsLocked = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetAutoLockMinutes(int minutes)
    {
        minutes = AutoLockChoices.Contains(minutes) ? minutes : 5;
        if (minutes == _data.AutoLockMinutes) return;
        _data.AutoLockMinutes = minutes;
        _lastActivity = DateTime.UtcNow;
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetLockOnMinimize(bool on)
    {
        _data.LockOnMinimize = on;
        Save();
    }

    public void SetLockOnSessionLock(bool on)
    {
        _data.LockOnSessionLock = on;
        Save();
    }

    /// <summary>Starts watching the window: input for the idle timer, minimizing, and Windows locking.</summary>
    public void Attach(Window window)
    {
        _window = window;
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Minimized && _data.LockOnMinimize) Lock();
        };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        window.Closed += (_, _) =>
        {
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            _timer.Stop();
        };
        _lastActivity = DateTime.UtcNow;
        _timer.Start();
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        // Real use of the app (not the idle timer's own ticks): mouse, keyboard, touch.
        if (e.StagingItem.Input is MouseEventArgs or KeyboardEventArgs or TouchEventArgs)
            _lastActivity = DateTime.UtcNow;
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (!_data.LockOnSessionLock) return;
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
            _window?.Dispatcher.BeginInvoke(Lock);
    }

    private void CheckIdle()
    {
        if (!HasPassword || IsLocked || _data.AutoLockMinutes <= 0) return;
        if (DateTime.UtcNow - _lastActivity >= TimeSpan.FromMinutes(_data.AutoLockMinutes)) Lock();
    }

    // =================================================================
    //  File
    // =================================================================

    private static Data Read(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return new Data();
            var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(filePath));
            if (data == null || (data.Hash == null) != (data.Salt == null)) throw new JsonException("incomplete lock file");
            data.AutoLockMinutes = AutoLockChoices.Contains(data.AutoLockMinutes) ? data.AutoLockMinutes : 5;
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
        {
            try { File.Move(filePath, filePath + ".bad", overwrite: true); }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException) { }
            return new Data();
        }
    }

    /// <summary>Written to a temporary file and moved into place, so a crash never leaves half a file.</summary>
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_filePath))!);
            string temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the setting still holds for this run; it just will not survive a restart
        }
    }

    /// <summary>Overwrites a password's characters in memory.</summary>
    public static void Wipe(char[]? chars)
    {
        if (chars != null) CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(chars.AsSpan()));
    }
}
