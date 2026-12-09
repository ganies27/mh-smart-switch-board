using Autodesk.Revit.DB;
using MH.SmartSwitchBoard.Core;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Finds the switch board and tag types in the project and, when they are missing,
/// loads them from the add-in's Families folder.
/// </summary>
internal static class BoardFamily
{
    // ---------------------------------------------------------------- switch board

    /// <summary>The board's FamilySymbol (type), loading the .rfa first if the project does not have it.</summary>
    public static FamilySymbol GetBoardSymbol(Document doc)
    {
        var fam = Env.Settings.Families.Board;
        return GetSymbol(doc, BuiltInCategory.OST_ElectricalFixtures, fam, "switch board");
    }

    /// <summary>
    /// Reload the board family from the add-in's Families folder over the project's copy
    /// (used to upgrade a project to the 3D family). Placed boards keep their values.
    /// Call inside a transaction.
    /// </summary>
    public static void ReloadBoardFamily(Document doc)
    {
        var fam = Env.Settings.Families.Board;
        var path = System.IO.Path.Combine(Env.FamilyDir, fam.File);
        if (!System.IO.File.Exists(path))
            throw new UserMessageException("The switch board family file was not found:\n" + path);

        bool ok = doc.LoadFamily(path, new SilentFamilyLoadOptions(), out Family? loaded);
        if (!ok && loaded == null)
            throw new UserMessageException(
                $"Revit could not reload \"{fam.File}\". The family may have been saved in a newer Revit than this one.");
    }

    /// <summary>All types of the board family in the project (empty if the family is not loaded).</summary>
    public static List<FamilySymbol> BoardSymbols(Document doc) =>
        SymbolsOf(doc, BuiltInCategory.OST_ElectricalFixtures, Env.Settings.Families.Board.FamilyName);

    /// <summary>Material the family ships with for each material parameter (version 2 and later).</summary>
    private static readonly (string Param, string Material)[] DefaultMaterials =
    {
        ("SB Plate Material", "MH SB Plastic White"),
        ("SB Device Material", "MH SB Plastic White"),
        ("SB Accent Material", "MH SB Plastic Black"),
        ("SB Indicator Material", "MH SB Indicator Red"),
    };

    /// <summary>Materials of the first 3D plate. They have no render appearance (dark grey in Realistic views).</summary>
    private static readonly HashSet<string> OldMaterials = new(StringComparer.OrdinalIgnoreCase)
    {
        "MH SB White", "MH SB Black", "MH SB Red"
    };

    /// <summary>
    /// After reloading the family: a reload keeps the project's type values, so board types still point
    /// at the old materials and the old version number. Re-point every board type that still uses the old
    /// (or no) materials to the family's new ones, and stamp the current 3D version. Materials a user chose
    /// themselves are left alone. Call inside a transaction.
    /// </summary>
    public static void UpgradeBoardTypes(Document doc, int version)
    {
        var materials = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var versionName = Env.Settings.Parameters.Version3D;

        foreach (var symbol in SymbolsOf(doc, BuiltInCategory.OST_ElectricalFixtures, Env.Settings.Families.Board.FamilyName))
        {
            foreach (var (param, name) in DefaultMaterials)
            {
                var p = symbol.LookupParameter(param);
                if (p == null || p.IsReadOnly || p.StorageType != StorageType.ElementId) continue;
                var current = doc.GetElement(p.AsElementId()) as Material;
                if (current != null && !OldMaterials.Contains(current.Name)) continue;
                if (materials.TryGetValue(name, out var m)) p.Set(m.Id);
            }
            var v = symbol.LookupParameter(versionName);
            if (v != null && !v.IsReadOnly && v.StorageType == StorageType.Integer && v.AsInteger() < version)
                v.Set(version);
        }
    }

    // ------------------------------------------------------------------------ tag

    /// <summary>The tag type to use: the one picked in the panel, else settings.families.tag.typeName.</summary>
    public static FamilySymbol GetTagSymbol(Document doc, string? preferredTypeName = null)
    {
        var fam = Env.Settings.Families.Tag;
        var wanted = new FamilyRef
        {
            FamilyName = fam.FamilyName,
            File = fam.File,
            TypeName = string.IsNullOrWhiteSpace(preferredTypeName) ? fam.TypeName : preferredTypeName!
        };
        return GetSymbol(doc, BuiltInCategory.OST_ElectricalFixtureTags, wanted, "tag");
    }

    /// <summary>Names of all types of the tag family in this project ("1 mm", "2 mm" ...).</summary>
    public static List<string> GetTagTypeNames(Document doc)
    {
        var famName = Env.Settings.Families.Tag.FamilyName;
        return SymbolsOf(doc, BuiltInCategory.OST_ElectricalFixtureTags, famName)
            .Select(s => s.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---------------------------------------------------------------------- core

    private static FamilySymbol GetSymbol(Document doc, BuiltInCategory category, FamilyRef fam, string what)
    {
        var symbols = SymbolsOf(doc, category, fam.FamilyName);

        if (symbols.Count == 0)
        {
            LoadFamilyFromDisk(doc, fam, what);
            symbols = SymbolsOf(doc, category, fam.FamilyName);
            if (symbols.Count == 0)
                throw new UserMessageException(
                    $"The {what} family \"{fam.FamilyName}\" could not be found after loading. " +
                    "Check the names in Data\\settings.json.");
        }

        // Prefer the configured type; otherwise take the first one rather than failing.
        var symbol = symbols.FirstOrDefault(s => string.Equals(s.Name, fam.TypeName, StringComparison.OrdinalIgnoreCase))
                     ?? symbols.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).First();

        if (!symbol.IsActive)
        {
            // A type must be activated before instances can be created from it.
            using var t = new Transaction(doc, "Activate " + what + " type");
            t.Start();
            symbol.Activate();
            t.Commit();
        }
        return symbol;
    }

    private static List<FamilySymbol> SymbolsOf(Document doc, BuiltInCategory category, string familyName) =>
        new FilteredElementCollector(doc)
            .OfCategory(category)
            .OfClass(typeof(FamilySymbol))
            .Cast<FamilySymbol>()
            .Where(s => string.Equals(s.FamilyName, familyName, StringComparison.OrdinalIgnoreCase))
            .ToList();

    private static void LoadFamilyFromDisk(Document doc, FamilyRef fam, string what)
    {
        var path = System.IO.Path.Combine(Env.FamilyDir, fam.File);
        if (!System.IO.File.Exists(path))
            throw new UserMessageException(
                $"The {what} family \"{fam.FamilyName}\" is not in this project and its file was not found:\n{path}\n\n" +
                "Put the .rfa in the add-in's Families folder, or load the family into the project yourself.");

        using var t = new Transaction(doc, "Load " + what + " family");
        t.Start();
        // LoadFamily returns false if loading failed (e.g. family saved in a newer Revit).
        bool ok = doc.LoadFamily(path, new SilentFamilyLoadOptions(), out Family? loaded);
        if (!ok && loaded == null)
        {
            t.RollBack();
            throw new UserMessageException(
                $"Revit could not load \"{fam.File}\". The family may have been saved in a newer Revit than this one.");
        }
        t.Commit();
    }

    /// <summary>Never prompts: if the family is already there we keep the project's copy and its values.</summary>
    private sealed class SilentFamilyLoadOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = false;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = false;
            return true;
        }
    }
}
