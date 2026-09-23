using System.Windows;
using System.Windows.Controls;

namespace CoinTrace.WPF
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void Window_Closing(object sender, ContextMenuEventArgs e)
        {
            // No custom context-menu-closing behavior yet.
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // No responsive layout logic needed yet.
        }
    }
}