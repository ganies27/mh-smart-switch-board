using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// "Create schedule": builds the "Switch Board Schedule" (ID | Modules | Switches 6/16/20 A |
/// Sockets 6/16/20 A | Height) as a normal Revit schedule that stays live as boards change.
/// If a schedule with that name exists it is opened instead of creating a duplicate.
/// </summary>
internal static class ScheduleAction
{
    public static void Run(UIApplication uiApp)
    {
        var uiDoc = Ctx.RequireDocument(uiApp);
        var doc = uiDoc.Document;
        var settings = Env.Settings;
        string name = string.IsNullOrWhiteSpace(settings.Schedule.Name) ? "Switch Board Schedule" : settings.Schedule.Name.Trim();

        // ---- a schedule with this name already exists: open it, or replace it on request
        var existing = FindSchedule(doc, name);
        if (existing != null)
        {
            var ask = new TaskDialog("Switch Board Schedule")
            {
                MainInstruction = $"\"{name}\" already exists.",
                MainContent = "The schedule updates itself when boards change, so you normally only need to open it.",
                CommonButtons = TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.CommandLink1
            };
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Open the existing schedule");
            ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Delete it and create a new one",
                "Use this after changing settings.json. A schedule placed on a sheet must be placed again.");

            var answer = ask.Show();
            if (answer == TaskDialogResult.CommandLink1)
            {
                uiDoc.RequestViewChange(existing);
                return;
            }
            if (answer != TaskDialogResult.CommandLink2) return;

            if (doc.ActiveView.Id.Value == existing.Id.Value)
                throw new UserMessageException("The schedule is open right now. Switch to another view first, then try again.");

            using var del = new Transaction(doc, "Delete old switch board schedule");
            del.Start();
            doc.Delete(existing.Id);
            del.Commit();
        }

        var warnings = new List<string>();
        ViewSchedule schedule;

        using (var t = new Transaction(doc, "Create switch board schedule"))
        {
            t.Start();
            schedule = Build(doc, name, settings, warnings);
            t.Commit();
        }

        uiDoc.RequestViewChange(schedule);

