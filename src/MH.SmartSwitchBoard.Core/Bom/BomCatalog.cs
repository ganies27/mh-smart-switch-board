using System.Text.Json;

namespace MH.SmartSwitchBoard.Core;

/// <summary>One catalog line. Code / Description / Remarks may contain {placeholders}.</summary>
public sealed class CatalogItem
{
    public int Rating { get; set; }          // switches & sockets: 6 / 16 / 20
    public int Modules { get; set; }         // regulators: 1 / 2
    public string Category { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string Unit { get; set; } = "Nos.";
    public string Remarks { get; set; } = "";
    public string RemarksPrefix { get; set; } = "";
}

/// <summary>Item codes and wording for the BOM, loaded from Data\bom_catalog.json.</summary>
public sealed class BomCatalog
{
    public List<CatalogItem> Switches { get; set; } = new();
    public List<CatalogItem> Sockets { get; set; } = new();
    public List<CatalogItem> Regulators { get; set; } = new();
    public CatalogItem GiBox { get; set; } = new();
    public CatalogItem CoverPlate { get; set; } = new();
    public CatalogItem BlankPlate { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static BomCatalog FromJson(string json) =>
        JsonSerializer.Deserialize<BomCatalog>(json, JsonOptions) ?? new BomCatalog();

    public static BomCatalog Embedded() => FromJson(EmbeddedResources.ReadText("Defaults.bom_catalog.json"));

    public static BomCatalog Load(string? path, out string? warning)
    {
        warning = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Embedded();
        try
        {
            return FromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            warning = $"bom_catalog.json could not be read ({ex.Message}). Built-in wording is used instead.";
            return Embedded();
        }
    }

    /// <summary>Replace {name} placeholders. Unknown placeholders are left as they are.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values)
    {
        var s = template ?? "";
        foreach (var kv in values) s = s.Replace("{" + kv.Key + "}", kv.Value);
        return s;
    }
}
