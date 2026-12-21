using System.Windows.Input;

namespace CoinTrace.WPF.View;

/// <summary>Dialog card: the cursor starts in the first field (named First).</summary>
public partial class ConfirmDialogView : System.Windows.Controls.UserControl
{
    public ConfirmDialogView()
    {
        InitializeComponent();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(First));
    }
}
