using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard.Commands;

// One tiny class per ribbon button. Revit needs a separate IExternalCommand class for each button;
// the real work is in Services\*Action.cs, shared with the side panel via Actions.Run.
// Transaction mode is Manual because every action opens and names its own transactions.

[Transaction(TransactionMode.Manual)]
public class OpenPanelCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        try
        {
            data.Application.GetDockablePane(PaneProvider.PaneId).Show();
            ActionBridge.Raise(ActionKind.Refresh);
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            Notify.Error("Smart Switch Board", ex);
        }
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class PlaceCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Place, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class EditCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Edit, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class TagsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Tags, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class DimensionsCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Dimensions, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class ScheduleCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Schedule, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class BomCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Bom, data.Application);
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public class Update3DCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        Actions.Run(ActionKind.Update3D, data.Application);
        return Result.Succeeded;
    }
}
