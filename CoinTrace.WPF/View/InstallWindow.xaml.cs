using System.ComponentModel;
using System.IO;
using System.Security;
using System.Windows;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Asks before installing, updating the installed copy, or uninstalling; for the first two it also does the copy and shows its progress.</summary>
public partial class InstallWindow : Window
{
    private readonly bool _copies;
    private CancellationTokenSource? _copying;

    /// <summary>The installed exe once the copy is done; null when it was not.</summary>
    public string? InstalledExe { get; private set; }

    /// <summary>The second button was pressed (closing the window with the X is no answer: it asks again next time).</summary>
    public bool Declined { get; private set; }

    private bool Accepted { get; set; }

    private InstallWindow(string heading, string body, string yes, string no, bool copies, bool askDesktop)
    {
        InitializeComponent();
        _copies = copies;
        TxtHeading.Text = heading;
        TxtBody.Text = body;
        BtnYes.Content = yes;
        BtnNo.Content = no;
        ChkDesktop.Visibility = askDesktop ? Visibility.Visible : Visibility.Collapsed;
        if (!askDesktop) ChkDesktop.IsChecked = false;
    }

    public static InstallWindow ForInstall(bool atStart) => new(Loc.T("Str_Install_Heading"), Loc.F("Str_Install_Body", AppInstaller.InstallFolder),
        Loc.T("Str_Install_Yes"), Loc.T(atStart ? "Str_InstallUpdate_No" : "Str_Install_Cancel"), copies: true, askDesktop: true);

    public static InstallWindow ForUpdate(string installed, string running, bool atStart) => new(Loc.T("Str_InstallUpdate_Heading"),
        Loc.F("Str_InstallUpdate_Body", installed, running), Loc.T("Str_InstallUpdate_Yes"),
        Loc.T(atStart ? "Str_InstallUpdate_No" : "Str_Install_Cancel"), copies: true, askDesktop: false);

    /// <summary>True when the user wants to uninstall.</summary>
    public static bool ConfirmUninstall(Window? owner)
    {
        var window = new InstallWindow(Loc.T("Str_Uninstall_Heading"),
            Loc.F("Str_Uninstall_Body", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoinTrace")),
            Loc.T("Str_Uninstall_Yes"), Loc.T("Str_Install_Cancel"), copies: false, askDesktop: false) { Owner = owner };
        window.ShowDialog();
        return window.Accepted;
    }

    private async void BtnYes_Click(object sender, RoutedEventArgs e)
    {
        if (!_copies)
        {
            Accepted = true;
            Close();
            return;
        }

        TxtError.Visibility = Visibility.Collapsed;
        Bar.Value = 0;
        Bar.Visibility = Visibility.Visible;
        BtnYes.IsEnabled = ChkDesktop.IsEnabled = false;
        object no = BtnNo.Content;
        BtnNo.Content = Loc.T("Str_Install_Cancel");
        using (_copying = new CancellationTokenSource())
        {
            try
            {
                InstalledExe = await AppInstaller.InstallAsync(ChkDesktop.IsChecked == true, new Progress<double>(v => Bar.Value = v), _copying.Token);
            }
            catch (OperationCanceledException) { /* the installed version, if any, is as it was */ }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                TxtError.Text = ex.Message;
                TxtError.Visibility = Visibility.Visible;
            }
        }
        _copying = null;
        if (InstalledExe != null)
        {
            Close();
            return;
        }
        Bar.Visibility = Visibility.Collapsed;
        BtnYes.IsEnabled = ChkDesktop.IsEnabled = BtnNo.IsEnabled = true;
        BtnNo.Content = no;
    }

    private void BtnNo_Click(object sender, RoutedEventArgs e)
    {
        if (_copying != null)
        {
            BtnNo.IsEnabled = false;
            _copying.Cancel();
            return;
        }
        Declined = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_copying != null)
        {
            e.Cancel = true;   // the X during the copy means cancel; the window stays until the copy has stopped
            _copying.Cancel();
        }
        base.OnClosing(e);
    }
}
