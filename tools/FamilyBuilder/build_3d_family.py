# encoding: utf-8
"""
Builds the realistic 3D plate into the switch board family. This is the exact procedure that produced
src/MH.SmartSwitchBoard/Content/Families/MH_Smart_Switch_Board.rfa (Revit 2027.3, Dec 2026).

Run inside Revit through pyRevit (or the Revit MCP connection) with any project open. The open
project is not touched: two new families are created and an upgraded copy of the board is saved
in OUT_DIR. Then copy OUT_DIR/MH_Smart_Switch_Board.rfa into Content/Families.

    run("all")       or step by step: run("device"), run("slot"), run("board")

Lessons learned while building it (worth knowing if you edit this):
  * Revit stops on any warning dialog (e.g. "Extrusion is too thin") and the script then waits for a
    click. Every transaction here uses a failures preprocessor that deletes warnings and rolls back
    on errors, and no solid is thinner than 1.5 mm.
  * Facing the board from the room, the viewer's RIGHT is family -X. Columns run that way and
    2-module devices extend that way.
  * Inside a wall-hosted family, only constraints tied to the wall-face plane ("Back") follow the
    real wall thickness in a project. The device face is therefore a reference plane locked 28 mm
    from "Back" (green box: 25 mm proud + 3 mm), not chained from other geometry.
  * A solid cannot be hidden in 3D only, so the green box is covered in 3D by a slightly bigger
    white 3D-only solid instead.
"""
from pyrevit import HOST_APP
from Autodesk.Revit.DB import *
import os, math

app = HOST_APP.app
FT = 304.8

TEMPLATE = os.path.join(app.FamilyTemplatePath, "English", "Metric Generic Model.rft")
BOARD_IN = r"C:\path\to\MH_Smart_Switch_Board.rfa"          # the original (box-only) family
OUT_DIR = r"C:\path\to\family_build"

PITCH, ROW_PITCH = 25.0, 52.0      # mm between module positions / rows
BOX = {"x0": 67.85, "x1": 182.15, "z0": -57.15, "z1": 57.15, "front_y": 100.0, "center_x": 125.0}
RIGHT = -1.0                        # family X sign of the viewer's right-hand side

MATERIALS = {"SB Plate Material": ("MH SB White", (246, 246, 243)),
             "SB Device Material": ("MH SB White", (246, 246, 243)),
             "SB Accent Material": ("MH SB Black", (30, 30, 30)),
             "SB Indicator Material": ("MH SB Red", (205, 35, 35))}


def mm(v):
    return v / FT


class Quiet(IFailuresPreprocessor):
    """Deletes warnings so no dialog appears; rolls back on errors."""
    messages = []

    def PreprocessFailures(self, fa):
        for f in fa.GetFailureMessages():
            Quiet.messages.append(f.GetDescriptionText())
            if f.GetSeverity() == FailureSeverity.Warning:
                fa.DeleteWarning(f)
            else:
                return FailureProcessingResult.ProceedWithRollBack
        return FailureProcessingResult.Continue


def tx(doc, name):
    t = Transaction(doc, name)
    o = t.GetFailureHandlingOptions()
    o.SetFailuresPreprocessor(Quiet())
    o.SetClearAfterRollback(True)
    o.SetForcedModalHandling(False)
    t.SetFailureHandlingOptions(o)
    t.Start()
    return t


def add_param(fm, name, spec, instance, group):
    e = fm.get_Parameter(name)
    return e if e is not None else fm.AddParameter(name, group, spec, instance)


def material(doc, name, rgb):
    for m in FilteredElementCollector(doc).OfClass(Material):
        if m.Name == name:
            return m.Id
    mid = Material.Create(doc, name)
    doc.GetElement(mid).Color = Color(rgb[0], rgb[1], rgb[2])
    return mid


def three_d_only(element):
    vis = FamilyElementVisibility(FamilyElementVisibilityType.Model)
    vis.IsShownInTopBottom = False     # "Plan/RCP" in the Visibility Settings dialog
    vis.IsShownInFrontBack = False
    vis.IsShownInLeftRight = False
    element.SetVisibility(vis)


