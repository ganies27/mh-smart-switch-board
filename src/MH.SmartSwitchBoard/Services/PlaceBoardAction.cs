using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MH.SmartSwitchBoard.Core;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Place". Two modes (settings.json "placement.liveDimensions"):
///   live  (default) - Revit's own placement tool with live distances to the walls, see LivePlacement.cs;
///   click           - click a wall -> pop-up -> board created; clicking an existing board edits it.
/// Both loop until you press Esc.
/// </summary>
internal static class PlaceBoardAction
{
    // The last height is remembered between boards (counts always start empty so nothing is copied by accident).
    internal static double? _lastHeightMm;

    // Parameter names reported as missing once already, so the same warning is not repeated for every board.
    private static readonly HashSet<string> ReportedMissing = new(StringComparer.OrdinalIgnoreCase);

    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        Ctx.RequireModelView(doc.ActiveView);

        // A project started with an older board family (no 3D plate, or an older 3D look) is upgraded
        // first, so the boards placed now get the current look (settings.json "model3D.autoUpgrade").
        Board3DUpgrade.AutoUpgrade(doc);

        // Loads the .rfa from the add-in's Families folder if the project does not have it yet.
        var symbol = BoardFamily.GetBoardSymbol(doc);

        // Default: Revit's own placement tool, which shows live distances to the nearby walls.
        // settings.json "liveDimensions": false switches back to the simple click mode below.
        if (Env.Settings.Placement.LiveDimensions)
        {
            LivePlacement.Run(uiApp, uiDoc, symbol);
            return;
        }

        PaneState.SetStatus("Place mode: click a wall (or a board to edit). Esc to finish.");

        var filter = new WallOrBoardFilter();
        int placed = 0, edited = 0;

        while (true)
        {
            Reference picked;
            try
            {
                // PointOnElement returns the clicked point as well as the element - we need the point
                // to know where along the wall, and on which side, the board goes.
                picked = uiDoc.Selection.PickObject(
                    ObjectType.PointOnElement, filter,
                    "Click a wall to place a switch board, or click a board to edit it. Esc to finish.");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                break; // Esc = done
            }

            var element = doc.GetElement(picked.ElementId);
            if (element is FamilyInstance board && BoardModel.IsBoard(board))
            {
                if (EditBoardAction.EditOne(uiApp, board)) edited++;
            }
            else if (element is Wall wall)
            {
                // Read the mouse position NOW, before the pop-up opens and the mouse moves away.
                var side = ClickSide.Resolve(uiDoc, wall, picked.GlobalPoint);
                if (PlaceOne(uiApp, uiDoc, symbol, wall, picked.GlobalPoint, side)) placed++;
            }
        }

        if (placed + edited > 0)
            Notify.Info("Switch boards",
                (placed > 0 ? $"Placed {placed} board{(placed == 1 ? "" : "s")}. " : "") +
                (edited > 0 ? $"Updated {edited}." : ""));
        else
            PaneState.SetStatus("Place mode finished.");
    }

    // --------------------------------------------------------------------------------------

    private static bool PlaceOne(UIApplication uiApp, UIDocument uiDoc, FamilySymbol symbol, Wall wall, XYZ clicked, XYZ side)
    {
        var doc = uiDoc.Document;
        var settings = Env.Settings;

        var usedIds = BoardModel.Collect(doc).Select(BoardModel.ReadId).ToList();
        string newId = BoardIds.Next(usedIds, settings.Placement.IdPrefix, settings.Placement.IdDigits);

        var model = new BoardDialogModel
        {
            Title = "New switch board",
            Subtitle = "Enter the devices and the height",
            OkText = "Place board",
            Id = newId,
            Counts = new BoardCounts(),
            HeightMm = _lastHeightMm ?? settings.Placement.DefaultHeightMm,
            HeightPresetsMm = settings.Placement.HeightPresetsMm,
            Evaluate = c => ModuleCalculator.Evaluate(c, Env.Sizes, settings.Placement.ReserveModules),
            ValidateId = id => Dialogs.ValidateId(usedIds, id)
        };

        if (!Dialogs.ShowBoardDialog(uiApp, model)) return false;

        var sizing = ModuleCalculator.Evaluate(model.Counts, Env.Sizes, settings.Placement.ReserveModules);
        if (!sizing.IsValid) return false; // the dialog already prevents this; belt and braces

        var onCentreLine = PointOnCentreLine(wall, clicked);
        var facing = side;
        var level = GetLevel(doc, uiDoc.ActiveView, wall, clicked.Z);
        double heightFt = ParamUtil.MmToFeet(model.HeightMm);

        List<string> problems;
        var sideNotes = new List<string>();
        using (var t = new Transaction(doc, "Place switch board " + model.Id))
        {
            t.Start();

            // Hosted placement: the wall, a point along it and the level fix the position.
            var location = new XYZ(onCentreLine.X, onCentreLine.Y, level.Elevation + heightFt);
            var board = doc.Create.NewFamilyInstance(location, symbol, wall, level, StructuralType.NonStructural);
            doc.Regenerate();

            // Revit always uses the exterior face; move it to the face that was clicked.
            board = WallSide.PutOnSide(doc, board, wall, facing, sideNotes);
            if (settings.Placement.FlipFacing && board.CanFlipFacing) board.flipFacing();

            problems = BoardModel.Apply(board, model.Id, model.Counts, sizing, model.HeightMm);

            t.Commit();
        }

        _lastHeightMm = model.HeightMm;
        ReportMissingOnce(problems);
        if (sideNotes.Count > 0) Notify.Warn("Place switch board", model.Id + ": " + string.Join(" ", sideNotes));
        PaneState.SetStatus($"Placed {model.Id} on the {WallSide.SideName(wall, facing)} face  ({sizing.Used} modules -> {sizing.Size!.Label} board)");
        return true;
    }

    /// <summary>The point on the wall's centre line closest to the click (sets the position along the wall).</summary>
    private static XYZ PointOnCentreLine(Wall wall, XYZ clicked)
    {
        var curve = (wall.Location as LocationCurve)?.Curve
                    ?? throw new UserMessageException("That wall has no location line, so a board cannot be placed on it.");
        var flat = new XYZ(clicked.X, clicked.Y, curve.GetEndPoint(0).Z);
        var projection = curve.Project(flat);
        return projection != null ? projection.XYZPoint : flat;
    }

    /// <summary>Level for the new board: the plan's level, else the highest level at or below the click.</summary>
    private static Level GetLevel(Document doc, View view, Wall wall, double clickedZ)
    {
        if (view is ViewPlan plan && plan.GenLevel != null) return plan.GenLevel;

        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.Elevation).ToList();
        if (levels.Count == 0) throw new UserMessageException("The project has no levels.");

        double tolerance = ParamUtil.MmToFeet(50);
        var below = levels.LastOrDefault(l => l.Elevation <= clickedZ + tolerance);
        if (below != null) return below;

        var baseId = wall.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT)?.AsElementId();
        if (baseId != null && doc.GetElement(baseId) is Level baseLevel) return baseLevel;
        return levels[0];
    }

    internal static void ReportMissingOnce(IEnumerable<string> problems)
    {
        var fresh = problems.Where(p => ReportedMissing.Add(p)).ToList();
        if (fresh.Count == 0) return;
        Notify.Warn("Switch board parameters",
            "These parameters could not be written (missing on the family, read-only, or a different data type):\n\n  " +
            string.Join("\n  ", fresh) +
            "\n\nThe board was still placed. Check the names in Data\\settings.json against the family.");
    }
}

