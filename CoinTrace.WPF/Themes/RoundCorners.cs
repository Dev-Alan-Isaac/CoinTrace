using System.Windows;
using System.Windows.Media;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Rounds the corners of any element (used for DataGrids, which have no Border of their own to round).
    /// A Clip does not push the content through an offscreen bitmap, so text stays crisp and scrolling stays fast.
    /// Usage: &lt;Setter Property="local:RoundCorners.Radius" Value="12" /&gt;
    /// </summary>
    public static class RoundCorners
    {
        public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
            "Radius", typeof(double), typeof(RoundCorners), new PropertyMetadata(0d, OnRadiusChanged));

        public static double GetRadius(DependencyObject d) => (double)d.GetValue(RadiusProperty);
        public static void SetRadius(DependencyObject d, double value) => d.SetValue(RadiusProperty, value);

        private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not FrameworkElement fe) return;
            fe.SizeChanged -= OnSizeChanged;
            if ((double)e.NewValue > 0)
            {
                fe.SizeChanged += OnSizeChanged;
                Apply(fe);
            }
            else
            {
                fe.ClearValue(UIElement.ClipProperty);
            }
        }

        private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((FrameworkElement)sender);

        private static void Apply(FrameworkElement fe)
        {
            double r = GetRadius(fe);
            if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0) return;
            var clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), r, r);
            clip.Freeze();
            fe.Clip = clip;
        }
    }
}
