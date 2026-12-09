# MH Smart Switch Board — Revit 2027 add-in

Places wall-hosted switch boards from a pop-up, sizes them from the Orbit Excel table, tags and dimensions them,
creates the **Switch Board Schedule** and exports the **BOM to Excel**.

> **Status:** builds and runs in Revit 2027. Placing boards on the clicked wall face, tags, and dimensions on
> visible boards have been checked in Revit. The live-dimension placement mode (**Place Board**) was added after
> that check and still needs a run in Revit. The logic (module maths, size table, IDs, Excel read/write, BOM) is
> covered by 91 automated checks. See [First run checklist](#6-first-run-checklist).

---

## 1. Install (for teammates)

1. Unzip `MH.SmartSwitchBoard_<version>.zip`.
2. Close Revit. Double-click **Install.cmd**.
3. Start Revit 2027. When Revit asks about the add-in, choose **Always Load**.
4. A **MH Switchboard** tab appears. Click **Open Panel** for the side panel.

Installs for the current Windows user only (no admin rights). Re-running Install.cmd upgrades it and **keeps your
edited settings** in `Data\`. **Uninstall.cmd** removes it. If you built the optional Setup.exe, it does the same.

**Manual install (Plan B)** if the bundle is not picked up: copy the contents of
`MH.SmartSwitchBoard.bundle\Contents` to a folder of your choice, open `MH.SmartSwitchBoard.addin` in Notepad,
change `<Assembly>` to the full path of `MH.SmartSwitchBoard.dll`, and put the `.addin` in
`%AppData%\Autodesk\Revit\Addins\2027\`.

If Windows blocks the DLL (downloaded zip): right-click the zip → Properties → **Unblock** *before* unzipping
(Install.cmd also tries to do this).

## 2. Using it

| Button | What it does |
|---|---|
| **Place Board** | Revit's own placement tool runs: as you move along a wall it shows **live distances to the walls on both sides**, snaps, and uses the face under the cursor (**Space** flips the side). Click to place; the pop-up opens beside the click for switches and sockets per 6 / 16 / 20 A, optional regulators and height, with a live *modules used → board size* line. **Save board** writes the values, **Cancel** removes the board. Repeats until **Esc**. To edit a placed board use **Edit Board** or double-click it in the panel list. (`"liveDimensions": false` in settings.json switches to the older click mode, where clicking a placed board edits it.) |
| **Edit Board** | Edit the selected board (or pick one). Also: double-click a row in the panel list. |
| **Assign Tags** | Active view (plan / section / elevation): tags every board that has no tag yet, using type "2 mm". Panel has the tag-type list and **Keep leader** (off by default). Plan: tag on the room side; elevation: just below the board. |
| **Assign Dimensions** | Separate button, as requested. Plan: chain along the wall (wall end → boards → wall end). Section / elevation: height above the level. Running it again replaces its own dimensions (they carry the comment `MH_SB_AUTO_DIM`); your own dimensions are never touched. |
| **Create Schedule** | "Switch Board Schedule": ID · Modules · Switches 6/16/20 A · Sockets 6/16/20 A · Height. Live (updates by itself). If it already exists you can open it or recreate it, never a duplicate. |
| **Export BOM** | Whole project → Excel (A4 landscape, print-ready): switches, sockets, GI boxes, cover plates, blank plates. Warns about boards that could not be sized. |
| **Update 3D** | 3D views show each board's real plate in white plastic: a rounded plate with a module frame for every device, tilted rocker switches (red indicator on 16/20 A), 5-pin 6 A and 3-pin 16/20 A sockets, regulator knobs with speed marks and blank plates, in the order and rows the counts give. Plans, sections and elevations keep the green symbol. New and edited boards update by themselves, and Place / Edit also upgrade an older project's family automatically (`model3D.autoUpgrade`); this button upgrades a whole project at once (it reloads the family when the project's copy is older than the add-in's, keeping every board's values, and switches the boards to the new materials) and refreshes all boards, e.g. after changing `model3D.order`. |
| panel → **Fix IDs** | After copy/paste two boards can share an ID. This renumbers the later one (you confirm the list first). |

![3D plate in Revit (Realistic view): 12M board with switches, regulator and 16 A sockets](docs/3d-plate.png)

![24M board with every device type](docs/3d-plate-24m.png)

**Rules built in**

- 1 switch = 1 module, 1 socket = 2 modules. Boards needing more than 24 modules are refused (largest in the table).
- Board size = smallest module count in the Excel table that holds the modules used (plus `reserveModules`).
  Its width/height are written to the family's `width` / `height`.
- IDs are `SB-01`, `SB-02`, … continuing from the highest number in the project.
- Blank plates in the BOM = board size − modules used, summed over all boards.
- 3D plate rows come from the plate height in the Orbit table: 12M = 2 x 6, 16M = 2 x 8, 18M = 3 x 6,
  20M = 2 x 10, 24M = 3 x 8, smaller boards one row. Devices fill left to right, top row first; a socket or
  2-module regulator is never split over two rows; spare positions get blank plates.

## 3. Settings you can change (no rebuild, no Revit restart)

Click **Data folder** in the panel, edit with Notepad, save — applies on the next button click. A broken file
never stops the add-in: it falls back to built-in defaults and tells you.

| File | Controls |
|---|---|
| `settings.json` | Family / type names, **shared-parameter names**, 3D plate on/off and device order (`model3D`), default height (1200 mm) and height chips, ID prefix and digits, reserve modules, what the *Module* parameter shows (`BoardSize` or `UsedModules`), flip facing, tag offset, dimension side and offsets, schedule name / columns, BOM options. Every key is commented. |
| `bom_catalog.json` | BOM wording: item codes (SW-6A…, SK-16A…, GB-10M, CP-10M, BP-1M), descriptions, units, remarks. |
| `Orbit_Switchboard_Dimensions.xlsx` | The board size table. Replace with an updated sheet of the same layout and it is used at once. |

## 4. Build from source

Needs the **.NET 10 SDK** and internet access once (NuGet downloads the Revit API reference packages).

```
build.cmd        (double-click; it runs build.ps1)
```

This runs the logic tests, builds, assembles the bundle and writes `dist\MH.SmartSwitchBoard_<version>.zip`
(plus a Setup.exe if Inno Setup is installed). Change the version in the first lines of `build.ps1`.
In Visual Studio 2022 17.14+ open `MH.SmartSwitchBoard.sln`; the GitHub workflow in `.github\workflows` does the
same build on every push.

If the build fails, the window stays open, lists the error lines, and saves everything to `build-log.txt` next to
`build.cmd`. Send me that file (or the first few `error CS…` lines) — they point at the exact line to fix.

## 5. Where things live (if you want to change something)

```
src/MH.SmartSwitchBoard.Core        pure logic, no Revit: tested, safe to edit
  Logic/ModuleCalculator.cs           modules → board size, error messages
  Logic/SizeTable.cs                  reads the Orbit Excel
  Logic/BoardIds.cs                   SB-01 numbering, duplicates
  Logic/SlotLayout.cs                 counts -> which device sits in which plate position (3D)
  Bom/*                               BOM lines + the Excel layout
  Xlsx/*                              small built-in .xlsx reader / writer (no Excel needed)
  Config/AppSettings.cs               every setting and its default
  Defaults/*                          the three data files (copied to Data\ on build)

src/MH.SmartSwitchBoard             Revit layer
  App.cs                              ribbon, side panel, events
  Services/PlaceBoardAction.cs        click wall → pop-up → place / edit
  Services/BoardModel.cs              read / write a board's parameters
  Services/TagAction.cs  DimensionAction.cs  ScheduleAction.cs  BomAction.cs  FixIdsAction.cs
  Services/ActionBridge.cs            panel buttons → Revit (ExternalEvent), one button→action table
  UI/BoardDialog.xaml                 the pop-up        UI/DockPane.xaml   the side panel
  UI/Theme.xaml                       colours and button styles for both
  Services/Update3DAction.cs          upgrade old projects to the 3D family, refresh all plates
  Content/Families/*.rfa              the two families, loaded into a project when missing

tools/FamilyBuilder                 how the 3D plate was built into the board family (see its README)
```

Why the panel talks to Revit through `ActionBridge`: Revit only lets add-ins change the model from inside its own
command context. A modeless panel is outside it, so a click queues a request and Revit runs it a moment later.

## 6. First run checklist

Things I could not test without Revit, and decisions I made where your files left room:

1. **Parameter names** are taken from your screenshots (`ID`, `Module`, `width`, `height`, `6A Switches` …). If a
   name differs, you get a message naming it — fix it in `settings.json`.
2. **Board faces the wrong way?** Set `"flipFacing": true`.
3. **Module parameter** shows the *board size* (e.g. 9 used → 10). Set `"moduleParameterShows": "UsedModules"`
   if the tag / schedule should show modules actually used.
4. **Dimensions**: when the family has no "Center" reference planes, the add-in dimensions to the board face nearest its insertion point. Wall-end references and the "behind the wall" side follow your sample image but are the part most
   likely to need a tweak (`planSide`, offsets).
5. **Height default** 1200 mm (you asked for a sensible default); chips 300 / 450 / 900 / 1200 / 1400.
6. **Regulators** (1M / 2M) are an optional extra in the pop-up and BOM; leave at 0 if unused. The schedule hides them
   unless `includeRegulators` is true.
7. **Differences between your samples and your written rules** — I followed the written rules and the Excel table:
   the sample schedule shows 8 modules where the rules give a 10-module board; some sample BOM box sizes differ
   from the Excel table; a "1 module" wording for sockets in the samples conflicts with "1 socket = 2 modules"
   (I used 2). Tell me if a sample is the intended behaviour and I will change the rule.
8. Zeros show as **0** in the Revit schedule (Revit cannot display "–" for numbers without a calculated field).
9. The two families were saved in **Revit 2027**; they will not load into older versions.
10. Boards are found by **family name**. Boards placed from a differently named copy of the family are ignored.

## 7. Troubleshooting

- **No tab in Revit** → check `%AppData%\Autodesk\ApplicationPlugins\MH.SmartSwitchBoard.bundle` exists; try
  Plan B. Errors are written to `%LocalAppData%\MH.SmartSwitchBoard\log.txt`.
- **"Parameter … could not be written"** → name mismatch or the parameter is read-only (see checklist 1).
- **BOM won't save** → the file is open in Excel; close it.
- **Schedule column missing** → the message names the parameter that was not found on the family.
