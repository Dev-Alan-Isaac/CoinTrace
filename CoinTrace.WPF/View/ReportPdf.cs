using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using CoinTrace.WPF.Modules;
using Microsoft.Win32;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace CoinTrace.WPF.View;

/// <summary>
/// Draws a report (or a payment receipt) into a styled PDF file with PDFsharp: a colour band with the title, cards for the figures, charts, and
/// tables that carry their header over to the next page. It always uses the same light colours, whatever the theme.
/// </summary>
internal static class ReportPdf
{
    private const double Margin = 40, RowPad = 5, BandHeight = 92;

    private static readonly XColor Accent = Color("#3563D4"), Ink = Color("#111827"), Muted = Color("#6B7280"), Rule = Color("#E5E7EB"),
        Soft = Color("#F3F5FA"), AccentSoft = Color("#E8EEFB");

    private static XColor Color(string hex) => XColor.FromArgb(Convert.ToInt32(hex[1..3], 16), Convert.ToInt32(hex[3..5], 16), Convert.ToInt32(hex[5..7], 16));

    private static XColor Series(ChartColor color) => Color(color switch
    {
        ChartColor.First => "#257DE0",
        ChartColor.Second => "#F47230",
        ChartColor.Good => "#15803D",
        _ => "#B91C1C",
    });

