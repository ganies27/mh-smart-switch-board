using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.Core;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// An error whose message is meant for the user ("Open a plan view first").
/// Shown as a plain warning, without a stack trace.
/// </summary>
internal sealed class UserMessageException : Exception
{
    public UserMessageException(string message) : base(message) { }
}

/// <summary>Where the add-in lives and the three user-editable data files, loaded on demand.</summary>
internal static class Env
{
    public static string AddInDir { get; } =
        System.IO.Path.GetDirectoryName(typeof(Env).Assembly.Location) ?? AppContext.BaseDirectory;

    public static string DataDir => System.IO.Path.Combine(AddInDir, "Data");
    public static string FamilyDir => System.IO.Path.Combine(AddInDir, "Families");

    public static AppSettings Settings { get; private set; } = AppSettings.Embedded();
    public static SizeTable Sizes { get; private set; } = SizeTable.Embedded();
    public static BomCatalog Catalog { get; private set; } = BomCatalog.Embedded();

    /// <summary>Problems found while loading the data files (shown once per load).</summary>
    public static List<string> LoadWarnings { get; } = new();

    /// <summary>
    /// (Re)read settings.json, bom_catalog.json and the Excel size table.
    /// Called at the start of every button click, so edits take effect without restarting Revit.
    /// A broken file never stops the add-in: the built-in copy is used and a warning is recorded.
    /// </summary>
    public static void Load()
    {
        LoadWarnings.Clear();

        Settings = AppSettings.Load(System.IO.Path.Combine(DataDir, "settings.json"), out var w1);
        if (w1 != null) LoadWarnings.Add(w1);

        Catalog = BomCatalog.Load(System.IO.Path.Combine(DataDir, "bom_catalog.json"), out var w2);
        if (w2 != null) LoadWarnings.Add(w2);

        var xlsx = System.IO.Path.Combine(DataDir, "Orbit_Switchboard_Dimensions.xlsx");
        try
        {
            Sizes = System.IO.File.Exists(xlsx) ? SizeTable.LoadXlsx(xlsx) : SizeTable.Embedded();
        }
        catch (Exception ex)
        {
            LoadWarnings.Add($"The Orbit size table could not be read ({ex.Message}). The built-in copy is used instead.");
            Sizes = SizeTable.Embedded();
        }
    }
}

/// <summary>Tiny append-only log in %LOCALAPPDATA%\MH.SmartSwitchBoard\log.txt for support.</summary>
internal static class Log
{
    public static string FilePath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MH.SmartSwitchBoard", "log.txt");

    /// <summary>A plain diagnostic line (e.g. how the clicked wall face was decided).</summary>
    public static void Note(string text)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            System.IO.File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never throw.
        }
    }

    public static void Write(Exception ex)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            System.IO.File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never throw.
        }
    }
}

/// <summary>State shared by the ribbon buttons and the dockable panel (so they stay in sync).</summary>
internal static class PaneState
{
    /// <summary>"Keep leader" check box. Off unless settings.json says otherwise.</summary>
    public static bool KeepLeader { get; set; }

    /// <summary>Tag type picked in the panel; null = use settings.families.tag.typeName.</summary>
    public static string? TagTypeName { get; set; }

    /// <summary>Called by actions to show a short result line in the panel.</summary>
    public static event Action<string>? StatusChanged;

    public static void SetStatus(string text) => StatusChanged?.Invoke(text);
}

/// <summary>One place for user messages: status line when the panel is open, dialogs otherwise.</summary>
internal static class Notify
{
    /// <summary>Routine success message. Goes to the panel's status line if it is open, else a dialog.</summary>
    public static void Info(string title, string message)
    {
        PaneState.SetStatus(message);
        if (DockPane.Current is { IsVisible: true }) return;
        TaskDialog.Show(title, message);
    }

    /// <summary>Something the user should read: always a dialog (and echoed in the panel).</summary>
    public static void Warn(string title, string message)
    {
        PaneState.SetStatus(message);
        TaskDialog.Show(title, message);
    }

    public static void Error(string title, Exception ex)
    {
        PaneState.SetStatus("Something went wrong - see the message.");
        var td = new TaskDialog(title)
        {
            MainInstruction = "Something went wrong",
            MainContent = ex.Message,
            ExpandedContent = "Details were written to:\n" + Log.FilePath,
            CommonButtons = TaskDialogCommonButtons.Close
        };
        td.Show();
    }
}

/// <summary>Wraps every button action: reload settings, catch Esc, show errors nicely.</summary>
internal static class Safe
{
    public static void Run(string actionName, Action body)
    {
        try
        {
            Env.Load();
            if (Env.LoadWarnings.Count > 0)
                TaskDialog.Show(actionName, string.Join("\n\n", Env.LoadWarnings));
            body();
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            // The user pressed Esc while picking - normal way to finish.
        }
        catch (UserMessageException ex)
        {
            Notify.Warn(actionName, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            Notify.Error(actionName, ex);
        }
    }
}
