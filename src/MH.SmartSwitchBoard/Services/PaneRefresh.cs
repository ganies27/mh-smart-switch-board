using Autodesk.Revit.DB;
using MH.SmartSwitchBoard.Core;
using MH.SmartSwitchBoard.UI;

namespace MH.SmartSwitchBoard;

/// <summary>Reads the boards of the project and hands them to the panel for display.</summary>
internal static class PaneRefresh
{
    public static void Refresh(Document? doc)
    {
        var pane = DockPane.Current;
        if (pane == null || !pane.IsVisible) return;

        try
        {
            if (doc == null || doc.IsFamilyDocument)
            {
                pane.ShowBoards(Array.Empty<BoardRow>(), 0, Array.Empty<string>());
                return;
            }

            var rows = new List<BoardRow>();
            foreach (var fi in BoardModel.Collect(doc))
            {
                var r = BoardModel.ToRecord(doc, fi);
                rows.Add(new BoardRow
                {
                    ElementId = fi.Id.Value,
                    Id = string.IsNullOrWhiteSpace(r.Id) ? "(no ID)" : r.Id,
                    Level = r.Level,
                    Used = r.UsedModules.ToString(),
                    Box = r.Size != null ? r.Size.Label : "-",
                    HeightText = BomBuilder.FormatMm(Math.Round(r.HeightMm)) + " mm",
                    SortKey = r.Id
                });
            }
            rows.Sort((a, b) => BoardIds.NaturalCompare(a.SortKey, b.SortKey));

            // Blank + duplicated IDs both count as "needs fixing".
            var ids = rows.Select(r => r.SortKey).ToList();
            int blanks = ids.Count(string.IsNullOrWhiteSpace);
            var dup = BoardIds.Duplicates(ids.Where(i => !string.IsNullOrWhiteSpace(i)));
            int problems = blanks + ids.Count(i => dup.Contains(i, StringComparer.OrdinalIgnoreCase));

            pane.ShowBoards(rows, problems, BoardFamily.GetTagTypeNames(doc));
        }
        catch (Exception ex)
        {
            Log.Write(ex); // the list is a convenience - never let it break an action
        }
    }
}
