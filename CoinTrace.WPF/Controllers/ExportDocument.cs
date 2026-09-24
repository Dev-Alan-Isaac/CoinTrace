using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CoinTrace.WPF.Services
{
    /// <summary>How a column's values are written: raw in CSV, formatted in PDF.</summary>
    public enum ExportKind
    {
        Text,
        Money,      // decimal
        Number,     // int / decimal, no symbol
        Percent,    // double 0-100
        Date        // DateTime / DateTime?
    }

    public sealed class ExportColumn
    {
        public string Header { get; set; }
        public ExportKind Kind { get; set; }
        /// <summary>Relative width in the PDF (1 = normal, 2 = twice as wide).</summary>
        public double Weight { get; set; }

        public ExportColumn(string header, ExportKind kind = ExportKind.Text, double weight = 1)
        {
            Header = header;
            Kind = kind;
            Weight = weight;
        }

        public bool IsNumeric => Kind == ExportKind.Money || Kind == ExportKind.Number || Kind == ExportKind.Percent;
    }

    /// <summary>One block of an export: either a table (Columns + Rows) or a set of headline facts.</summary>
    public sealed class ExportSection
    {
        public string Heading { get; set; } = string.Empty;
        public List<ExportColumn> Columns { get; } = new List<ExportColumn>();
        public List<object[]> Rows { get; } = new List<object[]>();
        /// <summary>Optional last row in bold (e.g. totals). Same length as Columns.</summary>
        public object[] Totals { get; set; }
        /// <summary>Label / value pairs shown as tiles in the PDF (report headlines).</summary>
        public List<KeyValuePair<string, string>> Facts { get; } = new List<KeyValuePair<string, string>>();

        /// <summary>Plain paragraphs (statement address block, receipt wording, notes).</summary>
        public List<string> Paragraphs { get; } = new List<string>();

        public bool IsFacts => Facts.Count > 0;
        public bool IsText => Paragraphs.Count > 0 && Facts.Count == 0 && Columns.Count == 0;

        public ExportSection AddColumn(string header, ExportKind kind = ExportKind.Text, double weight = 1)
        {
            Columns.Add(new ExportColumn(header, kind, weight));
            return this;
        }

        public ExportSection AddRow(params object[] cells)
        {
            Rows.Add(cells);
            return this;
        }

        public ExportSection AddFact(string label, string value)
        {
            Facts.Add(new KeyValuePair<string, string>(label, value));
            return this;
        }

        public ExportSection AddText(string paragraph)
        {
            Paragraphs.Add(paragraph ?? string.Empty);
            return this;
        }
    }

    /// <summary>
    /// What a page exports: a title, a subtitle (period / filter) and one or more
    /// sections. Pages build this from what's currently shown, so an export
    /// matches the screen - same filter, same order.
    /// </summary>
    public sealed class ExportDocument
    {
        public string Title { get; set; } = "Coin Trace";
        public string Subtitle { get; set; } = string.Empty;
        public List<ExportSection> Sections { get; } = new List<ExportSection>();

        /// <summary>A4 portrait instead of landscape (statements, receipts).</summary>
        public bool Portrait { get; set; }

        /// <summary>Overrides the suggested file name (without extension).</summary>
        public string FileName { get; set; }

        /// <summary>Suggested file name without extension, e.g. "CoinTrace-Loans-2026-09-24".</summary>
        public string FileBaseName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(FileName))
                    return SafeName(FileName);
                return $"CoinTrace-{SafeName(Title)}-{DateTime.Today:yyyy-MM-dd}";
            }
        }

        /// <summary>Letters, digits and dashes only - safe as a file name.</summary>
        public static string SafeName(string text)
            => new string((text ?? string.Empty).Where(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-').ToArray()).Trim().Replace(' ', '-');

        public ExportSection AddSection(string heading = "")
        {
            var section = new ExportSection { Heading = heading };
            Sections.Add(section);
            return section;
        }

        /// <summary>Text for a cell as shown on screen / in the PDF (currency symbol and date format from Settings).</summary>
        public static string Display(object value, ExportKind kind)
        {
            switch (value)
            {
                case null: return kind == ExportKind.Date ? "-" : string.Empty;
                case decimal d when kind == ExportKind.Money: return Fmt.Money(d);
                case decimal d: return kind == ExportKind.Percent ? $"{d:0.#}%" : d.ToString("#,##0.##", CultureInfo.CurrentCulture);
                case double db when kind == ExportKind.Percent: return $"{db:0.#}%";
                case double db: return db.ToString("#,##0.##", CultureInfo.CurrentCulture);
                case int i: return i.ToString("#,##0", CultureInfo.CurrentCulture);
                case DateTime dt: return Fmt.Date(dt);
                default: return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
            }
        }
    }

    /// <summary>
    /// Writes an ExportDocument as CSV for Excel / Google Sheets:
    ///   - UTF-8 with BOM (so Excel shows ₱, é... correctly), comma-separated
    ///   - raw values: amounts as plain numbers (15000.00), dates as 2026-09-24,
    ///     so they sort and sum as numbers and dates in the spreadsheet
    ///   - a single table exports as just that table; a report exports each
    ///     section under its heading, separated by a blank line
    ///   - text that starts with = + - @ is prefixed with ' so a spreadsheet
    ///     never runs it as a formula
    /// </summary>
    public static class CsvExporter
    {
        public static void Save(ExportDocument document, string path)
        {
            File.WriteAllText(path, ToCsv(document), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public static string ToCsv(ExportDocument document)
        {
            var sb = new StringBuilder();
            bool single = document.Sections.Count == 1 && !document.Sections[0].IsFacts && !document.Sections[0].IsText;

            if (!single)
            {
                Line(sb, document.Title);
                if (!string.IsNullOrEmpty(document.Subtitle)) Line(sb, document.Subtitle);
                sb.Append("\r\n");
            }

            foreach (var section in document.Sections)
            {
                if (!single && !string.IsNullOrEmpty(section.Heading))
                    Line(sb, section.Heading);

                if (section.IsFacts)
                {
                    foreach (var fact in section.Facts)
                        Line(sb, fact.Key, fact.Value);
                }
                else if (section.IsText)
                {
                    foreach (var paragraph in section.Paragraphs)
                        Line(sb, paragraph);
                }
                else
                {
                    Line(sb, section.Columns.Select(c => (object)c.Header).ToArray());
                    foreach (var row in section.Rows)
                        LineRaw(sb, section.Columns, row);
                    if (section.Totals != null)
                        LineRaw(sb, section.Columns, section.Totals);
                }

                if (!single) sb.Append("\r\n");
            }

            return sb.ToString();
        }

        private static void Line(StringBuilder sb, params object[] cells)
            => sb.Append(string.Join(",", cells.Select(c => Escape(Convert.ToString(c, CultureInfo.InvariantCulture) ?? string.Empty, guard: true)))).Append("\r\n");

        private static void LineRaw(StringBuilder sb, List<ExportColumn> columns, object[] row)
        {
            var cells = new List<string>();
            for (int i = 0; i < columns.Count; i++)
            {
                var value = i < row.Length ? row[i] : null;
                var column = columns[i];
                cells.Add(Escape(Raw(value, column.Kind), guard: !column.IsNumeric || !(value is decimal || value is double || value is int)));
            }
            sb.Append(string.Join(",", cells)).Append("\r\n");
        }

        /// <summary>Spreadsheet-friendly value: invariant numbers, ISO dates.</summary>
        public static string Raw(object value, ExportKind kind)
        {
            switch (value)
            {
                case null: return string.Empty;
                case decimal d: return d.ToString(kind == ExportKind.Money ? "0.00" : "0.##", CultureInfo.InvariantCulture);
                case double db: return db.ToString("0.##", CultureInfo.InvariantCulture);
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case DateTime dt: return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                default: return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }

        public static string Escape(string text, bool guard)
        {
            text = text ?? string.Empty;
            if (guard && text.Length > 0 && "=+-@".IndexOf(text[0]) >= 0)
                text = "'" + text;
            bool quote = text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 || text.StartsWith(" ") || text.EndsWith(" ");
            return quote ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }
    }
}
