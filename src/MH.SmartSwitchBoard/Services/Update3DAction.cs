using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Update 3D": brings every board in the project up to date with the realistic 3D plate.
///  1. If the project has an older family (no 3D plate, or an older "SB 3D Version"), it reloads the
///     family from the add-in's Families folder and moves board types to the new materials.
///     Placed boards keep all their values.
///  2. It recalculates the plate layout of every board from the counts already stored on it.
/// Boards placed or edited with the add-in get their layout automatically; this button is for
/// projects started with the old family, and after changing "model3D.order" in settings.json.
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
        int updated = 0;
        var skipped = new List<string>();

        using (var t = new Transaction(doc, "Update switch boards 3D"))
        {
            t.Start();

            int found = BoardModel.Family3DVersion(boards[0]);
            if (found < BoardModel.Current3DVersion)
            {
                var ask = new TaskDialog("Update 3D")
                {
                    MainInstruction = found == 0 ? "Load the 3D switch board family?" : "Load the new 3D look?",
                    MainContent = (found == 0
                                      ? "This project has the older switch board family, which has no 3D plate. "
                                      : "This project has the first version of the 3D plate. The new one has realistic " +
                                        "switches, sockets and regulators, a rounded plate edge and proper white plastic " +
                                        "materials for Realistic views. ") +
                                  "The add-in will reload the family from its Families folder. " +
                                  "All boards keep their IDs, counts and heights.",
                    CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                    DefaultButton = TaskDialogResult.Ok
                };
                if (ask.Show() != TaskDialogResult.Ok) { t.RollBack(); return; }

                BoardFamily.ReloadBoardFamily(doc);
                doc.Regenerate();
                boards = BoardModel.Collect(doc);
                if (boards.Count > 0 && !BoardModel.Has3DSlots(boards[0]))
                {
                    t.RollBack();
                    throw new UserMessageException(
                        "The family in the add-in's Families folder has no 3D slots either. " +
                        "Reinstall the add-in so its Families folder has the new MH_Smart_Switch_Board.rfa.");
                }
                BoardFamily.UpgradeBoardTypes(doc, BoardModel.Current3DVersion);
                doc.Regenerate();
                reloaded = true;
            }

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
            t.Commit();
        }

        string msg = (reloaded ? "Loaded the 3D family. " : "") +
                     $"Updated the 3D plate of {updated} board{(updated == 1 ? "" : "s")}. Open a 3D view to see them.";
        if (skipped.Count > 0)
            Notify.Warn("Update 3D", msg + "\n\nSkipped:\n  " + string.Join("\n  ", skipped));
        else
            Notify.Info("Update 3D", msg);
    }
}
