using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard.UI;

/// <summary>Tells Revit how to dock the panel (right-hand side, hidden until opened from the ribbon).</summary>
internal sealed class PaneProvider : IDockablePaneProvider
{
    /// <summary>Fixed GUID: Revit remembers the panel's position between sessions by this id. Never change it.</summary>
    public static readonly Guid PaneGuid = new("8B1E9A3D-5C2F-4F7B-9D61-3A7C0E5B2F48");

    public static DockablePaneId PaneId => new(PaneGuid);

    private readonly DockPane _pane;

    public PaneProvider(DockPane pane) => _pane = pane;

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = _pane;
        data.VisibleByDefault = false;
        data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
    }
}
