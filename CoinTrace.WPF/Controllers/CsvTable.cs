using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CoinTrace.WPF.Services
{
    /// <summary>A parsed CSV file: a header row and the data rows. No WPF types, so it can be checked without a window.</summary>
    public sealed class CsvTable
    {
        public IReadOnlyList<string> Headers { get; }
        public IReadOnlyList<string[]> Rows { get; }

        public CsvTable(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
        {
            Headers = headers;
            Rows = rows;
        }

        /// <summary>Reads a file (UTF-8 with or without BOM; falls back to the Windows code page when it is not valid UTF-8).</summary>
        public static CsvTable ReadFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            string text;
            try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
            catch (DecoderFallbackException) { text = Encoding.Default.GetString(bytes); }
            return Parse(text.TrimStart('\uFEFF'));
        }

        /// <summary>
        /// Parses CSV text. The separator (comma, semicolon or tab) is guessed from the first line; quoted fields may
        /// contain separators, line breaks and doubled quotes. Completely empty lines are skipped.
        /// </summary>
        public static CsvTable Parse(string text)
        {
            text ??= string.Empty;
            char sep = GuessSeparator(text);

            var rows = new List<string[]>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false, anyInRow = false;

            void EndField() { row.Add(field.ToString()); field.Clear(); }
            void EndRow()
            {
                EndField();
                if (anyInRow || row.Any(f => f.Length > 0)) rows.Add(row.ToArray());
                row.Clear();
                anyInRow = false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"' && field.Length == 0) { quoted = true; anyInRow = true; }
                else if (c == sep) { EndField(); anyInRow = true; }
                else if (c == '\r') { /* handled with \n */ }
                else if (c == '\n') EndRow();
                else { field.Append(c); anyInRow = true; }
            }
            if (field.Length > 0 || row.Count > 0) EndRow();

            if (rows.Count == 0) return new CsvTable(Array.Empty<string>(), Array.Empty<string[]>());
            var headers = rows[0].Select(h => h.Trim()).ToList();
            return new CsvTable(headers, rows.Skip(1).ToList());
        }

        private static char GuessSeparator(string text)
        {
            // Count candidates on the first line, outside quotes.
            int comma = 0, semi = 0, tab = 0;
            bool quoted = false;
            foreach (char c in text)
            {
                if (c == '"') quoted = !quoted;
                else if (!quoted)
                {
                    if (c == '\n') break;
                    if (c == ',') comma++;
                    else if (c == ';') semi++;
                    else if (c == '\t') tab++;
                }
            }
            return tab > comma && tab > semi ? '\t' : semi > comma ? ';' : ',';
        }

        /// <summary>A header with case, spaces and punctuation removed, for matching "Due date" to "due_date".</summary>
        public static string Normalize(string header)
            => new string((header ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    /// <summary>Reads the loosely formatted numbers and dates found in spreadsheets.</summary>
    public static class CsvParse
    {
        /// <summary>"1,234.50", "1.234,50", "$ 99", "(45.00)" (negative) -> a number; false when it is not one.</summary>
        public static bool TryAmount(string text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string s = text.Trim();
            bool negative = s.StartsWith("(") && s.EndsWith(")");
            s = new string(s.Where(c => char.IsDigit(c) || c == '.' || c == ',' || c == '-').ToArray());
            if (s.Length == 0) return false;

            // The last separator is the decimal one when 1-2 digits follow it; every other separator is a thousands mark.
            int lastDot = s.LastIndexOf('.'), lastComma = s.LastIndexOf(',');
            int dec = Math.Max(lastDot, lastComma);
            if (dec >= 0 && s.Length - dec - 1 is >= 1 and <= 2)
            {
                string whole = new string(s.Substring(0, dec).Where(c => char.IsDigit(c) || c == '-').ToArray());
                s = whole + "." + s.Substring(dec + 1);
            }
            else s = new string(s.Where(c => char.IsDigit(c) || c == '-').ToArray());

            if (!decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out value)) return false;
            if (negative) value = -value;
            return true;
        }

        public static bool TryDate(string text, out DateTime date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out date)
                || DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }
    }
}