using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoinTrace.WPF.Controls;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Asks for one to three passwords. <c>check</c> gets what was typed (one char[] per field, wiped afterwards) and returns
/// the text of what is wrong, or null when it worked; on null the dialog closes.
/// </summary>
public partial class PasswordDialogView : UserControl
{
    private readonly PasswordBox[] _boxes;
    private readonly int _count;
    private readonly Func<char[][], Task<string?>> _check;
    private readonly Action _close;

    public PasswordDialogView(string title, string intro, string[] labels, Func<char[][], Task<string?>> check, Action close)
    {
        InitializeComponent();
        _count = Math.Clamp(labels.Length, 1, 3);
        _check = check;
        _close = close;
        _boxes = [Pw1, Pw2, Pw3];
        foreach (var box in _boxes) PasswordReveal.WrapInPlace(box);   // adds the eye (show as plain text)

        TxtTitle.Text = title;
        TxtIntro.Text = intro;
        TxtIntro.Visibility = intro.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Label1.Text = labels[0];
        if (_count > 1) Label2.Text = labels[1];
        if (_count > 2) Label3.Text = labels[2];
        Row2.Visibility = _count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Row3.Visibility = _count > 2 ? Visibility.Visible : Visibility.Collapsed;

        BtnCancel.Click += (_, _) => _close();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(Pw1), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Pw_Changed(object sender, RoutedEventArgs e) => TxtError.Visibility = Visibility.Collapsed;

    private async void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        BtnOk.IsEnabled = false;
        var typed = _boxes.Take(_count).Select(PasswordText.Read).ToArray();
        string? problem;
        try
        {
            problem = await _check(typed);
        }
        finally
        {
            foreach (var chars in typed) AppLock.Wipe(chars);
        }

        if (problem == null)
        {
            _close();
            return;
        }
        TxtError.Text = problem;
        TxtError.Visibility = Visibility.Visible;
        BtnOk.IsEnabled = true;
    }
}
