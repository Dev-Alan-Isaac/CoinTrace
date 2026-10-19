using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Writes an ExportDocument as a printable PDF with PDFsharp 6 (NuGet "PDFsharp").
    ///
    /// A4 landscape; title, subtitle and "generated" line on top; headline facts
    /// as tiles; tables with a shaded header row that repeats on every page,
    /// light zebra rows, right-aligned amounts, long text shortened with "...",
    /// and "Page X of Y" in the footer. Amounts and dates use the Settings
    /// currency symbol and date format (same as on screen).
    /// </summary>
    public static class PdfExporter
    {
        private const string FontFamily = "CoinTrace Sans";

        private const double Margin = 36;          // 0.5 inch
        private const double RowHeight = 17;
        private const double CellPadding = 5;
        private const double FooterHeight = 20;

        private static readonly XColor Ink = XColor.FromArgb(15, 23, 42);           // slate-900
        private static readonly XColor Muted = XColor.FromArgb(100, 116, 139);      // slate-500
        private static readonly XColor Line = XColor.FromArgb(226, 232, 240);       // slate-200
        private static readonly XColor HeaderFill = XColor.FromArgb(241, 245, 249); // slate-100
        private static readonly XColor Zebra = XColor.FromArgb(248, 250, 252);      // slate-50
        private static readonly XColor Accent = XColor.FromArgb(57, 135, 229);      // #3987E5

        private static readonly object FontLock = new object();
        private static bool _fontsReady;

        public static void Save(ExportDocument document, string path)
        {
            EnsureFonts();

            var fonts = new Fonts();
            var pdf = new PdfDocument();
            pdf.Info.Title = document.Title;
            pdf.Info.Creator = Loc.Get("Str_Pdf_CoinTrace");

            var state = new PageState(pdf, fonts, document.Portrait);
            state.NewPage();

            // ---- title block (first page only)
            state.Gfx.DrawRectangle(new XSolidBrush(Accent), Margin, state.Y, 4, 30);
            state.Gfx.DrawString(document.Title, fonts.Title, new XSolidBrush(Ink), Margin + 12, state.Y, XStringFormats.TopLeft);
            state.Y += 21;
            string subtitle = string.IsNullOrEmpty(document.Subtitle)
                ? Loc.Format("Str_Pdf_Generated01Hh", Fmt.Date(DateTime.Now), DateTime.Now)
                : Loc.Format("Str_Pdf_0Generated12", document.Subtitle, Fmt.Date(DateTime.Now), DateTime.Now);
            state.Gfx.DrawString(subtitle, fonts.Small, new XSolidBrush(Muted), Margin + 12, state.Y, XStringFormats.TopLeft);
            state.Y += 26;

            foreach (var section in document.Sections)
            {
                if (section.IsFacts)
                    DrawFacts(state, section);
                else if (section.IsText)
                    DrawParagraphs(state, section);
                else
                    DrawTable(state, section);
                state.Y += 14;
            }

            state.Gfx.Dispose();   // must be released before the footer pass opens each page again
            DrawFooters(pdf, fonts, document.Title);

            pdf.Save(path);
        }

        // ================================================================ sections

        private static void DrawHeading(PageState state, string heading, double spaceNeeded)
        {
            if (string.IsNullOrEmpty(heading)) return;
            state.EnsureSpace(18 + spaceNeeded);
            state.Gfx.DrawString(heading, state.Fonts.Heading, new XSolidBrush(Ink), Margin, state.Y, XStringFormats.TopLeft);
            state.Y += 18;
        }

        /// <summary>Wrapped paragraphs of plain text.</summary>
        private static void DrawParagraphs(PageState state, ExportSection section)
        {
            const double lineHeight = 13;
            DrawHeading(state, section.Heading, lineHeight);
            foreach (var paragraph in section.Paragraphs)
            {
                foreach (var line in Wrap(state.Gfx, paragraph, state.Fonts.Text, state.ContentWidth))
                {
                    state.EnsureSpace(lineHeight);
                    state.Gfx.DrawString(line, state.Fonts.Text, new XSolidBrush(Ink), Margin, state.Y, XStringFormats.TopLeft);
                    state.Y += lineHeight;
                }
                state.Y += 4;
            }
        }

        /// <summary>Splits text into lines that fit the width (breaks on spaces; keeps explicit line breaks).</summary>
        private static IEnumerable<string> Wrap(XGraphics gfx, string text, XFont font, double width)
        {
            foreach (var rawLine in (text ?? string.Empty).Replace("\r", "").Split('\n'))
            {
                var words = rawLine.Split(' ');
                var line = string.Empty;
                foreach (var word in words)
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && gfx.MeasureString(candidate, font).Width > width)
                    {
                        yield return line;
                        line = word;
                    }
                    else
                    {
                        line = candidate;
                    }
                }
                yield return Fit(gfx, line, font, width);
            }
        }

        /// <summary>Headline numbers as tiles - 4 per row (3 on a portrait page).</summary>
        private static void DrawFacts(PageState state, ExportSection section)
        {
            int perRow = state.Portrait ? 3 : 4;
            const double tileHeight = 44;
            const double gap = 10;
            double tileWidth = (state.ContentWidth - gap * (perRow - 1)) / perRow;

            DrawHeading(state, section.Heading, tileHeight);

            for (int i = 0; i < section.Facts.Count; i++)
            {
                int col = i % perRow;
                if (col == 0 && i > 0) state.Y += tileHeight + gap;
                if (col == 0) state.EnsureSpace(tileHeight);

                double x = Margin + col * (tileWidth + gap);
                var fact = section.Facts[i];
                state.Gfx.DrawRectangle(new XSolidBrush(Zebra), x, state.Y, tileWidth, tileHeight);
                state.Gfx.DrawRectangle(new XSolidBrush(Accent), x, state.Y, 3, tileHeight);
                state.Gfx.DrawString(Fit(state.Gfx, fact.Key, state.Fonts.Small, tileWidth - 16), state.Fonts.Small, new XSolidBrush(Muted), x + 10, state.Y + 7, XStringFormats.TopLeft);
                state.Gfx.DrawString(Fit(state.Gfx, fact.Value, state.Fonts.FactValue, tileWidth - 16), state.Fonts.FactValue, new XSolidBrush(Ink), x + 10, state.Y + 20, XStringFormats.TopLeft);
            }
            if (section.Facts.Count > 0) state.Y += tileHeight;
        }

        private static void DrawTable(PageState state, ExportSection section)
        {
            var columns = section.Columns;
            if (columns.Count == 0) return;

            double totalWeight = columns.Sum(c => c.Weight <= 0 ? 1 : c.Weight);
            var widths = columns.Select(c => state.ContentWidth * (c.Weight <= 0 ? 1 : c.Weight) / totalWeight).ToArray();

            DrawHeading(state, section.Heading, RowHeight * 2);
            state.EnsureSpace(RowHeight * 2);
            DrawHeaderRow(state, columns, widths);

            if (section.Rows.Count == 0)
            {
                state.Gfx.DrawString(Loc.Get("Str_Pdf_NothingToShow"), state.Fonts.Body, new XSolidBrush(Muted), Margin + CellPadding, state.Y + 4, XStringFormats.TopLeft);
                state.Y += RowHeight;
                return;
            }

            for (int r = 0; r < section.Rows.Count; r++)
            {
                if (state.Y + RowHeight > state.Bottom)
                {
                    state.NewPage();
                    DrawHeaderRow(state, columns, widths);   // repeat the header on every page
                }

                if (r % 2 == 1)
                    state.Gfx.DrawRectangle(new XSolidBrush(Zebra), Margin, state.Y, state.ContentWidth, RowHeight);

                DrawCells(state, columns, widths, section.Rows[r], state.Fonts.Body);
                state.Y += RowHeight;
            }

            if (section.Totals != null)
            {
                state.EnsureSpace(RowHeight + 2);
                state.Gfx.DrawLine(new XPen(Muted, 0.8), Margin, state.Y, Margin + state.ContentWidth, state.Y);
                DrawCells(state, columns, widths, section.Totals, state.Fonts.Bold);
                state.Y += RowHeight;
            }

            state.Gfx.DrawLine(new XPen(Line, 0.6), Margin, state.Y, Margin + state.ContentWidth, state.Y);
        }

        private static void DrawHeaderRow(PageState state, List<ExportColumn> columns, double[] widths)
        {
            state.Gfx.DrawRectangle(new XSolidBrush(HeaderFill), Margin, state.Y, state.ContentWidth, RowHeight);
            double x = Margin;
            for (int i = 0; i < columns.Count; i++)
            {
                DrawCellText(state.Gfx, columns[i].Header, state.Fonts.Bold, Muted, x, state.Y, widths[i], columns[i].IsNumeric);
                x += widths[i];
            }
            state.Y += RowHeight;
        }

        private static void DrawCells(PageState state, List<ExportColumn> columns, double[] widths, object[] row, XFont font)
        {
            double x = Margin;
            for (int i = 0; i < columns.Count; i++)
            {
                var value = i < row.Length ? row[i] : null;
                var text = value == null && font == state.Fonts.Bold ? string.Empty   // totals row: empty cells stay blank
                    : ExportDocument.Display(value, columns[i].Kind);
                DrawCellText(state.Gfx, text, font, Ink, x, state.Y, widths[i], columns[i].IsNumeric);
                x += widths[i];
            }
        }

        private static void DrawCellText(XGraphics gfx, string text, XFont font, XColor color, double x, double y, double width, bool rightAlign)
        {
            text = Fit(gfx, (text ?? string.Empty).Replace("\r", " ").Replace("\n", " "), font, width - CellPadding * 2);
            double textX = rightAlign
                ? x + width - CellPadding - gfx.MeasureString(text, font).Width
                : x + CellPadding;
            gfx.DrawString(text, font, new XSolidBrush(color), textX, y + 4, XStringFormats.TopLeft);
        }

        /// <summary>Shortens text with "..." until it fits the width.</summary>
        private static string Fit(XGraphics gfx, string text, XFont font, double maxWidth)
        {
            if (string.IsNullOrEmpty(text) || gfx.MeasureString(text, font).Width <= maxWidth) return text ?? string.Empty;
            const string ellipsis = "...";
            int lo = 0, hi = text.Length;
            while (lo < hi)   // longest prefix that fits with the ellipsis
            {
                int mid = (lo + hi + 1) / 2;
                if (gfx.MeasureString(text.Substring(0, mid).TrimEnd() + ellipsis, font).Width <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return lo == 0 ? ellipsis : text.Substring(0, lo).TrimEnd() + ellipsis;
        }

        private static void DrawFooters(PdfDocument pdf, Fonts fonts, string title)
        {
            int count = pdf.PageCount;
            for (int i = 0; i < count; i++)
            {
                var page = pdf.Pages[i];
                using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
                {
                    double width = page.Width.Point;
                    double y = page.Height.Point - Margin + 6;
                    gfx.DrawLine(new XPen(Line, 0.6), Margin, y - 6, width - Margin, y - 6);
                    gfx.DrawString($"Coin Trace  ·  {title}", fonts.Small, new XSolidBrush(Muted), Margin, y, XStringFormats.TopLeft);
                    var pageText = Loc.Format("Str_Pdf_Page0Of1", i + 1, count);
                    gfx.DrawString(pageText, fonts.Small, new XSolidBrush(Muted), width - Margin - gfx.MeasureString(pageText, fonts.Small).Width, y, XStringFormats.TopLeft);
                }
            }
        }

        // ================================================================ page state

        private sealed class PageState
        {
            private readonly PdfDocument _pdf;
            public Fonts Fonts { get; }
            public XGraphics Gfx { get; private set; }
            public double Y { get; set; }
            public double ContentWidth { get; private set; }
            public double Bottom { get; private set; }

            public bool Portrait { get; }

            public PageState(PdfDocument pdf, Fonts fonts, bool portrait)
            {
                _pdf = pdf;
                Fonts = fonts;
                Portrait = portrait;
            }

            public void NewPage()
            {
                Gfx?.Dispose();
                var page = _pdf.AddPage();
                page.Size = PageSize.A4;
                page.Orientation = Portrait ? PageOrientation.Portrait : PageOrientation.Landscape;
                Gfx = XGraphics.FromPdfPage(page);
                ContentWidth = page.Width.Point - Margin * 2;
                Bottom = page.Height.Point - Margin - FooterHeight;
                Y = Margin;
            }

            public void EnsureSpace(double height)
            {
                if (Y + height > Bottom) NewPage();
            }
        }

        private sealed class Fonts
        {
            public XFont Title { get; } = new XFont(FontFamily, 16, XFontStyleEx.Bold);
            public XFont Heading { get; } = new XFont(FontFamily, 11.5, XFontStyleEx.Bold);
            public XFont Body { get; } = new XFont(FontFamily, 8.5, XFontStyleEx.Regular);
            public XFont Bold { get; } = new XFont(FontFamily, 8.5, XFontStyleEx.Bold);
            public XFont Small { get; } = new XFont(FontFamily, 8, XFontStyleEx.Regular);
            public XFont Text { get; } = new XFont(FontFamily, 9.5, XFontStyleEx.Regular);
            public XFont FactValue { get; } = new XFont(FontFamily, 12.5, XFontStyleEx.Bold);
        }

        // ================================================================ fonts

        /// <summary>
        /// PDFsharp 6 needs to be told where fonts come from. This uses the
        /// Windows fonts (Segoe UI - which has the ₱ sign - falling back to Arial),
        /// read from C:\Windows\Fonts, and embeds them in the PDF.
        /// </summary>
        private static void EnsureFonts()
        {
            lock (FontLock)
            {
                if (_fontsReady) return;
                if (GlobalFontSettings.FontResolver == null)
                    GlobalFontSettings.FontResolver = new WindowsFontResolver();
                _fontsReady = true;
            }
        }

        private sealed class WindowsFontResolver : IFontResolver
        {
            private static readonly string FontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

            // face name -> candidate files, first that exists wins
            private static readonly Dictionary<string, string[]> Faces = new Dictionary<string, string[]>
            {
                ["CT-Regular"] = new[] { "segoeui.ttf", "arial.ttf" },
                ["CT-Bold"] = new[] { "segoeuib.ttf", "arialbd.ttf" },
                ["CT-Italic"] = new[] { "segoeuii.ttf", "ariali.ttf" },
                ["CT-BoldItalic"] = new[] { "segoeuiz.ttf", "arialbi.ttf" }
            };

            public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic)
            {
                string face = bold && italic ? "CT-BoldItalic" : bold ? "CT-Bold" : italic ? "CT-Italic" : "CT-Regular";
                return new FontResolverInfo(face);
            }

            public byte[] GetFont(string faceName)
            {
                if (!Faces.TryGetValue(faceName, out var files)) files = Faces["CT-Regular"];
                foreach (var file in files)
                {
                    var path = Path.Combine(FontsFolder, file);
                    if (File.Exists(path)) return File.ReadAllBytes(path);
                }
                throw new FileNotFoundException(Loc.Get("Str_Pdf_NoUsableFontFound") + FontsFolder + Loc.Get("Str_Pdf_LookedForSegoeUi"));
            }
        }
    }
}
