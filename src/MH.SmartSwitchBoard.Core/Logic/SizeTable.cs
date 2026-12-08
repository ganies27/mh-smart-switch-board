using System.Globalization;
using System.Reflection;

namespace MH.SmartSwitchBoard.Core;

/// <summary>One row of the Orbit size table: the box you need for N modules.</summary>
public sealed record BoardSize(int Modules, double WidthMm, double HeightMm, double DepthMm)
{
    /// <summary>"8M", "12M" ... as written in the Excel sheet and used in BOM codes.</summary>
    public string Label => Modules.ToString(CultureInfo.InvariantCulture) + "M";
}

/// <summary>
/// The Excel table "Orbit Switchboard Sizes" (Module | Front Width | Front Height | Depth).
/// Given the number of modules a board needs, it picks the smallest standard box that fits.
/// </summary>
public sealed class SizeTable
{
    private readonly List<BoardSize> _sizes;

    public SizeTable(IEnumerable<BoardSize> sizes)
    {
        // Sorted ascending; if the sheet lists the same module count twice the first row wins.
        _sizes = sizes.OrderBy(s => s.Modules).GroupBy(s => s.Modules).Select(g => g.First()).ToList();
        if (_sizes.Count == 0)
            throw new FormatException("The size table contains no usable rows.");
    }

    public IReadOnlyList<BoardSize> Sizes => _sizes;

    /// <summary>Largest standard box in the table (24 for the supplied sheet).</summary>
    public int MaxModules => _sizes[^1].Modules;

    /// <summary>
    /// Smallest standard box with at least <paramref name="requiredModules"/> modules.
    /// 5 modules -> 6M, 9 -> 10M, 13 -> 16M ... Returns null when nothing is that big (or required &lt;= 0).
    /// </summary>
    public BoardSize? Pick(int requiredModules)
    {
        if (requiredModules <= 0) return null;
        return _sizes.FirstOrDefault(s => s.Modules >= requiredModules);
    }

    /// <summary>Exact lookup by module count (used by the BOM).</summary>
    public BoardSize? Find(int modules) => _sizes.FirstOrDefault(s => s.Modules == modules);

    // ---------------------------------------------------------------- loading

    /// <summary>Parse rows (header row first) as read from the sheet.</summary>
    public static SizeTable FromRows(IReadOnlyList<string[]> rows)
    {
        if (rows.Count == 0) throw new FormatException("The size table sheet is empty.");

        // Find columns by header text so a re-ordered sheet still works; fall back to A..D.
        int cMod = 0, cW = 1, cH = 2, cD = 3;
        var header = rows[0];
        for (int i = 0; i < header.Length; i++)
        {
            var h = (header[i] ?? "").Trim().ToLowerInvariant();
            if (h.Contains("module")) cMod = i;
            else if (h.Contains("width")) cW = i;
            else if (h.Contains("height")) cH = i;
            else if (h.Contains("depth")) cD = i;
        }

        var list = new List<BoardSize>();
        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (!TryParseModules(Get(row, cMod), out int modules)) continue;
            if (!TryParseNumber(Get(row, cW), out double w)) continue;
            if (!TryParseNumber(Get(row, cH), out double h)) continue;
            TryParseNumber(Get(row, cD), out double d); // depth is optional, 0 if blank
            list.Add(new BoardSize(modules, w, h, d));
        }
        return new SizeTable(list);
    }

    public static SizeTable LoadXlsx(string path)
    {
        // FileShare.ReadWrite: still readable while someone has the sheet open in Excel.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return LoadXlsx(fs);
    }

    public static SizeTable LoadXlsx(Stream stream) => FromRows(XlsxReader.ReadFirstSheet(stream));

    /// <summary>The copy of the supplied Excel file that is compiled into the add-in (fallback).</summary>
    public static SizeTable Embedded()
    {
        using var s = EmbeddedResources.Open("Defaults.Orbit_Switchboard_Dimensions.xlsx");
        return LoadXlsx(s);
    }

    private static string Get(string[] row, int i) => i < row.Length ? (row[i] ?? "") : "";

    /// <summary>"8M ", "12m", "6" -> 8, 12, 6.</summary>
    public static bool TryParseModules(string text, out int modules)
    {
        var t = (text ?? "").Trim().TrimEnd('M', 'm').Trim();
        return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out modules) && modules > 0;
    }

    private static bool TryParseNumber(string text, out double value)
    {
        var t = (text ?? "").Trim();
        // Accept "114,3" (comma decimal) as well as "114.3".
        if (t.Contains(',') && !t.Contains('.')) t = t.Replace(',', '.');
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>Reads files that were compiled into this assembly (see the .csproj).</summary>
internal static class EmbeddedResources
{
    public static Stream Open(string logicalName)
    {
        var asm = Assembly.GetExecutingAssembly();
        return asm.GetManifestResourceStream(logicalName)
               ?? throw new FileNotFoundException("Embedded resource not found: " + logicalName);
    }

    public static string ReadText(string logicalName)
    {
        using var s = Open(logicalName);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