def rect(cx, cz, w, h, y=0.0):
    pts = [XYZ(mm(cx - w / 2.0), mm(y), mm(cz - h / 2.0)), XYZ(mm(cx + w / 2.0), mm(y), mm(cz - h / 2.0)),
           XYZ(mm(cx + w / 2.0), mm(y), mm(cz + h / 2.0)), XYZ(mm(cx - w / 2.0), mm(y), mm(cz + h / 2.0))]
    arr = CurveArray()
    for i in range(4):
        arr.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]))
    return arr


def circle(cx, cz, r):
    c = XYZ(mm(cx), 0, mm(cz))
    arr = CurveArray()
    arr.Append(Arc.Create(c, mm(r), 0.0, math.pi, XYZ.BasisX, XYZ.BasisZ))
    arr.Append(Arc.Create(c, mm(r), math.pi, 2 * math.pi, XYZ.BasisX, XYZ.BasisZ))
    return arr


def planar_faces(ext, view):
    opt = Options()
    opt.ComputeReferences = True
    opt.View = view
    res = {}
    for g in ext.get_Geometry(opt):
        if isinstance(g, Solid):
            for f in g.Faces:
                if isinstance(f, PlanarFace):
                    n = f.FaceNormal
                    res[(round(n.X), round(n.Y), round(n.Z))] = f.Reference
    return res


def save_as(doc, path):
    o = SaveAsOptions()
    o.OverwriteExistingFile = True
    doc.SaveAs(path, o)
    print("saved", path)


