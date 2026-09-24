using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace CoinTrace.WPF.Services
{
    /// <summary>
    /// Shared, forgiving reader/writer for Coin Trace's data files
    /// (borrowers.json, loans.json), built on Newtonsoft.Json.
    ///
    /// Files are saved in one shape:
    ///
    ///     { "NextId": 5, "Borrowers": [ {...}, {...} ] }
    ///
    /// but older files differ - a bare [ ... ] list, text/GUID IDs instead
    /// of numbers, other field names ("FullName", "Phone", "Amount"...).
    /// So reading happens in two steps:
    ///
    ///   1. <see cref="ReadRecords"/> parses the file into raw JObject records
    ///      without forcing them into a C# type - nothing can fail on a
    ///      field's type here, only on the file not being JSON at all.
    ///   2. Each manager builds its objects from those records with the
    ///      tolerant getters below (<see cref="Str"/>, <see cref="Dec"/>,
    ///      <see cref="Int"/>, <see cref="Date"/>), which accept several
    ///      names per field and never throw.
    ///
    /// If a file genuinely isn't JSON, it is COPIED to a timestamped backup
    /// before the error is reported. Otherwise the app would start empty and
    /// the next save would overwrite - and permanently lose - the original.
    /// </summary>
    internal static class JsonDataFile
    {
        /// <summary>How data files are written: indented, enums as names, nulls left out.</summary>
        public static readonly JsonSerializerSettings WriteSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            DateTimeZoneHandling = DateTimeZoneHandling.RoundtripKind,
            Converters = { new StringEnumConverter() }
        };

        /// <summary>What was found on disk.</summary>
        public enum FileFormat
        {
            /// <summary>No file, or an empty one.</summary>
            Missing,
            /// <summary>The current { "NextId": ..., "&lt;List&gt;": [...] } shape.</summary>
            Current,
            /// <summary>Anything older (bare list, other list name, single record) - should be upgraded.</summary>
            Legacy
        }

        public sealed class ReadResult
        {
            public List<JObject> Records { get; set; } = new List<JObject>();
            /// <summary>0 when the file didn't store one - the caller works it out from the IDs.</summary>
            public int NextId { get; set; }
            public FileFormat Format { get; set; } = FileFormat.Missing;
        }

        // ================================================================ read

        /// <summary>
        /// Reads <paramref name="path"/> into raw records. Throws
        /// <see cref="InvalidDataException"/> (after backing the file up) only
        /// if the file isn't valid JSON.
        /// </summary>
        public static ReadResult ReadRecords(string path, string listPropertyName)
        {
            var result = new ReadResult();

            if (!File.Exists(path))
                return result;

            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return result;

            try
            {
                var root = ParseToken(json);

                // The whole file is one JSON string containing JSON (saved twice
                // by mistake somewhere) - unwrap it once.
                bool unwrapped = false;
                if (root.Type == JTokenType.String)
                {
                    root = ParseToken((string)root ?? string.Empty);
                    unwrapped = true;
                }

                switch (root)
                {
                    case JArray array:
                        result.Records = array.OfType<JObject>().ToList();
                        result.Format = FileFormat.Legacy;
                        break;

                    case JObject obj:
                        ReadObject(obj, listPropertyName, result);
                        break;

                    default:
                        throw new JsonReaderException($"Expected a list or an object at the start of the file, found {root.Type}.");
                }

                if (unwrapped)
                    result.Format = FileFormat.Legacy;

                return result;
            }
            catch (JsonException ex)   // JsonReaderException derives from JsonException
            {
                var backup = BackUp(path, "unreadable");
                throw new InvalidDataException(
                    $"{Path.GetFileName(path)} isn't in a format Coin Trace can read.\n\n" +
                    $"Your original file was kept safe as:\n{backup}\n\n" +
                    $"The list will start empty. Details: {ex.Message}",
                    ex);
            }
        }

        private static JToken ParseToken(string json)
        {
            using var stringReader = new StringReader(json);
            using var reader = new JsonTextReader(stringReader)
            {
                // Keep dates as text (we parse them ourselves, in one place) and
                // read decimals as decimal, so money never goes through double.
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Decimal
            };

            var token = JToken.ReadFrom(reader, new JsonLoadSettings
            {
                CommentHandling = CommentHandling.Ignore,
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace
            });

            // Anything other than comments after the first value means a damaged file.
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                    throw new JsonReaderException($"Unexpected extra content in the file at line {reader.LineNumber}.");
            }

            return token;
        }

        private static void ReadObject(JObject root, string listPropertyName, ReadResult result)
        {
            result.NextId = Int(root, "NextId") ?? 0;

            // The expected list ("Borrowers" / "Loans"), matched case-insensitively.
            if (root.GetValue(listPropertyName, StringComparison.OrdinalIgnoreCase) is JArray expected)
            {
                result.Records = expected.OfType<JObject>().ToList();
                result.Format = FileFormat.Current;
                return;
            }

            // Otherwise the first list in the object ({ "items": [...] } from some other version).
            var firstArray = root.Properties().Select(p => p.Value).OfType<JArray>().FirstOrDefault();
            if (firstArray != null)
            {
                result.Records = firstArray.OfType<JObject>().ToList();
                result.Format = FileFormat.Legacy;
                return;
            }

            // A lone object with no list at all - a single record saved on its own.
            result.Records = new List<JObject> { root };
            result.Format = FileFormat.Legacy;
        }

        // ================================================================ write / backup

        /// <summary>Serializes <paramref name="data"/> to <paramref name="path"/> via a temp file, so a crash mid-write can't corrupt it.</summary>
        public static void WriteAtomic(string path, object data)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = path + ".tmp";
            File.WriteAllText(tempPath, JsonConvert.SerializeObject(data, WriteSettings));
            File.Move(tempPath, path, true);
        }

        /// <summary>
        /// Copies <paramref name="path"/> next to itself as
        /// "&lt;name&gt;.&lt;reason&gt;-yyyyMMdd-HHmmss.json" and returns the copy's full path.
        /// </summary>
        public static string BackUp(string path, string reason)
        {
            var directory = Path.GetDirectoryName(path) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path);
            var backupPath = Path.Combine(directory, $"{name}.{reason}-{DateTime.Now:yyyyMMdd-HHmmss}{extension}");

            File.Copy(path, backupPath, overwrite: true);
            return backupPath;
        }

        // ================================================================ tolerant field getters
        //
        // Each takes one or more accepted names (first match wins, case-insensitive)
        // and never throws: a missing, null or unparseable field gives the fallback.

        /// <summary>The first non-null field among <paramref name="names"/>, or null.</summary>
        public static JToken Find(JObject record, params string[] names)
        {
            foreach (var name in names)
            {
                var token = record.GetValue(name, StringComparison.OrdinalIgnoreCase);
                if (token != null && token.Type != JTokenType.Null && token.Type != JTokenType.Undefined)
                    return token;
            }
            return null;
        }

        public static string Str(JObject record, params string[] names) => AsString(Find(record, names));

        public static decimal Dec(JObject record, params string[] names) => AsDecimal(Find(record, names)) ?? 0m;

        public static int? Int(JObject record, params string[] names) => AsInt(Find(record, names));

        public static DateTime? Date(JObject record, params string[] names) => AsDate(Find(record, names));

        public static string AsString(JToken token)
        {
            if (token == null) return string.Empty;
            if (token is JValue value)
                return Convert.ToString(value.Value, CultureInfo.InvariantCulture)?.Trim() ?? string.Empty;
            return token.ToString(Formatting.None);
        }

        /// <summary>Whole number from 7, 7.0 or "7"; null for "3f2b-...", "", 7.5 etc.</summary>
        public static int? AsInt(JToken token)
        {
            switch (token?.Type)
            {
                case JTokenType.Integer:
                    var l = token.Value<long>();
                    return l >= int.MinValue && l <= int.MaxValue ? (int)l : (int?)null;
                case JTokenType.Float:
                    var d = token.Value<decimal>();
                    return d == Math.Truncate(d) && d >= int.MinValue && d <= int.MaxValue ? (int)d : (int?)null;
                case JTokenType.String:
                    return int.TryParse(((string)token).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : (int?)null;
                default:
                    return null;
            }
        }

        private static readonly Regex NonNumeric = new Regex(@"[^\d.,\-]", RegexOptions.Compiled);

        /// <summary>Amount from 15000, 15000.5, "15000", "15,000.50" or "₱15,000"; null if unreadable.</summary>
        public static decimal? AsDecimal(JToken token)
        {
            switch (token?.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    try { return token.Value<decimal>(); } catch { return null; }

                case JTokenType.String:
                    var text = NonNumeric.Replace((string)token, string.Empty);
                    if (text.Length == 0) return null;
                    if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var inv)) return inv;
                    if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var cur)) return cur;
                    return null;

                default:
                    return null;
            }
        }

        public static DateTime? AsDate(JToken token)
        {
            if (token == null) return null;

            if (token.Type == JTokenType.Date)
                return token.Value<DateTime>();

            var text = AsString(token);
            if (text.Length == 0) return null;

            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var inv)) return inv;
            if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var cur)) return cur;
            return null;
        }
    }
}
