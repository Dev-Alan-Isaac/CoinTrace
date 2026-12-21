using System.Windows;
using System.Windows.Controls;

namespace CoinTrace.WPF.View;

public partial class ConfirmDialogView : UserControl
{
    private readonly Action _confirmed;
    private readonly Action _close;

    /// <param name="danger">The confirm button is red (for something that removes or replaces data).</param>
    public ConfirmDialogView(string title, string text, string confirmText, bool danger, Action confirmed, Action close)
    {
        InitializeComponent();
        _confirmed = confirmed;
        _close = close;
        TxtTitle.Text = title;
        TxtText.Text = text;
        BtnConfirm.Content = confirmText;
        BtnConfirm.Style = (Style)FindResource(danger ? "DangerButtonStyle" : "AccentPrimaryButtonStyle");
        BtnCancel.Click += (_, _) => _close();
    }

    private void BtnConfirm_Click(object sender, RoutedEventArgs e)
    {
        _close();
        _confirmed();
    }
}
