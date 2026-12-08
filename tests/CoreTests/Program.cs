using MH.SmartSwitchBoard.Core;

// Run with:  dotnet run --project tests/CoreTests [-- <folder for sample output>]
// Exit code 0 = all passed.

int failed = 0, passed = 0;

void Check(bool ok, string what)
{
    if (ok) { passed++; return; }
    failed++;
    Console.WriteLine("FAIL: " + what);
}
void Eq<T>(T actual, T expected, string what) =>
    Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{what} (expected {expected}, got {actual})");

string outDir = args.Length > 0 ? args[0] : Path.GetTempPath();
Directory.CreateDirectory(outDir);

// ---------------------------------------------------------------- Size table from the real Excel
var table = SizeTable.Embedded();
Eq(table.Sizes.Count, 12, "size table rows");
Eq(table.MaxModules, 24, "largest board");
var m8 = table.Find(8)!;                       // the sheet has "8M " with a trailing space
Eq(m8.WidthMm, 266.7, "8M width"); Eq(m8.HeightMm, 114.3, "8M height"); Eq(m8.DepthMm, 50.0, "8M depth");
Eq(table.Find(12)!.WidthMm, 215.9, "12M width"); Eq(table.Find(12)!.HeightMm, 165.1, "12M height");

// Pick(): smallest box that holds N modules.
(int need, int? box)[] picks =
{
    (1, 1), (2, 2), (3, 3), (4, 4), (5, 6), (6, 6), (7, 8), (8, 8), (9, 10), (10, 10),
    (11, 12), (12, 12), (13, 16), (16, 16), (17, 18), (18, 18), (19, 20), (20, 20),
    (21, 24), (23, 24), (24, 24), (25, null), (0, null), (-3, null)
};
foreach (var (need, box) in picks)
    Eq(table.Pick(need)?.Modules, box, $"Pick({need})");

// The same file on disk (what the add-in really reads) gives the same answer.
var xlsxOnDisk = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src",
    "MH.SmartSwitchBoard.Core", "Defaults", "Orbit_Switchboard_Dimensions.xlsx");
if (File.Exists(xlsxOnDisk))
    Eq(SizeTable.LoadXlsx(xlsxOnDisk).Sizes.Count, 12, "size table from file on disk");

// ---------------------------------------------------------------- Module maths (rules from the brief)
BoardCounts C(int s6 = 0, int s16 = 0, int s20 = 0, int k6 = 0, int k16 = 0, int k20 = 0, int r1 = 0, int r2 = 0) =>
    new() { Switch6 = s6, Switch16 = s16, Switch20 = s20, Socket6 = k6, Socket16 = k16, Socket20 = k20, Regulator1M = r1, Regulator2M = r2 };

Eq(ModuleCalculator.UsedModules(C(s6: 1)), 1, "1 switch = 1 module");
Eq(ModuleCalculator.UsedModules(C(k6: 1)), 2, "1 socket = 2 modules");
Eq(ModuleCalculator.UsedModules(C(s6: 2, k6: 1)), 4, "SB-02 of the sample schedule: 2 sw + 1 sk = 4");
Eq(ModuleCalculator.UsedModules(C(s6: 1, k6: 1)), 3, "SB-03: 1 sw + 1 sk = 3");
Eq(ModuleCalculator.UsedModules(C(s6: 4, s16: 1, s20: 2, k6: 1, k16: 1)), 11, "SB-04: 7 sw + 2 sk = 11");
Eq(ModuleCalculator.UsedModules(C(r1: 1, r2: 1)), 3, "regulators 1M + 2M");

