using Autodesk.Revit.DB;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Everything that reads a placed switch board out of Revit, or writes values back into it.
/// The rest of the add-in talks to boards only through this class.
/// </summary>
internal static class BoardModel
{
    // ----------------------------------------------------------------- finding

    public static bool IsBoard(Element? e)
    {
        if (e is not FamilyInstance fi) return false;
        var name = fi.Symbol?.FamilyName;
        return name != null &&
               string.Equals(name, Env.Settings.Families.Board.FamilyName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>All boards in the project, or only those visible in <paramref name="view"/> when given.</summary>
    public static List<FamilyInstance> Collect(Document doc, View? view = null)
    {
        var collector = view == null
            ? new FilteredElementCollector(doc)
            : new FilteredElementCollector(doc, view.Id);

        return collector
            .OfCategory(BuiltInCategory.OST_ElectricalFixtures)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .Where(IsBoard)
            .ToList();
    }

    /// <summary>
    /// Boards you can actually SEE in the view. A view's element list also contains boards that are
    /// hidden: on the back face of a wall, edge-on on side walls, or behind a nearer wall. In sections and
    /// elevations those are removed here; in plans every board is visible.
    /// </summary>
    public static List<FamilyInstance> CollectVisible(Document doc, View view)
    {
        var boards = Collect(doc, view);
        if (view is not ViewSection) return boards;

        var toViewer = view.ViewDirection;           // points out of the screen, towards you
        var walls = new FilteredElementCollector(doc, view.Id)
            .OfClass(typeof(Wall)).Cast<Wall>()
            .Where(w => w.Location is LocationCurve { Curve: Line })
            .ToList();

        return boards.Where(b =>
        {
            // 1) must face you (rules out back faces and side walls seen edge-on)
            if (b.FacingOrientation.DotProduct(toViewer) < 0.5) return false;
            // 2) no other wall between the board and you
            return !HiddenBehindWall(b, walls, view);
        }).ToList();
    }

    private static bool HiddenBehindWall(FamilyInstance board, List<Wall> walls, View view)
    {
        var box = board.get_BoundingBox(null);
        var p = box != null ? (box.Min + box.Max) * 0.5 : (board.Location as LocationPoint)?.Point;
        if (p == null) return false;

        var dir = new XYZ(view.ViewDirection.X, view.ViewDirection.Y, 0);
        if (dir.GetLength() < 1e-6) return false;
        dir = dir.Normalize();

        // How far the board is from the view plane (anything beyond that is behind you, not in front).
        double toPlane = (view.Origin - p).DotProduct(view.ViewDirection);
        if (toPlane <= 0) toPlane = double.MaxValue;

        foreach (var wall in walls)
        {
            if (board.Host != null && wall.Id.Value == board.Host.Id.Value) continue;

            var line = (Line)((LocationCurve)wall.Location).Curve;
            var a = line.GetEndPoint(0);
            var b = line.GetEndPoint(1);
            var seg = new XYZ(b.X - a.X, b.Y - a.Y, 0);

            // Solve p + t*dir = a + s*seg in plan (2D).
            double denom = dir.X * seg.Y - dir.Y * seg.X;
            if (Math.Abs(denom) < 1e-9) continue; // parallel to the line of sight
            double ax = a.X - p.X, ay = a.Y - p.Y;
            double t = (ax * seg.Y - ay * seg.X) / denom;
            double s = (ax * dir.Y - ay * dir.X) / denom;
            if (s < 0 || s > 1) continue;                      // misses the wall's length
            if (t <= wall.Width / 2 + 0.05 || t >= toPlane) continue; // touching / behind the view

            var wb = wall.get_BoundingBox(null);
            if (wb != null && (p.Z < wb.Min.Z || p.Z > wb.Max.Z)) continue; // below / above the wall

            return true;
        }
        return false;
    }

    // ----------------------------------------------------------------- reading

    public static string ReadId(FamilyInstance fi) => ParamUtil.GetString(fi, Env.Settings.Parameters.Id).Trim();

    public static BoardCounts ReadCounts(FamilyInstance fi)
    {
        var p = Env.Settings.Parameters;
        return new BoardCounts
        {
            Switch6 = ParamUtil.GetInt(fi, p.Switch6),
            Switch16 = ParamUtil.GetInt(fi, p.Switch16),
            Switch20 = ParamUtil.GetInt(fi, p.Switch20),
            Socket6 = ParamUtil.GetInt(fi, p.Socket6),
            Socket16 = ParamUtil.GetInt(fi, p.Socket16),
            Socket20 = ParamUtil.GetInt(fi, p.Socket20),
            Regulator1M = ParamUtil.GetInt(fi, p.Regulator1M),
            Regulator2M = ParamUtil.GetInt(fi, p.Regulator2M)
        };
    }

    /// <summary>"Elevation from Level" in millimetres (the built-in instance elevation parameter).</summary>
    public static double ReadHeightMm(FamilyInstance fi)
    {
        var p = fi.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM);
        return p != null && p.StorageType == StorageType.Double ? ParamUtil.FeetToMm(p.AsDouble()) : 0;
    }

    public static string ReadLevelName(Document doc, FamilyInstance fi)
    {
        var level = doc.GetElement(fi.LevelId) as Level;
        return level?.Name ?? "";
    }

    /// <summary>Snapshot used by the BOM and the panel list. Re-derives size and modules from the counts.</summary>
    public static BoardRecord ToRecord(Document doc, FamilyInstance fi)
    {
        var counts = ReadCounts(fi);
        var sizing = ModuleCalculator.Evaluate(counts, Env.Sizes, Env.Settings.Placement.ReserveModules);
        return new BoardRecord
        {
            Id = ReadId(fi),
            Level = ReadLevelName(doc, fi),
            HeightMm = ReadHeightMm(fi),
            Counts = counts,
            UsedModules = sizing.Used,
            Size = sizing.Size
        };
    }

    // ----------------------------------------------------------------- writing

    /// <summary>
    /// Write ID, device counts, Module, width/height and elevation into a board.
    /// Must be called inside an open transaction. Returns the names of parameters that
    /// were missing or read-only, so the caller can tell the user instead of failing silently.
    /// </summary>
    /// <summary>True when the board's family has the 3D plate slots (the 3D family version).</summary>
    public static bool Has3DSlots(FamilyInstance fi) =>
        ParamUtil.Find(fi, Env.Settings.Parameters.SlotName(1)) != null;

    /// <summary>
    /// Version of the 3D plate in the family shipped with this add-in ("SB 3D Version").
    /// 1 = first 3D plate (no version parameter), 2 = realistic devices, rounded plate edge, render materials.
    /// </summary>
    public const int Current3DVersion = 2;

    /// <summary>3D plate version of the board's family in the project: 0 = no 3D plate at all.</summary>
    public static int Family3DVersion(FamilyInstance fi)
    {
        if (!Has3DSlots(fi)) return 0;
        return Math.Max(1, Symbol3DVersion(fi.Symbol));
    }

    /// <summary>"SB 3D Version" of a board type; 0 when the type has no such parameter (older family).</summary>
    public static int Symbol3DVersion(FamilySymbol symbol)
    {
        var p = symbol.LookupParameter(Env.Settings.Parameters.Version3D);
        return p == null || p.StorageType != StorageType.Integer ? 0 : p.AsInteger();
    }

    /// <summary>
    /// Write the 3D plate layout: grid size plus one device code per module position.
    /// Returns false if the family has no slots (older family) or 3D is switched off in settings.
    /// </summary>
    public static bool Apply3D(FamilyInstance fi, BoardCounts counts, BoardSize size)
    {
        var settings = Env.Settings;
        if (!settings.Model3D.Enabled || !Has3DSlots(fi)) return false;

        var p = settings.Parameters;
        var layout = SlotLayout.Build(counts, size, settings.Model3D.Order);
        if (layout.Warning != null) Log.Note($"3D layout for {ReadId(fi)}: {layout.Warning}");

        // Grid first: the family positions the slots from these two numbers.
        ParamUtil.SetInt(fi, p.Columns, layout.Columns);
        ParamUtil.SetInt(fi, p.Rows, layout.Rows);
        for (int i = 0; i < layout.Slots.Count; i++)
            ParamUtil.SetInt(fi, p.SlotName(i + 1), (int)layout.Slots[i]);
        return true;
    }

    public static List<string> Apply(FamilyInstance fi, string id, BoardCounts counts, BoardSizing sizing, double heightMm)
    {
        var p = Env.Settings.Parameters;
        var problems = new List<string>();

        void Req(bool ok, string paramName) { if (!ok) problems.Add(paramName); }

        Req(ParamUtil.SetString(fi, p.Id, id), p.Id);

        Req(ParamUtil.SetInt(fi, p.Switch6, counts.Switch6), p.Switch6);
        Req(ParamUtil.SetInt(fi, p.Switch16, counts.Switch16), p.Switch16);
        Req(ParamUtil.SetInt(fi, p.Switch20, counts.Switch20), p.Switch20);
        Req(ParamUtil.SetInt(fi, p.Socket6, counts.Socket6), p.Socket6);
        Req(ParamUtil.SetInt(fi, p.Socket16, counts.Socket16), p.Socket16);
        Req(ParamUtil.SetInt(fi, p.Socket20, counts.Socket20), p.Socket20);
        Req(ParamUtil.SetInt(fi, p.Regulator1M, counts.Regulator1M), p.Regulator1M);
        Req(ParamUtil.SetInt(fi, p.Regulator2M, counts.Regulator2M), p.Regulator2M);

        // "Module" = box size from the Excel table (or modules used, per settings).
        int module = Env.Settings.Placement.ModuleIsBoardSize && sizing.Size != null
            ? sizing.Size.Modules
            : sizing.Used;
        Req(ParamUtil.SetInt(fi, p.Module, module), p.Module);

        if (sizing.Size != null)
        {
            Req(ParamUtil.SetLengthMm(fi, p.Width, sizing.Size.WidthMm), p.Width);
            Req(ParamUtil.SetLengthMm(fi, p.Height, sizing.Size.HeightMm), p.Height);
        }

        // 3D plate: which device sits in which module position (families without slots are skipped).
        if (sizing.Size != null) Apply3D(fi, counts, sizing.Size);

        // "Elevation from Level" = height from the floor finish.
        var elev = fi.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM);
        if (elev != null && !elev.IsReadOnly)
            elev.Set(ParamUtil.MmToFeet(heightMm));
        else
            problems.Add("Elevation from Level");

        return problems;
    }
}
