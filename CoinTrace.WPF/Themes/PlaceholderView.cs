using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.Controllers
{
    /// <summary>
    /// Stand-in page for a sidebar entry whose real view isn't built yet
    /// (e.g. Deposits). Navigation still works end-to-end - clicking the
    /// entry shows this card instead of leaving the previous page on screen
    /// or crashing. When the real view exists, swap it in with a one-line
    /// change in MainWindow.xaml.cs.
    ///
    /// Built in code rather than XAML so it's a single file to drop in.
    /// Colors come from the same theme keys as every other view, so it
    /// follows Light/Dark switching.
    /// </summary>
    public class PlaceholderView : UserControl
    {
        public PlaceholderView(string title, string message, PackIconKind icon)
        {
            SetResourceReference(BackgroundProperty, "ContentBg");

            var card = new Border
            {
                Margin = new Thickness(16),
                Padding = new Thickness(40, 36, 40, 36),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 460
            };
            card.SetResourceReference(StyleProperty, "CardStyle");

            var badge = new Border
            {
                Width = 56,
                Height = 56,
                CornerRadius = new CornerRadius(14),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new PackIcon
                {
                    Kind = icon,
                    Width = 28,
                    Height = 28,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentGradient");

            var titleText = new TextBlock
            {
                Text = title,
                Margin = new Thickness(0, 16, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            titleText.SetResourceReference(StyleProperty, "PageTitle");

            var messageText = new TextBlock
            {
                Text = message,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            messageText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            var comingSoon = new Border
            {
                Margin = new Thickness(0, 18, 0, 0),
                Padding = new Thickness(10, 3, 10, 3),
                CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock { Text = "Coming soon", FontSize = 11, FontWeight = FontWeights.SemiBold }
            };
            comingSoon.SetResourceReference(Border.BackgroundProperty, "AccentColorSubtle");
            ((TextBlock)comingSoon.Child).SetResourceReference(TextBlock.ForegroundProperty, "AccentColor");

            var stack = new StackPanel();
            stack.Children.Add(badge);
            stack.Children.Add(titleText);
            stack.Children.Add(messageText);
            stack.Children.Add(comingSoon);

            card.Child = stack;
            Content = card;
        }
    }
}
