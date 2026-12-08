using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Assign dimensions" (its own button, as requested):
///   plan view            -> a chain along each wall: wall end, board, board ..., wall end
///   section / elevation  -> the height of each board above its level
/// Dimensions created here are marked in their Comments field, so running the command again
/// replaces them instead of piling up duplicates. Your own dimensions are never touched.
/// </summary>
internal static class DimensionAction
{
    private const string AutoMark = "MH_SB_AUTO_DIM";

    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var view = doc.ActiveView;

        var report = new List<string>();
        int created = 0, removed = 0;

        using (var t = new Transaction(doc, "Assign switch board dimensions"))
        {
            t.Start();

            if (view is ViewPlan plan)
            {
                removed = DeleteOldDimensions(doc, view);
                created = DimensionPlan(doc, plan, report);
            }
            else if (view is ViewSection section)
            {
                removed = DeleteOldDimensions(doc, view);
                created = DimensionElevation(doc, section, report);
            }
            else
            {
                t.RollBack();
                throw new UserMessageException(
                    "Dimensions can be created in plan views (distances to walls) and in section / elevation views (heights). " +
                    "Open one of those and try again.");
            }

            t.Commit();
        }

        string msg = $"Created {created} dimension{(created == 1 ? "" : "s")}";
        if (removed > 0) msg += $" (replaced {removed} earlier)";
        msg += ".";
        if (report.Count > 0)
            Notify.Warn("Assign dimensions", msg + "\n\nNotes:\n  " + string.Join("\n  ", report));
        else
            Notify.Info("Assign dimensions", msg);
    }

    // ----------------------------------------------------------------------------- plan

    private static int DimensionPlan(Document doc, ViewPlan view, List<string> report)
    {
        var boards = BoardModel.Collect(doc, view).Where(b => b.Host is Wall).ToList();
        if (boards.Count == 0)
            throw new UserMessageException("No wall-hosted switch boards are visible in this view.");

        double gapFt = Ctx.PaperMmToFeet(Env.Settings.Dimensions.OffsetPaperMm, view);
        double sideSign = Env.Settings.Dimensions.PlanSideIsBehind ? -1.0 : 1.0;
        int created = 0;

        // One chain per (wall, side of the wall).
        var groups = boards.GroupBy(b =>
        {
            var f = b.FacingOrientation;
            return (WallId: b.Host.Id.Value, Fx: (int)Math.Round(f.X * 100), Fy: (int)Math.Round(f.Y * 100));
        });

        foreach (var group in groups)
        {
            var first = group.First();
            var wall = (Wall)first.Host;
            string ids = string.Join(", ", group.Select(BoardModel.ReadId));

            try
            {
                if ((wall.Location as LocationCurve)?.Curve is not Line)
                {
                    report.Add($"{ids}: curved walls are not supported yet - dimension these by hand.");
                    continue;
                }

                // "facing" points out of the wall toward the room; "along" runs parallel to the wall.
                var f = first.FacingOrientation;
                var facing = new XYZ(f.X, f.Y, 0).Normalize();
                var along = new XYZ(-facing.Y, facing.X, 0);

                // 1) board references, ordered along the wall
                var items = new List<(double T, Reference Ref)>();
                foreach (var board in group)
                {
                    var point = (board.Location as LocationPoint)?.Point;
                    var reference = point == null ? null : BoardReference(board, view, along,
                        FamilyInstanceReferenceType.CenterLeftRight, FamilyInstanceReferenceType.Left, FamilyInstanceReferenceType.Right);
                    if (reference == null || point == null)
                    {
                        report.Add($"{BoardModel.ReadId(board)}: no reference plane or face found on the board to dimension to.");
                        continue;
                    }
                    items.Add((point.DotProduct(along), reference));
                }
                if (items.Count == 0) continue;
                items.Sort((a, b) => a.T.CompareTo(b.T));

                // 2) the two ends of the wall face the boards sit on
                var ends = FindWallEnds(wall, view, facing, along);

                var refArray = new ReferenceArray();
                double tMin = items[0].T, tMax = items[^1].T;

                if (ends.MinRef != null && ends.MinT < items[0].T - 1e-6) { refArray.Append(ends.MinRef); tMin = ends.MinT; }
                foreach (var item in items) refArray.Append(item.Ref);
                if (ends.MaxRef != null && ends.MaxT > items[^1].T + 1e-6) { refArray.Append(ends.MaxRef); tMax = ends.MaxT; }

                if (refArray.Size < 2)
                {
                    report.Add($"{ids}: could not find a wall end to measure from.");
                    continue;
                }
                if (tMax - tMin < 0.01) continue; // nothing to measure

                // 3) the dimension line: parallel to the wall, offset from the wall face
                var curve = (Line)((LocationCurve)wall.Location).Curve;
                var anyBoardPoint = ((LocationPoint)first.Location).Point;
                var centre = curve.Project(new XYZ(anyBoardPoint.X, anyBoardPoint.Y, curve.GetEndPoint(0).Z)).XYZPoint;
                var anchor = centre + facing.Multiply(sideSign * (wall.Width / 2.0 + gapFt));

                double z = view.GenLevel != null ? view.GenLevel.Elevation : anyBoardPoint.Z;
                double anchorT = anchor.DotProduct(along);
                var p0 = anchor + along.Multiply(tMin - anchorT);
                var p1 = anchor + along.Multiply(tMax - anchorT);
                var line = Line.CreateBound(new XYZ(p0.X, p0.Y, z), new XYZ(p1.X, p1.Y, z));

                var dim = doc.Create.NewDimension(view, line, refArray);
                Mark(dim);
                created++;
            }
            catch (Exception ex)
            {
                report.Add($"{ids}: {ex.Message}");
            }
        }
        return created;
    }

    private sealed class WallEnds
    {
        public Reference? MinRef, MaxRef;
        public double MinT, MaxT;
    }

    /// <summary>
    /// Find the vertical edges at both ends of the wall face that carries the boards
    /// (the face whose normal is <paramref name="facing"/>). Their references are what a dimension
    /// to the "wall end / corner" measures from.
    /// </summary>
    private static WallEnds FindWallEnds(Wall wall, View view, XYZ facing, XYZ along)
    {
        var ends = new WallEnds();

        // ComputeReferences = true is what makes Face/Edge objects usable as dimension references.
        var options = new Options { ComputeReferences = true, View = view, IncludeNonVisibleObjects = false };
        var geometry = wall.get_Geometry(options);
        if (geometry == null) return ends;

        // The outermost planar face looking the same way as the board.
        PlanarFace? face = null;
        double bestOffset = double.MinValue;
        foreach (var candidate in EnumerateFaces(geometry))
        {
            if (candidate is not PlanarFace planar) continue;
            if (planar.FaceNormal.DotProduct(facing) < 0.99) continue;
            double offset = planar.Origin.DotProduct(facing);
            if (offset > bestOffset) { bestOffset = offset; face = planar; }
        }
        if (face == null) return ends;

        // Of all vertical edges of that face, the extreme ones along the wall are its ends.
        foreach (EdgeArray loop in face.EdgeLoops)
        {
            foreach (Edge edge in loop)
            {
                if (edge.AsCurve() is not Line line) continue;
                if (Math.Abs(line.Direction.Z) < 0.99) continue; // not vertical
                var reference = edge.Reference;
                if (reference == null) continue;

                double t = line.GetEndPoint(0).DotProduct(along);
                if (ends.MinRef == null || t < ends.MinT) { ends.MinRef = reference; ends.MinT = t; }
                if (ends.MaxRef == null || t > ends.MaxT) { ends.MaxRef = reference; ends.MaxT = t; }
            }
        }
        return ends;
    }

    private static IEnumerable<Face> EnumerateFaces(GeometryElement geometry)
    {
        foreach (GeometryObject obj in geometry)
        {
            if (obj is Solid solid && solid.Faces.Size > 0)
            {
                foreach (Face f in solid.Faces) yield return f;
            }
            else if (obj is GeometryInstance instance)
            {
                foreach (var f in EnumerateFaces(instance.GetInstanceGeometry())) yield return f;
            }
        }
    }

    // ---------------------------------------------------------------------- elevation

    private static int DimensionElevation(Document doc, ViewSection view, List<string> report)
    {
        // Only boards you can see: not on the back face of a wall, not edge-on, not behind another wall.
        var boards = BoardModel.CollectVisible(doc, view);
        if (boards.Count == 0)
            throw new UserMessageException("No switch boards are visible in this view.");

        double offsetFt = Ctx.PaperMmToFeet(Env.Settings.Dimensions.ElevationOffsetPaperMm, view);
        int created = 0;

        foreach (var board in boards)
        {
            string id = BoardModel.ReadId(board);
            try
            {
                var level = doc.GetElement(board.LevelId) as Level;
                if (level == null) { report.Add($"{id}: the board has no level."); continue; }

                var point = (board.Location as LocationPoint)?.Point;
                // Measure to the plane of the board's insertion point - the same height "Elevation from Level" holds.
                var reference = point == null ? null : BoardReference(board, view, XYZ.BasisZ,
                    FamilyInstanceReferenceType.CenterElevation, FamilyInstanceReferenceType.Bottom, FamilyInstanceReferenceType.Top);
                if (reference == null || point == null)
                {
                    report.Add($"{id}: no horizontal reference plane or face found on the board to dimension to.");
                    continue;
                }
                if (point.Z - level.Elevation < 0.01) continue; // sits on the level: nothing to measure

                var refArray = new ReferenceArray();
                refArray.Append(level.GetPlaneReference());
                refArray.Append(reference);

                // Vertical dimension line, to the left of the board (left = against the view's right direction).
                var anchor = point - view.RightDirection.Multiply(offsetFt);
                var line = Line.CreateBound(
                    new XYZ(anchor.X, anchor.Y, level.Elevation),
                    new XYZ(anchor.X, anchor.Y, point.Z));

                var dim = doc.Create.NewDimension(view, line, refArray);
                Mark(dim);
                created++;
            }
            catch (Exception ex)
            {
                report.Add($"{id}: {ex.Message}");
            }
        }
        return created;
    }

    // ----------------------------------------------------------------------- helpers

    /// <summary>
    /// A reference on the board that a dimension can attach to, measured along <paramref name="axis"/>.
    /// 1) the family's named reference planes, in the order given (e.g. "Center (Elevation)");
    /// 2) otherwise a flat face of the board's geometry at right angles to the axis - the one closest to
    ///    the insertion point, so the dimension measures what "Elevation from Level" / the position holds.
    /// Your family has no "Center (Elevation)" plane, which is why step 2 exists.
    /// </summary>
    private static Reference? BoardReference(FamilyInstance board, View view, XYZ axis, params FamilyInstanceReferenceType[] types)
    {
        foreach (var type in types)
        {
            var refs = board.GetReferences(type);
            if (refs != null && refs.Count > 0) return refs[0];
        }

        var point = (board.Location as LocationPoint)?.Point;
        if (point == null) return null;
        double target = point.DotProduct(axis);

        var geometry = board.get_Geometry(new Options { ComputeReferences = true, View = view });
        if (geometry == null) return null;

        Reference? best = null;
        double bestDistance = double.MaxValue;

        void Consider(Solid solid, Transform transform)
        {
            foreach (Face face in solid.Faces)
            {
                if (face is not PlanarFace planar || planar.Reference == null) continue;
                var normal = transform.OfVector(planar.FaceNormal);
                if (Math.Abs(normal.DotProduct(axis)) < 0.99) continue;
                double distance = Math.Abs(transform.OfPoint(planar.Origin).DotProduct(axis) - target);
                if (distance < bestDistance) { bestDistance = distance; best = planar.Reference; }
            }
        }

        foreach (GeometryObject obj in geometry)
        {
            if (obj is GeometryInstance instance)
            {
                // Symbol geometry gives references Revit accepts for dimensions on family instances;
                // its coordinates are in the family's space, hence the transform.
                foreach (GeometryObject inner in instance.GetSymbolGeometry())
                    if (inner is Solid s && s.Faces.Size > 0) Consider(s, instance.Transform);
            }
            else if (obj is Solid solid && solid.Faces.Size > 0)
            {
                Consider(solid, Transform.Identity);
            }
        }
        return best;
    }


    private static void Mark(Dimension dim)
    {
        var comments = dim.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        if (comments != null && !comments.IsReadOnly) comments.Set(AutoMark);
    }

    /// <summary>Delete the dimensions this command made earlier in this view.</summary>
    private static int DeleteOldDimensions(Document doc, View view)
    {
        var ids = new FilteredElementCollector(doc, view.Id)
            .OfClass(typeof(Dimension))
            .Cast<Dimension>()
            .Where(d => d.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() == AutoMark)
            .Select(d => d.Id)
            .ToList();
        if (ids.Count > 0) doc.Delete(ids);
        return ids.Count;
    }
}