# ------------------------------------------------------------------------------- device
def build_device():
    fdoc = app.NewFamilyDocument(TEMPLATE)
    try:
        fm = fdoc.FamilyManager
        t = tx(fdoc, "params")
        fdoc.OwnerFamily.FamilyCategory = Category.GetCategory(fdoc, BuiltInCategory.OST_ElectricalFixtures)
        fdoc.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_WORK_PLANE_BASED).Set(1)
        if fm.CurrentType is None:
            fm.NewType("Default")
        code = add_param(fm, "SB Code", SpecTypeId.Int.Integer, True, GroupTypeId.Data)
        fm.Set(code, 1)
        vp = {}
        for n, f in [("SB Show 1M Cap", "or(SB Code = 1, and(SB Code > 1, SB Code < 5), SB Code = 8)"),
                     ("SB Show 2M Cap", "or(and(SB Code > 4, SB Code < 8), SB Code = 9)"),
                     ("SB Show Rocker", "and(SB Code > 1, SB Code < 5)"),
                     ("SB Show Indicator", "or(SB Code = 3, SB Code = 4)"),
                     ("SB Show Socket 6A", "SB Code = 5"),
                     ("SB Show Socket 16A", "or(SB Code = 6, SB Code = 7)"),
                     ("SB Show Reg 1M", "SB Code = 8"),
                     ("SB Show Reg 2M", "SB Code = 9")]:
            p = add_param(fm, n, SpecTypeId.Boolean.YesNo, True, GroupTypeId.Graphics)
            fm.SetFormula(p, f)
            vp[n] = p
        mats = {}
        for n in ("SB Device Material", "SB Accent Material", "SB Indicator Material"):
            p = add_param(fm, n, SpecTypeId.Reference.Material, False, GroupTypeId.Materials)
            fm.Set(p, material(fdoc, *MATERIALS[n]))
            mats[n] = p
        t.Commit()

        t = tx(fdoc, "solids")
        plane = SketchPlane.Create(fdoc, Plane.CreateByNormalAndOrigin(XYZ.BasisY, XYZ.Zero))
        made = []

        def solid(loop, d0, d1, vis_name, mat_name):
            prof = CurveArrArray()
            prof.Append(loop)
            e = fdoc.FamilyCreate.NewExtrusion(True, prof, plane, mm(d1))
            e.StartOffset = mm(d0)
            made.append((e, vis_name, mat_name))

        half = RIGHT * PITCH / 2.0          # centre of a 2-module device relative to its first slot
        w1, h = PITCH - 1.0, 44.0
        D, A, R = "SB Device Material", "SB Accent Material", "SB Indicator Material"
        solid(rect(0, 0, w1, h), 0, 3, "SB Show 1M Cap", D)                      # module fronts
        solid(rect(half, 0, 2 * PITCH - 1.0, h), 0, 3, "SB Show 2M Cap", D)
        solid(rect(0, 0, w1 - 7, 30), 3, 5.5, "SB Show Rocker", D)               # rocker switch
        solid(rect(0, 7, w1 - 7, 16), 4.0, 6.5, "SB Show Rocker", D)
        solid(circle(0, 11, 1.8), 5.5, 7.0, "SB Show Indicator", R)              # 16/20 A indicator
        solid(circle(half, 0, 16), 3, 5, "SB Show Socket 6A", D)                 # 6 A 3-pin socket
        solid(circle(half, 7, 2.6), 3.8, 5.4, "SB Show Socket 6A", A)
        solid(circle(half - 8.5, -4.5, 2.0), 3.8, 5.4, "SB Show Socket 6A", A)
        solid(circle(half + 8.5, -4.5, 2.0), 3.8, 5.4, "SB Show Socket 6A", A)
        solid(circle(half, 0, 19.5), 3, 5, "SB Show Socket 16A", D)              # 16/20 A socket
        solid(circle(half, 8.5, 3.6), 3.8, 5.4, "SB Show Socket 16A", A)
        solid(circle(half - 11, -5.5, 2.9), 3.8, 5.4, "SB Show Socket 16A", A)
        solid(circle(half + 11, -5.5, 2.9), 3.8, 5.4, "SB Show Socket 16A", A)
        solid(circle(0, 0, 8.5), 3, 11, "SB Show Reg 1M", D)                     # regulators
        solid(rect(0, 4.5, 1.8, 5), 9.8, 11.4, "SB Show Reg 1M", A)
        solid(circle(half, 0, 17), 3, 4.5, "SB Show Reg 2M", D)
        solid(circle(half, 0, 13), 4, 13, "SB Show Reg 2M", D)
        solid(rect(half, 7.5, 2, 7), 11.8, 13.4, "SB Show Reg 2M", A)
        t.Commit()

        t = tx(fdoc, "visibility")
        for e, vn, mn in made:
            three_d_only(e)
            fm.AssociateElementParameterToFamilyParameter(e.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), vp[vn])
            fm.AssociateElementParameterToFamilyParameter(e.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), mats[mn])
        t.Commit()
        save_as(fdoc, os.path.join(OUT_DIR, "MH_SB_Device.rfa"))
    finally:
        fdoc.Close(False)


