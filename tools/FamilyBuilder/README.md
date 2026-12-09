# Family builder (3D plate)

`build_3d_family.py` adds the realistic 3D plate to `MH_Smart_Switch_Board.rfa`. It is run once inside
Revit (pyRevit or the Revit MCP connection) and the resulting .rfa is committed to
`src/MH.SmartSwitchBoard/Content/Families/`. You only need it again to change the 3D shapes.

## How the family works

```
MH_Smart_Switch_Board            board family (your parameters kept)
 ├─ SB Columns, SB Rows          grid of the plate, written by the add-in
 ├─ SB Slot 01 … SB Slot 24      what sits in each module position, written by the add-in
 ├─ SB Module Pitch / Row Pitch  spacing of the positions (type parameters)
 ├─ SB 3D Version                plate version (2); "Update 3D" reloads families older than the add-in's
 ├─ white cover (3D only)        three steps, the back one 1 mm bigger than the green box (hides it
 │                               in 3D), the front ones smaller: reads as a rounded plate edge
 └─ 24 × MH_SB_Slot              one per position; "SB Index" = 1 … 24
       │  works out its own column/row from Index, Columns and Rows (Revit formulas)
       │  and moves its reference plane "SB Position X" there
       └─ MH_SB_Device           locked to that plane, raised by "SB Pos Z";
                                 shows one shape for its code; every solid is 3D-only
```

Slot codes (also in `src/MH.SmartSwitchBoard.Core/Logic/SlotLayout.cs`):

| Code | Shows | Code | Shows |
|---|---|---|---|
| 0 | nothing (outside the board, or right half of a 2-module device) | 5 | 6 A socket (2 modules) |
| 1 | blank plate | 6 | 16 A socket (2 modules) |
| 2 | 6 A switch | 7 | 20 A socket (2 modules) |
| 3 | 16 A switch (red indicator) | 8 | 1-module regulator |
| 4 | 20 A switch (red indicator) | 9 | 2-module regulator |

**3D only:** in the family editor every device solid has *Visibility Settings → Plan/RCP, Front/Back,
Left/Right* unticked. Revit then draws it only in 3D views, so plans, sections and elevations show the
board exactly as before.

**Why slots instead of arrays:** a Revit array needs a count of at least 2, repeats only one family, and
gets messy across rows. A fixed set of positions, each told what to show by a number, handles any mix of
devices in any order.

## Files

- `build_3d_family.py`: the builder. Set `BOARD_IN` (the original box-only family, in git history at
  commit 8deaa6a) and `OUT_DIR`, then run `run("all")` inside Revit.
- `nested/MH_SB_Device.rfa`, `nested/MH_SB_Slot.rfa`: the two nested families on their own, for
  editing shapes by hand. After editing, load the slot family into the board family again
  (or rerun the builder).

## What the devices look like (version 2)

Modelled on Indian modular plates (Anchor Roma, Legrand Myrius, GM style):

- every module sits in its own raised frame, and the frames touch, so the plate shows a neat module grid;
- switches: a rocker surround with a tilted rocker (top end proud); 16 A and 20 A have a red indicator;
- 6 A socket: square module with a raised rim and a 5-pin hole pattern; 16 A / 20 A: 3 big pin holes;
- regulators: stepped round knob with a pointer and speed marks (1-module and 2-module versions);
- blank: plain raised cover.

## Changing the look

The shapes are extrusions in `build_device()`; sizes are in millimetres, the module pitch is 25 mm and
the row pitch 52 mm. Plate and device colours are the type parameters *SB Plate / Device / Accent /
Indicator Material* on the board family, so a project can change them without editing the family.

Materials need a render appearance, or Realistic views draw them dark grey; the builder gives each a
"Generic" appearance with its colour and gloss. A material that already exists in a project wins over the
family's when the family is reloaded. So if you change the materials, give them new names, raise
`VERSION_3D` in the builder and `BoardModel.Current3DVersion` in the add-in, and add the new names to
`BoardFamily.DefaultMaterials` (the old ones to `OldMaterials`). "Update 3D" then switches projects over.
