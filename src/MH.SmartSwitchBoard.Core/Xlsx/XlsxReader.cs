using System.IO.Compression;
using System.Xml.Linq;

namespace MH.SmartSwitchBoard.Core;

/// <summary>
/// Minimal .xlsx reader (no NuGet packages): returns the first worksheet as rows of text.
/// An .xlsx file is a zip of XML parts; we only need sharedStrings + the first sheet.
/// That is all the size table needs, and it avoids shipping a big Excel library inside Revit.
/// </summary>
public static class XlsxReader
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static List<string[]> ReadFirstSheet(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var shared = ReadSharedStrings(zip);
        var sheetPart = FindFirstSheetPart(zip);

        var entry = zip.GetEntry(sheetPart) ?? throw new FormatException("Worksheet part not found: " + sheetPart);
        XDocument doc;
        using (var s = entry.Open()) doc = XDocument.Load(s);

        var rows = new List<string[]>();
        foreach (var row in doc.Descendants(Main + "row"))
        {
            var cells = new Dictionary<int, string>();
            int maxCol = -1;
            int fallbackCol = 0;
            foreach (var c in row.Elements(Main + "c"))
            {
                var r = (string?)c.Attribute("r");
                int col = r != null ? ColumnIndex(r) : fallbackCol;
                fallbackCol = col + 1;

                cells[col] = CellText(c, shared);
                if (col > maxCol) maxCol = col;
            }

            var arr = new string[maxCol + 1];
            for (int i = 0; i <= maxCol; i++) arr[i] = cells.TryGetValue(i, out var v) ? v : "";

            // Keep row positions (blank rows stay blank) but ignore trailing empty rows later.
            int rowNo = (int?)row.Attribute("r") ?? rows.Count + 1;
            while (rows.Count < rowNo - 1) rows.Add(Array.Empty<string>());
            rows.Add(arr);
        }

        while (rows.Count > 0 && rows[^1].All(string.IsNullOrWhiteSpace)) rows.RemoveAt(rows.Count - 1);
        return rows;
    }

    private static string CellText(XElement c, List<string> shared)
    {
        var type = (string?)c.Attribute("t");
        if (type == "inlineStr")
            return string.Concat(c.Descendants(Main + "t").Select(t => t.Value));

        var v = (string?)c.Element(Main + "v") ?? "";
        if (type == "s" && int.TryParse(v, out int idx) && idx >= 0 && idx < shared.Count)
            return shared[idx];
        return v;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry == null) return list;

        using var s = entry.Open();
        var doc = XDocument.Load(s);
        foreach (var si in doc.Descendants(Main + "si"))
            // A shared string is either <t>text</t> or several rich-text runs <r><t>..</t></r>.
            list.Add(string.Concat(si.Descendants(Main + "t").Select(t => t.Value)));
        return list;
    }

    private static string FindFirstSheetPart(ZipArchive zip)
    {
        const string fallback = "xl/worksheets/sheet1.xml";
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wbEntry == null || relEntry == null) return fallback;

        XDocument wb, rels;
        using (var s = wbEntry.Open()) wb = XDocument.Load(s);
        using (var s = relEntry.Open()) rels = XDocument.Load(s);

        var rid = wb.Descendants(Main + "sheet").Select(x => (string?)x.Attribute(Rel + "id")).FirstOrDefault();
        if (rid == null) return fallback;

        var target = rels.Descendants(PkgRel + "Relationship")
            .Where(r => (string?)r.Attribute("Id") == rid)
            .Select(r => (string?)r.Attribute("Target"))
            .FirstOrDefault();
        if (string.IsNullOrEmpty(target)) return fallback;

        // Targets are relative to the "xl/" folder unless they start with "/".
        return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
    }

    /// <summary>"B7" -> 1, "AA3" -> 26 (zero-based column index).</summary>
    internal static int ColumnIndex(string cellRef)
    {
        int col = 0;
        foreach (char ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return col - 1;
    }
}
