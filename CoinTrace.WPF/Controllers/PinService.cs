using System;
using System.Linq;
using System.Security.Cryptography;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// The app's PIN lock.
    ///
    /// The PIN itself is never stored: settings.json keeps a PBKDF2-SHA256 hash
    /// (100,000 rounds, random 16-byte salt), so reading the file doesn't reveal
    /// it. Wrong attempts are throttled: after 5 in a row, a 30-second wait that
    /// doubles with each further miss (up to 5 minutes).
    ///
    /// Note: this is a privacy lock for the app window. It does not encrypt the
    /// data files in %AppData%\CoinTrace.
    /// </summary>
    public class PinService
    {
        public const int MinLength = 4;
        public const int MaxLength = 8;
        public const int FreeAttempts = 5;

        private const int SaltBytes = 16;
        private const int HashBytes = 32;
        private const int DefaultIterations = 100_000;

        public static PinService Instance { get; } = new PinService();

        private int _failedAttempts;
        private DateTime _lockedOutUntil = DateTime.MinValue;

        public bool HasPin => AppSettingsStore.HasPin;

        /// <summary>Raised after a PIN is set, changed or removed (the window shows/hides its lock button).</summary>
        public event EventHandler PinChanged;

        /// <summary>Raised by "Lock now"; the main window shows its lock screen.</summary>
        public event EventHandler LockRequested;

        public void RequestLock()
        {
            if (HasPin) LockRequested?.Invoke(this, EventArgs.Empty);
        }

        // ================================================================ validation

        /// <summary>Error for a new PIN, or null if it's acceptable (4-8 digits, not all the same, not 1234-style).</summary>
        public static string ValidateNewPin(string pin)
        {
            pin = pin ?? string.Empty;
            if (pin.Length < MinLength || pin.Length > MaxLength)
                return Loc.Format("Str_Settings_PinLength", MinLength, MaxLength);
            if (!pin.All(char.IsDigit))
                return Loc.Get("Str_Settings_PinDigits");
            if (pin.Distinct().Count() == 1)
                return Loc.Get("Str_Settings_PinSame");
            if (IsSequence(pin))
                return Loc.Get("Str_Settings_PinSequence");
            return null;
        }

        private static bool IsSequence(string pin)
        {
            bool up = true, down = true;
            for (int i = 1; i < pin.Length; i++)
            {
                if (pin[i] - pin[i - 1] != 1) up = false;
                if (pin[i - 1] - pin[i] != 1) down = false;
            }
            return up || down;
        }

        // ================================================================ set / remove

        public void SetPin(string pin)
        {
            var error = ValidateNewPin(pin);
            if (error != null) throw new ArgumentException(error);

            var salt = new byte[SaltBytes];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(salt);

            var (oldHash, oldSalt, oldIterations, oldLock) = Snapshot();
            AppSettingsStore.PinSalt = Convert.ToBase64String(salt);
            AppSettingsStore.PinIterations = DefaultIterations;
            AppSettingsStore.PinHash = Convert.ToBase64String(Hash(pin, salt, DefaultIterations));
            if (!AppSettingsStore.Save())
            {
                Restore(oldHash, oldSalt, oldIterations, oldLock);   // keep the old PIN working
                throw new InvalidOperationException("Couldn't save the PIN to settings.json.");
            }

            ResetAttempts();
            PinChanged?.Invoke(this, EventArgs.Empty);
        }

        public void RemovePin()
        {
            var (oldHash, oldSalt, oldIterations, oldLock) = Snapshot();
            AppSettingsStore.PinHash = string.Empty;
            AppSettingsStore.PinSalt = string.Empty;
            AppSettingsStore.AutoLockMinutes = 0;
            if (!AppSettingsStore.Save())
            {
                Restore(oldHash, oldSalt, oldIterations, oldLock);
                throw new InvalidOperationException("Couldn't save settings.json.");
            }
            ResetAttempts();
            PinChanged?.Invoke(this, EventArgs.Empty);
        }

        private static (string, string, int, int) Snapshot()
            => (AppSettingsStore.PinHash, AppSettingsStore.PinSalt, AppSettingsStore.PinIterations, AppSettingsStore.AutoLockMinutes);

        private static void Restore(string hash, string salt, int iterations, int autoLock)
        {
            AppSettingsStore.PinHash = hash;
            AppSettingsStore.PinSalt = salt;
            AppSettingsStore.PinIterations = iterations;
            AppSettingsStore.AutoLockMinutes = autoLock;
        }

        // ================================================================ check

        /// <summary>Seconds to wait before another try is allowed (0 = can try now).</summary>
        public int SecondsUntilRetry(DateTime? now = null)
        {
            var remaining = _lockedOutUntil - (now ?? DateTime.Now);
            return remaining > TimeSpan.Zero ? (int)Math.Ceiling(remaining.TotalSeconds) : 0;
        }

        public int FailedAttempts => _failedAttempts;

        /// <summary>
        /// True if <paramref name="pin"/> is right. Wrong answers count toward the
        /// throttle; while throttled, always false (check SecondsUntilRetry first).
        /// With no PIN set, anything unlocks.
        /// </summary>
        public bool Verify(string pin, DateTime? now = null)
        {
            if (!HasPin) return true;
            if (SecondsUntilRetry(now) > 0) return false;

            bool ok;
            try
            {
                var salt = Convert.FromBase64String(AppSettingsStore.PinSalt);
                var expected = Convert.FromBase64String(AppSettingsStore.PinHash);
                int iterations = AppSettingsStore.PinIterations > 0 ? AppSettingsStore.PinIterations : DefaultIterations;
                var actual = Hash(pin ?? string.Empty, salt, iterations);
                ok = FixedTimeEquals(actual, expected);
            }
            catch (FormatException)
            {
                ok = false;   // corrupted settings - treated as a wrong PIN
            }

            if (ok)
            {
                ResetAttempts();
                return true;
            }

            _failedAttempts++;
            if (_failedAttempts >= FreeAttempts)
            {
                int extra = _failedAttempts - FreeAttempts;   // 0, 1, 2...
                int seconds = (int)Math.Min(300, 30 * Math.Pow(2, extra));
                _lockedOutUntil = (now ?? DateTime.Now).AddSeconds(seconds);
            }
            return false;
        }

        public void ResetAttempts()
        {
            _failedAttempts = 0;
            _lockedOutUntil = DateTime.MinValue;
        }

        private static byte[] Hash(string pin, byte[] salt, int iterations)
        {
            using (var kdf = new Rfc2898DeriveBytes(pin, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(HashBytes);
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
