using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Export BOM": counts every switch board in the project and writes the bill of materials
/// (switches, sockets, GI boxes, cover plates, blank plates) to an Excel file.
/// The BOM covers the whole project, not just the active view.
/// </summary>
internal static class BomAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var settings = Env.Settings;

        var instances = BoardModel.Collect(doc);
        if (instances.Count == 0)
            throw new UserMessageException("There are no switch boards in this project yet.");

        var boards = instances
            .Select(fi => BoardModel.ToRecord(doc, fi))
            .OrderBy(b => b.Id, Comparer<string>.Create(BoardIds.NaturalCompare))
            .ToList();

        // ---- things the person should know before they trust the numbers
        var warnings = new List<string>();
        foreach (var b in boards.Where(b => b.Size == null))
            warnings.Add($"{(string.IsNullOrWhiteSpace(b.Id) ? "(no ID)" : b.Id)}: " +
                         (b.Counts.IsEmpty ? "no devices entered" : "does not fit any board in the size table") +
                         " - left out of the box, cover plate and blank plate counts.");

        var dup = BoardIds.Duplicates(boards.Select(b => b.Id));
        if (dup.Count > 0)
            warnings.Add("Duplicate IDs: " + string.Join(", ", dup) + " (use \"Fix IDs\" in the panel).");

        var rows = BomBuilder.Build(boards, Env.Catalog, settings.Bom.HideZeroRows);
        var report = new BomReport
        {
            ProjectName = doc.ProjectInformation?.Name ?? doc.Title,
            ProjectNumber = doc.ProjectInformation?.Number ?? "",
            Date = DateTime.Now,
            Rows = rows,
            Boards = boards,
            Warnings = warnings
        };

        // ---- where to save
        string? path = AskForPath(doc, report.ProjectName);
        if (path == null) return; // cancelled

        try
        {
            BomWorkbookWriter.Write(path, report);
        }
        catch (System.IO.IOException ex)
        {
            throw new UserMessageException(
                "The file could not be written. If it is open in Excel, close it and try again.\n\n" + ex.Message);
        }
        catch (UnauthorizedAccessException)
        {
            throw new UserMessageException("You do not have permission to save in that folder. Pick another location.");
        }

        string summary = $"BOM saved for {boards.Count} board{(boards.Count == 1 ? "" : "s")}: {System.IO.Path.GetFileName(path)}";
        PaneState.SetStatus(summary);

        if (warnings.Count > 0)
            TaskDialog.Show("Export BOM", summary + "\n\nPlease note:\n  " + string.Join("\n  ", warnings));

        if (settings.Bom.OfferToOpen)
        {
            var td = new TaskDialog("Export BOM")
            {
                MainInstruction = "BOM exported",
                MainContent = path,
                CommonButtons = TaskDialogCommonButtons.Close
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Open the file");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Show it in its folder");
            var r = td.Show();
            if (r == TaskDialogResult.CommandLink1) Launch(path);
            else if (r == TaskDialogResult.CommandLink2) Launch("explorer.exe", "/select,\"" + path + "\"");
        }
    }

    private static string? AskForPath(Document doc, string projectName)
    {
        string baseName = string.IsNullOrWhiteSpace(projectName) ? "Project" : projectName;
        foreach (char bad in System.IO.Path.GetInvalidFileNameChars()) baseName = baseName.Replace(bad, '_');

        string folder = !string.IsNullOrEmpty(doc.PathName) && System.IO.Path.GetDirectoryName(doc.PathName) is { Length: > 0 } dir && System.IO.Directory.Exists(dir)
            ? dir
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        var dialog = new SaveFileDialog
        {
            Title = "Export switch board BOM",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = folder,
            FileName = $"{baseName}_Switchboard_BOM_{DateTime.Now:yyyy-MM-dd}.xlsx"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static void Launch(string fileName, string? arguments = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(fileName) { UseShellExecute = true, Arguments = arguments ?? "" });
        }
        catch (Exception ex)
        {
            Log.Write(ex);
        }
    }
}
