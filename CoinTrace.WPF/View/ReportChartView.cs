using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>
/// Draws the charts of a report with plain WPF elements, so they print as they show. The figures of every chart are also in the table under it,
/// and the screen shows them when the pointer is on a bar.
/// </summary>
internal static class ReportChartView
{
    private const double PlotHeight = 150, BarWidth = 22, AxisWidth = 74;

    public static FrameworkElement Build(ReportChart chart, bool forPrint)
        => chart.Kind == ChartKind.Columns ? Columns(chart, forPrint) : Bars(chart, forPrint);

    // ============================================================ colours

    /// <summary>The series colours, stepped for the surface they are on (paper counts as light).</summary>
    private static Brush Series(ChartColor color, bool forPrint)
    {
        bool dark = !forPrint && Application.Current.TryFindResource("CardBg") is SolidColorBrush { Color.R: < 128 };
        string hex = color switch
        {
            ChartColor.First => dark ? "#338CED" : "#257DE0",
            ChartColor.Second => dark ? "#E76624" : "#F47230",
            ChartColor.Good => dark ? "#4ADE80" : "#15803D",
            _ => dark ? "#F87171" : "#B91C1C",
        };
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    private static TextBlock Label(string text, bool forPrint, bool muted = true)
    {
        var label = new TextBlock { Text = text, FontSize = forPrint ? 9 : 12, TextWrapping = TextWrapping.NoWrap };
        if (forPrint) label.Foreground = muted ? Brushes.DimGray : Brushes.Black;
        else label.SetResourceReference(TextBlock.ForegroundProperty, muted ? "TextSecondary" : "TextPrimary");
        return label;
    }

    private static Border Line(bool forPrint)
    {
        var line = new Border { Height = 1 };
        if (forPrint) line.Background = Brushes.LightGray;
        else line.SetResourceReference(Border.BackgroundProperty, "CardBorder");
        return line;
    }

    // ============================================================ grouped columns (lent vs collected)

    private static FrameworkElement Columns(ReportChart chart, bool forPrint)
    {
        var panel = new StackPanel();

        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(AxisWidth, 0, 0, 8) };
        foreach (var s in chart.Series)
        {
            legend.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new(2), Background = Series(s.Color, forPrint), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 6, 0) });
            var name = Label(s.Name, forPrint, muted: false);
            name.Margin = new(0, 0, 18, 0);
            legend.Children.Add(name);
        }
        panel.Children.Add(legend);

        var plot = new Grid();
        plot.ColumnDefinitions.Add(new ColumnDefinition { Width = new(AxisWidth) });
        foreach (var _ in chart.Categories) plot.ColumnDefinitions.Add(new ColumnDefinition());
        plot.RowDefinitions.Add(new RowDefinition { Height = new(PlotHeight + 8) });
        plot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // three hairlines with their amounts: the top, the middle and the baseline
        foreach (var (share, text) in new[] { (1.0, chart.AxisTop), (0.5, chart.AxisMiddle), (0.0, chart.AxisZero) })
        {
            var line = Line(forPrint);
            line.VerticalAlignment = VerticalAlignment.Bottom;
            line.Margin = new(0, 0, 0, PlotHeight * share);
            Grid.SetColumn(line, 1);
            Grid.SetColumnSpan(line, chart.Categories.Count);
            plot.Children.Add(line);
            var value = Label(text, forPrint);
            value.VerticalAlignment = VerticalAlignment.Bottom;
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.Margin = new(0, 0, 8, PlotHeight * share - 6);
            plot.Children.Add(value);
        }

        double top = (double)chart.Max;
        for (int i = 0; i < chart.Categories.Count; i++)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var s in chart.Series)
            {
                double value = (double)s.Values[i];
                group.Children.Add(new Border
                {
                    Width = BarWidth,
                    Height = value <= 0 || top <= 0 ? 0 : Math.Max(2, PlotHeight * value / top),
                    Margin = new(1, 0, 1, 0),   // 2 px between the two bars of a month
                    CornerRadius = new(4, 4, 0, 0),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Background = Series(s.Color, forPrint),
                    ToolTip = $"{chart.Categories[i]} · {s.Name}: {s.Labels[i]}",
                });
            }
            Grid.SetColumn(group, i + 1);
            plot.Children.Add(group);

            var month = Label(chart.Categories[i], forPrint);
            month.HorizontalAlignment = HorizontalAlignment.Center;
            month.Margin = new(0, 4, 0, 0);
            Grid.SetColumn(month, i + 1);
            Grid.SetRow(month, 1);
            plot.Children.Add(month);
        }
        panel.Children.Add(plot);
        return panel;
    }

    // ============================================================ horizontal bars (loans by status)

    private static FrameworkElement Bars(ReportChart chart, bool forPrint)
    {
        var series = chart.Series;   // one bar each: its name, value and colour
        var panel = new StackPanel();
        foreach (var s in series)
        {
            double value = (double)s.Values[0], rest = Math.Max(0, (double)chart.Max - value);
            var row = new Grid { Margin = new(0, 3, 0, 3), Background = Brushes.Transparent, ToolTip = $"{s.Name}: {s.Labels[0]}" };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(AxisWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(value, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(value == 0 && rest == 0 ? 1 : rest, GridUnitType.Star) });

            var name = Label(s.Name, forPrint, muted: false);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            var bar = new Border { Height = 18, CornerRadius = new(0, 4, 4, 0), Background = Series(s.Color, forPrint) };
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);
            var count = Label(s.Values[0].ToString("0"), forPrint, muted: false);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.Margin = new(8, 0, 0, 0);
            Grid.SetColumn(count, 2);
            row.Children.Add(count);
            panel.Children.Add(row);
        }
        return panel;
    }
}
