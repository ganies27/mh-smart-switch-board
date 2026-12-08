using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>Checks shared by every action.</summary>
internal static class Ctx
{
    /// <summary>The open project, or a friendly error if there is none / it is a family file / read-only.</summary>
    public static UIDocument RequireDocument(UIApplication app)
    {
        var uiDoc = app.ActiveUIDocument
                    ?? throw new UserMessageException("Open a Revit project first.");
        if (uiDoc.Document.IsFamilyDocument)
            throw new UserMessageException("This add-in works inside a project (.rvt), not in the family editor.");
        if (uiDoc.Document.IsReadOnly)
            throw new UserMessageException("This project is read-only, so nothing can be changed.");
        return uiDoc;
    }

    /// <summary>Views where a point on a wall can be clicked: plan, section / elevation, 3D.</summary>
    public static void RequireModelView(View view)
    {
        if (view is ViewPlan || view is ViewSection || view is View3D) return;
        throw new UserMessageException("Switch to a plan, section, elevation or 3D view first.");
    }

    /// <summary>
    /// Millimetres drawn on paper -> model feet for this view's scale.
    /// 6 mm on paper at 1:50 is 300 mm in the model. 304.8 mm = 1 ft.
    /// </summary>
    public static double PaperMmToFeet(double paperMm, View view) => paperMm * Math.Max(1, view.Scale) / 304.8;
}

/// <summary>Lets the user click a wall (to place) or an existing board (to edit).</summary>
internal sealed class WallOrBoardFilter : ISelectionFilter
{
    public bool AllowElement(Element elem) => elem is Wall || BoardModel.IsBoard(elem);
    public bool AllowReference(Reference reference, XYZ position) => true;
}

/// <summary>Only existing switch boards can be picked.</summary>
internal sealed class BoardFilter : ISelectionFilter
{
    public bool AllowElement(Element elem) => BoardModel.IsBoard(elem);
    public bool AllowReference(Reference reference, XYZ position) => false;
}

internal static class Dialogs
{
    /// <summary>Show the pop-up modally, owned by the Revit window and positioned next to the cursor.</summary>
    public static bool ShowBoardDialog(UIApplication uiApp, BoardDialogModel model)
    {
        var dialog = new BoardDialog(model);
        new WindowInteropHelper(dialog).Owner = uiApp.MainWindowHandle;
        PopupPositioner.PlaceNearCursor(dialog);
        return dialog.ShowDialog() == true;
    }

    /// <summary>Error text for the ID box, or null if the ID is fine.</summary>
    public static string? ValidateId(IEnumerable<string> usedByOthers, string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Enter a board ID, e.g. SB-01.";
        if (usedByOthers.Any(o => string.Equals(o, id, StringComparison.OrdinalIgnoreCase)))
            return $"{id} is already used by another board.";
        return null;
    }
}
