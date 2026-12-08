using Autodesk.Revit.DB;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Puts a newly placed wall-hosted board on the wall face that was clicked.
///
/// The problem: Revit's NewFamilyInstance(point, type, wall, level, ...) always hosts a wall-based family
/// on the wall's EXTERIOR face, whatever point you pass. flipFacing() only helps when the family has a
/// facing flip control, which yours does not. The reliable way (Autodesk forum, FAIR59) is to mirror the
/// board twice:
///   1. across the wall's centre plane       -> it moves to the other face (but is mirrored),
///   2. across a plane square to the wall    -> un-mirrors it, at the same spot along the wall.
/// Each step checks where the board actually ended up, by measuring its geometry, so nothing relies on
/// how the family was modelled.
/// </summary>
internal static class WallSide
{
    /// <summary>
    /// Returns the board that ends up on <paramref name="wantedSide"/> (it may be a new element after
    /// mirroring, so always continue with the returned instance). Call inside a transaction.
    /// </summary>
    public static FamilyInstance PutOnSide(Document doc, FamilyInstance board, Wall wall, XYZ wantedSide, List<string> notes)
    {
        if (IsOnSide(board, wall, wantedSide) != false) return board;

        // 1) Families with a flip control: the cheap way.
        if (board.CanFlipFacing)
        {
            try
            {
                board.flipFacing();
                doc.Regenerate();
                if (IsOnSide(board, wall, wantedSide) == true) return board;
                board.flipFacing(); // did not move it to the other face - undo
                doc.Regenerate();
            }
            catch (Exception ex) { Log.Write(ex); }
        }

        // 2) Mirror twice.
        var curve = (wall.Location as LocationCurve)?.Curve;
        var point = (board.Location as LocationPoint)?.Point;
        if (curve == null || point == null) { notes.Add("could not move the board to the clicked face (no wall line)."); return board; }

        var onLine = curve.Project(new XYZ(point.X, point.Y, curve.GetEndPoint(0).Z))?.XYZPoint
                     ?? new XYZ(point.X, point.Y, curve.GetEndPoint(0).Z);
        var normal = Flat(wall.Orientation);
        var along = new XYZ(-normal.Y, normal.X, 0);

        try
        {
            var step1 = MirrorAndDeleteOriginal(doc, board, Plane.CreateByNormalAndOrigin(normal, onLine));
            if (step1 == null) { notes.Add("mirroring the board to the clicked face failed."); return board; }

            var p1 = (step1.Location as LocationPoint)?.Point ?? point;
            var step2 = MirrorAndDeleteOriginal(doc, step1, Plane.CreateByNormalAndOrigin(along, p1));
            var result = step2 ?? step1;

            if (IsOnSide(result, wall, wantedSide) == false)
                notes.Add("the board could not be moved to the clicked face - it stays on the exterior face.");
            return result;
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            notes.Add("moving the board to the clicked face failed: " + ex.Message);
            return board;
        }
    }

    /// <summary>
    /// true / false = the board's geometry is on / not on the wanted side of the wall's centre line;
    /// null = cannot tell (no geometry yet).
    /// </summary>
    public static bool? IsOnSide(FamilyInstance board, Wall wall, XYZ wantedSide)
    {
        var box = board.get_BoundingBox(null);
        var curve = (wall.Location as LocationCurve)?.Curve;
        if (box == null || curve == null) return null;

        var centre = (box.Min + box.Max) * 0.5;
        var flat = new XYZ(centre.X, centre.Y, curve.GetEndPoint(0).Z);
        var onLine = curve.Project(flat)?.XYZPoint;
        if (onLine == null) return null;

        double offset = (flat - onLine).DotProduct(Flat(wantedSide));
        if (Math.Abs(offset) < 1e-4) return null;
        return offset > 0;
    }

    /// <summary>"exterior" / "interior" in Revit's sense of the wall (its Orientation vector points to exterior).</summary>
    public static string SideName(Wall wall, XYZ side) => Flat(wall.Orientation).DotProduct(side) >= 0 ? "exterior" : "interior";

    private static FamilyInstance? MirrorAndDeleteOriginal(Document doc, FamilyInstance board, Plane plane)
    {
        var newIds = ElementTransformUtils.MirrorElements(doc, new List<ElementId> { board.Id }, plane, true);
        doc.Regenerate();

        var copy = newIds?
            .Select(id => doc.GetElement(id))
            .OfType<FamilyInstance>()
            .FirstOrDefault(BoardModel.IsBoard);
        if (copy == null) return null;

        doc.Delete(board.Id);
        doc.Regenerate();
        return copy;
    }

    private static XYZ Flat(XYZ v)
    {
        var f = new XYZ(v.X, v.Y, 0);
        return f.GetLength() > 1e-9 ? f.Normalize() : f;
    }
}
