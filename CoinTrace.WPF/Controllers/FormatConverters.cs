using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using CoinTrace.WPF.Services;
using MaterialDesignThemes.Wpf;

namespace CoinTrace.WPF.View
{
    /// <summary>
    /// Shows an amount with the currency symbol from Settings: {Binding Amount, Converter={StaticResource Money}}.
    /// ConverterParameter: "signed" for +/- ("+₱5,000.00"), "left" to add " left" ("₱14,950.00 left").
    /// Used instead of StringFormat=N2 because WPF's StringFormat can't pick up the app's setting.
    /// </summary>
    public class MoneyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            decimal? amount = ToDecimal(value);
            if (amount == null) return string.Empty;

            string mode = parameter as string ?? string.Empty;
            string text = mode.Equals("signed", StringComparison.OrdinalIgnoreCase)
                ? Fmt.SignedMoney(amount.Value)
                : Fmt.Money(amount.Value);

            return mode.Equals("left", StringComparison.OrdinalIgnoreCase) ? text + Loc.Get("Str_Chart_Left") : text;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;

        private static decimal? ToDecimal(object value)
        {
            switch (value)
            {
                case decimal d: return d;
                case double db: return (decimal)db;
                case float f: return (decimal)f;
                case int i: return i;
                case long l: return l;
                default: return null;
            }
        }
    }

    /// <summary>
    /// Shows a date in the format from Settings: {Binding DueDate, Converter={StaticResource Date}}.
    /// A null date shows as "-" (or the ConverterParameter, if given).
    /// </summary>
    public class DateConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is DateTime date) return Fmt.Date(date);
            return parameter as string ?? "-";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    /// <summary>
    /// Shows an account's name from its ID: {Binding AccountId, Converter={StaticResource AccountName}}.
    /// No account = "-" (or the ConverterParameter).
    /// </summary>
    public class AccountNameConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is int id && AccountManager.Instance.Find(id) is Models.Account account)
                return account.Name;
            return parameter as string ?? "-";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    // =====================================================================
    //  Report charts (moved here from ReportControls.cs)
    // =====================================================================

    /// <summary>
    /// Shared building blocks for the report pages, built in code so both
    /// reports use exactly the same chart rules:
    ///
    ///   - one value axis starting at 0, a "nice" top value, 4 light gridlines
    ///   - two series side by side per month, 2px apart, 4px rounded tops
    ///   - series colors are a validated colorblind-safe pair (blue #3987E5 /
    ///     orange #D95926 - pass contrast + CVD checks on light AND dark surfaces)
    ///   - a legend (2 series), and a tooltip per month over the whole column
    ///     (bigger hit target than the bars), so no value relies on color alone
    ///   - all text uses the theme's text colors, never the series colors
    /// </summary>
    public static class ReportColors
    {
        public const string SeriesA = "#3987E5";   // blue
        public const string SeriesB = "#D95926";   // orange

        public static Brush Brush(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }

        /// <summary>15,000 -> "15K", 1,250,000 -> "1.25M" (axis labels only - tooltips show full amounts).</summary>
        public static string Compact(decimal value)
        {
            var abs = Math.Abs(value);
            if (abs >= 1_000_000m) return (value / 1_000_000m).ToString("0.##", CultureInfo.CurrentCulture) + "M";
            if (abs >= 1_000m) return (value / 1_000m).ToString("0.##", CultureInfo.CurrentCulture) + "K";
            return value.ToString("0.##", CultureInfo.CurrentCulture);
        }

        /// <summary>Rounds up to 1, 2, 2.5 or 5 x 10^n so axis labels are round numbers.</summary>
        public static decimal NiceCeiling(decimal value)
        {
            if (value <= 0m) return 1m;
            double v = (double)value;
            double exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / exp;
            double nice = f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10;
            return (decimal)(nice * exp);
        }
    }

    /// <summary>Two-series monthly bar chart (e.g. Lent vs Collected over 12 months).</summary>
    public class GroupedBarChart : UserControl
    {
        private const int GridSteps = 4;

        public string SeriesAName { get; set; } = "A";
        public string SeriesBName { get; set; } = "B";

        public GroupedBarChart()
        {
            MinHeight = 200;
        }

        public void SetData(IList<ReportCalculator.MonthPoint> points)
        {
            points = points ?? new List<ReportCalculator.MonthPoint>();
            decimal max = points.Count == 0 ? 0m : points.Max(p => Math.Max(p.A, p.B));
            decimal top = ReportColors.NiceCeiling(max);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                  // legend
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // plot
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                  // month labels
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });          // y labels
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---- legend (2 series -> always shown)
            var legend = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10) };
            legend.Children.Add(LegendItem(SeriesAName, "ChartSeries1"));
            legend.Children.Add(LegendItem(SeriesBName, "ChartSeries3"));
            Grid.SetColumn(legend, 1);
            root.Children.Add(legend);

            // ---- y labels + gridlines
            var yLabels = new Grid();
            var gridLines = new Grid();
            for (int i = 0; i < GridSteps; i++)
            {
                yLabels.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                gridLines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                var label = MutedText(ReportColors.Compact(top * (GridSteps - i) / GridSteps), 10.5);
                label.VerticalAlignment = VerticalAlignment.Top;
                label.HorizontalAlignment = HorizontalAlignment.Right;
                label.Margin = new Thickness(0, -7, 8, 0);
                Grid.SetRow(label, i);
                yLabels.Children.Add(label);

                var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Opacity = 0.6 };
                line.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
                Grid.SetRow(line, i);
                gridLines.Children.Add(line);
            }
            var zero = MutedText("0", 10.5);
            zero.VerticalAlignment = VerticalAlignment.Bottom;
            zero.HorizontalAlignment = HorizontalAlignment.Right;
            zero.Margin = new Thickness(0, 0, 8, -7);
            Grid.SetRow(zero, GridSteps - 1);
            yLabels.Children.Add(zero);

            var baseline = new Border { BorderThickness = new Thickness(0, 0, 0, 1), VerticalAlignment = VerticalAlignment.Bottom };
            baseline.SetResourceReference(Border.BorderBrushProperty, "TextSecondary");
            baseline.Opacity = 0.5;
            Grid.SetRow(baseline, GridSteps - 1);
            gridLines.Children.Add(baseline);

            Grid.SetRow(yLabels, 1);
            root.Children.Add(yLabels);

            var plot = new Grid();
            plot.Children.Add(gridLines);

            // ---- bars: one column per month, two bars side by side
            var bars = new UniformGrid { Rows = 1, Columns = Math.Max(1, points.Count) };

            foreach (var p in points)
            {
                // Transparent background = the whole column is the hover target.
                var cell = new Grid { Background = Brushes.Transparent, Margin = new Thickness(4, 0, 4, 0) };
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });   // 2px gap between the pair
                cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var barA = Bar(p.A, top, "ChartSeries1");
                var barB = Bar(p.B, top, "ChartSeries3");
                Grid.SetColumn(barB, 2);
                cell.Children.Add(barA);
                cell.Children.Add(barB);

                cell.ToolTip = new TextBlock
                {
                    Text = $"{p.LongLabel}\n{SeriesAName}: {p.A.ToMoney()}\n{SeriesBName}: {p.B.ToMoney()}"
                };
                ToolTipService.SetInitialShowDelay(cell, 100);
                bars.Children.Add(cell);
            }
            plot.Children.Add(bars);

            if (max <= 0m)
            {
                var empty = MutedText(Loc.Get("Str_Chart_NothingRecordedInThe"), 12);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.VerticalAlignment = VerticalAlignment.Center;
                plot.Children.Add(empty);
            }

            Grid.SetRow(plot, 1);
            Grid.SetColumn(plot, 1);
            root.Children.Add(plot);

            // ---- month labels (year shown on January and on the first month)
            var months = new UniformGrid { Rows = 1, Columns = Math.Max(1, points.Count), Margin = new Thickness(0, 6, 0, 0) };
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                bool withYear = i == 0 || p.Month.Month == 1;
                var label = MutedText(withYear ? Loc.Format("Str_Chart_01Yy", p.Label, p.Month) : p.Label, 10.5);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                months.Children.Add(label);
            }
            Grid.SetRow(months, 2);
            Grid.SetColumn(months, 1);
            root.Children.Add(months);

            Content = root;
        }

        /// <summary>A bar filling value/top of the height: rows (1-p)* over p* - no pixel math needed.</summary>
        private static Grid Bar(decimal value, decimal top, string brushKey)
        {
            double share = top <= 0m ? 0 : (double)Math.Max(0m, Math.Min(1m, value / top));
            var holder = new Grid();
            holder.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - share, GridUnitType.Star) });
            holder.RowDefinitions.Add(new RowDefinition { Height = new GridLength(share, GridUnitType.Star) });

            if (share > 0)
            {
                var bar = new Border
                {
                    // Background set from the theme token below
                    CornerRadius = new CornerRadius(6, 6, 0, 0),
                    MinHeight = 2,
                    MaxWidth = 26,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                bar.SetResourceReference(Border.BackgroundProperty, brushKey);
                Grid.SetRow(bar, 1);
                holder.Children.Add(bar);
            }
            return holder;
        }

        private static UIElement LegendItem(string name, string brushKey)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0) };
            var swatch = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            swatch.SetResourceReference(Border.BackgroundProperty, brushKey);
            panel.Children.Add(swatch);
            var text = new TextBlock { Text = name, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            panel.Children.Add(text);
            return panel;
        }

        internal static TextBlock MutedText(string text, double size)
        {
            var block = new TextBlock { Text = text, FontSize = size };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            return block;
        }
    }

    /// <summary>
    /// Ranked rows with a share bar (top borrowers, spending by category...):
    /// icon + label + amount on one line, a thin bar for the share of the total
    /// under it. Label and amount are always written out, so the bar color is
    /// never the only way to read a row.
    /// </summary>
    public class RankedBarList : UserControl
    {
        public string EmptyText { get; set; } = Loc.Get("Str_Chart_NothingToShowYet");

        public void SetData(IEnumerable<ReportCalculator.RankedRow> rows, bool showPercent = true)
        {
            var list = rows?.ToList() ?? new List<ReportCalculator.RankedRow>();
            var stack = new StackPanel();

            if (list.Count == 0)
            {
                var empty = GroupedBarChart.MutedText(EmptyText, 12);
                empty.Margin = new Thickness(0, 6, 0, 6);
                stack.Children.Add(empty);
                Content = stack;
                return;
            }

            foreach (var row in list)
            {
                var item = new Grid { Margin = new Thickness(0, 6, 0, 6), Background = Brushes.Transparent };
                item.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                item.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var color = ReportColors.Brush(row.Color);

                // icon on a soft tint of its color
                var badge = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                badge.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(7), Opacity = 0.18 });
                if (Enum.TryParse(row.Icon, out PackIconKind kind))
                    badge.Children.Add(new PackIcon { Kind = kind, Width = 15, Height = 15, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetRowSpan(badge, 2);
                item.Children.Add(badge);

                var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = new TextBlock { Text = row.Label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                labels.Children.Add(name);
                if (!string.IsNullOrEmpty(row.Sub))
                    labels.Children.Add(GroupedBarChart.MutedText(row.Sub, 10.5));
                Grid.SetColumn(labels, 1);
                item.Children.Add(labels);

                var amount = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0),
                    Text = showPercent ? Loc.Format("Str_Chart_010", row.Amount.ToMoney(), row.Percent) : row.Amount.ToMoney()
                };
                amount.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                Grid.SetColumn(amount, 2);
                item.Children.Add(amount);

                // share bar: p* filled, (100 - p)* track
                var bar = new Grid { Height = 5, Margin = new Thickness(0, 5, 0, 0) };
                double pct = Math.Max(0, Math.Min(100, row.Percent));
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pct, GridUnitType.Star) });
                var track = new Border { CornerRadius = new CornerRadius(3), };
                track.SetResourceReference(Border.BackgroundProperty, "InsetBg");
                Grid.SetColumnSpan(track, 2);
                bar.Children.Add(track);
                if (pct > 0)
                    bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = color });
                Grid.SetRow(bar, 1);
                Grid.SetColumn(bar, 1);
                Grid.SetColumnSpan(bar, 2);
                item.Children.Add(bar);

                item.ToolTip = Loc.Format("Str_Chart_0120", row.Label, row.Amount.ToMoney(), row.Percent);
                stack.Children.Add(item);
            }

            Content = stack;
        }
    }
}
