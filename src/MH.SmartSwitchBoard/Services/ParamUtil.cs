using Autodesk.Revit.DB;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Small helpers for reading/writing parameters by name.
/// Revit stores every length in decimal feet internally, whatever the project units are,
/// so millimetres from the Excel sheet must be converted before they are written.
/// </summary>
internal static class ParamUtil
{
    public static double MmToFeet(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
    public static double FeetToMm(double feet) => UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters);

    /// <summary>
    /// Find a parameter by its display name. Exact match first (LookupParameter is case-sensitive),
    /// then a trimmed, case-insensitive scan, so "Height" vs "height" typos do not break things.
    /// </summary>
    public static Parameter? Find(Element element, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        var p = element.LookupParameter(name);
        if (p != null) return p;

        var wanted = name.Trim();
        foreach (Parameter candidate in element.Parameters)
        {
            var n = candidate.Definition?.Name;
            if (n != null && string.Equals(n.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    public static string GetString(Element element, string name)
    {
        var p = Find(element, name);
        if (p == null) return "";
        return p.StorageType == StorageType.String ? (p.AsString() ?? "") : (p.AsValueString() ?? "");
    }

    public static int GetInt(Element element, string name)
    {
        var p = Find(element, name);
        if (p == null) return 0;
        return p.StorageType switch
        {
            StorageType.Integer => p.AsInteger(),
            StorageType.Double => (int)Math.Round(p.AsDouble()),
            StorageType.String => int.TryParse(p.AsString(), out var v) ? v : 0,
            _ => 0
        };
    }

    /// <summary>
    /// Write a whole number into a parameter, whatever numeric type the family used
    /// (Integer, Number or Text). Returns false if it is missing or read-only.
    /// </summary>
    public static bool SetInt(Element element, string name, int value)
    {
        var p = Find(element, name);
        if (p == null || p.IsReadOnly) return false;
        switch (p.StorageType)
        {
            case StorageType.Integer: return p.Set(value);
            case StorageType.Double: return p.Set((double)value);
            case StorageType.String: return p.Set(value.ToString());
            default: return false;
        }
    }

    public static bool SetString(Element element, string name, string value)
    {
        var p = Find(element, name);
        if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) return false;
        return p.Set(value);
    }

    /// <summary>Write a length given in millimetres (converted to feet).</summary>
    public static bool SetLengthMm(Element element, string name, double mm)
    {
        var p = Find(element, name);
        if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) return false;
        return p.Set(MmToFeet(mm));
    }

    public static bool SetLengthMm(Parameter? p, double mm)
    {
        if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) return false;
        return p.Set(MmToFeet(mm));
    }
}