# --------------------------------------------------------------------------------- slot
def build_slot():
    fdoc = app.NewFamilyDocument(TEMPLATE)
    try:
        fm = fdoc.FamilyManager
        t = tx(fdoc, "setup")
        fdoc.OwnerFamily.FamilyCategory = Category.GetCategory(fdoc, BuiltInCategory.OST_ElectricalFixtures)
        if fm.CurrentType is None:
            fm.NewType("Default")
        fdoc.LoadFamily(os.path.join(OUT_DIR, "MH_SB_Device.rfa"))
        t.Commit()
        dsym = [s for s in FilteredElementCollector(fdoc).OfClass(FamilySymbol) if s.FamilyName == "MH_SB_Device"][0]
        plan = [v for v in FilteredElementCollector(fdoc).OfClass(ViewPlan) if not v.IsTemplate and v.ViewType == ViewType.FloorPlan][0]
        level = list(FilteredElementCollector(fdoc).OfClass(Level))[0]
        center_lr = [r for r in FilteredElementCollector(fdoc).OfClass(ReferencePlane) if r.Name == "Center (Left/Right)"][0]

        t = tx(fdoc, "params")
        I, L = SpecTypeId.Int.Integer, SpecTypeId.Length
        P = {}
        for n, spec, inst, grp in (("SB Index", I, True, GroupTypeId.Data), ("SB Columns", I, True, GroupTypeId.Data),
                                   ("SB Rows", I, True, GroupTypeId.Data), ("SB Code", I, True, GroupTypeId.Data),
                                   ("SB Module Pitch", L, True, GroupTypeId.Graphics), ("SB Row Pitch", L, True, GroupTypeId.Graphics),
                                   ("SB Plate Center Z", L, True, GroupTypeId.Graphics), ("SB Origin Offset", L, False, GroupTypeId.Graphics)):
            P[n] = add_param(fm, n, spec, inst, grp)
        for n in ("SB Index", "SB Columns", "SB Rows", "SB Code"):
            fm.Set(P[n], 1)
        fm.Set(P["SB Module Pitch"], mm(PITCH))
        fm.Set(P["SB Row Pitch"], mm(ROW_PITCH))
        fm.Set(P["SB Plate Center Z"], 0.0)
        fm.Set(P["SB Origin Offset"], mm(600))      # labelled dimensions cannot be negative
        for n, spec, f in (("SB Cols", I, "if(SB Columns < 1, 1, SB Columns)"),
                           ("SB NRows", I, "if(SB Rows < 1, 1, SB Rows)"),
                           ("SB Row", I, "rounddown((SB Index - 1) / SB Cols)"),
                           ("SB Col", I, "(SB Index - 1) - SB Cols * SB Row"),
                           ("SB Inside", SpecTypeId.Boolean.YesNo, "SB Row < SB NRows"),
                           ("SB Pos X Abs", L, "SB Origin Offset - (SB Col - (SB Cols - 1) / 2) * SB Module Pitch"),
                           ("SB Pos Z", L, "SB Plate Center Z + if(SB Inside, ((SB NRows - 1) / 2 - SB Row) * SB Row Pitch, 0 mm)"),
                           ("SB Shape Code", I, "if(SB Inside, SB Code, 0)")):
            P[n] = add_param(fm, n, spec, True, GroupTypeId.Graphics if spec == L else GroupTypeId.Data)
            fm.SetFormula(P[n], f)
        for n in ("SB Device Material", "SB Accent Material", "SB Indicator Material"):
            P[n] = add_param(fm, n, SpecTypeId.Reference.Material, False, GroupTypeId.Materials)
        t.Commit()

        t = tx(fdoc, "planes")
        y0, y1 = mm(-60), mm(60)
        origin_rp = fdoc.FamilyCreate.NewReferencePlane(XYZ(mm(-600), y0, 0), XYZ(mm(-600), y1, 0), XYZ.BasisZ, plan)
        origin_rp.Name = "SB Origin X"
        pos_rp = fdoc.FamilyCreate.NewReferencePlane(XYZ(0, y0, 0), XYZ(0, y1, 0), XYZ.BasisZ, plan)
        pos_rp.Name = "SB Position X"
        fdoc.Regenerate()

        def dim(a, b, label, y):
            ra = ReferenceArray()
            ra.Append(a)
            ra.Append(b)
            d = fdoc.FamilyCreate.NewDimension(plan, Line.CreateBound(XYZ(mm(-700), y, 0), XYZ(mm(100), y, 0)), ra)
            d.FamilyLabel = label

        dim(center_lr.GetReference(), origin_rp.GetReference(), P["SB Origin Offset"], mm(40))
        dim(origin_rp.GetReference(), pos_rp.GetReference(), P["SB Pos X Abs"], mm(50))
        t.Commit()

        t = tx(fdoc, "device")
        if not dsym.IsActive:
            dsym.Activate()
        inst = fdoc.FamilyCreate.NewFamilyInstance(level.GetPlaneReference(), XYZ.Zero, XYZ.BasisX, dsym)
        fdoc.Regenerate()
        al = fdoc.FamilyCreate.NewAlignment(plan, pos_rp.GetReference(),
                                            inst.GetReferences(FamilyInstanceReferenceType.CenterLeftRight)[0])
        al.IsLocked = True
        fm.AssociateElementParameterToFamilyParameter(inst.LookupParameter("SB Code"), P["SB Shape Code"])
        fm.AssociateElementParameterToFamilyParameter(inst.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM), P["SB Pos Z"])
        for n in ("SB Device Material", "SB Accent Material", "SB Indicator Material"):
            fm.AssociateElementParameterToFamilyParameter(dsym.LookupParameter(n), P[n])
        t.Commit()

        # self-check: slot 7 on a 6 x 2 plate = first column of the second row
        t = tx(fdoc, "flex")
        fm.Set(P["SB Columns"], 6)
        fm.Set(P["SB Rows"], 2)
        fm.Set(P["SB Index"], 7)
        fdoc.Regenerate()
        o = inst.GetTransform().Origin
        print("slot 7 of 6x2 at x=%.1f z=%.1f (expect %.1f, -26.0)" % (o.X * FT, o.Z * FT, -RIGHT * 2.5 * PITCH))
        t.RollBack()
        save_as(fdoc, os.path.join(OUT_DIR, "MH_SB_Slot.rfa"))
    finally:
        fdoc.Close(False)


