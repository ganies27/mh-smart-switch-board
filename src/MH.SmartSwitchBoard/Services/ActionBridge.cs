using System.Collections.Concurrent;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard;

internal enum ActionKind
{
    Place,
    Edit,
    Tags,
    Dimensions,
    Schedule,
    Bom,
    FixIds,
    Update3D,
    Select,
    Refresh
}

/// <summary>
/// The single place that knows which button runs which action.
/// Ribbon buttons call <see cref="Run"/> directly; panel buttons go through <see cref="ActionBridge"/>.
/// </summary>
internal static class Actions
{
    private static int _depth;

    /// <summary>True while an action is running (used to ignore the document changes it causes).</summary>
    public static bool Busy => _depth > 0;

    public static void Run(ActionKind kind, UIApplication app, long elementId = -1)
    {
        _depth++;
        try
        {
            switch (kind)
            {
                case ActionKind.Place:
                    Safe.Run("Place switch board", () => PlaceBoardAction.Run(app));
                    break;
                case ActionKind.Edit:
                    Safe.Run("Edit switch board", () => EditBoard(app, elementId));
                    break;
                case ActionKind.Tags:
                    Safe.Run("Assign tags", () => TagAction.Run(app));
                    break;
                case ActionKind.Dimensions:
                    Safe.Run("Assign dimensions", () => DimensionAction.Run(app));
                    break;
                case ActionKind.Schedule:
                    Safe.Run("Create schedule", () => ScheduleAction.Run(app));
                    break;
                case ActionKind.Bom:
                    Safe.Run("Export BOM", () => BomAction.Run(app));
                    break;
                case ActionKind.FixIds:
                    Safe.Run("Fix IDs", () => FixIdsAction.Run(app));
                    break;
                case ActionKind.Update3D:
                    Safe.Run("Update 3D", () => Update3DAction.Run(app));
                    break;
                case ActionKind.Select:
                    Safe.Run("Show board", () => SelectBoard(app, elementId));
                    break;
                case ActionKind.Refresh:
                    break; // the refresh below is the whole job
            }
        }
        finally
        {
            _depth--;
        }

        PaneRefresh.Refresh(app.ActiveUIDocument?.Document);
    }

    private static void EditBoard(UIApplication app, long elementId)
    {
        if (elementId < 0)
        {
            EditBoardAction.Run(app);
            return;
        }

        var uiDoc = Ctx.RequireDocument(app);
        if (uiDoc.Document.GetElement(new ElementId(elementId)) is FamilyInstance board && BoardModel.IsBoard(board))
        {
            if (EditBoardAction.EditOne(app, board))
                Notify.Info("Edit switch board", $"Updated {BoardModel.ReadId(board)}.");
        }
        else
        {
            throw new UserMessageException("That board no longer exists. The list has been refreshed.");
        }
    }

    /// <summary>Select the board in Revit and scroll the view to it.</summary>
    private static void SelectBoard(UIApplication app, long elementId)
    {
        var uiDoc = app.ActiveUIDocument ?? throw new UserMessageException("Open a Revit project first.");
        var id = new ElementId(elementId);
        if (uiDoc.Document.GetElement(id) == null)
            throw new UserMessageException("That board no longer exists. The list has been refreshed.");

        uiDoc.Selection.SetElementIds(new List<ElementId> { id });
        uiDoc.ShowElements(id);
    }
}

/// <summary>
/// The dockable panel lives outside Revit's command context, so it cannot touch the model directly.
/// It queues a request here and raises an ExternalEvent; Revit then calls <see cref="Execute"/>
/// at a safe moment, on its own thread, with a valid UIApplication.
/// </summary>
internal sealed class ActionBridge : IExternalEventHandler
{
    private static ExternalEvent? _event;
    private static readonly ConcurrentQueue<(ActionKind Kind, long ElementId)> Queue = new();

    /// <summary>Call once from OnStartup (ExternalEvent.Create needs a valid API context).</summary>
    public static void Init() => _event = ExternalEvent.Create(new ActionBridge());

    public static void Raise(ActionKind kind, long elementId = -1)
    {
        Queue.Enqueue((kind, elementId));
        _event?.Raise();
    }

    public void Execute(UIApplication app)
    {
        while (Queue.TryDequeue(out var item))
        {
            try
            {
                Actions.Run(item.Kind, app, item.ElementId);
            }
            catch (Exception ex)
            {
                // Actions.Run already handles its own errors; this only guards the queue loop.
                Log.Write(ex);
            }
        }
    }

    public string GetName() => "MH Smart Switch Board";
}
