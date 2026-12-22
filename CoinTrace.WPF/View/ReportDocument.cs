using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using CoinTrace.WPF.Modules;

namespace CoinTrace.WPF.View;

/// <summary>Turns a <see cref="Report"/> into a document: in the theme's colours for the screen, black on white for paper.</summary>
internal static class ReportDocument
{
    public static FlowDocument Build(Report report, bool forPrint, string? notice = null)
    {
        var doc = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = forPrint ? 10 : 13, TextAlignment = TextAlignment.Left };

        void Paint(FrameworkContentElement element, DependencyProperty property, string themeKey, Brush paper)
        {
            if (forPrint) element.SetValue(property, paper);
            else element.SetResourceReference(property, themeKey);
        }
        Paragraph Text(string text, double size, FontWeight weight, Thickness margin, bool muted = false)
        {
            var p = new Paragraph(new Run(text)) { FontSize = size, FontWeight = weight, Margin = margin };
            Paint(p, TextElement.ForegroundProperty, muted ? "TextSecondary" : "TextPrimary", muted ? Brushes.DimGray : Brushes.Black);
            return p;
        }

        double big = forPrint ? 18 : 22, head = forPrint ? 13 : 16, small = forPrint ? 9 : 12;
        doc.Blocks.Add(Text(report.Title, big, FontWeights.SemiBold, new(0)));
        doc.Blocks.Add(Text($"{report.Period}  ·  {Loc.F("Str_Report_Generated", DateTime.Now.ToString("g", System.Globalization.CultureInfo.CurrentUICulture))}",
            small, FontWeights.Normal, new(0, 2, 0, 6), muted: true));
        if (notice != null) doc.Blocks.Add(Text(notice, small, FontWeights.SemiBold, new(0, 4, 0, 4)));

        foreach (var section in report.Sections)
        {
            var title = Text(section.Title, head, FontWeights.SemiBold, new(0, 18, 0, 6));
            title.KeepWithNext = true;
            title.BorderThickness = new(0, 0, 0, 1);
            title.Padding = new(0, 0, 0, 4);
            Paint(title, Block.BorderBrushProperty, "CardBorder", Brushes.Gray);
            doc.Blocks.Add(title);

            if (section.Stats.Count > 0)
            {
                var stats = Grid(Enumerable.Repeat(1.0, section.Stats.Count));
                var labels = new TableRow();
                var values = new TableRow();
                foreach (var s in section.Stats)
                {
                    labels.Cells.Add(new TableCell(Text(s.Label, small, FontWeights.SemiBold, new(0), muted: true)));
                    values.Cells.Add(new TableCell(Text(s.Value, head, FontWeights.SemiBold, new(0))));
                }
                stats.RowGroups[0].Rows.Add(labels);
                stats.RowGroups[0].Rows.Add(values);
                doc.Blocks.Add(stats);
            }

            if (section.Chart is { } chart)
                doc.Blocks.Add(new BlockUIContainer(ReportChartView.Build(chart, forPrint)) { Margin = new(0, 6, 0, 8) });

            foreach (var table in section.Tables)
            {
                // a section with a single table of the same name needs no second title
                if (table.Title != section.Title)
                {
                    var caption = Text(table.Title, forPrint ? 11 : 13, FontWeights.SemiBold, new(0, 8, 0, 4));
                    caption.KeepWithNext = true;
                    doc.Blocks.Add(caption);
                }
                if (table.Rows.Count == 0)
                {
                    doc.Blocks.Add(Text(Loc.T("Str_Report_Nothing"), small, FontWeights.Normal, new(0, 4, 0, 4), muted: true));
                    continue;
                }

                var grid = Grid(table.Headers.Select((_, i) => table.Numeric[i] ? 1.0 : 1.3));
                TableRow Row(string[] cells, bool header)
                {
                    var row = new TableRow();
                    for (int i = 0; i < cells.Length; i++)
                    {
                        var p = Text(cells[i], header ? small : doc.FontSize, header ? FontWeights.SemiBold : FontWeights.Normal, new(0), muted: header);
                        p.TextAlignment = table.Numeric[i] ? TextAlignment.Right : TextAlignment.Left;
                        var cell = new TableCell(p) { Padding = new(8, 4, 8, 4), BorderThickness = new(0, 0, 0, header ? 1 : 0.5) };
                        Paint(cell, TableCell.BorderBrushProperty, "CardBorder", header ? Brushes.Black : Brushes.LightGray);
                        row.Cells.Add(cell);
                    }
                    return row;
                }
                grid.RowGroups[0].Rows.Add(Row(table.Headers, header: true));
                foreach (var cells in table.Rows) grid.RowGroups[0].Rows.Add(Row(cells, header: false));
                doc.Blocks.Add(grid);
            }
        }
        return doc;

        static Table Grid(IEnumerable<double> widths)
        {
            var table = new Table { CellSpacing = 0, Margin = new(0, 2, 0, 6) };
            foreach (double w in widths) table.Columns.Add(new TableColumn { Width = new GridLength(w, GridUnitType.Star) });
            table.RowGroups.Add(new TableRowGroup());
            return table;
        }
    }
}
