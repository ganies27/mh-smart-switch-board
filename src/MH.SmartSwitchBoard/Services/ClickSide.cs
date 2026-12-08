using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MH.SmartSwitchBoard;

/// <summary>
/// Works out WHICH FACE of the wall was clicked, so the board goes on that face.
///
/// Why this is needed: in a plan view Revit's "point on element" pick does not reliably return a point
/// on the face you clicked (it can lie on the wall's centre), so it cannot tell inside from outside.
/// Instead:
///   plan view            -> convert the mouse position on screen into model coordinates and see which
///                           side of the wall's centre line it is on;
///   section / elev / 3D  -> the face you can click is the one turned towards you, so the board faces
///                           the viewer.
/// Returns a horizontal unit vector pointing out of the clicked face.
/// </summary>
internal static class ClickSide
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    public static XYZ Resolve(UIDocument uiDoc, Wall wall, XYZ globalPoint)
    {
        var normal = Flat(wall.Orientation);          // wall's exterior direction
        var view = uiDoc.ActiveView;

        if (view is ViewPlan)
        {
            var mouse = MouseInModel(uiDoc, view);
            double? mouseOffset = mouse == null ? null : OffsetFromCentre(wall, mouse);
            double? pickOffset = OffsetFromCentre(wall, globalPoint);
            Log.Note($"Place: wall {wall.Id.Value} width {wall.Width * 304.8:0} mm, mouse offset {Mm(mouseOffset)}, pick offset {Mm(pickOffset)} (+ = exterior side)");

            // The mouse position is the most reliable; the picked point is the fallback.
            double? offset = mouseOffset is double m && Math.Abs(m) > 1e-4 ? m : pickOffset;
            if (offset is double o && Math.Abs(o) > 1e-4)
                return o > 0 ? normal : normal.Negate();
            return normal;
        }

        // Section, elevation, 3D: you click the face that looks at you.
        var towardViewer = Flat(view.ViewDirection);
        if (towardViewer.GetLength() < 1e-6) return normal;
        return towardViewer.DotProduct(normal) >= 0 ? normal : normal.Negate();
    }

    /// <summary>Mouse position converted to model coordinates in the active view (plan: the XY under the cursor).</summary>
    private static XYZ? MouseInModel(UIDocument uiDoc, View view)
    {
        try
        {
            if (!GetCursorPos(out var p)) return null;
            var uiView = uiDoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId.Value == view.Id.Value);
            if (uiView == null) return null;

            var rect = uiView.GetWindowRectangle();       // screen pixels of the view's drawing area
            var corners = uiView.GetZoomCorners();         // model points at its bottom-left and top-right
            double w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
            if (w <= 0 || h <= 0 || corners.Count < 2) return null;

            double fx = (p.X - rect.Left) / w;
            double fy = (rect.Bottom - p.Y) / h;          // screen y grows downwards

            var diagonal = corners[1] - corners[0];
            var right = view.RightDirection;
            var up = view.UpDirection;
            return corners[0]
                   + right.Multiply(diagonal.DotProduct(right) * fx)
                   + up.Multiply(diagonal.DotProduct(up) * fy);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Signed distance of a point from the wall's centre line, + towards the wall's exterior.</summary>
    private static double? OffsetFromCentre(Wall wall, XYZ point)
    {
        var curve = (wall.Location as LocationCurve)?.Curve;
        if (curve == null) return null;
        var flat = new XYZ(point.X, point.Y, curve.GetEndPoint(0).Z);
        var onLine = curve.Project(flat)?.XYZPoint;
        if (onLine == null) return null;
        return (flat - onLine).DotProduct(Flat(wall.Orientation));
    }

    private static string Mm(double? feet) => feet is double f ? $"{f * 304.8:0} mm" : "n/a";

    private static XYZ Flat(XYZ v)
    {
        var f = new XYZ(v.X, v.Y, 0);
        return f.GetLength() > 1e-9 ? f.Normalize() : f;
    }
}
