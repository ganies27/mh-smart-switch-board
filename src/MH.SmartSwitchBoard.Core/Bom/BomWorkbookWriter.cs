using System.Globalization;

namespace MH.SmartSwitchBoard.Core;

/// <summary>Everything the Excel BOM needs, gathered by the Revit layer.</summary>
public sealed class BomReport
{
    public string ProjectName { get; init; } = "";
    public string ProjectNumber { get; init; } = "";
    public DateTime Date { get; init; } = DateTime.Now;
    public IReadOnlyList<BomRow> Rows { get; init; } = Array.Empty<BomRow>();
    public IReadOnlyList<BoardRecord> Boards { get; init; } = Array.Empty<BoardRecord>();
    /// <summary>Notes shown under the table, e.g. boards that could not be sized.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>Lays the BOM out as a print-ready A4 landscape workbook ("BOM" + "Boards" sheets).</summary>
public static class BomWorkbookWriter
{
    // Colours (ARGB).
    private const string Navy = "FF1F3A5F";
    private const string HeaderFill = "FFD9E2F3";
    private const string LightFill = "FFF3F6FA";
    private const string White = "FFFFFFFF";

    private static readonly CellStyle Title = new() { Bold = true, FontSize = 15, FontColor = White, Fill = Navy, Horizontal = HAlign.Center };
    private static readonly CellStyle Info = new() { FontSize = 10, Fill = LightFill, Horizontal = HAlign.Left };
    private static readonly CellStyle Header = new() { Bold = true, Fill = HeaderFill, Border = true, Horizontal = HAlign.Center, Wrap = true };
    private static readonly CellStyle Category = new() { Bold = true, Fill = LightFill, Border = true, Horizontal = HAlign.Center };
    private static readonly CellStyle Text = new() { Border = true, Wrap = true, Horizontal = HAlign.Left };
    private static readonly CellStyle TextBold = new() { Border = true, Bold = true, Horizontal = HAlign.Left };
    private static readonly CellStyle Center = new() { Border = true, Horizontal = HAlign.Center };
    private static readonly CellStyle CenterBold = new() { Border = true, Bold = true, Horizontal = HAlign.Center };
    private static readonly CellStyle Note = new() { Italic = true, FontSize = 9, FontColor = "FF555555", Wrap = true, Vertical = VAlign.Top };
    private static readonly CellStyle WarnNote = new() { Italic = true, FontSize = 9, FontColor = "FFC00000", Wrap = true, Vertical = VAlign.Top };

    public static void Write(string path, BomReport report)
    {
        var wb = new XlsxWorkbook();
        WriteBomSheet(wb.AddSheet("BOM"), report);
        WriteBoardsSheet(wb.AddSheet("Boards"), report);
        wb.Save(path);
    }

    // -------------------------------------------------------------- BOM sheet

    private static void WriteBomSheet(XlsxSheet sh, BomReport r)
    {
        const int lastCol = 11;
        double[] widths = { 11, 10, 62, 9, 9, 9, 9, 8, 7, 7, 34 };
        for (int i = 0; i < widths.Length; i++) sh.SetColumnWidth(i + 1, widths[i]);

        sh.Merge(1, 1, 1, lastCol, "BILL OF MATERIALS - SWITCH BOARDS", Title);
        sh.SetRowHeight(1, 30);

        string project = string.IsNullOrWhiteSpace(r.ProjectName) ? "-" : r.ProjectName;
        if (!string.IsNullOrWhiteSpace(r.ProjectNumber)) project += "  (" + r.ProjectNumber + ")";
        sh.Merge(2, 1, 2, lastCol,
            $"Project: {project}     Date: {r.Date:dd-MMM-yyyy}     Switch boards: {r.Boards.Count}", Info);
        sh.SetRowHeight(2, 20);

        // Header row (row 4). Row 3 is a thin spacer.
        sh.SetRowHeight(3, 6);
        string[] heads = { "Item", "Code", "Description", "Length\n(mm)", "Width\n(mm)", "Height\n(mm)", "Depth\n(mm)", "Dia.\n(mm)", "Unit", "Qty", "Remarks" };
        for (int i = 0; i < heads.Length; i++) sh.Set(4, i + 1, heads[i], Header);
        sh.SetRowHeight(4, 30);
        sh.PrintTitleFirstRow = 4;
        sh.PrintTitleLastRow = 4;
        sh.FreezeRows = 4;
        sh.FooterLeft = "Switch board BOM - " + project;

        int row = 5;
        int groupStart = row;
        string? currentCat = null;

        for (int i = 0; i < r.Rows.Count; i++)
        {
            var b = r.Rows[i];

            // Close the previous category block (merge its "Item" cell down) when the category changes.
            if (currentCat != null && !string.Equals(currentCat, b.Category, StringComparison.Ordinal))
            {
                MergeCategory(sh, groupStart, row - 1, currentCat);
                groupStart = row;
            }
            currentCat = b.Category;

            sh.Set(row, 2, b.Code, TextBold);
            sh.Set(row, 3, b.Description, Text);
            sh.Set(row, 4, Dim(b.Length), Center);
            sh.Set(row, 5, Dim(b.Width), Center);
            sh.Set(row, 6, Dim(b.Height), Center);
            sh.Set(row, 7, Dim(b.Depth), Center);
            sh.Set(row, 8, Dim(b.Dia), Center);
            sh.Set(row, 9, b.Unit, Center);
            sh.Set(row, 10, b.Qty, CenterBold);
            sh.Set(row, 11, b.Remarks, Text);
            sh.SetRowHeight(row, Math.Max(
                RowHeightFor(b.Description, widths[2]),
                RowHeightFor(b.Remarks, widths[10])));
            row++;
        }
        if (currentCat != null) MergeCategory(sh, groupStart, row - 1, currentCat);

        if (r.Rows.Count == 0)
        {
            sh.Merge(row, 1, row, lastCol, "No switch boards found in the model.", Center);
            row++;
        }

        // Notes under the table.
        row++;
        foreach (var w in r.Warnings)
        {
            sh.Merge(row, 1, row, lastCol, "Warning: " + w, WarnNote);
            sh.SetRowHeight(row, RowHeightFor(w, 150));
            row++;
        }
        sh.Merge(row, 1, row, lastCol,
            "Quantities are counted from the switch boards placed in the Revit model. Box sizes come from the Orbit switch board size table.", Note);
        sh.SetRowHeight(row, 16);
    }