var ev = ModuleCalculator.Evaluate(C(s6: 4, s16: 1, s20: 2, k6: 1, k16: 1), table);
Check(ev.IsValid, "SB-04 evaluates"); Eq(ev.Size!.Modules, 12, "SB-04 box"); Eq(ev.Blank, 1, "SB-04 blank slots");
ev = ModuleCalculator.Evaluate(C(s6: 5, k6: 2), table);   // the sample schedule shows 8M here; the rules give 9 -> 10M
Eq(ev.Used, 9, "SB-01 used"); Eq(ev.Size!.Modules, 10, "SB-01 box (9 used rounds up to 10M)");
ev = ModuleCalculator.Evaluate(C(), table);
Check(!ev.IsValid && ev.Error != null, "empty board is rejected");
ev = ModuleCalculator.Evaluate(C(k6: 13), table);          // 26 modules
Check(!ev.IsValid && ev.Error != null && ev.Error.Contains("24M"), "oversize board is rejected");
ev = ModuleCalculator.Evaluate(C(s6: 3), table, reserveModules: 1);
Eq(ev.Size!.Modules, 4, "3 used + 1 reserved -> 4M"); Eq(ev.Blank, 1, "reserve shows up as blank slot");

// ---------------------------------------------------------------- IDs
Eq(BoardIds.Format(1), "SB-01", "format 1"); Eq(BoardIds.Format(12), "SB-12", "format 12"); Eq(BoardIds.Format(100), "SB-100", "format 100");
Eq(BoardIds.Next(Array.Empty<string?>()), "SB-01", "first ID");
Eq(BoardIds.Next(new string?[] { "SB-01", "SB-02", "SB-05" }), "SB-06", "continues after highest");
Eq(BoardIds.Next(new string?[] { "sb-09", "", null, "junk", "SB-x1", "DB-40" }), "SB-10", "ignores junk, case-insensitive");
Eq(BoardIds.Next(new string?[] { "SB-99" }), "SB-100", "rolls over to 3 digits");
Eq(string.Join(",", BoardIds.Duplicates(new string?[] { "SB-01", "sb-01", "SB-02", null, "" })), "SB-01", "duplicate detection");
var sorted = new[] { "SB-10", "SB-2", "SB-1" }.OrderBy(x => x, Comparer<string>.Create(BoardIds.NaturalCompare)).ToArray();
Eq(string.Join(",", sorted), "SB-1,SB-2,SB-10", "natural sort");

// ---------------------------------------------------------------- Settings + catalog
var settings = AppSettings.Embedded();
Eq(settings.Families.Board.FamilyName, "MH_Smart_Switch_Board", "board family name");
Eq(settings.Families.Tag.TypeName, "2 mm", "default tag type");
Eq(settings.Parameters.Switch16, "16A Switches", "param name");
Eq(settings.Parameters.Height, "height", "height param is lower case in the family");
Eq(settings.Placement.DefaultHeightMm, 1200.0, "default height");
Check(settings.Placement.ModuleIsBoardSize, "module param shows board size by default");
Check(!settings.Tags.KeepLeaderDefault, "leader off by default");
var loaded = AppSettings.Load(Path.Combine(outDir, "does-not-exist.json"), out var w1);
Check(w1 == null && loaded.Schedule.Name == "Switch Board Schedule", "missing settings file falls back silently");
var bad = Path.Combine(outDir, "bad-settings.json"); File.WriteAllText(bad, "{ not json");
loaded = AppSettings.Load(bad, out var w2);
Check(w2 != null && loaded.Placement.IdPrefix == "SB-", "broken settings file falls back with a warning");
var partial = AppSettings.FromJson("{ \"placement\": { \"defaultHeightMm\": 1500 } // comment\n }");
Eq(partial.Placement.DefaultHeightMm, 1500.0, "partial file overrides one value"); Eq(partial.Placement.IdPrefix, "SB-", "...and keeps the rest");

var catalog = BomCatalog.Embedded();
Eq(catalog.Switches.Count, 3, "3 switch ratings"); Eq(catalog.Sockets.Count, 3, "3 socket ratings"); Eq(catalog.Regulators.Count, 2, "2 regulator sizes");

