using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

public partial class LockView : UserControl
{
    public LockView()
    {
        InitializeComponent();
        PasswordReveal.WrapInPlace(PwBox);   // adds the eye (show as plain text)
    }

    /// <summary>Clears the box and puts the cursor in it (called each time the lock screen appears).</summary>
    public void Reset()
    {
        PwBox.Clear();
        TxtError.Visibility = Visibility.Collapsed;
        BtnUnlock.IsEnabled = true;
        Dispatcher.BeginInvoke(() => Keyboard.Focus(PwBox), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void PwBox_PasswordChanged(object sender, RoutedEventArgs e) => TxtError.Visibility = Visibility.Collapsed;

    private async void BtnUnlock_Click(object sender, RoutedEventArgs e)
    {
        if (PwBox.SecurePassword.Length == 0) return;
        BtnUnlock.IsEnabled = false;   // the check takes a moment; one try at a time
        char[] typed = PasswordText.Read(PwBox);
        try
        {
            if (await AppLock.Instance.UnlockAsync(typed))
            {
                PwBox.Clear();   // nothing typed stays behind once unlocked (MainWindow hides this screen)
                return;
            }
        }
        finally
        {
            AppLock.Wipe(typed);
        }

        PwBox.Clear();
        TxtError.Visibility = Visibility.Visible;
        BtnUnlock.IsEnabled = true;
        Keyboard.Focus(PwBox);
    }
}
