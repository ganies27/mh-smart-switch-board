using System.Globalization;

namespace MH.SmartSwitchBoard.Core;

/// <summary>One line of the BOM: Item | Code | Description | L | W | H | D | Dia | Unit | Qty | Remarks.</summary>
public sealed class BomRow
{
    public string Category { get; init; } = "";
    public string Code { get; init; } = "";
    public string Description { get; init; } = "";
    public double? Length { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }
    public double? Depth { get; init; }
    public double? Dia { get; init; }
    public string Unit { get; init; } = "Nos.";
    public int Qty { get; init; }
    public string Remarks { get; init; } = "";
}

public static class BomBuilder
{
    /// <summary>
    /// Turn the placed boards into BOM lines, in the order of the sample format:
    /// switches, sockets, (regulators), then GI boxes, cover plates and blank plates.
    /// </summary>
    public static List<BomRow> Build(IReadOnlyCollection<BoardRecord> boards, BomCatalog catalog, bool hideZeroRows = true)
    {
        var rows = new List<BomRow>();

        // ---- Switches and sockets: total count per rating over all boards.
        foreach (var item in catalog.Switches)
            Add(rows, hideZeroRows, FromItem(item, boards.Sum(b => b.Counts.GetSwitches(item.Rating)),
                Values(("amp", item.Rating.ToString(CultureInfo.InvariantCulture)))));

        foreach (var item in catalog.Sockets)
            Add(rows, hideZeroRows, FromItem(item, boards.Sum(b => b.Counts.GetSockets(item.Rating)),
                Values(("amp", item.Rating.ToString(CultureInfo.InvariantCulture)))));

        foreach (var item in catalog.Regulators)
        {
            int qty = boards.Sum(b => item.Modules == 1 ? b.Counts.Regulator1M : b.Counts.Regulator2M);
            Add(rows, hideZeroRows, FromItem(item, qty,
                Values(("modules", item.Modules.ToString(CultureInfo.InvariantCulture)))));
        }

        // ---- GI box + cover plate: one line per box size that is actually used.
        var sized = boards.Where(b => b.Size != null).ToList();
        var bySize = sized.GroupBy(b => b.Size!.Modules).OrderBy(g => g.Key).ToList();

        foreach (var g in bySize)
        {
            var size = g.First().Size!;
            var v = SizeValues(size);
            rows.Add(new BomRow
            {
                Category = catalog.GiBox.Category,
                Code = BomCatalog.Fill(catalog.GiBox.Code, v),
                Description = BomCatalog.Fill(catalog.GiBox.Description, v),
                Width = size.WidthMm,
                Height = size.HeightMm,
                Depth = size.DepthMm,
                Unit = catalog.GiBox.Unit,
                Qty = g.Count(),
                Remarks = IdList(g)
            });
        }

        foreach (var g in bySize)
        {
            var size = g.First().Size!;
            var v = SizeValues(size);
            rows.Add(new BomRow
            {
                Category = catalog.CoverPlate.Category,
                Code = BomCatalog.Fill(catalog.CoverPlate.Code, v),
                Description = BomCatalog.Fill(catalog.CoverPlate.Description, v),
                Width = size.WidthMm,
                Height = size.HeightMm,
                Unit = catalog.CoverPlate.Unit,
                Qty = g.Count(),
                Remarks = catalog.CoverPlate.RemarksPrefix + IdList(g)
            });
        }

        // ---- Blank plates fill every empty module slot (box size - modules used).
        int blanks = sized.Sum(b => Math.Max(0, b.Size!.Modules - b.UsedModules));
        Add(rows, hideZeroRows, new BomRow
        {
            Category = catalog.BlankPlate.Category,
            Code = catalog.BlankPlate.Code,
            Description = catalog.BlankPlate.Description,
            Unit = catalog.BlankPlate.Unit,
            Qty = blanks,
            Remarks = catalog.BlankPlate.Remarks
        });

        return rows;
    }

    private static BomRow FromItem(CatalogItem item, int qty, Dictionary<string, string> values) => new()
    {
        Category = item.Category,
        Code = BomCatalog.Fill(item.Code, values),
        Description = BomCatalog.Fill(item.Description, values),
        Unit = item.Unit,
        Qty = qty,
        Remarks = BomCatalog.Fill(item.Remarks, values)
    };

    private static void Add(List<BomRow> rows, bool hideZero, BomRow row)
    {
        if (hideZero && row.Qty == 0) return;
        rows.Add(row);
    }

    private static string IdList(IEnumerable<BoardRecord> boards) =>
        string.Join(", ", boards.Select(b => b.Id).Where(i => !string.IsNullOrWhiteSpace(i))
            .OrderBy(i => i, Comparer<string>.Create((a, b) => BoardIds.NaturalCompare(a, b))));

    private static Dictionary<string, string> Values(params (string key, string value)[] pairs) =>
        pairs.ToDictionary(p => p.key, p => p.value);

    private static Dictionary<string, string> SizeValues(BoardSize s) => new()
    {
        ["modules"] = s.Modules.ToString(CultureInfo.InvariantCulture),
        ["w"] = FormatMm(s.WidthMm),
        ["h"] = FormatMm(s.HeightMm),
        ["d"] = FormatMm(s.DepthMm)
    };

    /// <summary>114.3 -> "114.3", 50 -> "50".</summary>
    public static string FormatMm(double mm) => mm.ToString("0.##", CultureInfo.InvariantCulture);
}
