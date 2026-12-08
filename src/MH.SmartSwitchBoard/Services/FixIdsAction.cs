using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Fix IDs": boards copied in Revit (Copy / Paste / Array) keep the ID of the original, so two boards
/// can end up as SB-03. This gives the later copy the next free number. The board created first keeps
/// its ID. Nothing changes until the person confirms the list.
/// </summary>
internal static class FixIdsAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var settings = Env.Settings;

        // Oldest board first, so the original keeps the ID and the copy is renumbered.
        var boards = BoardModel.Collect(doc).OrderBy(b => b.Id.Value).ToList();

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toFix = new List<FamilyInstance>();
        foreach (var board in boards)
        {
            string id = BoardModel.ReadId(board);
            if (string.IsNullOrWhiteSpace(id) || !keep.Add(id)) toFix.Add(board);
        }

        if (toFix.Count == 0)
        {
            Notify.Info("Fix IDs", "Every board already has its own ID.");
            return;
        }

        var used = keep.ToList();
        var plan = new List<(FamilyInstance Board, string Old, string New)>();
        foreach (var board in toFix)
        {
            string next = BoardIds.Next(used, settings.Placement.IdPrefix, settings.Placement.IdDigits);
            used.Add(next);
            string old = BoardModel.ReadId(board);
            plan.Add((board, string.IsNullOrWhiteSpace(old) ? "(blank)" : old, next));
        }

        const int show = 12;
        string list = string.Join("\n", plan.Take(show).Select(p => $"  {p.Old}  ->  {p.New}"));
        if (plan.Count > show) list += $"\n  ... and {plan.Count - show} more";

        var ask = new TaskDialog("Fix IDs")
        {
            MainInstruction = $"{plan.Count} board{(plan.Count == 1 ? "" : "s")} will get a new ID",
            MainContent = list + "\n\nTags and the schedule follow the new IDs automatically.",
            CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
            DefaultButton = TaskDialogResult.Cancel
        };
        if (ask.Show() != TaskDialogResult.Ok) return;

        using var t = new Transaction(doc, "Fix switch board IDs");
        t.Start();
        foreach (var (board, _, newId) in plan)
            ParamUtil.SetString(board, settings.Parameters.Id, newId);
        t.Commit();

        Notify.Info("Fix IDs", $"Renumbered {plan.Count} board{(plan.Count == 1 ? "" : "s")}.");
    }
}
