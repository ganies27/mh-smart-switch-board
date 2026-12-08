using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using MH.SmartSwitchBoard.Commands;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Entry point. Revit creates one instance when it starts (see MH.SmartSwitchBoard.addin) and calls
/// OnStartup, where we build the ribbon tab, register the side panel and hook two events.
/// </summary>
public class App : IExternalApplication
{
    private const string TabName = "MH Switchboard";
    private const string PanelName = "Smart Switch Board";

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            Env.Load();
            PaneState.KeepLeader = Env.Settings.Tags.KeepLeaderDefault;

            ActionBridge.Init();

            var pane = new DockPane();
            application.RegisterDockablePane(PaneProvider.PaneId, "Smart Switch Board", new PaneProvider(pane));

            BuildRibbon(application);

            // Keep the board list in the panel up to date.
            application.ViewActivated += OnViewActivated;
            application.ControlledApplication.DocumentChanged += OnDocumentChanged;

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            TaskDialog.Show("Smart Switch Board",
                "The add-in could not start:\n\n" + ex.Message + "\n\nDetails: " + Log.FilePath);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        application.ViewActivated -= OnViewActivated;
        application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
        return Result.Succeeded;
    }

    // ----------------------------------------------------------------------- ribbon

    private static void BuildRibbon(UIControlledApplication app)
    {
        try { app.CreateRibbonTab(TabName); }
        catch (Autodesk.Revit.Exceptions.ArgumentException) { /* tab already exists */ }

        var panel = app.CreateRibbonPanel(TabName, PanelName);
        string dll = typeof(App).Assembly.Location;

        PushButtonData Button(string id, string text, Type command, string icon, string tip)
        {
            var data = new PushButtonData(id, text, dll, command.FullName!)
            {
                ToolTip = tip,
                LargeImage = Icon(icon + "_32"),
                Image = Icon(icon + "_16")
            };
            return data;
        }

        var open = Button("MH_SB_Panel", "Open\nPanel", typeof(OpenPanelCommand), "panel",
            "Open the Smart Switch Board side panel.");
        var place = Button("MH_SB_Place", "Place\nBoard", typeof(PlaceCommand), "place",
            "Click a wall to place a switch board. Click a placed board to edit it. Esc to finish.");
        var edit = Button("MH_SB_Edit", "Edit Board", typeof(EditCommand), "edit",
            "Edit the selected switch board (devices, height, ID).");
        var tags = Button("MH_SB_Tags", "Assign Tags", typeof(TagsCommand), "tag",
            "Tag all switch boards in the active view that have no tag yet.");
        var dims = Button("MH_SB_Dims", "Assign Dimensions", typeof(DimensionsCommand), "dim",
            "Plan: distances along the wall. Section / elevation: height of each board.");
        var schedule = Button("MH_SB_Schedule", "Create\nSchedule", typeof(ScheduleCommand), "schedule",
            "Create the Switch Board Schedule (or open it if it exists).");
        var bom = Button("MH_SB_Bom", "Export BOM", typeof(BomCommand), "bom",
            "Write the bill of materials for all switch boards to Excel.");

        panel.AddItem(open);
        panel.AddItem(place);
        panel.AddStackedItems(edit, tags, dims);
        panel.AddSeparator();
        var update3d = Button("MH_SB_Update3D", "Update\n3D", typeof(Update3DCommand), "cube",
            "Load the 3D switch board family if needed and refresh the 3D plate of every board.");

        panel.AddItem(schedule);
        panel.AddItem(bom);
        panel.AddItem(update3d);
    }

    /// <summary>Reads a PNG compiled into the DLL (Resources\Icons\*.png). Missing icon = text-only button.</summary>
    private static ImageSource? Icon(string name)
    {
        try
        {
            using var stream = typeof(App).Assembly.GetManifestResourceStream("Icons." + name + ".png");
            if (stream == null) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // read everything now, so the stream can close
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    // ----------------------------------------------------------------------- events

    private static void OnViewActivated(object? sender, ViewActivatedEventArgs e)
    {
        try { PaneRefresh.Refresh(e.Document); }
        catch (Exception ex) { Log.Write(ex); }
    }

    /// <summary>
    /// Runs after every change in the model, so it must be cheap and must never throw.
    /// It only asks for a refresh when a switch board was touched and the panel is open.
    /// </summary>
    private static void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        try
        {
            if (DockPane.Current is not { IsVisible: true }) return;
            if (Actions.Busy) return; // our own actions refresh the list when they finish

            var doc = e.GetDocument();
            bool relevant = e.GetDeletedElementIds().Count > 0 ||
                            Touches(doc, e.GetAddedElementIds()) ||
                            Touches(doc, e.GetModifiedElementIds());
            if (relevant) ActionBridge.Raise(ActionKind.Refresh);
        }
        catch
        {
            // Never disturb the user's own edit.
        }
    }

    private static bool Touches(Document doc, ICollection<ElementId> ids)
    {
        foreach (var id in ids)
            if (doc.GetElement(id) is FamilyInstance fi && BoardModel.IsBoard(fi))
                return true;
        return false;
    }
}
