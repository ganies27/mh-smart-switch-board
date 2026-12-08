using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using MH.SmartSwitchBoard.Core;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Placement with LIVE DIMENSIONS to the nearby walls.
///
/// Instead of drawing our own preview, this hands placement to Revit's native tool
/// (UIDocument.PromptForFamilyInstancePlacement - the same tool as Architecture > Component).
/// While you move the mouse along a wall, Revit shows its temporary dimensions to the walls on both
/// sides, snaps, and puts the board on the face under the cursor (Space flips the side).
///
/// How one board is placed:
///   1. Revit's tool runs; we listen to DocumentChanged.
///   2. The moment a board is added we post an Esc key, so the tool ends after this one board.
///   3. The pop-up opens beside the click; OK writes the values, Cancel deletes the board again.
///   4. Repeat until you press Esc yourself without placing.
/// </summary>
internal static class LivePlacement
{
    private const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;
    private static readonly IntPtr VK_ESCAPE = new(0x1B);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static void Run(UIApplication uiApp, UIDocument uiDoc, FamilySymbol symbol)
    {
        var doc = uiDoc.Document;
        int placed = 0, cancelled = 0;

        while (true)
        {
            PaneState.SetStatus("Place mode: move along a wall - Revit shows the distances to the walls on both sides. " +
                                "Space flips the side. Click to place, Esc to finish.");

            var newBoards = PlaceWithRevitTool(uiApp, uiDoc, symbol);
            if (newBoards.Count == 0) break; // Esc without placing = done

            foreach (var board in newBoards)
            {
                if (Finish(uiApp, board)) placed++;
                else cancelled++;
            }
        }

        if (placed > 0)
            Notify.Info("Switch boards", $"Placed {placed} board{(placed == 1 ? "" : "s")}." +
                                         (cancelled > 0 ? $" {cancelled} cancelled." : ""));
        else
            PaneState.SetStatus("Place mode finished.");
    }

    /// <summary>Run Revit's placement tool until one board has been placed (or the user presses Esc).</summary>
    private static List<FamilyInstance> PlaceWithRevitTool(UIApplication uiApp, UIDocument uiDoc, FamilySymbol symbol)
    {
        var doc = uiDoc.Document;
        var added = new List<ElementId>();
        bool escPosted = false;

        void OnChanged(object? sender, DocumentChangedEventArgs e)
        {
            try
            {
                var changed = e.GetDocument();
                foreach (var id in e.GetAddedElementIds())
                    if (changed.GetElement(id) is FamilyInstance fi && BoardModel.IsBoard(fi))
                        added.Add(id);

                if (added.Count > 0 && !escPosted)
                {
                    // End the tool after this board: same as the user pressing Esc once.
                    escPosted = true;
                    PostMessage(uiApp.MainWindowHandle, WM_KEYDOWN, VK_ESCAPE, IntPtr.Zero);
                    PostMessage(uiApp.MainWindowHandle, WM_KEYUP, VK_ESCAPE, IntPtr.Zero);
                }
            }
            catch (Exception ex)
            {
                Log.Write(ex); // never disturb Revit's own transaction
            }
        }

        uiApp.Application.DocumentChanged += OnChanged;
        try
        {
            uiDoc.PromptForFamilyInstancePlacement(symbol);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            // Esc - from the user or from us after the board was placed.
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            throw new UserMessageException("Revit cannot place the board in this view: " + ex.Message +
                                           "\n\nOpen a floor plan and try again, or set \"liveDimensions\": false in settings.json.");
        }
        finally
        {
            uiApp.Application.DocumentChanged -= OnChanged;
        }

        return added
            .Distinct(new IdComparer())
            .Select(id => doc.GetElement(id))
            .OfType<FamilyInstance>()
            .ToList();
    }

    /// <summary>Pop-up for a board Revit just placed. OK = write values; Cancel = delete it again.</summary>
    private static bool Finish(UIApplication uiApp, FamilyInstance board)
    {
        var doc = board.Document;
        var settings = Env.Settings;

        var others = BoardModel.Collect(doc)
            .Where(b => b.Id.Value != board.Id.Value)
            .Select(BoardModel.ReadId)
            .ToList();

        var model = new BoardDialogModel
        {
            Title = "New switch board",
            Subtitle = "Level " + BoardModel.ReadLevelName(doc, board),
            OkText = "Save board",
            Id = BoardIds.Next(others, settings.Placement.IdPrefix, settings.Placement.IdDigits),
            Counts = new BoardCounts(),
            HeightMm = PlaceBoardAction._lastHeightMm ?? settings.Placement.DefaultHeightMm,
            HeightPresetsMm = settings.Placement.HeightPresetsMm,
            Evaluate = c => ModuleCalculator.Evaluate(c, Env.Sizes, settings.Placement.ReserveModules),
            ValidateId = x => Dialogs.ValidateId(others, x)
        };

        bool ok = Dialogs.ShowBoardDialog(uiApp, model);
        var sizing = ModuleCalculator.Evaluate(model.Counts, Env.Sizes, settings.Placement.ReserveModules);

        using var t = new Transaction(doc, ok ? "Switch board " + model.Id : "Cancel switch board");
        t.Start();
        if (!ok || !sizing.IsValid)
        {
            doc.Delete(board.Id);
            t.Commit();
            PaneState.SetStatus("Board cancelled and removed.");
            return false;
        }

        var problems = BoardModel.Apply(board, model.Id, model.Counts, sizing, model.HeightMm);
        if (settings.Placement.FlipFacing && board.CanFlipFacing) board.flipFacing();
        t.Commit();

        PlaceBoardAction._lastHeightMm = model.HeightMm;
        PlaceBoardAction.ReportMissingOnce(problems);
        PaneState.SetStatus($"Placed {model.Id}  ({sizing.Used} modules -> {sizing.Size!.Label} board)");
        return true;
    }

    private sealed class IdComparer : IEqualityComparer<ElementId>
    {
        public bool Equals(ElementId? a, ElementId? b) => a?.Value == b?.Value;
        public int GetHashCode(ElementId id) => id.Value.GetHashCode();
    }
}
