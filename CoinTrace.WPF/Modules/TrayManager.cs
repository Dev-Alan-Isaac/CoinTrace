using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// The system tray (notification area) icon, so Coin Trace can keep running in the background.
/// Two choices, kept in %AppData%\CoinTrace\tray.json (a new file), both off by default:
///   minimize to the tray: minimizing hides the window and the taskbar button, the icon stays near the clock;
///   keep running when closed: the close button hides the window to the tray instead of quitting. Quit with "Exit" in the icon's menu.
/// While it runs in the background, the automatic backup and the reminders keep working.
/// </summary>
public static class TrayManager
{
    private static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace", "tray.json");

    private static WinForms.NotifyIcon? _icon;
    private static WinForms.ToolStripMenuItem? _openItem, _exitItem;
    private static bool _minimizeToTray, _closeToTray, _loaded, _balloonShown;
    private static WindowState _stateBeforeHide = WindowState.Maximized;

    /// <summary>Set when the app is really leaving (Exit in the menu, Windows shutting down), so the close button does not hide it again.</summary>
    public static bool Exiting { get; set; }

    public static bool MinimizeToTray
    {
        get { Load(); return _minimizeToTray; }
        set { Load(); _minimizeToTray = value; Save(); Refresh(); }
    }

    public static bool CloseToTray
    {
        get { Load(); return _closeToTray; }
        set { Load(); _closeToTray = value; Save(); Refresh(); }
    }

    /// <summary>Called once the main window exists: creates the icon if a choice is on, and follows the language.</summary>
    public static void Start()
    {
        Load();
        ThemeManager.LanguageChanged += (_, _) => UpdateTexts();
        Refresh();
    }

    /// <summary>The icon is there while at least one choice is on.</summary>
    private static void Refresh()
    {
        bool want = _minimizeToTray || _closeToTray;
        if (want && _icon == null) CreateIcon();
        if (_icon != null) _icon.Visible = want;
        if (!want && Application.Current?.MainWindow is { IsVisible: false } hidden) Restore(hidden);   // never leave the window hidden with no icon
    }

    private static void CreateIcon()
    {
        Icon? appIcon = null;
        try { appIcon = Environment.ProcessPath is { } exe ? Icon.ExtractAssociatedIcon(exe) : null; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { /* the default icon is used */ }

        var menu = new WinForms.ContextMenuStrip();
        _openItem = new WinForms.ToolStripMenuItem { Font = new Font(menu.Font, System.Drawing.FontStyle.Bold) };
        _openItem.Click += (_, _) => ShowWindow();
        _exitItem = new WinForms.ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitApp();
        menu.Items.Add(_openItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _icon = new WinForms.NotifyIcon { Icon = appIcon ?? SystemIcons.Application, ContextMenuStrip = menu, Text = "Coin Trace" };
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowWindow(); };
        UpdateTexts();
    }

    private static void UpdateTexts()
    {
        if (_openItem != null) _openItem.Text = Loc.T("Str_Tray_Open");
        if (_exitItem != null) _exitItem.Text = Loc.T("Str_Tray_Exit");
    }

    // =================================================================
    //  What the window does
    // =================================================================

    /// <summary>The window was minimized: hide it too when "minimize to the tray" is on.</summary>
    public static void OnMinimized(Window window)
    {
        if (!MinimizeToTray || _icon == null || !window.IsVisible) return;
        window.Hide();
    }

    /// <summary>The close button was pressed. Returns true when the window went to the tray instead (the caller cancels the close).</summary>
    public static bool OnClosing(Window window)
    {
        if (Exiting || !CloseToTray || _icon == null) return false;
        _stateBeforeHide = window.WindowState == WindowState.Minimized ? WindowState.Maximized : window.WindowState;
        window.WindowState = WindowState.Minimized;   // the same as minimizing, so "lock when minimized" applies
        window.Hide();
        if (!_balloonShown)
        {
            _balloonShown = true;
            _icon.ShowBalloonTip(3000, Loc.T("Str_App_Title"), Loc.T("Str_Tray_Balloon"), WinForms.ToolTipIcon.Info);
        }
        return true;
    }

    public static void RememberState(Window window)
    {
        if (window.WindowState != WindowState.Minimized) _stateBeforeHide = window.WindowState;
    }

    private static void ShowWindow()
    {
        if (Application.Current?.MainWindow is { } w) Restore(w);
    }

    private static void Restore(Window window)
    {
        window.Show();
        window.WindowState = _stateBeforeHide;
        window.Activate();
    }

    private static void ExitApp()
    {
        Exiting = true;
        if (_icon != null) _icon.Visible = false;
        Application.Current?.Shutdown();
    }

    /// <summary>Removes the icon from the tray (it would stay there, dead, until the mouse passes over it).</summary>
    public static void Dispose()
    {
        _icon?.Dispose();
        _icon = null;
    }

    // =================================================================
    //  The two choices, on disk
    // =================================================================

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(SettingsFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            _minimizeToTray = doc.RootElement.TryGetProperty("MinimizeToTray", out var m) && m.ValueKind == JsonValueKind.True;
            _closeToTray = doc.RootElement.TryGetProperty("CloseToTray", out var c) && c.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a bad file just means both off
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new { MinimizeToTray = _minimizeToTray, CloseToTray = _closeToTray }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not saving the choice is not worth an error window
        }
    }
}
