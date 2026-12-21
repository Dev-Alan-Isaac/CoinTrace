using System.Windows.Input;

namespace CoinTrace.WPF.View;

/// <summary>Dialog card: the cursor starts in the first field (named First).</summary>
public partial class BorrowerEditorView : System.Windows.Controls.UserControl
{
    public BorrowerEditorView()
    {
        InitializeComponent();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => Keyboard.Focus(First));
    }
}
