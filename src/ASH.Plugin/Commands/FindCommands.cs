using System.Collections.Generic;
using System.Linq;
using ASH.Core.Layout;
using ASH.Plugin.Cad;
using ASH.Plugin.Ui;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Geometry;
using ZwSoft.ZwCAD.Runtime;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(ASH.Plugin.Commands.FindCommands))]

namespace ASH.Plugin.Commands;

/// <summary>The palette's finder: AGVFIND fills its list from the drawing, AGVGOTO pans to a double-clicked row.</summary>
public sealed class FindCommands
{
    [CommandMethod("AGVFIND")]
    public void AgvFind()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        PathCommands.Run(doc, "AGVFIND", (db, tr) =>
        {
            var items = ObjectIndex.Build(DrawingReader.Read(db, tr), DrawingUnits.PerMeter);
            PaletteStatus.SetObjects(items);
            PathCommands.FinalStatus = $"AGVFIND: {items.Count}개 객체";
            return false; // nothing changes in the drawing
        }, refreshArrows: false);
    }

    /// <summary>Pans so the object is in the middle of the screen and selects it so it shows. The finder keeps the zoom;
    /// the problem list (Target.Zoom) zooms in on the spot so the object fits around it (10 m to 50 m wide).</summary>
    [CommandMethod("AGVGOTO")]
    public void AgvGoto()
    {
        var t = Navigator.Pending;
        Navigator.Pending = null;
        if (t == null) return;
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        try
        {
            var id = t.Handle == null ? ObjectId.Null : DrawingWriter.FromHandle(doc.Database, t.Handle);
            bool found = !id.IsNull && !id.IsErased;
            var box = found && (t.Zoom || !t.At) ? Extents(doc.Database, id) : null; // the finder only pans: no need to open the object
            double x = t.X, y = t.Y;
            if (!t.At)
            {
                if (box == null) return; // nowhere to go
                x = (box.Value.MinPoint.X + box.Value.MaxPoint.X) / 2; y = (box.Value.MinPoint.Y + box.Value.MaxPoint.Y) / 2;
            }
            if (t.Zoom) ZoomTo(ed, x, y, ZoomWidth(x, y, box, ASH.Core.Settings.UnitScale.FromSettings(ExportCommands.SavedSettings())));
            else PanTo(ed, x, y);
            if (found) ed.SetImpliedSelection(new[] { id });
        }
        catch (System.Exception ex)
        {
            PluginLog.Write("AGVGOTO failed", ex);
            ed.WriteMessage("\nLSH: " + ex.Message);
            IssueCommands.OfferError("AGVGOTO", ex);
        }
    }

    /// <summary>Wide enough to show the whole object around the spot (twice its farthest corner), at least 10 m and at most 50 m.</summary>
    internal static double ZoomWidth(double x, double y, Extents3d? box, double perMeter)
    {
        double far = 0;
        if (box is { } b)
            foreach (var cx in new[] { b.MinPoint.X, b.MaxPoint.X })
                foreach (var cy in new[] { b.MinPoint.Y, b.MaxPoint.Y })
                    far = System.Math.Max(far, System.Math.Sqrt((cx - x) * (cx - x) + (cy - y) * (cy - y)));
        return System.Math.Max(10 * perMeter, System.Math.Min(50 * perMeter, 2.2 * far));
    }

    private static Extents3d? Extents(Database db, ObjectId id)
    {
        try
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                var box = e?.GeometricExtents;
                tr.Commit();
                return box;
            }
        }
        catch (ZwSoft.ZwCAD.Runtime.Exception) { return null; } // no extents (empty text ...): the spot alone decides
    }

    /// <summary>Centres the view on a world point and sets its width (the height keeps the window's aspect). Rotated views are handled as in <see cref="PanTo"/>.</summary>
    internal static void ZoomTo(Editor ed, double x, double y, double width)
    {
        using (var v = ed.GetCurrentView())
        {
            var dcsToWcs = Matrix3d.PlaneToWorld(v.ViewDirection) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target);
            var p = new Point3d(x, y, 0).TransformBy(dcsToWcs.Inverse());
            double aspect = v.Width > 0 ? v.Height / v.Width : 1;
            v.CenterPoint = new Point2d(p.X, p.Y);
            v.Width = width;
            v.Height = width * aspect;
            ed.SetCurrentView(v);
        }
    }

    /// <summary>Moves the view centre to a world point. Width and Height stay, so the zoom is the same afterwards.</summary>
    internal static void PanTo(Editor ed, double x, double y)
    {
        using (var v = ed.GetCurrentView())
        {
            // CenterPoint is in the view's own coordinates: undo target, twist and direction so a world point lands right in rotated views too
            var dcsToWcs = Matrix3d.PlaneToWorld(v.ViewDirection) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target);
            var p = new Point3d(x, y, 0).TransformBy(dcsToWcs.Inverse());
            v.CenterPoint = new Point2d(p.X, p.Y);
            ed.SetCurrentView(v);
        }
    }
}
