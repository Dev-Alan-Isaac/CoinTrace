using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CoinTrace.WPF.Modules;

/// <summary>
/// An .xlsx workbook that holds a whole backup, written by hand (an .xlsx is a zip of XML files), so no package is needed. Pure: bytes in, bytes out.
///   Visible sheets: a cover, then one per kind of record, for people to read. Lists inside a record (the payments of a debt) get their own sheet.
///   Hidden sheet:   the normal backup zip as Base64 text. Only this is read back, so a restore is exact whatever was typed in the visible sheets.
/// </summary>
public static class XlsxBackup
{
    private const string Marker = "CoinTraceBackup/1";
    private const string HiddenSheet = "CoinTraceBackup";
    private const int MaxCellText = 32_767;   // Excel's limit
    private const int ChunkLength = 30_000;
    private const long MaxPartBytes = 200L * 1024 * 1024;
    private const int BoldStyle = 1, DateStyle = 2, DateTimeStyle = 3;

    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly Regex IsoDate = new(@"^\d{4}-\d\d-\d\d(T\d\d:\d\d.*)?$", RegexOptions.Compiled);

    private sealed record Sheet(string Name, List<XElement?[]> Rows, bool Hidden = false);

    // ============================================================ write

    /// <param name="coverName">Name of the first sheet.</param>
    /// <param name="cover">The lines of the first sheet.</param>
    /// <param name="tables">Sheet name and the JSON list it shows.</param>
    /// <param name="backupZip">The backup to hide inside, returned by <see cref="ReadBackup"/>.</param>
    public static byte[] Write(string coverName, IEnumerable<string> cover, IEnumerable<(string Name, byte[] Json)> tables, byte[] backupZip)
    {
        var sheets = new List<Sheet> { new(coverName, cover.Select((line, i) => new[] { Text(line, i == 0 ? BoldStyle : 0) }).ToList()) };
        foreach (var (name, json) in tables)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                AddTable(sheets, name, null, doc.RootElement.EnumerateArray().Select(r => ("", r)).ToList());
        }