/// <summary>Edit an existing board with the same pop-up (ribbon "Edit" button, or click a board while placing).</summary>
internal static class EditBoardAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;

        // Same as Place: bring an older board family up to the current 3D look first.
        Board3DUpgrade.AutoUpgrade(doc);

        // Boards already selected in Revit are edited directly; otherwise ask for a click.
        var boards = uiDoc.Selection.GetElementIds()
            .Select(id => doc.GetElement(id))
            .OfType<FamilyInstance>()
            .Where(BoardModel.IsBoard)
            .ToList();

        if (boards.Count == 0)
        {
            PaneState.SetStatus("Edit: click a switch board. Esc to cancel.");
            var reference = uiDoc.Selection.PickObject(ObjectType.Element, new BoardFilter(),
                "Click a switch board to edit. Esc to cancel.");
            if (doc.GetElement(reference.ElementId) is FamilyInstance picked) boards.Add(picked);
        }

        int changed = 0;
        foreach (var board in boards)
            if (EditOne(uiApp, board)) changed++;

        if (changed > 0) Notify.Info("Edit switch board", $"Updated {changed} board{(changed == 1 ? "" : "s")}.");
    }

    /// <summary>Open the pop-up pre-filled with this board's values; write back if the user confirms.</summary>
    public static bool EditOne(UIApplication uiApp, FamilyInstance board)
    {
        var doc = board.Document;
        var settings = Env.Settings;

        var others = BoardModel.Collect(doc)
            .Where(b => b.Id.Value != board.Id.Value)
            .Select(BoardModel.ReadId)
            .ToList();

        string id = BoardModel.ReadId(board);
        if (string.IsNullOrWhiteSpace(id))
            id = BoardIds.Next(others, settings.Placement.IdPrefix, settings.Placement.IdDigits);

        var model = new BoardDialogModel
        {
            Title = "Edit switch board",
            Subtitle = "Level " + BoardModel.ReadLevelName(doc, board),
            OkText = "Apply changes",
            Id = id,
            Counts = BoardModel.ReadCounts(board),
            HeightMm = BoardModel.ReadHeightMm(board),
            HeightPresetsMm = settings.Placement.HeightPresetsMm,
            Evaluate = c => ModuleCalculator.Evaluate(c, Env.Sizes, settings.Placement.ReserveModules),
            ValidateId = x => Dialogs.ValidateId(others, x)
        };

        if (!Dialogs.ShowBoardDialog(uiApp, model)) return false;

        var sizing = ModuleCalculator.Evaluate(model.Counts, Env.Sizes, settings.Placement.ReserveModules);
        if (!sizing.IsValid) return false;

        using var t = new Transaction(doc, "Edit switch board " + model.Id);
        t.Start();
        BoardModel.Apply(board, model.Id, model.Counts, sizing, model.HeightMm);
        t.Commit();

        PaneState.SetStatus($"Updated {model.Id}  ({sizing.Used} modules -> {sizing.Size!.Label} board)");
        return true;
    }
}