# -------------------------------------------------------------------------------- board
def upgrade_board():
    bdoc = app.OpenDocumentFile(BOARD_IN)
    try:
        fm = bdoc.FamilyManager
        plan = [v for v in FilteredElementCollector(bdoc).OfClass(ViewPlan) if not v.IsTemplate and v.ViewType == ViewType.FloorPlan][0]
        front = [v for v in FilteredElementCollector(bdoc).OfClass(View) if not v.IsTemplate and v.Name == "Placement Side"][0]
        box = list(FilteredElementCollector(bdoc).OfClass(Extrusion))[0]
        back = [r for r in FilteredElementCollector(bdoc).OfClass(ReferencePlane) if r.Name == "Back"][0]
        t = tx(bdoc, "load slot")
        bdoc.LoadFamily(os.path.join(OUT_DIR, "MH_SB_Slot.rfa"))
        t.Commit()
        ssym = [s for s in FilteredElementCollector(bdoc).OfClass(FamilySymbol) if s.FamilyName == "MH_SB_Slot"][0]

        t = tx(bdoc, "params")
        I, L = SpecTypeId.Int.Integer, SpecTypeId.Length
        P = {"SB Columns": add_param(fm, "SB Columns", I, True, GroupTypeId.Data),
             "SB Rows": add_param(fm, "SB Rows", I, True, GroupTypeId.Data),
             "SB Module Pitch": add_param(fm, "SB Module Pitch", L, False, GroupTypeId.Graphics),
             "SB Row Pitch": add_param(fm, "SB Row Pitch", L, False, GroupTypeId.Graphics),
             "SB Plate Center Z": add_param(fm, "SB Plate Center Z", L, True, GroupTypeId.Graphics)}
        slots = [add_param(fm, "SB Slot %02d" % n, I, True, GroupTypeId.Data) for n in range(1, 25)]
        for n in MATERIALS:
            P[n] = add_param(fm, n, SpecTypeId.Reference.Material, False, GroupTypeId.Materials)
        for typ in fm.Types:
            fm.CurrentType = typ
            fm.Set(P["SB Columns"], 1)
            fm.Set(P["SB Rows"], 1)
            fm.Set(P["SB Module Pitch"], mm(PITCH))
            fm.Set(P["SB Row Pitch"], mm(ROW_PITCH))
            fm.Set(P["SB Plate Center Z"], 0.0)
            for i, p in enumerate(slots):
                fm.Set(p, 1 if i == 0 else 0)
            for n, (mname, rgb) in MATERIALS.items():
                fm.Set(P[n], material(bdoc, mname, rgb))
        t.Commit()

        # Device face plane, locked 28 mm from the wall face ("Back"), and a white 3D-only cover:
        # 1 mm bigger than the green box on every side, from the wall face to the device face, so in
        # 3D views it hides the green box completely (plans/elevations still show the box).
        t = tx(bdoc, "cover")
        dev_face_y = BOX["front_y"] + 3.0
        rp = bdoc.FamilyCreate.NewReferencePlane(XYZ(mm(300), mm(dev_face_y), 0), XYZ(mm(-50), mm(dev_face_y), 0), XYZ.BasisZ, plan)
        rp.Name = "SB Device Face"
        bdoc.Regenerate()
        ra = ReferenceArray()
        ra.Append(back.GetReference())
        ra.Append(rp.GetReference())
        d = bdoc.FamilyCreate.NewDimension(plan, Line.CreateBound(XYZ(mm(250), mm(75), 0), XYZ(mm(250), mm(dev_face_y), 0)), ra)
        d.IsLocked = True
        wall_face_y = 75.0
        sp = SketchPlane.Create(bdoc, Plane.CreateByNormalAndOrigin(XYZ.BasisY, XYZ(0, mm(wall_face_y), 0)))
        prof = CurveArrArray()
        prof.Append(rect((BOX["x0"] + BOX["x1"]) / 2, (BOX["z0"] + BOX["z1"]) / 2,
                         BOX["x1"] - BOX["x0"] + 2, BOX["z1"] - BOX["z0"] + 2, wall_face_y))
        cover = bdoc.FamilyCreate.NewExtrusion(True, prof, sp, mm(dev_face_y - wall_face_y))
        three_d_only(cover)
        fm.AssociateElementParameterToFamilyParameter(cover.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), P["SB Plate Material"])
        bdoc.Regenerate()
        cpl = planar_faces(cover, plan)
        bdoc.FamilyCreate.NewAlignment(plan, back.GetReference(), cpl[(0, -1, 0)]).IsLocked = True
        bdoc.FamilyCreate.NewAlignment(plan, rp.GetReference(), cpl[(0, 1, 0)]).IsLocked = True
        bf, cf = planar_faces(box, front), planar_faces(cover, front)
        # locked 1 mm gaps to the box sides, so the cover follows width / height
        for key, (p0, p1) in (((-1, 0, 0), ((60, 80), (70, 80))), ((1, 0, 0), ((180, 80), (190, 80))),
                              ((0, 0, 1), ((40, 50), (40, 65))), ((0, 0, -1), ((40, -65), (40, -50)))):
            ra = ReferenceArray()
            ra.Append(bf[key])
            ra.Append(cf[key])
            line = Line.CreateBound(XYZ(mm(p0[0]), mm(110), mm(p0[1])), XYZ(mm(p1[0]), mm(110), mm(p1[1])))
            bdoc.FamilyCreate.NewDimension(front, line, ra).IsLocked = True
        t.Commit()

        t = tx(bdoc, "slots")
        if not ssym.IsActive:
            ssym.Activate()
        for n in ("SB Device Material", "SB Accent Material", "SB Indicator Material"):
            fm.AssociateElementParameterToFamilyParameter(ssym.LookupParameter(n), P[n])
        for n in range(1, 25):
            inst = bdoc.FamilyCreate.NewFamilyInstance(XYZ(mm(BOX["center_x"]), mm(dev_face_y), 0), ssym,
                                                       Structure.StructuralType.NonStructural)
            inst.LookupParameter("SB Index").Set(n)
            for k in ("SB Columns", "SB Rows", "SB Module Pitch", "SB Row Pitch", "SB Plate Center Z"):
                fm.AssociateElementParameterToFamilyParameter(inst.LookupParameter(k), P[k])
            fm.AssociateElementParameterToFamilyParameter(inst.LookupParameter("SB Code"), slots[n - 1])
        bdoc.Regenerate()
        for inst in FilteredElementCollector(bdoc).OfClass(FamilyInstance):
            if inst.Symbol.FamilyName == "MH_SB_Slot":
                bdoc.FamilyCreate.NewAlignment(plan, rp.GetReference(),
                                               inst.GetReferences(FamilyInstanceReferenceType.CenterFrontBack)[0]).IsLocked = True
        t.Commit()
        save_as(bdoc, os.path.join(OUT_DIR, "MH_Smart_Switch_Board.rfa"))
    finally:
        bdoc.Close(False)


def run(step="all"):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    if step in ("all", "device"):
        build_device()
    if step in ("all", "slot"):
        build_slot()
    if step in ("all", "board"):
        upgrade_board()
    if Quiet.messages:
        print("Revit messages:", Quiet.messages)
