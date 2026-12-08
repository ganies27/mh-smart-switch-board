using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace MH.SmartSwitchBoard.Core;

public enum HAlign { General, Left, Center, Right }
public enum VAlign { Top, Center, Bottom }

/// <summary>
/// Visual style of a cell. It is a record so two identical styles compare equal,
/// which is how the writer de-duplicates them into the workbook's style table.
/// </summary>
public sealed record CellStyle
{
    public static readonly CellStyle Default = new();

    public string FontName { get; init; } = "Calibri";
    public double FontSize { get; init; } = 10;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public string FontColor { get; init; } = "FF000000";   // ARGB
    public string? Fill { get; init; }                      // ARGB, null = no fill
    public HAlign Horizontal { get; init; } = HAlign.General;
    public VAlign Vertical { get; init; } = VAlign.Center;
    public bool Wrap { get; init; }
    public bool Border { get; init; }                       // thin box around the cell
    public string? NumberFormat { get; init; }              // e.g. "0.0"; null = General
}

public sealed class XlsxSheet
{
    internal readonly SortedDictionary<int, SortedDictionary<int, (object? Value, CellStyle Style)>> Rows = new();
    internal readonly List<(int r1, int c1, int r2, int c2)> Merges = new();
    internal readonly SortedDictionary<int, double> ColumnWidths = new();
    internal readonly SortedDictionary<int, double> RowHeights = new();

    public string Name { get; }
    public bool Landscape { get; set; } = true;
    /// <summary>Scale to one page wide (any number of pages tall) when printing.</summary>
    public bool FitToPageWidth { get; set; } = true;
    /// <summary>Rows repeated at the top of every printed page, 1-based inclusive; 0 = none.</summary>
    public int PrintTitleFirstRow { get; set; }
    public int PrintTitleLastRow { get; set; }
    /// <summary>Number of top rows to freeze on screen.</summary>
    public int FreezeRows { get; set; }
    public string? FooterLeft { get; set; }

    internal XlsxSheet(string name) { Name = name; }

    /// <summary>Write a value (string, number, bool or null) with a style. Row/column are 1-based.</summary>
    public void Set(int row, int col, object? value, CellStyle? style = null)
    {
        if (!Rows.TryGetValue(row, out var r)) Rows[row] = r = new SortedDictionary<int, (object?, CellStyle)>();
        r[col] = (value, style ?? CellStyle.Default);
    }

    /// <summary>
    /// Merge a block and give every cell the same style, so borders and fills draw correctly
    /// around the whole merged area (Excel only paints a merged cell's border from its own cells).
    /// </summary>
    public void Merge(int r1, int c1, int r2, int c2, object? value, CellStyle? style = null)
    {
        for (int r = r1; r <= r2; r++)
            for (int c = c1; c <= c2; c++)
                Set(r, c, (r == r1 && c == c1) ? value : null, style);
        if (r1 != r2 || c1 != c2) Merges.Add((r1, c1, r2, c2));
    }

    public void SetColumnWidth(int col, double widthChars) => ColumnWidths[col] = widthChars;
    public void SetRowHeight(int row, double points) => RowHeights[row] = points;
}

/// <summary>
/// Tiny, dependency-free .xlsx writer: styled cells, merges, column widths, print setup.
/// Enough to produce the BOM workbook without bundling a large Excel library into Revit.
/// </summary>
public sealed class XlsxWorkbook
{
    private const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly List<XlsxSheet> _sheets = new();

    public XlsxSheet AddSheet(string name)
    {
        var s = new XlsxSheet(SafeSheetName(name));
        _sheets.Add(s);
        return s;
    }

