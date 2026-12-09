using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Keeps the project's switch board family at the 3D look shipped with the add-in.
/// Used by Place and Edit (automatic, no questions) and by the "Update 3D" button.
/// </summary>
internal static class Board3DUpgrade
{
    /// <summary>
    /// True when the project has the board family but an older one than the add-in's:
    /// the box-only family (no 3D plate) or an older "SB 3D Version".
    /// False when the family is not in the project yet (it is then loaded fresh, already current).
    /// </summary>
    public static bool IsOutdated(Document doc)
    {
        var symbols = BoardFamily.BoardSymbols(doc);
        return symbols.Count > 0 && symbols.Max(BoardModel.Symbol3DVersion) < BoardModel.Current3DVersion;
    }

    /// <summary>
    /// Reload the family from the add-in's Families folder, move board types to the new materials and
    /// rebuild every board's plate from the counts stored on it. Boards keep their IDs, counts and heights.
    /// Call inside a transaction. Returns how many boards got a plate, and the ones that were skipped.
    /// </summary>
    public static (int Updated, List<string> Skipped) Upgrade(Document doc)
    {
        BoardFamily.ReloadBoardFamily(doc);
        doc.Regenerate();

        var boards = BoardModel.Collect(doc);
        if (boards.Count > 0 && !BoardModel.Has3DSlots(boards[0]))
            throw new UserMessageException(
                "The family in the add-in's Families folder has no 3D slots. " +
                "Reinstall the add-in so its Families folder has the new MH_Smart_Switch_Board.rfa.");

        BoardFamily.UpgradeBoardTypes(doc, BoardModel.Current3DVersion);
        doc.Regenerate();
        return RefreshAll(doc, boards);
    }

    /// <summary>Recalculate and write the plate layout of every board from its stored counts.</summary>
    public static (int Updated, List<string> Skipped) RefreshAll(Document doc, List<FamilyInstance> boards)
    {
        var settings = Env.Settings;
        int updated = 0;
        var skipped = new List<string>();
        foreach (var board in boards)
        {
            var counts = BoardModel.ReadCounts(board);
            var sizing = ModuleCalculator.Evaluate(counts, Env.Sizes, settings.Placement.ReserveModules);
            string id = BoardModel.ReadId(board);
            if (!sizing.IsValid)
            {
                skipped.Add($"{(id.Length > 0 ? id : "(no ID)")}: {sizing.Error}");
                continue;
            }
            if (BoardModel.Apply3D(board, counts, sizing.Size!)) updated++;
        }
        return (updated, skipped);
    }

    /// <summary>
    /// Called at the start of Place and Edit. If the project's family is older than the add-in's (and
    /// "model3D.autoUpgrade" is on), upgrade it in its own transaction so the boards placed or edited next
    /// get the current look. Never stops the command: if the reload fails it is logged and work goes on
    /// with the project's family.
    /// </summary>
    public static void AutoUpgrade(Document doc)
    {
        var m = Env.Settings.Model3D;
        if (!m.Enabled || !m.AutoUpgrade || !IsOutdated(doc)) return;

        using var t = new Transaction(doc, "Upgrade switch board 3D family");
        try
        {
            t.Start();
            var (updated, skipped) = Upgrade(doc);
            t.Commit();
            PaneState.SetStatus($"Switch board family upgraded to the current 3D look ({updated} existing board{(updated == 1 ? "" : "s")} refreshed).");
            Log.Note($"Auto-upgraded the board family to 3D version {BoardModel.Current3DVersion}; refreshed {updated}, skipped {skipped.Count}.");
            foreach (var s in skipped) Log.Note("  skipped " + s);
        }
        catch (Exception ex)
        {
            if (t.HasStarted() && !t.HasEnded()) t.RollBack();
            Log.Note("Automatic upgrade of the board family failed; carrying on with the project's copy: " + ex.Message);
        }
    }
}

/// <summary>
/// "Update 3D": brings every board in the project up to date with the realistic 3D plate.
///  1. If the project has an older family (no 3D plate, or an older "SB 3D Version"), it reloads the
///     family from the add-in's Families folder and moves board types to the new materials.
///     Placed boards keep all their values.
///  2. It recalculates the plate layout of every board from the counts already stored on it.
/// Place and Edit do step 1 by themselves (settings.json "model3D.autoUpgrade"); this button is for
/// upgrading a whole project at once, and after changing "model3D.order" in settings.json.
/// </summary>
internal static class Update3DAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var settings = Env.Settings;

        if (!settings.Model3D.Enabled)
            throw new UserMessageException("The 3D plate is switched off in settings.json (\"model3D\": { \"enabled\": false }).");

        var boards = BoardModel.Collect(doc);
        if (boards.Count == 0)
            throw new UserMessageException("There are no switch boards in this project yet.");

        bool reloaded = false;
        int updated;
        List<string> skipped;

        using (var t = new Transaction(doc, "Update switch boards 3D"))
        {
            t.Start();

            int found = BoardModel.Family3DVersion(boards[0]);
            if (Board3DUpgrade.IsOutdated(doc))
            {
                var ask = new TaskDialog("Update 3D")
                {
                    MainInstruction = found == 0 ? "Load the 3D switch board family?" : "Load the new 3D look?",
                    MainContent = (found == 0
                                      ? "This project has the older switch board family, which has no 3D plate. "
                                      : "This project has an older version of the 3D plate. The new one has realistic " +
                                        "switches, sockets and regulators, a rounded plate edge and proper white plastic " +
                                        "materials for Realistic views. ") +
                                  "The add-in will reload the family from its Families folder. " +
                                  "All boards keep their IDs, counts and heights.",
                    CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                    DefaultButton = TaskDialogResult.Ok
                };
                if (ask.Show() != TaskDialogResult.Ok) { t.RollBack(); return; }

                try
                {
                    (updated, skipped) = Board3DUpgrade.Upgrade(doc);
                }
                catch
                {
                    t.RollBack();
                    throw;
                }
                reloaded = true;
            }
            else
            {
                (updated, skipped) = Board3DUpgrade.RefreshAll(doc, boards);
            }
            t.Commit();
        }

        string msg = (reloaded ? "Loaded the new 3D family. " : "") +
                     $"Updated the 3D plate of {updated} board{(updated == 1 ? "" : "s")}. Open a 3D view to see them.";
        if (skipped.Count > 0)
            Notify.Warn("Update 3D", msg + "\n\nSkipped:\n  " + string.Join("\n  ", skipped));
        else
            Notify.Info("Update 3D", msg);
    }
}