    private static void MergeCategory(XlsxSheet sh, int first, int last, string category)
    {
        if (last < first) return;
        sh.Merge(first, 1, last, 1, category, Category);
    }

    // ------------------------------------------------------------ Boards sheet

    private static void WriteBoardsSheet(XlsxSheet sh, BomReport r)
    {
        const int lastCol = 14;
        double[] widths = { 11, 12, 10, 7, 7, 7, 7, 7, 7, 7, 7, 10, 9, 20 };
        for (int i = 0; i < widths.Length; i++) sh.SetColumnWidth(i + 1, widths[i]);

        sh.Merge(1, 1, 1, lastCol, "SWITCH BOARD LIST", Title);
        sh.SetRowHeight(1, 28);

        // Two-row header with grouped "Switches" / "Sockets" / "Regulators" like the Revit schedule.
        sh.Merge(3, 1, 4, 1, "Switch Board ID", Header);
        sh.Merge(3, 2, 4, 2, "Level", Header);
        sh.Merge(3, 3, 4, 3, "Height\n(mm)", Header);
        sh.Merge(3, 4, 3, 6, "Switches", Header);
        sh.Merge(3, 7, 3, 9, "Sockets", Header);
        sh.Merge(3, 10, 3, 11, "Regulators", Header);
        sh.Merge(3, 12, 4, 12, "Modules\nused", Header);
        sh.Merge(3, 13, 4, 13, "Board\nsize", Header);
        sh.Merge(3, 14, 4, 14, "W x H x D (mm)", Header);
        string[] sub = { "6A", "16A", "20A", "6A", "16A", "20A", "1M", "2M" };
        for (int i = 0; i < sub.Length; i++) sh.Set(4, 4 + i, sub[i], Header);
        sh.SetRowHeight(3, 22);
        sh.SetRowHeight(4, 20);
        sh.PrintTitleFirstRow = 3;
        sh.PrintTitleLastRow = 4;
        sh.FreezeRows = 4;
        sh.FooterLeft = "Switch board list";

        var boards = r.Boards.OrderBy(b => b.Id, Comparer<string>.Create((a, b) => BoardIds.NaturalCompare(a, b))).ToList();
        int row = 5;
        foreach (var b in boards)
        {
            var c = b.Counts;
            sh.Set(row, 1, b.Id, CenterBold);
            sh.Set(row, 2, b.Level, Center);
            sh.Set(row, 3, Math.Round(b.HeightMm), Center);
            int col = 4;
            foreach (int a in BoardCounts.Ratings) sh.Set(row, col++, Dash(c.GetSwitches(a)), Center);
            foreach (int a in BoardCounts.Ratings) sh.Set(row, col++, Dash(c.GetSockets(a)), Center);
            sh.Set(row, 10, Dash(c.Regulator1M), Center);
            sh.Set(row, 11, Dash(c.Regulator2M), Center);
            sh.Set(row, 12, b.UsedModules, Center);
            sh.Set(row, 13, b.Size != null ? b.Size.Label : "-", CenterBold);
            sh.Set(row, 14, b.Size != null
                ? $"{BomBuilder.FormatMm(b.Size.WidthMm)} x {BomBuilder.FormatMm(b.Size.HeightMm)} x {BomBuilder.FormatMm(b.Size.DepthMm)}"
                : "-", Center);
            row++;
        }

        // Totals row.
        sh.Merge(row, 1, row, 3, "Total", CenterBold);
        int cc = 4;
        foreach (int a in BoardCounts.Ratings) sh.Set(row, cc++, Dash(boards.Sum(b => b.Counts.GetSwitches(a))), CenterBold);
        foreach (int a in BoardCounts.Ratings) sh.Set(row, cc++, Dash(boards.Sum(b => b.Counts.GetSockets(a))), CenterBold);
        sh.Set(row, 10, Dash(boards.Sum(b => b.Counts.Regulator1M)), CenterBold);
        sh.Set(row, 11, Dash(boards.Sum(b => b.Counts.Regulator2M)), CenterBold);
        sh.Set(row, 12, boards.Sum(b => b.UsedModules), CenterBold);
        sh.Merge(row, 13, row, 14, boards.Count + " boards", CenterBold);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Numbers stay numbers (so Excel can sum them); empty dimensions print as "-".</summary>
    private static object Dim(double? v) => v.HasValue ? Math.Round(v.Value, 2) : "-";

    /// <summary>Zero shows as "-", like the sample schedule.</summary>
    private static object Dash(int v) => v == 0 ? "-" : v;

    /// <summary>Rough row height for wrapped text (Excel does not auto-fit rows that we size explicitly).</summary>
    private static double RowHeightFor(string text, double columnWidthChars)
    {
        if (string.IsNullOrEmpty(text)) return 18;
        int perLine = Math.Max(8, (int)(columnWidthChars * 1.1));
        int lines = text.Split('\n').Sum(l => Math.Max(1, (int)Math.Ceiling(l.Length / (double)perLine)));
        return Math.Max(18, lines * 13.5 + 5);
    }
}
