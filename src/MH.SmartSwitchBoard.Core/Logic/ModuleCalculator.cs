namespace MH.SmartSwitchBoard.Core;

/// <summary>Result of sizing one board: what the pop-up shows in real time.</summary>
public sealed class BoardSizing
{
    /// <summary>Modules occupied by devices.</summary>
    public int Used { get; init; }

    /// <summary>Modules reserved on top of that (settings: placement.reserveModules).</summary>
    public int Reserve { get; init; }

    /// <summary>Used + Reserve: what the box must hold.</summary>
    public int Required => Used + Reserve;

    /// <summary>Standard box from the Excel table, or null if nothing fits / nothing entered.</summary>
    public BoardSize? Size { get; init; }

    /// <summary>Empty module slots left in the chosen box; these get blank plates in the BOM.</summary>
    public int Blank => Size == null ? 0 : Size.Modules - Used;

    /// <summary>Human-readable reason the board cannot be created (null = OK).</summary>
    public string? Error { get; init; }

    public bool IsValid => Error == null && Size != null;
}

public static class ModuleCalculator
{
    /// <summary>
    /// 1 switch = 1 module, 1 socket = 2 modules, regulators = 1 or 2 modules (as named).
    /// </summary>
    public static int UsedModules(BoardCounts c) =>
        c.TotalSwitches * BoardCounts.ModulesPerSwitch
        + c.TotalSockets * BoardCounts.ModulesPerSocket
        + c.Regulator1M * 1
        + c.Regulator2M * 2;

    /// <summary>Count modules, then look the box up in the Excel table.</summary>
    public static BoardSizing Evaluate(BoardCounts counts, SizeTable table, int reserveModules = 0)
    {
        int used = UsedModules(counts);
        int reserve = Math.Max(0, reserveModules);

        if (used == 0)
        {
            return new BoardSizing
            {
                Used = 0,
                Reserve = reserve,
                Error = "Enter at least one switch, socket or regulator."
            };
        }

        var size = table.Pick(used + reserve);
        if (size == null)
        {
            return new BoardSizing
            {
                Used = used,
                Reserve = reserve,
                Error = $"{used + reserve} modules is more than the largest board ({table.MaxModules}M). Reduce the counts."
            };
        }

        return new BoardSizing { Used = used, Reserve = reserve, Size = size };
    }
}