    private static XFont Font(double size, bool bold = false) => new("Segoe UI", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    /// <summary>Letter where it is the usual paper, A4 elsewhere.</summary>
    private static PageSize Paper => RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "CA" or "MX" or "CO" or "CL" ? PageSize.Letter : PageSize.A4;

    /// <summary>The page being drawn and how far down it is.</summary>
    private sealed class Writer
    {
        public readonly PdfDocument Document = new();
        public XGraphics G = null!;
        public double Y, Width, Height;
        private readonly string _title;

        public Writer(string title)
        {
            _title = title;
            Document.Info.Title = $"Coin Trace - {title}";
            Document.Info.Creator = "Coin Trace";
            NewPage();
        }

        public double Inner => Width - 2 * Margin;
        public double Bottom => Height - Margin - 16;

        public void NewPage()
        {
            G?.Dispose();
            var page = Document.AddPage();
            page.Size = Paper;
            G = XGraphics.FromPdfPage(page);
            Width = page.Width.Point;
            Height = page.Height.Point;
            Y = Margin;
        }

        /// <summary>Starts a new page when <paramref name="height"/> does not fit on this one.</summary>
        public bool Need(double height)
        {
            if (Y + height <= Bottom) return false;
            NewPage();
            return true;
        }

        public void Band(string subtitle)
        {
            G.DrawRectangle(new XSolidBrush(Accent), 0, 0, Width, BandHeight);
            Text("COIN TRACE", Font(9, true), XColor.FromArgb(200, 255, 255, 255), Margin, 18, Inner);
            Text(_title, Font(24, true), XColors.White, Margin, 32, Inner);
            Text(subtitle, Font(10), XColor.FromArgb(225, 255, 255, 255), Margin, 66, Inner);
            Y = BandHeight + 18;
        }

        /// <summary>One line, cut with "…" when it is too long.</summary>
        public void Text(string text, XFont font, XColor color, double x, double y, double width, bool right = false)
        {
            string shown = text;
            if (G.MeasureString(shown, font).Width > width)
            {
                while (shown.Length > 1 && G.MeasureString(shown + "…", font).Width > width) shown = shown[..^1];
                shown += "…";
            }
            var format = right ? XStringFormats.TopRight : XStringFormats.TopLeft;
            G.DrawString(shown, font, new XSolidBrush(color), new XRect(x, y, width, font.Height), format);
        }

        public void Save(string path)
        {
            G.Dispose();
            var font = Font(8);
            for (int i = 0; i < Document.PageCount; i++)
            {
                using var g = XGraphics.FromPdfPage(Document.Pages[i]);
                double y = Height - Margin + 6;
                g.DrawLine(new XPen(Rule, 0.6), Margin, y - 6, Width - Margin, y - 6);
                g.DrawString($"Coin Trace  ·  {_title}", font, new XSolidBrush(Muted), new XRect(Margin, y, Inner, 12), XStringFormats.TopLeft);
                g.DrawString($"{i + 1} / {Document.PageCount}", font, new XSolidBrush(Muted), new XRect(Margin, y, Inner, 12), XStringFormats.TopRight);
            }
            Document.Save(path);
        }
    }

    // ============================================================ report

    public static void Save(Report report, string path, string? notice = null)
    {
        var w = new Writer(report.Title);
        w.Band($"{report.Period}  ·  {Loc.F("Str_Report_Generated", DateTime.Now.ToString("g", CultureInfo.CurrentUICulture))}");
        if (notice != null)
        {
            w.Text(notice, Font(9, true), Series(ChartColor.Bad), Margin, w.Y, w.Inner);
            w.Y += 18;
        }

        foreach (var section in report.Sections)
        {
            w.Need(120);   // a heading never stays alone at the bottom
            w.G.DrawRoundedRectangle(new XSolidBrush(Accent), Margin, w.Y + 2, 4, 15, 2, 2);
            w.Text(section.Title, Font(14, true), Ink, Margin + 12, w.Y, w.Inner - 12);
            w.Y += 27;
            if (section.Stats.Count > 0) Cards(w, section.Stats);
            if (section.Chart is { } chart) Chart(w, chart);
            foreach (var table in section.Tables)
            {
                if (table.Title != section.Title)
                {
                    w.Need(60);
                    w.Text(table.Title, Font(10.5, true), Ink, Margin, w.Y, w.Inner);
                    w.Y += 18;
                }
                Table(w, table);
            }
            w.Y += 8;
        }
        w.Save(path);
    }

    private static void Cards(Writer w, IReadOnlyList<ReportStat> stats)
    {
        const int perRow = 3;
        const double gap = 8, height = 46;
        for (int start = 0; start < stats.Count; start += perRow)
        {
            w.Need(height);
            var row = stats.Skip(start).Take(perRow).ToList();
            double width = (w.Inner - gap * (perRow - 1)) / perRow;
            for (int i = 0; i < row.Count; i++)
            {
                double x = Margin + i * (width + gap);
                w.G.DrawRoundedRectangle(new XSolidBrush(Soft), x, w.Y, width, height, 10, 10);
                w.Text(row[i].Label, Font(8.5), Muted, x + 10, w.Y + 7, width - 20);
                // long values (several currencies) shrink to fit before they are cut
                var font = Font(14, true);
                for (double size = 13; size > 8 && w.G.MeasureString(row[i].Value, font).Width > width - 20; size--) font = Font(size, true);
                w.Text(row[i].Value, font, Ink, x + 10, w.Y + 21, width - 20);
            }
            w.Y += height + gap;
        }
        w.Y += 4;
    }

    private static void Table(Writer w, ReportTable table)
    {
        var normal = Font(9);
        var bold = Font(8.5, true);
        if (table.Rows.Count == 0)
        {
            w.Need(20);
            w.Text(Loc.T("Str_Report_Nothing"), normal, Muted, Margin, w.Y, w.Inner);
            w.Y += 22;
            return;
        }

        // columns share the width by the longest text in each, within limits
        var wanted = table.Headers.Select((h, i) => Math.Clamp(
            table.Rows.Select(r => w.G.MeasureString(r[i], normal).Width).Append(w.G.MeasureString(h, bold).Width).Max() + 2 * RowPad + 4, 44, 200)).ToList();
        var widths = wanted.Select(x => x * w.Inner / wanted.Sum()).ToList();
        double height = normal.Height + 2 * RowPad;

        void Line(string[] cells, XFont font, XColor color, XColor? fill)
        {
            if (fill is { } f) w.G.DrawRectangle(new XSolidBrush(f), Margin, w.Y, w.Inner, height);
            double x = Margin;
            for (int i = 0; i < cells.Length; i++)
            {
                w.Text(cells[i], font, color, x + RowPad, w.Y + RowPad, widths[i] - 2 * RowPad, table.Numeric[i]);
                x += widths[i];
            }
            w.G.DrawLine(new XPen(Rule, 0.5), Margin, w.Y + height, Margin + w.Inner, w.Y + height);
            w.Y += height;
        }
        void Header() => Line(table.Headers, bold, Accent, AccentSoft);

        w.Need(height * 2);
        Header();
        for (int i = 0; i < table.Rows.Count; i++)
        {
            if (w.Need(height)) Header();
            Line(table.Rows[i], normal, Ink, i % 2 == 1 ? Soft : null);
        }
        w.Y += 10;
    }

    private static void Chart(Writer w, ReportChart chart)
    {
        if (chart.Kind == ChartKind.Bars)
        {
            double max = Math.Max(1, (double)chart.Max);
            w.Need(chart.Series.Count * 18 + 8);
            foreach (var s in chart.Series)
            {
                double length = (w.Inner - 130) * (double)s.Values[0] / max;
                w.Text(s.Name, Font(9), Ink, Margin, w.Y + 1, 80);
                if (length > 0) w.G.DrawRoundedRectangle(new XSolidBrush(Series(s.Color)), Margin + 88, w.Y + 2, Math.Max(4, length), 11, 4, 4);
                w.Text(s.Labels[0], Font(9, true), Ink, Margin + 94 + length, w.Y + 1, 36);
                w.Y += 18;
            }
            w.Y += 8;
            return;
        }

        const double plot = 120, axis = 70;
        w.Need(plot + 46);
        double legend = Margin + axis;
        foreach (var s in chart.Series)
        {
            w.G.DrawRoundedRectangle(new XSolidBrush(Series(s.Color)), legend, w.Y + 2, 8, 8, 2, 2);
            w.Text(s.Name, Font(8.5), Ink, legend + 12, w.Y, 140);
            legend += 30 + w.G.MeasureString(s.Name, Font(8.5)).Width;
        }
        w.Y += 20;

        double baseline = w.Y + plot;
        foreach (var (share, text) in new[] { (1.0, chart.AxisTop), (0.5, chart.AxisMiddle), (0.0, chart.AxisZero) })
        {
            double y = baseline - plot * share;
            w.G.DrawLine(new XPen(Rule, 0.6), Margin + axis, y, Margin + w.Inner, y);
            w.Text(text, Font(8), Muted, Margin, y - 6, axis - 8, right: true);
        }
        double slot = (w.Inner - axis) / chart.Categories.Count, bar = Math.Min(16, (slot - 6) / Math.Max(1, chart.Series.Count));
        for (int i = 0; i < chart.Categories.Count; i++)
        {
            double x = Margin + axis + i * slot + (slot - bar * chart.Series.Count) / 2;
            foreach (var s in chart.Series)
            {
                double value = (double)s.Values[i];
                if (value > 0 && chart.Max > 0)
                {
                    double height = Math.Max(2, plot * value / (double)chart.Max);
                    w.G.DrawRectangle(new XSolidBrush(Series(s.Color)), x + 0.5, baseline - height, bar - 1, height);
                }
                x += bar;
            }
            var font = Font(7.5);
            double labelWidth = w.G.MeasureString(chart.Categories[i], font).Width;
            w.Text(chart.Categories[i], font, Muted, Margin + axis + i * slot + Math.Max(0, (slot - labelWidth) / 2), baseline + 4, slot);
        }
        w.Y = baseline + 24;
    }

    // ============================================================ receipt

    /// <param name="lines">Name and value of each line; the strong ones stand out.</param>
    public static void SaveReceipt(string number, IReadOnlyList<(string Name, string Value, bool Strong)> lines, string path)
    {
        var w = new Writer(Loc.T("Str_Receipt_Title"));
        w.Band(number);
        double value = Margin + w.Inner * 0.38;
        foreach (var line in lines)
        {
            const double height = 28;
            w.Need(height);
            if (line.Strong) w.G.DrawRoundedRectangle(new XSolidBrush(AccentSoft), Margin, w.Y + 1, w.Inner, height - 2, 8, 8);
            else w.G.DrawLine(new XPen(Rule, 0.6), Margin, w.Y + height, Margin + w.Inner, w.Y + height);
            w.Text(line.Name, Font(10), Muted, Margin + 10, w.Y + 7, value - Margin - 16);
            w.Text(line.Value, Font(line.Strong ? 13 : 11, line.Strong), line.Strong ? Accent : Ink, value, w.Y + (line.Strong ? 5 : 6), Margin + w.Inner - value - 10);
            w.Y += height;
        }
        w.Need(90);
        w.Y += 64;
        w.G.DrawLine(new XPen(Ink, 0.8), Margin, w.Y, Margin + 200, w.Y);
        w.Text(Loc.T("Str_Receipt_Signature"), Font(9), Muted, Margin, w.Y + 5, 200);
        w.Save(path);
    }

    // ============================================================ asking where

    /// <summary>Asks for the file, writes it and opens it. False when it could not be written (closing the question is not a failure).</summary>
    public static bool AskAndSave(string suggestedName, Action<string> write)
    {
        var dialog = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", DefaultExt = ".pdf", FileName = SafeName(suggestedName) };
        if (dialog.ShowDialog(Application.Current.MainWindow) != true) return true;
        try
        {
            write(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return false;   // most often the file is open in a viewer
        }
        try { Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }   // saved; there is just no program to show it
        return true;
    }

    private static string SafeName(string name) => string.Join("-", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
}