        string payload = Convert.ToBase64String(backupZip);
        var hidden = new List<XElement?[]> { new[] { Text(Marker) } };
        for (int i = 0; i < payload.Length; i += ChunkLength)
            hidden.Add([Text(payload.Substring(i, Math.Min(ChunkLength, payload.Length - i)))]);
        sheets.Add(new Sheet(HiddenSheet, hidden, Hidden: true));
        return Package(sheets);
    }

    private static void AddTable(List<Sheet> sheets, string name, string? parentHeader, List<(string Parent, JsonElement Row)> records)
    {
        var columns = new List<string>();
        var lines = new List<(string Parent, Dictionary<string, JsonElement> Cells)>();
        var children = new Dictionary<string, List<(string, JsonElement)>>();

        foreach (var (parent, record) in records)
        {
            var cells = new Dictionary<string, JsonElement>();
            string id = record.ValueKind == JsonValueKind.Object
                ? Plain(record, "Id") ?? Plain(record, "Name") ?? (lines.Count + 1).ToString(CultureInfo.InvariantCulture) : "";
            Flatten(record, "");
            lines.Add((parent, cells));

            void Flatten(JsonElement value, string path)
            {
                if (value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in value.EnumerateObject()) Flatten(p.Value, path.Length == 0 ? p.Name : path + " " + p.Name);
                    return;
                }
                if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object))
                {
                    if (!children.TryGetValue(path, out var list)) children[path] = list = [];
                    list.AddRange(value.EnumerateArray().Select(x => (id, x)));
                    return;
                }
                string column = path.Length == 0 ? "Value" : path;
                if (!columns.Contains(column)) columns.Add(column);
                cells[column] = value;
            }
        }

        if (lines.Count > 0)
        {
            var header = columns.Select(c => (XElement?)Text(Regex.Replace(c, "(?<=[a-z0-9])(?=[A-Z])", " "), BoldStyle));
            var rows = new List<XElement?[]> { (parentHeader == null ? header : header.Prepend(Text(parentHeader, BoldStyle))).ToArray() };
            foreach (var (parent, cells) in lines)
            {
                var line = columns.Select(c => cells.TryGetValue(c, out var v) ? Cell(v) : null);
                rows.Add((parentHeader == null ? line : line.Prepend(Text(parent))).ToArray());
            }
            sheets.Add(new Sheet(name, rows));
        }
        foreach (var (path, list) in children) AddTable(sheets, $"{name} - {path}", name, list);
    }

    private static string? Plain(JsonElement record, string property)
        => record.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static XElement? Cell(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return null;
            case JsonValueKind.Number:
                return new XElement(Main + "c", new XElement(Main + "v", value.GetRawText()));
            case JsonValueKind.True or JsonValueKind.False:
                return new XElement(Main + "c", new XAttribute("t", "b"), new XElement(Main + "v", value.GetBoolean() ? 1 : 0));
            case JsonValueKind.String:
                string s = value.GetString()!;
                if (s.Length == 0) return null;
                if (IsoDate.IsMatch(s) && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year >= 1901)
                    return new XElement(Main + "c", new XAttribute("s", s.Length == 10 ? DateStyle : DateTimeStyle),
                        new XElement(Main + "v", date.DateTime.ToOADate().ToString("R", CultureInfo.InvariantCulture)));
                return Text(s);
            default:
                return Text(value.GetRawText());
        }
    }

    /// <summary>Always stored as text, so something typed in the app that starts with "=" is never run as a formula.</summary>
    private static XElement Text(string text, int style = 0)
    {
        string clean = string.Concat(text.EnumerateRunes().Where(r => r.Value > 0xFFFF || XmlConvert.IsXmlChar((char)r.Value)));
        if (clean.Length > MaxCellText) clean = clean[..(MaxCellText - 2)].TrimEnd('\uD83C', '\uD83D', '\uD83E') + "…";
        return new XElement(Main + "c", new XAttribute("t", "inlineStr"), style == 0 ? null : new XAttribute("s", style),
            new XElement(Main + "is", new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), clean)));
    }

    private static byte[] Package(List<Sheet> sheets)
    {
        const string office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        var names = UniqueNames(sheets);
        var ids = Enumerable.Range(1, sheets.Count).ToList();

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", new XElement(Types + "Types",
                new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Override("/xl/workbook.xml", "sheet.main+xml"), Override("/xl/styles.xml", "styles+xml"),
                ids.Select(i => Override($"/xl/worksheets/sheet{i}.xml", "worksheet+xml"))));
            Part(zip, "_rels/.rels", new XElement(PackageRel + "Relationships", Relation("rId1", "officeDocument", "xl/workbook.xml")));
            Part(zip, "xl/workbook.xml", new XElement(Main + "workbook", new XAttribute(XNamespace.Xmlns + "r", Rel.NamespaceName),
                new XElement(Main + "sheets", ids.Select(i => new XElement(Main + "sheet", new XAttribute("name", names[i - 1]), new XAttribute("sheetId", i),
                    sheets[i - 1].Hidden ? new XAttribute("state", "veryHidden") : null, new XAttribute(Rel + "id", "rId" + i))))));
            Part(zip, "xl/_rels/workbook.xml.rels", new XElement(PackageRel + "Relationships",
                ids.Select(i => Relation("rId" + i, "worksheet", $"worksheets/sheet{i}.xml")), Relation("rId" + (sheets.Count + 1), "styles", "styles.xml")));
            Part(zip, "xl/styles.xml", Styles());
            foreach (int i in ids) Part(zip, $"xl/worksheets/sheet{i}.xml", SheetXml(sheets[i - 1], isCover: i == 1));
        }
        return ms.ToArray();

        XElement Override(string part, string kind) => new(Types + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", type + kind));
        XElement Relation(string id, string kind, string target) => new(PackageRel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", office + kind), new XAttribute("Target", target));
    }

    private static void Part(ZipArchive zip, string name, XElement root)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(stream, SaveOptions.DisableFormatting);
    }

    private static XElement SheetXml(Sheet sheet, bool isCover)
    {
        int width = sheet.Rows.Max(r => r.Length);
        bool table = !isCover && !sheet.Hidden;
        return new XElement(Main + "worksheet",
            table   // the headings stay in view while scrolling
                ? new XElement(Main + "sheetViews", new XElement(Main + "sheetView", new XAttribute("workbookViewId", 0),
                    new XElement(Main + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen"))))
                : null,
            new XElement(Main + "cols", new XElement(Main + "col", new XAttribute("min", 1), new XAttribute("max", width), new XAttribute("width", isCover ? 90 : 20), new XAttribute("customWidth", 1))),
            new XElement(Main + "sheetData", sheet.Rows.Select((row, r) => new XElement(Main + "row", new XAttribute("r", r + 1),
                row.Select((cell, c) =>
                {
                    if (cell == null) return null;
                    var placed = new XElement(cell);   // the reference has to be there for the columns to line up when a cell is empty
                    placed.SetAttributeValue("r", ColumnName(c) + (r + 1).ToString(CultureInfo.InvariantCulture));
                    return placed;
                })))));
    }

    private static string ColumnName(int index)
    {
        string name = "";
        for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    private static XElement Styles()
    {
        XElement Xf(int format, int font) => new(Main + "xf", new XAttribute("numFmtId", format), new XAttribute("fontId", font), new XAttribute("fillId", 0), new XAttribute("borderId", 0),
            new XAttribute("applyNumberFormat", format == 0 ? 0 : 1), new XAttribute("applyFont", font));
        XElement Font(bool bold) => new(Main + "font", bold ? new XElement(Main + "b") : null, new XElement(Main + "sz", new XAttribute("val", 11)), new XElement(Main + "name", new XAttribute("val", "Calibri")));
        XElement Fill(string pattern) => new(Main + "fill", new XElement(Main + "patternFill", new XAttribute("patternType", pattern)));
        return new XElement(Main + "styleSheet",
            new XElement(Main + "numFmts", new XAttribute("count", 2),
                new XElement(Main + "numFmt", new XAttribute("numFmtId", 164), new XAttribute("formatCode", "yyyy\\-mm\\-dd")),
                new XElement(Main + "numFmt", new XAttribute("numFmtId", 165), new XAttribute("formatCode", "yyyy\\-mm\\-dd\\ hh:mm"))),
            new XElement(Main + "fonts", new XAttribute("count", 2), Font(false), Font(true)),
            new XElement(Main + "fills", new XAttribute("count", 2), Fill("none"), Fill("gray125")),
            new XElement(Main + "borders", new XAttribute("count", 1), new XElement(Main + "border")),
            new XElement(Main + "cellStyleXfs", new XAttribute("count", 1), Xf(0, 0)),
            new XElement(Main + "cellXfs", new XAttribute("count", 4), Xf(0, 0), Xf(0, 1), Xf(164, 0), Xf(165, 0)));
    }

    /// <summary>Excel allows 31 characters, none of []:*?/\, and no two names alike.</summary>
    private static List<string> UniqueNames(List<Sheet> sheets)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return sheets.Select(s =>
        {
            string clean = Regex.Replace(s.Name, @"[\[\]:*?/\\]", " ").Trim().Trim('\'');
            if (clean.Length == 0) clean = "Sheet";
            string name = clean[..Math.Min(31, clean.Length)];
            for (int i = 2; !used.Add(name); i++) name = clean[..Math.Min(27, clean.Length)] + " " + i;
            return name;
        }).ToList();
    }

    // ============================================================ read

    /// <summary>The backup zip hidden in a workbook, also after Excel or Google Sheets saved it again. Null when the file is not one of ours.</summary>
    public static byte[]? ReadBackup(byte[] workbook)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
            var shared = zip.GetEntry("xl/sharedStrings.xml") is { } entry
                ? Load(entry).Elements(Main + "si").Select(TextOf).ToList() : [];
            foreach (var part in zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                var cells = Load(part).Descendants(Main + "row").Select(r => r.Elements(Main + "c").FirstOrDefault()).Where(c => c != null).Select(c => Value(c!, shared)).ToList();
                if (cells.Count > 1 && cells[0] == Marker) return Convert.FromBase64String(string.Concat(cells.Skip(1)));
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or FormatException or ArgumentOutOfRangeException)
        {
            // not a workbook, or the hidden sheet was damaged
        }
        return null;
    }

    private static XElement Load(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxPartBytes) throw new InvalidDataException("too big");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XElement.Load(reader);
    }

    private static string TextOf(XElement item) => string.Concat(item.Descendants(Main + "t").Select(t => t.Value));

    private static string Value(XElement cell, List<string> shared) => (string?)cell.Attribute("t") switch
    {
        "inlineStr" => TextOf(cell),
        "s" => shared[int.Parse((string?)cell.Element(Main + "v") ?? "-1", CultureInfo.InvariantCulture)],
        _ => (string?)cell.Element(Main + "v") ?? "",
    };
}