        if (warnings.Count > 0)
            Notify.Warn("Switch Board Schedule",
                "The schedule was created, but:\n\n  " + string.Join("\n  ", warnings) +
                "\n\nCheck the parameter names in Data\\settings.json against the family.");
        else
            Notify.Info("Switch Board Schedule", $"Created \"{name}\".");
    }

    // ----------------------------------------------------------------------- lookup

    private static ViewSchedule? FindSchedule(Document doc, string name) =>
        new FilteredElementCollector(doc)
            .OfClass(typeof(ViewSchedule))
            .Cast<ViewSchedule>()
            .FirstOrDefault(s => !s.IsTemplate &&
                                 string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------------ build

    private sealed class Column
    {
        public string Heading = "";      // text in the bottom header row
        public string Group = "";        // text above it ("Switches"); empty = spans both header rows
        public ScheduleField Field = null!;
    }

    private static ViewSchedule Build(Document doc, string name, Core.AppSettings s, List<string> warnings)
    {
        var schedule = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_ElectricalFixtures));
        schedule.Name = name;

        var def = schedule.Definition;
        def.IsItemized = true;          // one row per board
        def.ShowTitle = true;
        def.ShowHeaders = true;
        def.ShowGrandTotal = false;

        var available = def.GetSchedulableFields();
        var p = s.Parameters;
        var columns = new List<Column>();

        void Add(string heading, string group, string paramName)
        {
            var f = AddByName(def, available, doc, paramName);
            if (f == null) { warnings.Add($"Column \"{heading}\": parameter \"{paramName}\" was not found on the family."); return; }
            f.ColumnHeading = heading;
            f.HorizontalAlignment = ScheduleHorizontalAlignment.Center;
            columns.Add(new Column { Heading = heading, Group = group, Field = f });
        }

        Add("Switch Board ID", "", p.Id);
        Add("Modules", "", p.Module);
        Add("6A", "Switches", p.Switch6);
        Add("16A", "Switches", p.Switch16);
        Add("20A", "Switches", p.Switch20);
        Add("6A", "Sockets", p.Socket6);
        Add("16A", "Sockets", p.Socket16);
        Add("20A", "Sockets", p.Socket20);
        if (s.Schedule.IncludeRegulators)
        {
            Add("1M", "Regulators", p.Regulator1M);
            Add("2M", "Regulators", p.Regulator2M);
        }

        if (s.Schedule.ShowHeight)
        {
            var h = AddBuiltIn(def, available, BuiltInParameter.INSTANCE_ELEVATION_PARAM);
            if (h == null)
                warnings.Add("Column \"Height\": the built-in \"Elevation from Level\" field is not available.");
            else
            {
                string heading = "Height";
                try
                {
                    // Show the height in millimetres whatever the project's length unit is.
                    var format = new FormatOptions(UnitTypeId.Millimeters) { UseDefault = false, Accuracy = 1 };
                    h.SetFormatOptions(format);
                    heading = "Height (mm)";
                }
                catch { /* keep the project's own unit; the heading stays plain "Height" */ }
                h.ColumnHeading = heading;
                h.HorizontalAlignment = ScheduleHorizontalAlignment.Center;
                columns.Add(new Column { Heading = heading, Group = "", Field = h });
            }
        }

        if (columns.Count == 0)
            throw new UserMessageException("None of the schedule columns could be created. Check the parameter names in Data\\settings.json.");

        // ---- only our board family: a hidden "Family" field with a filter
        var familyField = AddBuiltIn(def, available, BuiltInParameter.ELEM_FAMILY_PARAM)
                          ?? AddBuiltIn(def, available, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM);
        if (familyField != null)
        {
            familyField.IsHidden = true;
            def.AddFilter(new ScheduleFilter(familyField.FieldId, ScheduleFilterType.Contains, s.Families.Board.FamilyName));
        }
        else
        {
            warnings.Add("Could not filter the schedule to the switch board family - other electrical fixtures may appear in it.");
        }

        // ---- sorted by ID
        var idColumn = columns.FirstOrDefault(c => c.Heading == "Switch Board ID");
        if (idColumn != null)
            def.AddSortGroupField(new ScheduleSortGroupField(idColumn.Field.FieldId, ScheduleSortOrder.Ascending));

        // ---- column widths (feet on paper; 1 mm = 1/304.8 ft)
        foreach (var c in columns)
        {
            try { c.Field.GridColumnWidth = (c.Heading == "Switch Board ID" ? 32 : c.Heading.StartsWith("Height") ? 26 : 18) / 304.8; }
            catch { /* optional */ }
        }

        BuildGroupedHeader(schedule, columns, name, warnings);
        return schedule;
    }

    // ------------------------------------------------------------------ header block

    /// <summary>
    /// Groups the 6A / 16A / 20A headings under "Switches" and "Sockets" (and "Regulators"),
    /// exactly like Revit's own "Group" button in the schedule header. No extra rows are added.
    /// </summary>
    private static void BuildGroupedHeader(ViewSchedule schedule, List<Column> columns, string title, List<string> warnings)
    {
        try
        {
            // dynamic = checked when it runs, not at compile time, so an API difference cannot break the build.
            dynamic table = schedule;
            dynamic header = schedule.GetTableData().GetSectionData(SectionType.Header);

            for (int c = 0; c < columns.Count; c++)
            {
                string group = columns[c].Group;
                if (group.Length == 0) continue;

                int end = c;
                while (end + 1 < columns.Count && columns[end + 1].Group == group) end++;

                // The column headings are always the bottom row of the header section
                // (row 0 = title; each group adds a row above the headings).
                int row = (int)header.LastRowNumber;
                if ((bool)table.CanGroupHeaders(row, c, row, end))
                    table.GroupHeaders(row, c, row, end, group);
                c = end;
            }
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            warnings.Add("The \"Switches\" / \"Sockets\" group headings could not be created, so plain column headings were used.");
        }
    }

    // ----------------------------------------------------------------------- fields

    /// <summary>Add the schedulable field whose displayed name matches a (shared) parameter name.</summary>
    private static ScheduleField? AddByName(ScheduleDefinition def, IList<SchedulableField> available, Document doc, string parameterName)
    {
        foreach (var f in available)
        {
            string name;
            try { name = f.GetName(doc); } catch { continue; }
            if (string.Equals(name, parameterName, StringComparison.OrdinalIgnoreCase))
                return def.AddField(f);
        }
        return null;
    }

    private static ScheduleField? AddBuiltIn(ScheduleDefinition def, IList<SchedulableField> available, BuiltInParameter parameter)
    {
        long wanted = new ElementId(parameter).Value;
        foreach (var f in available)
            if (f.ParameterId.Value == wanted)
                return def.AddField(f);
        return null;
    }
}
