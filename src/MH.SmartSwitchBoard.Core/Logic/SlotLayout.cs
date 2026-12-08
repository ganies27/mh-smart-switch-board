namespace MH.SmartSwitchBoard.Core;

/// <summary>
/// What each module position on the plate shows in the 3D view.
/// The number is written to the family's "SB Slot NN" parameters and the nested device family
/// shows the matching shape. Keep these values in step with the family (see tools/FamilyBuilder).
/// </summary>
public enum SlotCode
{
    /// <summary>No geometry: outside the board, or the right half of a 2-module device.</summary>
    Empty = 0,
    Blank = 1,
    Switch6 = 2,
    Switch16 = 3,
    Switch20 = 4,
    Socket6 = 5,
    Socket16 = 6,
    Socket20 = 7,
    Regulator1M = 8,
    Regulator2M = 9
}

/// <summary>The plate arrangement of one board: grid size plus one code per slot, row by row from top left.</summary>
public sealed class PlateLayout
{
    public int Columns { get; init; }
    public int Rows { get; init; }

    /// <summary>Always <see cref="SlotLayout.MaxSlots"/> long; slots past Columns x Rows are Empty.</summary>
    public IReadOnlyList<SlotCode> Slots { get; init; } = Array.Empty<SlotCode>();

    /// <summary>Set when the devices did not fit the grid (should not happen for a valid board).</summary>
    public string? Warning { get; init; }
}

/// <summary>
/// Turns the device counts and the chosen board size into the 3D plate layout.
///
/// Rules:
///  - Rows come from the plate height in the Orbit table (114.3 mm = 1 row, 165.1 = 2, 215.9 = 3),
///    columns = modules / rows. So 12M = 2 x 6, 16M = 2 x 8, 18M = 3 x 6, 20M = 2 x 10, 24M = 3 x 8.
///  - Devices go left to right, top row first, in the order from settings (switches first by default).
///  - A 2-module device (socket, 2M regulator) is never split over two rows: the next 1-module device
///    in the list is pulled forward into the gap, or the gap gets a blank plate.
///  - Every remaining position inside the board gets a blank plate.
/// </summary>
public static class SlotLayout
{
    /// <summary>Slots in the family (the largest board, 24M).</summary>
    public const int MaxSlots = 24;

    /// <summary>Default device order on the plate.</summary>
    public static readonly string[] DefaultOrder =
    {
        "Switch6", "Switch16", "Switch20", "Regulator1M", "Regulator2M", "Socket6", "Socket16", "Socket20"
    };

    /// <summary>Plate rows for a board of this height: one per 50.8 mm (2 in) above a single-row 114.3 mm plate.</summary>
    public static int RowsFor(BoardSize size)
    {
        int rows = 1 + (int)Math.Round((size.HeightMm - 114.3) / 50.8);
        rows = Math.Clamp(rows, 1, 3);
        while (rows > 1 && size.Modules % rows != 0) rows--; // e.g. a table row with an odd module count
        return rows;
    }

    public static PlateLayout Build(BoardCounts counts, BoardSize size, IReadOnlyList<string>? order = null)
    {
        int rows = RowsFor(size);
        int columns = Math.Max(1, (int)Math.Ceiling(size.Modules / (double)rows));
        int cells = Math.Min(MaxSlots, columns * rows);

        var queue = Expand(counts, order ?? DefaultOrder);
        var slots = TryPlace(queue, columns, cells);
        string? warning = null;

        if (slots == null)
        {
            // Did not fit in the requested order: put all 1-module devices first, which always packs tightly.
            var packed = queue.OrderBy(Width).ToList();
            slots = TryPlace(packed, columns, cells);
            warning = "Devices were re-ordered so that no socket is split over two rows.";
        }
        if (slots == null)
        {
            slots = Enumerable.Repeat(SlotCode.Empty, MaxSlots).ToArray();
            warning = $"The devices do not fit a {columns} x {rows} plate.";
        }

        return new PlateLayout { Columns = columns, Rows = rows, Slots = slots, Warning = warning };
    }

    // ---------------------------------------------------------------------------------------

    private static int Width(SlotCode c) =>
        c is SlotCode.Socket6 or SlotCode.Socket16 or SlotCode.Socket20 or SlotCode.Regulator2M ? 2 : 1;

    /// <summary>The device list in plate order, e.g. [Switch6, Switch6, Socket16].</summary>
    private static List<SlotCode> Expand(BoardCounts c, IReadOnlyList<string> order)
    {
        var map = new (string Key, SlotCode Code, int Count)[]
        {
            ("Switch6", SlotCode.Switch6, c.Switch6),
            ("Switch16", SlotCode.Switch16, c.Switch16),
            ("Switch20", SlotCode.Switch20, c.Switch20),
            ("Socket6", SlotCode.Socket6, c.Socket6),
            ("Socket16", SlotCode.Socket16, c.Socket16),
            ("Socket20", SlotCode.Socket20, c.Socket20),
            ("Regulator1M", SlotCode.Regulator1M, c.Regulator1M),
            ("Regulator2M", SlotCode.Regulator2M, c.Regulator2M)
        };

        // Keys named in the order come first, in that order; anything the order forgot follows.
        var keys = order.Where(k => map.Any(m => string.Equals(m.Key, k, StringComparison.OrdinalIgnoreCase)))
                        .Select(k => map.First(m => string.Equals(m.Key, k, StringComparison.OrdinalIgnoreCase)).Key)
                        .Distinct()
                        .Concat(map.Select(m => m.Key))
                        .Distinct();

        var list = new List<SlotCode>();
        foreach (var key in keys)
        {
            var m = map.First(x => x.Key == key);
            for (int i = 0; i < Math.Max(0, m.Count); i++) list.Add(m.Code);
        }
        return list;
    }

    /// <summary>Fill the grid; null if the devices do not fit.</summary>
    private static SlotCode[]? TryPlace(List<SlotCode> devices, int columns, int cells)
    {
        var slots = Enumerable.Repeat(SlotCode.Empty, MaxSlots).ToArray();
        var queue = new List<SlotCode>(devices);
        int pos = 0;

        while (queue.Count > 0)
        {
            if (pos >= cells) return null;

            var next = queue[0];
            int leftInRow = columns - pos % columns;

            if (Width(next) == 2 && leftInRow < 2)
            {
                // Would be split over two rows: pull the next 1-module device forward, else leave a blank.
                int single = queue.FindIndex(d => Width(d) == 1);
                if (single >= 0)
                {
                    slots[pos++] = queue[single];
                    queue.RemoveAt(single);
                }
                else
                {
                    slots[pos++] = SlotCode.Blank;
                }
                continue;
            }

            if (pos + Width(next) > cells) return null;
            slots[pos] = next;
            pos += Width(next);         // the covered right half stays Empty
            queue.RemoveAt(0);
        }

        for (; pos < cells; pos++) slots[pos] = SlotCode.Blank;
        return slots;
    }
}
