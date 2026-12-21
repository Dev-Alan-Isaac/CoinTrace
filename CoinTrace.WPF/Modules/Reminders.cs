using System.IO;
using System.Text.Json;
using Microsoft.Toolkit.Uwp.Notifications;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// Reminders shown as Windows notifications (toasts). The on/off choice is kept in %AppData%\CoinTrace\reminders.json (a new file).
/// Whatever needs to remind you later calls <see cref="Notify"/>; it shows nothing while reminders are off.
/// </summary>
public static class Reminders
{
    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "reminders.json");

    private static bool? _enabled;

    /// <summary>On by default.</summary>
    public static bool Enabled
    {
        get => _enabled ??= Read();
        set
        {
            _enabled = value;
            Save(value);
        }
    }

    /// <summary>Shows a notification when reminders are on. Returns false when it is off or Windows refused it.</summary>
    public static bool Notify(string title, string body) => Enabled && Show(title, body);

    /// <summary>The test button: shows one even when reminders are off, so the Windows side can be checked. Returns false when Windows refused it.</summary>
    public static bool Show(string title, string body)
    {
        try
        {
            new ToastContentBuilder().AddText(title).AddText(body).Show();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;   // notifications can be blocked by Windows (Focus assist, policy); the caller tells the user
        }
    }

    private static bool Read()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return true;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            return !doc.RootElement.TryGetProperty("Enabled", out var e) || e.ValueKind != JsonValueKind.False;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return true;
        }
    }

    private static void Save(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { Enabled = enabled }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
    }
}