    public void Save(string path)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        Save(fs);
    }

    public void Save(Stream output)
    {
        if (_sheets.Count == 0) throw new InvalidOperationException("Add at least one sheet.");

        var styles = new StyleRegistry();
        // Pre-register every style so sheet XML can refer to its index.
        foreach (var sh in _sheets)
            foreach (var row in sh.Rows.Values)
                foreach (var cell in row.Values)
                    styles.IndexOf(cell.Style);

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

        WritePart(zip, "[Content_Types].xml", w => WriteContentTypes(w));
        WritePart(zip, "_rels/.rels", w =>
        {
            w.WriteStartElement("Relationships", NsPkgRel);
            Rel(w, "rId1", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument", "xl/workbook.xml");
            w.WriteEndElement();
        });
        WritePart(zip, "xl/workbook.xml", w => WriteWorkbook(w));
        WritePart(zip, "xl/_rels/workbook.xml.rels", w =>
        {
            w.WriteStartElement("Relationships", NsPkgRel);
            for (int i = 0; i < _sheets.Count; i++)
                Rel(w, "rId" + (i + 1), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet", $"worksheets/sheet{i + 1}.xml");
            Rel(w, "rId" + (_sheets.Count + 1), "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles", "styles.xml");
            w.WriteEndElement();
        });
        WritePart(zip, "xl/styles.xml", w => styles.Write(w));
        for (int i = 0; i < _sheets.Count; i++)
        {
            var sheet = _sheets[i];
            WritePart(zip, $"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheet, styles));
        }
    }

    // ------------------------------------------------------------------ parts

    private static void Rel(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship");
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }

    private void WriteContentTypes(XmlWriter w)
    {
        w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
        Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
        Default(w, "xml", "application/xml");
        Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        for (int i = 0; i < _sheets.Count; i++)
            Override(w, $"/xl/worksheets/sheet{i + 1}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
        w.WriteEndElement();

        static void Default(XmlWriter x, string ext, string type)
        {
            x.WriteStartElement("Default");
            x.WriteAttributeString("Extension", ext);
            x.WriteAttributeString("ContentType", type);
            x.WriteEndElement();
        }
        static void Override(XmlWriter x, string part, string type)
        {
            x.WriteStartElement("Override");
            x.WriteAttributeString("PartName", part);
            x.WriteAttributeString("ContentType", type);
            x.WriteEndElement();
        }
    }

    private void WriteWorkbook(XmlWriter w)
    {
        w.WriteStartElement("workbook", NsMain);
        w.WriteAttributeString("xmlns", "r", null, NsRel);

        w.WriteStartElement("sheets");
        for (int i = 0; i < _sheets.Count; i++)
        {
            w.WriteStartElement("sheet");
            w.WriteAttributeString("name", _sheets[i].Name);
            w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("id", NsRel, "rId" + (i + 1));
            w.WriteEndElement();
        }
        w.WriteEndElement();

        // Print titles = header rows repeated on every printed page.
        var withTitles = _sheets.Select((s, i) => (s, i)).Where(x => x.s.PrintTitleFirstRow > 0).ToList();
        if (withTitles.Count > 0)
        {
            w.WriteStartElement("definedNames");
            foreach (var (s, i) in withTitles)
            {
                w.WriteStartElement("definedName");
                w.WriteAttributeString("name", "_xlnm.Print_Titles");
                w.WriteAttributeString("localSheetId", i.ToString(CultureInfo.InvariantCulture));
                int last = Math.Max(s.PrintTitleFirstRow, s.PrintTitleLastRow);
                w.WriteString($"'{s.Name.Replace("'", "''")}'!${s.PrintTitleFirstRow}:${last}");
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteSheet(XmlWriter w, XlsxSheet sh, StyleRegistry styles)
    {
        // Element order below follows the OOXML schema; Excel rejects files that reorder it.
        w.WriteStartElement("worksheet", NsMain);

        if (sh.FitToPageWidth)
        {
            w.WriteStartElement("sheetPr");
            w.WriteStartElement("pageSetUpPr");
            w.WriteAttributeString("fitToPage", "1");
            w.WriteEndElement();
            w.WriteEndElement();
        }

        w.WriteStartElement("sheetViews");
        w.WriteStartElement("sheetView");
        w.WriteAttributeString("workbookViewId", "0");
        w.WriteAttributeString("showGridLines", "0");
        if (sh.FreezeRows > 0)
        {
            w.WriteStartElement("pane");
            w.WriteAttributeString("ySplit", sh.FreezeRows.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("topLeftCell", "A" + (sh.FreezeRows + 1));
            w.WriteAttributeString("activePane", "bottomLeft");
            w.WriteAttributeString("state", "frozen");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("sheetFormatPr");
        w.WriteAttributeString("defaultRowHeight", "15");
        w.WriteEndElement();

        if (sh.ColumnWidths.Count > 0)
        {
            w.WriteStartElement("cols");
            foreach (var kv in sh.ColumnWidths)
            {
                w.WriteStartElement("col");
                w.WriteAttributeString("min", kv.Key.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("max", kv.Key.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("width", kv.Value.ToString("0.##", CultureInfo.InvariantCulture));
                w.WriteAttributeString("customWidth", "1");
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }

        w.WriteStartElement("sheetData");
        foreach (var rowKv in sh.Rows)
        {
            w.WriteStartElement("row");
            w.WriteAttributeString("r", rowKv.Key.ToString(CultureInfo.InvariantCulture));
            if (sh.RowHeights.TryGetValue(rowKv.Key, out var ht))
            {
                w.WriteAttributeString("ht", ht.ToString("0.##", CultureInfo.InvariantCulture));
                w.WriteAttributeString("customHeight", "1");
            }
            foreach (var cellKv in rowKv.Value)
                WriteCell(w, rowKv.Key, cellKv.Key, cellKv.Value.Value, styles.IndexOf(cellKv.Value.Style));
            w.WriteEndElement();
        }
        w.WriteEndElement();

        if (sh.Merges.Count > 0)
        {
            w.WriteStartElement("mergeCells");
            w.WriteAttributeString("count", sh.Merges.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var m in sh.Merges)
            {
                w.WriteStartElement("mergeCell");
                w.WriteAttributeString("ref", $"{CellRef(m.r1, m.c1)}:{CellRef(m.r2, m.c2)}");
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }

        w.WriteStartElement("printOptions");
        w.WriteAttributeString("horizontalCentered", "1");
        w.WriteEndElement();

        w.WriteStartElement("pageMargins");
        w.WriteAttributeString("left", "0.4");
        w.WriteAttributeString("right", "0.4");
        w.WriteAttributeString("top", "0.5");
        w.WriteAttributeString("bottom", "0.6");
        w.WriteAttributeString("header", "0.3");
        w.WriteAttributeString("footer", "0.3");
        w.WriteEndElement();

        w.WriteStartElement("pageSetup");
        w.WriteAttributeString("paperSize", "9"); // 9 = A4
        w.WriteAttributeString("orientation", sh.Landscape ? "landscape" : "portrait");
        if (sh.FitToPageWidth)
        {
            w.WriteAttributeString("fitToWidth", "1");
            w.WriteAttributeString("fitToHeight", "0"); // 0 = as many pages tall as needed
        }
        w.WriteEndElement();

        w.WriteStartElement("headerFooter");
        w.WriteStartElement("oddFooter");
        w.WriteString("&L" + Escape(sh.FooterLeft ?? "") + "&CPage &P of &N&R&D");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteEndElement(); // worksheet

        // '&' starts a code in Excel footers; a literal '&' must be doubled.
        static string Escape(string s) => s.Replace("&", "&&");
    }

    private static void WriteCell(XmlWriter w, int row, int col, object? value, int styleIndex)
    {
        w.WriteStartElement("c");
        w.WriteAttributeString("r", CellRef(row, col));
        if (styleIndex != 0) w.WriteAttributeString("s", styleIndex.ToString(CultureInfo.InvariantCulture));

        switch (value)
        {
            case null:
                break;
            case string s:
                w.WriteAttributeString("t", "inlineStr");
                w.WriteStartElement("is");
                w.WriteStartElement("t");
                w.WriteAttributeString("xml", "space", null, "preserve");
                w.WriteString(CleanXml(s));
                w.WriteEndElement();
                w.WriteEndElement();
                break;
            case bool b:
                w.WriteAttributeString("t", "b");
                w.WriteElementString("v", b ? "1" : "0");
                break;
            case IFormattable f:
                w.WriteElementString("v", f.ToString(null, CultureInfo.InvariantCulture));
                break;
            default:
                w.WriteAttributeString("t", "inlineStr");
                w.WriteStartElement("is");
                w.WriteElementString("t", CleanXml(value.ToString() ?? ""));
                w.WriteEndElement();
                break;
        }
        w.WriteEndElement();
    }

    private static void WritePart(ZipArchive zip, string name, Action<XmlWriter> body)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var es = entry.Open();
        using var xw = XmlWriter.Create(es, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            CloseOutput = false
        });
        xw.WriteStartDocument(true);
        body(xw);
        xw.WriteEndDocument();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>1,1 -> "A1"; 3,28 -> "AB3".</summary>
    internal static string CellRef(int row, int col)
    {
        var sb = new StringBuilder();
        for (int c = col; c > 0; c = (c - 1) / 26)
            sb.Insert(0, (char)('A' + (c - 1) % 26));
        return sb.Append(row.ToString(CultureInfo.InvariantCulture)).ToString();
    }

    private static string SafeSheetName(string name)
    {
        var bad = new[] { '[', ']', ':', '*', '?', '/', '\\' };
        var clean = new string(name.Select(ch => bad.Contains(ch) ? ' ' : ch).ToArray()).Trim();
        if (clean.Length == 0) clean = "Sheet";
        return clean.Length > 31 ? clean.Substring(0, 31) : clean;
    }

    /// <summary>XML 1.0 cannot contain most control characters; drop them instead of crashing.</summary>
    private static string CleanXml(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
            if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= ' ') sb.Append(ch);
        return sb.ToString();
    }

    // ------------------------------------------------------------ style table

    private sealed class StyleRegistry
    {
        private readonly List<CellStyle> _styles = new();
        private readonly Dictionary<CellStyle, int> _index = new();

        public StyleRegistry() { IndexOf(CellStyle.Default); } // index 0 must be the default style

        public int IndexOf(CellStyle s)
        {
            if (_index.TryGetValue(s, out int i)) return i;
            _index[s] = _styles.Count;
            _styles.Add(s);
            return _styles.Count - 1;
        }

        public void Write(XmlWriter w)
        {
            // Distinct fonts / fills / borders / number formats; each cell format ("xf") points into them.
            var fonts = _styles.Select(s => (s.FontName, s.FontSize, s.Bold, s.Italic, s.FontColor)).Distinct().ToList();
            var fills = _styles.Select(s => s.Fill).Where(f => f != null).Distinct().ToList();
            var numFmts = _styles.Select(s => s.NumberFormat).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();

            w.WriteStartElement("styleSheet", NsMain);

            if (numFmts.Count > 0)
            {
                w.WriteStartElement("numFmts");
                w.WriteAttributeString("count", numFmts.Count.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < numFmts.Count; i++)
                {
                    w.WriteStartElement("numFmt");
                    w.WriteAttributeString("numFmtId", (164 + i).ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("formatCode", numFmts[i]);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }

            w.WriteStartElement("fonts");
            w.WriteAttributeString("count", fonts.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var f in fonts)
            {
                w.WriteStartElement("font");
                if (f.Bold) w.WriteElementString("b", null);
                if (f.Italic) w.WriteElementString("i", null);
                w.WriteStartElement("sz"); w.WriteAttributeString("val", f.FontSize.ToString("0.##", CultureInfo.InvariantCulture)); w.WriteEndElement();
                w.WriteStartElement("color"); w.WriteAttributeString("rgb", f.FontColor); w.WriteEndElement();
                w.WriteStartElement("name"); w.WriteAttributeString("val", f.FontName); w.WriteEndElement();
                w.WriteStartElement("family"); w.WriteAttributeString("val", "2"); w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();

            // fills 0 and 1 are reserved by Excel ("none" and "gray125"); ours start at 2.
            w.WriteStartElement("fills");
            w.WriteAttributeString("count", (fills.Count + 2).ToString(CultureInfo.InvariantCulture));
            WriteFill(w, "none", null);
            WriteFill(w, "gray125", null);
            foreach (var f in fills) WriteFill(w, "solid", f);
            w.WriteEndElement();

            w.WriteStartElement("borders");
            w.WriteAttributeString("count", "2");
            w.WriteStartElement("border");
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" }) w.WriteElementString(side, null);
            w.WriteEndElement();
            w.WriteStartElement("border");
            foreach (var side in new[] { "left", "right", "top", "bottom" })
            {
                w.WriteStartElement(side);
                w.WriteAttributeString("style", "thin");
                w.WriteStartElement("color"); w.WriteAttributeString("rgb", "FF000000"); w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteElementString("diagonal", null);
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("cellStyleXfs");
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("xf");
            w.WriteAttributeString("numFmtId", "0"); w.WriteAttributeString("fontId", "0");
            w.WriteAttributeString("fillId", "0"); w.WriteAttributeString("borderId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("cellXfs");
            w.WriteAttributeString("count", _styles.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var s in _styles)
            {
                int fontId = fonts.IndexOf((s.FontName, s.FontSize, s.Bold, s.Italic, s.FontColor));
                int fillId = s.Fill == null ? 0 : fills.IndexOf(s.Fill) + 2;
                int numFmtId = string.IsNullOrEmpty(s.NumberFormat) ? 0 : 164 + numFmts.IndexOf(s.NumberFormat);

                w.WriteStartElement("xf");
                w.WriteAttributeString("numFmtId", numFmtId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fontId", fontId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fillId", fillId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("borderId", s.Border ? "1" : "0");
                w.WriteAttributeString("xfId", "0");
                w.WriteAttributeString("applyNumberFormat", "1");
                w.WriteAttributeString("applyFont", "1");
                w.WriteAttributeString("applyFill", "1");
                w.WriteAttributeString("applyBorder", "1");
                w.WriteAttributeString("applyAlignment", "1");
                w.WriteStartElement("alignment");
                if (s.Horizontal != HAlign.General) w.WriteAttributeString("horizontal", s.Horizontal.ToString().ToLowerInvariant());
                w.WriteAttributeString("vertical", s.Vertical switch { VAlign.Top => "top", VAlign.Bottom => "bottom", _ => "center" });
                if (s.Wrap) w.WriteAttributeString("wrapText", "1");
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("cellStyles");
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("cellStyle");
            w.WriteAttributeString("name", "Normal"); w.WriteAttributeString("xfId", "0"); w.WriteAttributeString("builtinId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteEndElement(); // styleSheet
        }

        private static void WriteFill(XmlWriter w, string pattern, string? argb)
        {
            w.WriteStartElement("fill");
            w.WriteStartElement("patternFill");
            w.WriteAttributeString("patternType", pattern);
            if (argb != null)
            {
                w.WriteStartElement("fgColor"); w.WriteAttributeString("rgb", argb); w.WriteEndElement();
                w.WriteStartElement("bgColor"); w.WriteAttributeString("indexed", "64"); w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
    }
}