// ---------------------------------------------------------------- BOM from a sample set of boards
BoardRecord Rec(string id, BoardCounts c)
{
    var sz = ModuleCalculator.Evaluate(c, table);
    return new BoardRecord { Id = id, Level = "L1", HeightMm = 1200, Counts = c, UsedModules = sz.Used, Size = sz.Size };
}
var boards = new List<BoardRecord>
{
    Rec("SB-01", C(s6: 5, k6: 2)),                                   // 9  -> 10M
    Rec("SB-02", C(s6: 2, k6: 1)),                                   // 4  -> 4M
    Rec("SB-03", C(s6: 1, k6: 1)),                                   // 3  -> 3M
    Rec("SB-04", C(s6: 4, s16: 1, s20: 2, k6: 1, k16: 1)),           // 11 -> 12M
    Rec("SB-05", C(s6: 1, k6: 1)),                                   // 3  -> 3M
    Rec("SB-06", C(s16: 1, k16: 1, r2: 1)),                          // 5  -> 6M
};
var rows = BomBuilder.Build(boards, catalog);

int Qty(string code) => rows.Single(r => r.Code == code).Qty;
// 6A switches: 5+2+1+4+1 = 13   6A sockets: 2+1+1+1+1 = 6   (SB-06 only has 16A devices)
Eq(Qty("SW-6A"), 13, "total 6A switches"); Eq(Qty("SW-16A"), 2, "total 16A switches"); Eq(Qty("SW-20A"), 2, "total 20A switches");
Eq(Qty("SK-6A"), 6, "total 6A sockets"); Eq(Qty("SK-16A"), 2, "total 16A sockets");
Check(rows.All(r => r.Code != "SK-20A"), "zero-quantity rows hidden");
Eq(Qty("RG-2M"), 1, "regulator row appears when used");
Eq(Qty("GB-3M"), 2, "two 3M boxes"); Eq(Qty("GB-10M"), 1, "one 10M box");
Eq(rows.Single(r => r.Code == "GB-3M").Remarks, "SB-03, SB-05", "GI box remarks list board IDs");
Eq(rows.Single(r => r.Code == "CP-3M").Remarks, "for SB-03, SB-05", "cover plate remarks");
Eq(rows.Single(r => r.Code == "GB-3M").Width, 114.3, "GI box width comes from the Excel table");
Eq(rows.Single(r => r.Code == "GB-3M").Depth, 50.0, "GI box depth");
Check(rows.Single(r => r.Code == "GB-12M").Description.Contains("215.9 x 165.1 x 50 mm"), "box description has dimensions");
// blanks: (10-9)+(4-4)+(3-3)+(12-11)+(3-3)+(6-5) = 3
Eq(Qty("BP-1M"), 3, "blank plates fill the empty slots");
// order: switches, sockets, regulators, GI boxes, cover plates, blank plate last
Eq(rows[0].Code, "SW-6A", "first row"); Eq(rows[^1].Code, "BP-1M", "last row");
Check(rows.TakeWhile(r => r.Category == "Switch").Count() == 3, "switch rows first");

Console.WriteLine();
foreach (var r in rows)
    Console.WriteLine($"{r.Category,-9} {r.Code,-7} qty={r.Qty,-3} W={r.Width?.ToString() ?? "-",-6} {r.Remarks}");

// ---------------------------------------------------------------- xlsx write -> (checked externally with openpyxl)
var report = new BomReport
{
    ProjectName = "Test Project & Co <A>", ProjectNumber = "P-001", Date = new DateTime(2026, 10, 30),
    Rows = rows, Boards = boards, Warnings = new[] { "SB-09 could not be sized (26 modules)." }
};
var xlsxOut = Path.Combine(outDir, "sample_bom.xlsx");
BomWorkbookWriter.Write(xlsxOut, report);
Check(File.Exists(xlsxOut) && new FileInfo(xlsxOut).Length > 2000, "BOM workbook written");

// and it must read back with our own reader
using (var fs = File.OpenRead(xlsxOut))
{
    var back = XlsxReader.ReadFirstSheet(fs);
    Check(back.Count > 5, "BOM sheet reads back");
    Check(back[0][0].StartsWith("BILL OF MATERIALS"), "title cell reads back");
}

Console.WriteLine($"\n{passed} checks passed, {failed} failed.");
return failed == 0 ? 0 : 1;
