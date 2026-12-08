namespace MH.SmartSwitchBoard.Core;

/// <summary>
/// A plain snapshot of one placed switch board, read from the Revit model.
/// The BOM builder and the "Boards" sheet work from these, so they never touch Revit.
/// </summary>
public sealed class BoardRecord
{
    public string Id { get; init; } = "";
    public string Level { get; init; } = "";

    /// <summary>"Elevation from Level" in millimetres.</summary>
    public double HeightMm { get; init; }

    public BoardCounts Counts { get; init; } = new();

    /// <summary>Modules actually occupied by devices (switches + 2 x sockets + regulators).</summary>
    public int UsedModules { get; init; }

    /// <summary>Standard box picked from the Excel size table; null if none fits.</summary>
    public BoardSize? Size { get; init; }
}
