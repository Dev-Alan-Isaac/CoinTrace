using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Contact the developer: opens the mail app or the GitHub page. Same page as in Smart Tools.</summary>
public partial class ContactDeveloperView : UserControl
{
    private const string EmailAddress = "contactalanisaac@gmail.com";
    private const string GitHubUrl = "https://github.com/Dev-Alan-Isaac";

    public ContactDeveloperView() => InitializeComponent();

    private void BtnContactEmail_Click(object sender, RoutedEventArgs e) =>
        SetContactStatus(OpenUrl($"mailto:{EmailAddress}") ? null : Loc.T("Str_Contact_NoMail"));

    private void BtnContactGitHub_Click(object sender, RoutedEventArgs e) =>
        SetContactStatus(OpenUrl(GitHubUrl) ? null : Loc.T("Str_Contact_NoBrowser"));

    private void SetContactStatus(string? message)
    {
        TxtContactStatus.Text = message ?? "";
        TxtContactStatus.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;   // no default mail app or browser: say so, do not crash
        }
    }
}
