using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// "A new version is available": the version, its notes, and Open on GitHub / Skip this version / Later (Esc and a click outside
/// are also "later"). It only opens the release page in the browser; the app downloads nothing.
/// </summary>
public partial class UpdateDialogView : UserControl
{
    public UpdateDialogView(ReleaseInfo release, string currentVersion, Action skip, Action close)
    {
        InitializeComponent();
        TxtVersions.Text = Loc.F("Str_Update_Versions", release.Version, currentVersion);
        TxtReleaseName.Text = release.Name;
        TxtNotes.Text = release.Notes.Replace("**", "");   // the notes are Markdown; the bold marks only get in the way here
        NotesPanel.Visibility = release.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        BtnSkip.Click += (_, _) => { skip(); close(); };
        BtnLater.Click += (_, _) => close();
        BtnOpen.Click += (_, _) =>
        {
            if (OpenPage(release.PageUrl)) close();
            else TxtError.Visibility = Visibility.Visible;
        };
    }

    /// <summary>
    /// Asks GitHub and shows the prompt when a newer version is out. <paramref name="userAsked"/> (Settings > Check now) also shows a
    /// version that was skipped. The time is kept only when GitHub answered and the prompt could be shown; otherwise the next start tries again.
    /// </summary>
    public static async Task<UpdateCheckResult> CheckAndAskAsync(MainWindow window, bool userAsked)
    {
        string current = UpdateCheck.CurrentVersion;
        var result = await UpdateCheck.CheckAsync(current);
        if (result.Outcome == UpdateCheckOutcome.Failed) return result;

        if (result is { Outcome: UpdateCheckOutcome.NewVersion, Release: { } release }
            && (userAsked || !string.Equals(UpdateSettings.SkippedVersion, release.Version, StringComparison.OrdinalIgnoreCase)))
        {
            if (!window.CanShowPrompt) return result;   // locked, hidden or busy with another card by now
            window.ShowModalCard(close => new UpdateDialogView(release, current, () => UpdateSettings.SkippedVersion = release.Version, close));
        }
        UpdateSettings.LastCheckUtc = DateTime.UtcNow;
        return result;
    }

    private static bool OpenPage(string url)
    {
        if (!UpdateCheck.IsGitHubPage(url)) url = UpdateCheck.ReleasesPage;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;   // no default browser
        }
    }
}
