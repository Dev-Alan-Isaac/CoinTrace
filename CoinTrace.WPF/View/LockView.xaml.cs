using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CoinTrace.WPF.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

public partial class LockView : UserControl
{
    // Each check is slow on purpose, so it waits for a short pause in the typing instead of running on every key.
    private readonly DispatcherTimer _typingPause = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public LockView()
    {
        InitializeComponent();
        _typingPause.Tick += TypingPause_Tick;
        PasswordReveal.WrapInPlace(PwBox);   // adds the eye (show as plain text)
    }

    /// <summary>Clears the box and puts the cursor in it (called each time the lock screen appears).</summary>
    public void Reset()
    {
        PwBox.Clear();
        TxtError.Visibility = Visibility.Collapsed;
        BtnUnlock.IsEnabled = true;
        Dispatcher.BeginInvoke(() => Keyboard.Focus(PwBox), DispatcherPriority.Input);
    }

    private void PwBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        TxtError.Visibility = Visibility.Collapsed;
        _typingPause.Stop();
        if (PwBox.SecurePassword.Length >= AppLock.MinPasswordLength) _typingPause.Start();
    }

    /// <summary>Unlocks by itself once the right password is typed. A wrong one says nothing: the user may still be typing.</summary>
    private async void TypingPause_Tick(object? sender, EventArgs e)
    {
        _typingPause.Stop();
        char[] typed = PasswordText.Read(PwBox);
        try
        {
            if (await AppLock.Instance.UnlockAsync(typed)) PwBox.Clear();
        }
        finally
        {
            AppLock.Wipe(typed);
        }
    }

    private async void BtnUnlock_Click(object sender, RoutedEventArgs e)
    {
        if (PwBox.SecurePassword.Length == 0) return;
        _typingPause.Stop();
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
