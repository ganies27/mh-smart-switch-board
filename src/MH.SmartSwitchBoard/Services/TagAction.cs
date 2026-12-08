using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Assign tags": puts the electrical-fixture tag (ID + Module) next to every switch board that is
/// visible in the active view and does not have one yet. Plan: tag on the room side of the board.
/// Section / elevation: tag just below the board (as in the sample images).
/// </summary>
internal static class TagAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var view = doc.ActiveView;

        if (view is not (ViewPlan or ViewSection))
            throw new UserMessageException("Tags can be placed in plan, section and elevation views. Open one of those and try again.");

        var tagSymbol = BoardFamily.GetTagSymbol(doc, PaneState.TagTypeName);
        var boards = BoardModel.CollectVisible(doc, view);
        var visibleIds = new HashSet<long>(boards.Select(b => b.Id.Value));

        // Boards that already carry a tag from our tag family in this view are left alone,
        // so pressing the button twice never doubles up.
        // Tags of ours on boards that are NOT visible here (back face, behind a wall) are removed.
        string tagFamilyName = Env.Settings.Families.Tag.FamilyName;
        var alreadyTagged = new HashSet<long>();
        var staleTags = new List<ElementId>();
        foreach (var existing in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
        {
            var type = doc.GetElement(existing.GetTypeId()) as FamilySymbol;
            if (type == null || !string.Equals(type.FamilyName, tagFamilyName, StringComparison.OrdinalIgnoreCase)) continue;
            var tagged = existing.GetTaggedLocalElementIds().Select(id => id.Value).ToList();
            if (tagged.Count > 0 && tagged.All(id => !visibleIds.Contains(id))) { staleTags.Add(existing.Id); continue; }
            foreach (var id in tagged) alreadyTagged.Add(id);
        }

        if (boards.Count == 0 && staleTags.Count == 0)
            throw new UserMessageException("No switch boards are visible in this view.");

        bool leader = PaneState.KeepLeader;
        double offsetFt = Ctx.PaperMmToFeet(Env.Settings.Tags.OffsetPaperMm, view);

        int created = 0, skipped = 0;
        var failures = new List<string>();

        using (var t = new Transaction(doc, "Assign switch board tags"))
        {
            t.Start();
            if (staleTags.Count > 0) doc.Delete(staleTags);
            foreach (var board in boards)
            {
                if (alreadyTagged.Contains(board.Id.Value)) { skipped++; continue; }

                try
                {
                    var target = TagTarget(view, board, offsetFt);
                    var tag = IndependentTag.Create(doc, tagSymbol.Id, view.Id, new Reference(board),
                        leader, TagOrientation.Horizontal, target);
                    CentreOn(doc, view, tag, target);
                    created++;
                }
                catch (Exception ex)
                {
                    failures.Add($"{BoardModel.ReadId(board)}: {ex.Message}");
                }
            }
            t.Commit();
        }

        var msg = $"Tagged {created} board{(created == 1 ? "" : "s")}";
        if (skipped > 0) msg += $", {skipped} already had a tag";
        if (staleTags.Count > 0) msg += $", removed {staleTags.Count} tag{(staleTags.Count == 1 ? "" : "s")} on hidden boards";
        msg += ".";
        if (failures.Count > 0)
            Notify.Warn("Assign tags", msg + "\n\nCould not tag:\n  " + string.Join("\n  ", failures));
        else
            Notify.Info("Assign tags", msg);
    }

    /// <summary>Where the middle of the tag should be.</summary>
    private static XYZ TagTarget(View view, FamilyInstance board, double offsetFt)
    {
        var point = (board.Location as LocationPoint)?.Point
                    ?? throw new InvalidOperationException("the board has no location point");

        if (view is ViewPlan)
        {
            // Room side of the board: along its facing direction, flattened to the plan.
            var f = board.FacingOrientation;
            var flat = new XYZ(f.X, f.Y, 0);
            var dir = flat.GetLength() > 1e-6 ? flat.Normalize() : XYZ.BasisY.Negate();
            return point + dir.Multiply(offsetFt);
        }

        // Section / elevation: straight below the board, in the view's own "down" direction.
        return point - view.UpDirection.Multiply(offsetFt);
    }

    /// <summary>
    /// A tag family's insertion point is not necessarily its middle, so after creating the tag we
    /// measure its bounding box and slide it until the box is centred on the target point.
    /// Cosmetic only: any failure here is ignored.
    /// </summary>
    private static void CentreOn(Document doc, View view, IndependentTag tag, XYZ target)
    {
        try
        {
            doc.Regenerate();
            var box = tag.get_BoundingBox(view);
            if (box == null) return;

            var centre = (box.Min + box.Max) * 0.5;
            var shift = target - centre;

            // Only move within the view plane (never "into" the screen).
            var normal = view.ViewDirection;
            shift -= normal.Multiply(shift.DotProduct(normal));

            if (shift.GetLength() > 1e-6)
                ElementTransformUtils.MoveElement(doc, tag.Id, shift);
        }
        catch
        {
            // Leave the tag where Revit put it.
        }
    }
}
