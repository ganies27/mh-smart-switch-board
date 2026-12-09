using System.Text.Json;

namespace MH.SmartSwitchBoard.Core;

/// <summary>A family + type the add-in works with, plus its .rfa file in the add-in's Families folder.</summary>
public sealed class FamilyRef
{
    public string FamilyName { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string File { get; set; } = "";
}

public sealed class FamilySettings
{
    public FamilyRef Board { get; set; } = new()
    { FamilyName = "MH_Smart_Switch_Board", TypeName = "Type 1", File = "MH_Smart_Switch_Board.rfa" };

    public FamilyRef Tag { get; set; } = new()
    { FamilyName = "MH_ID_SB", TypeName = "2 mm", File = "MH_ID_SB.rfa" };
}

/// <summary>Shared-parameter names exactly as they appear in the family's Properties palette.</summary>
public sealed class ParameterNames
{
    public string Id { get; set; } = "ID";
    public string Module { get; set; } = "Module";
    public string Height { get; set; } = "height";
    public string Width { get; set; } = "width";
    public string Switch6 { get; set; } = "6A Switches";
    public string Switch16 { get; set; } = "16A Switches";
    public string Switch20 { get; set; } = "20A Switches";
    public string Socket6 { get; set; } = "6A Sockets";
    public string Socket16 { get; set; } = "16A Sockets";
    public string Socket20 { get; set; } = "20A Sockets";
    public string Regulator1M { get; set; } = "1M Regulator";
    public string Regulator2M { get; set; } = "2M Regulator";

    /// <summary>3D plate: one integer per module position, e.g. "SB Slot 01" ... "SB Slot 24".</summary>
    public string SlotFormat { get; set; } = "SB Slot {0:00}";
    public string Columns { get; set; } = "SB Columns";
    public string Rows { get; set; } = "SB Rows";
    /// <summary>Type parameter: which version of the 3D plate the family in the project has.</summary>
    public string Version3D { get; set; } = "SB 3D Version";

    public string SlotName(int number) => string.Format(System.Globalization.CultureInfo.InvariantCulture, SlotFormat, number);

    public string SwitchName(int rating) => rating switch { 6 => Switch6, 16 => Switch16, 20 => Switch20, _ => "" };
    public string SocketName(int rating) => rating switch { 6 => Socket6, 16 => Socket16, 20 => Socket20, _ => "" };
}

public sealed class PlacementSettings
{
    public double DefaultHeightMm { get; set; } = 1200;
    public List<double> HeightPresetsMm { get; set; } = new() { 300, 450, 900, 1200, 1400 };
    public string IdPrefix { get; set; } = "SB-";
    public int IdDigits { get; set; } = 2;
    public int ReserveModules { get; set; } = 0;
    /// <summary>"BoardSize" (box picked from the Excel table) or "UsedModules".</summary>
    public string ModuleParameterShows { get; set; } = "BoardSize";
    public bool FlipFacing { get; set; }
    /// <summary>true = Revit's own placement tool with live distances to the walls; false = simple click mode.</summary>
    public bool LiveDimensions { get; set; } = true;

    public bool ModuleIsBoardSize =>
        !string.Equals(ModuleParameterShows, "UsedModules", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The realistic 3D plate (switches, sockets and blank plates shown in 3D views).</summary>
public sealed class Model3DSettings
{
    /// <summary>false = the add-in leaves the slot parameters alone.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// true = Place / Edit quietly reload the board family when the project's copy is older than the
    /// add-in's (no 3D plate, or an older 3D look), so new boards always get the current look.
    /// </summary>
    public bool AutoUpgrade { get; set; } = true;

    /// <summary>Device order on the plate, left to right, top row first.</summary>
    public List<string> Order { get; set; } = new(SlotLayout.DefaultOrder);
}

public sealed class TagSettings
{
    public bool KeepLeaderDefault { get; set; }
    public double OffsetPaperMm { get; set; } = 7;
}

public sealed class DimensionSettings
{
    public double OffsetPaperMm { get; set; } = 9;
    /// <summary>"Behind" = far side of the wall (as in the sample image); "Front" = room side.</summary>
    public string PlanSide { get; set; } = "Behind";
    public double ElevationOffsetPaperMm { get; set; } = 10;

    public bool PlanSideIsBehind =>
        !string.Equals(PlanSide, "Front", StringComparison.OrdinalIgnoreCase);
}

public sealed class ScheduleSettings
{
    public string Name { get; set; } = "Switch Board Schedule";
    public bool ShowHeight { get; set; } = true;
    public bool IncludeRegulators { get; set; }
}

public sealed class BomSettings
{
    public bool HideZeroRows { get; set; } = true;
    public bool OfferToOpen { get; set; } = true;
}

/// <summary>
/// Everything configurable lives in Data\settings.json next to the add-in.
/// Missing keys keep the defaults above, so a partial file is fine.
/// </summary>
public sealed class AppSettings
{
    public FamilySettings Families { get; set; } = new();
    public ParameterNames Parameters { get; set; } = new();
    public PlacementSettings Placement { get; set; } = new();
    public Model3DSettings Model3D { get; set; } = new();
    public TagSettings Tags { get; set; } = new();
    public DimensionSettings Dimensions { get; set; } = new();
    public ScheduleSettings Schedule { get; set; } = new();
    public BomSettings Bom { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,   // allow // comments in the file
        AllowTrailingCommas = true
    };

    /// <summary>Parse JSON text. Throws JsonException with a line number if the file is malformed.</summary>
    public static AppSettings FromJson(string json) =>
        JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

    /// <summary>The factory defaults compiled into the assembly.</summary>
    public static AppSettings Embedded() => FromJson(EmbeddedResources.ReadText("Defaults.settings.json"));

    /// <summary>
    /// Load the user's file; if it is missing or broken, fall back to the factory defaults
    /// and report why through <paramref name="warning"/>.
    /// </summary>
    public static AppSettings Load(string? path, out string? warning)
    {
        warning = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Embedded();
        try
        {
            return FromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            warning = $"settings.json could not be read ({ex.Message}). Built-in defaults are used instead.";
            return Embedded();
        }
    }
}
