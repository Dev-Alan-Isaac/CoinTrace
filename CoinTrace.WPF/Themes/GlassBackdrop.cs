using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// "Sandblasted glass" behind dialogs: blurs the page layers under an overlay scrim.
    /// The scrim itself supplies the translucent, theme-tinted veil (GlassScrim brush).
    ///
    /// Convention: inside the overlay host Panel, everything declared BEFORE the scrim is
    /// page content (gets blurred); everything after it is a dialog (stays sharp).
    /// </summary>
    public static class GlassBackdrop
    {
        private const double BlurRadius = 18;

        public static void Show(FrameworkElement scrim)
        {
            foreach (var layer in PageLayers(scrim))
            {
                if (layer.Effect is BlurEffect) continue;   // already frosted (dialog handing off to another)
                var blur = new BlurEffect { Radius = UiMotion.Enabled ? 0 : BlurRadius, KernelType = KernelType.Gaussian };
                layer.Effect = blur;
                if (UiMotion.Enabled)
                    blur.BeginAnimation(BlurEffect.RadiusProperty,
                        new DoubleAnimation(0, BlurRadius, System.TimeSpan.FromMilliseconds(180)));
            }
        }

        public static void Hide(FrameworkElement scrim)
        {
            foreach (var layer in PageLayers(scrim))
                layer.Effect = null;
        }

        private static IEnumerable<UIElement> PageLayers(FrameworkElement scrim)
        {
            if (scrim.Parent is not Panel host) yield break;
            foreach (UIElement child in host.Children)
            {
                if (ReferenceEquals(child, scrim)) yield break;
                yield return child;
            }
        }
    }
}
