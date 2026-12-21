using System.Windows;
using CoinTrace.WPF.ViewModels;

namespace CoinTrace.WPF.View;

public partial class MainWindow : Window
{
    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;
    }
}
