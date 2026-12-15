using System;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Layout;
using ZwSoft.ZwCAD.DatabaseServices;
using CoreLayout = ASH.Core.Layout.Layout;

namespace ASH.Plugin.Cad;

public static class DrawingReader
{
    private const double MinLen = 1e-9;

    public static CoreLayout Read(Database db, Transaction tr)
    {
        using var time = PluginLog.Time("도면 읽기");
        var layout = new CoreLayout { Tolerance = 0.001 * DrawingUnits.PerMeter };
        var blockTags = new List<(Point2 Pos, Dictionary<string, string> Attrs, string Id)>();
        var rects = new List<(Polyline Pl, string Id)>();
        var useMarks = new List<(string Conv, Point2 At)>();
        foreach (ObjectId id in ModelSpace(db, tr, OpenMode.ForRead))
        {
            if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e.IsErased) continue;
            string layer = e.Layer;
            if (Conventions.PathLayers.Any(l => Eq(layer, l)))
            {
                var p = ReadPath(e, Conventions.KindOfLayer(layer));
                if (p != null) layout.Paths.Add(p);
            }
            else if (e is Polyline cpl && (Eq(layer, Conventions.LayerConv) || Eq(layer, Conventions.Layer3dConv)))
            {
                var conv = ReadConveyor(cpl, Eq(layer, Conventions.Layer3dConv));
                if (conv != null) layout.Conveyors.Add(conv);
            }
            else if (e is Line ul && Eq(layer, Conventions.LayerConvUse))
            {
                // use-point marker: its bar's middle is the point; it is resolved after all conveyors are known
                if (XData.ReadUse(ul) is { } u && u.Name.Length > 0) useMarks.Add((u.Name, new Point2((ul.StartPoint.X + ul.EndPoint.X) / 2, (ul.StartPoint.Y + ul.EndPoint.Y) / 2)));
            }
            else if (e is BlockReference br)
            {
                string name = BlockName(br, tr);
                if (Conventions.IsCpLayer(layer) && Eq(name, Conventions.CpBlockName))
                {
                    var a = Attributes(br, tr);
                    layout.Cps.Add(new LayoutCp
                    {
                        Name = Get(a, "NAME"), Type = Get(a, "TYPE").ToLowerInvariant(), Group = Get(a, "GROUP"),
                        Cap = ParseCap(Get(a, "CAP")),
                        Position = Xy(br.Position), Id = br.Handle.ToString(), RouteId = XData.ReadCpRoute(br),
                    });
                }
                else if (Eq(name, Conventions.StationBlockName))
                    layout.Stations.Add(new LayoutStation { Name = Get(Attributes(br, tr), "NAME"), Position = Xy(br.Position) });
                else if (Eq(layer, Conventions.LayerBlock) && Eq(name, Conventions.BlockBlockName))
                    blockTags.Add((Xy(br.Position), Attributes(br, tr), br.Handle.ToString()));
                else if (name.StartsWith(Conventions.Asset3dBlockPrefix, StringComparison.OrdinalIgnoreCase)
                    && Array.IndexOf(AssetKinds.Blocks, name.Substring(Conventions.Asset3dBlockPrefix.Length).ToUpperInvariant()) >= 0)
                    // any layer; the block is drawn in metres and AGV3D scales it by PerMeter, so scale / PerMeter = multiple of the base size
                    layout.Assets.Add(new LayoutAsset
                    {
                        Kind = name.Substring(Conventions.Asset3dBlockPrefix.Length).ToUpperInvariant(), X = br.Position.X, Y = br.Position.Y,
                        RotDeg = br.Rotation * 180 / Math.PI, Sx = Math.Abs(br.ScaleFactors.X) / DrawingUnits.PerMeter, Sy = Math.Abs(br.ScaleFactors.Y) / DrawingUnits.PerMeter,
                    });
            }
            else if ((Eq(layer, Conventions.Layer3dWall) || Eq(layer, Conventions.Layer3dFence)) && Segments(e) is { Count: > 0 } segs)
                layout.Assets.Add(new LayoutAsset
                {
                    Kind = Eq(layer, Conventions.Layer3dWall) ? AssetKinds.Wall : AssetKinds.Fence, Segments = segs,
                    WidthM = e is Polyline wpl && wpl.NumberOfVertices > 0 ? wpl.GetStartWidthAt(0) / DrawingUnits.PerMeter : 0, // global width sets every vertex's
                });
            else if (Eq(layer, Conventions.LayerBlock) && e is Polyline pl && pl.Closed && pl.NumberOfVertices >= 3)
                rects.Add((pl, pl.Handle.ToString()));
        }
        foreach (var (cname, at) in useMarks)
            if (layout.Conveyors.FirstOrDefault(c => !c.GraphicOnly && c.Name.Length > 0 && Eq(c.Name, cname)) is { } cv)
                cv.ConsumeAtM = cv.Nearest(at).Dist / DrawingUnits.PerMeter;
        foreach (var (pl, id) in rects)
        {
            var pts = Enumerable.Range(0, pl.NumberOfVertices).Select(i => Xy(pl.GetPoint3dAt(i))).ToList();
            // shortcut: non-rectangular closed polylines become their bounding box; fine until polygon blocks are needed.
            var rect = new Rect2(new Point2(pts.Min(q => q.X), pts.Min(q => q.Y)), new Point2(pts.Max(q => q.X), pts.Max(q => q.Y)));
            // AddBlock puts the tag at the centre; take the nearest tag inside the rect so nested/adjacent rects don't steal each other's
            var centre = new Point2((rect.Min.X + rect.Max.X) / 2, (rect.Min.Y + rect.Max.Y) / 2);
            var tag = blockTags.Where(t => rect.Contains(t.Pos)).OrderBy(t => t.Pos.DistanceTo(centre)).FirstOrDefault();
            layout.Blocks.Add(new LayoutBlock
            {
                Id = id, Rect = rect, TagId = tag.Id ?? "",
                Name = tag.Attrs == null ? "" : Get(tag.Attrs, "NAME"),
                Cap = tag.Attrs == null ? 1 : ParseCap(Get(tag.Attrs, "CAP")),
            });
        }
        return layout;
    }

    /// <summary>Converts a path entity (Line/Arc/Polyline) to a LayoutPath in travel order; null for other entity types.</summary>
    public static LayoutPath? ReadPath(Entity e, (bool Spur, bool Two, bool Crab) layerKind)
    {
        var segs = Segments(e);
        if (segs == null || segs.Count == 0) return null;
        var x = XData.ReadPath(e);
        if (x?.Reversed == true)
        {
            segs.Reverse();
            segs = segs.Select(s => s.Reversed()).ToList();
        }
        return new LayoutPath(x?.Name ?? "?" + e.Handle)
        {
            Id = e.Handle.ToString(), Segments = segs,
            IsSpur = x?.IsSpur ?? layerKind.Spur, IsTwoWay = x?.IsTwoWay ?? layerKind.Two, IsCrab = x?.IsCrab ?? layerKind.Crab,
        };
    }

    /// <summary>A conveyor polyline in drawing order (= flow); segments in drawing units like paths, the width (first segment's start width,
    /// which the global width sets) in metres. AGV_CONV ones carry their AGVCONV name, AGV_3D_CONV ones are picture only.</summary>
    public static LayoutConveyor? ReadConveyor(Polyline pl, bool graphicOnly)
    {
        var segs = Segments(pl);
        if (segs == null || segs.Count == 0) return null;
        return new LayoutConveyor
        {
            Name = graphicOnly ? "" : XData.ReadConv(pl)?.Name ?? "", GraphicOnly = graphicOnly, Segments = segs, Id = pl.Handle.ToString(),
            WidthM = pl.NumberOfVertices > 0 ? Math.Abs(pl.GetStartWidthAt(0)) / DrawingUnits.PerMeter : 0,
        };
    }

    /// <summary>Line/Arc/Polyline geometry in drawing (vertex) order, XData ignored; null for other entity types.</summary>
    public static List<Segment>? Segments(Entity e)
    {
        var segs = new List<Segment>();
        switch (e)
        {
            case Line ln:
                segs.Add(new LineSeg(Xy(ln.StartPoint), Xy(ln.EndPoint)));
                break;
            case Arc arc:
            {
                double sweep = arc.EndAngle - arc.StartAngle;
                while (sweep <= 0) sweep += 2 * Math.PI;
                if (arc.Normal.Z < 0) sweep = -sweep; // CCW about a -Z normal is CW in plan
                segs.Add(new ArcSeg(Xy(arc.Center), Xy(arc.StartPoint), sweep * 180 / Math.PI));
                break;
            }
            case Polyline pl:
            {
                double flip = pl.Normal.Z < 0 ? -1 : 1;
                var v = Enumerable.Range(0, pl.NumberOfVertices).Select(i => (Xy(pl.GetPoint3dAt(i)), pl.GetBulgeAt(i) * flip)).ToList();
                return PathConvert.FromVertices(v, pl.Closed);
            }
            default:
                return null;
        }
        segs.RemoveAll(s => s.Length <= MinLen);
        return segs;
    }

    /// <summary>A simple (not fitted) old-style 2D POLYLINE, as <see cref="Segments(Entity)"/> does for LWPOLYLINE.</summary>
    public static List<Segment> Segments(Polyline2d p, Transaction tr)
    {
        double flip = p.Normal.Z < 0 ? -1 : 1;
        var v = new List<(Point2, double)>();
        int i = 0;
        foreach (ObjectId vid in p)
            if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d vx)
                v.Add((Xy(p.GetPointAtParameter(i++)), vx.Bulge * flip)); // vertex k sits at parameter k, in WCS
        return PathConvert.FromVertices(v, p.Closed);
    }

    /// <summary>The model-space objects ASH reads or writes: everything on an AGV_ layer plus ASH blocks on any layer (stations, 3D assets, arrows).
    /// Every caller filters to those, so ZWCAD's own filter (ssget "X": off, frozen and locked layers included) picks them without opening each
    /// of the drawing's other objects, which took seconds per scan on a 300 MB drawing. The first scan of a drawing is checked against a full walk;
    /// a mismatch falls back to the full walk for that drawing, as does no editor or a failed selection.</summary>
    internal static IEnumerable<ObjectId> ModelSpace(Database db, Transaction tr, OpenMode mode)
    {
        if (_shared is { } sh && sh.Db == db)
        {
            sh.Ids ??= Scan(db, tr);
            return sh.Ids.Where(i => !i.IsErased).ToList(); // a copy: callers append arrows and markers while they walk it
        }
        return Scan(db, tr);
    }

    static List<ObjectId> Scan(Database db, Transaction tr)
    {
        var ids = _filterOff.Contains(db) ? null : Selected(db, Ash);
        if (ids != null && _checked.Add(db))
        {
            var full = AllModelSpace(db, tr).Where(i => IsAsh(tr.GetObject(i, OpenMode.ForRead) as Entity, tr)).ToList();
            if (full.Count != ids.Count || full.Except(ids).Any())
            {
                PluginLog.Write($"ASH 개체 선택 필터 불일치(필터 {ids.Count}개, 전체 검사 {full.Count}개): 전체 검사로 전환");
                _filterOff.Add(db);
                ids = null;
            }
            else PluginLog.Write($"ASH 개체 선택 필터 사용: {ids.Count}개");
        }
        return ids ?? AllModelSpace(db, tr);
    }

    /// <summary>`using (DrawingReader.ShareScans(db))` around one command: its model-space scans share one selection (ZWCAD's SelectAll walks the whole
    /// database each time, so a path drawn on a drawing with many other objects paid for it six or more times). Objects that DrawingWriter appends to
    /// model space meanwhile join the shared list (<see cref="NoteAppended"/>; callers filter by layer and block anyway), erased ones drop out.
    /// No Database.ObjectAppended handler: in ZWCAD, touching the new object in that event left ASH's new paths and arrows undrawn (even after REGEN).
    /// A nested call for the same drawing does nothing.</summary>
    internal static IDisposable ShareScans(Database db)
    {
        if (_shared != null && _shared.Db == db) return NoScope.Instance;
        var sh = new Shared(db) { Prev = _shared };
        _shared = sh;
        return sh;
    }

    /// <summary>An object appended to model space by ASH (DrawingWriter.Append) joins the shared list, so later scans in the same command see it.</summary>
    internal static void NoteAppended(Database db, ObjectId id)
    {
        if (!(_shared is { } sh) || sh.Db != db) return;
        sh.Appended++;
        sh.Ids?.Add(id);
    }

    /// <summary>Before the command commits: when ASH appended objects, one more filtered selection of model space, as every scan did before the scans were
    /// shared (v0.38.1). Since v0.38.2 skipped it, paths and arrows a command made existed (찾기 tab, copy/paste of them showed) but were never drawn,
    /// even after REGEN: ZWCAD's selection brings the transaction's new objects into its display.</summary>
    internal static void SyncAppended(Database db)
    {
        if (!(_shared is { } sh) || sh.Db != db || sh.Appended == 0) return;
        sh.Appended = 0;
        if (!_filterOff.Contains(db)) Selected(db, Ash);
    }

    static Shared? _shared;

    sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new NoScope();
        public void Dispose() { }
    }

    sealed class Shared : IDisposable
    {
        public readonly Database Db;
        public List<ObjectId>? Ids; // null until the first scan: that scan sees what was appended before it
        public int Appended;
        public Shared? Prev;
        bool _done;
        public Shared(Database db) { Db = db; }

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (_shared == this) _shared = Prev;
        }
    }

    /// <summary>Model-space objects on one layer (any layer, e.g. the one AGVCONVERT converts) by the same filter; null = walk model space instead.</summary>
    internal static List<ObjectId>? OnLayer(Database db, string layer) =>
        _filterOff.Contains(db) ? null : Selected(db, new[] { new TypedValue((int)DxfCode.LayoutName, "Model"), new TypedValue((int)DxfCode.LayerName, Literal(layer)) });

    // a layer name taken literally: #, @, ., *, ?, ~, [, ], -, , and ` are wildcards in a selection filter; ` escapes the next character
    static string Literal(string name) => string.Concat(name.Select(c => "#@.*?~[]-,`".IndexOf(c) >= 0 ? "`" + c : c.ToString()));

    static readonly TypedValue[] Ash =
    {
        new TypedValue((int)DxfCode.Operator, "<AND"), new TypedValue((int)DxfCode.LayoutName, "Model"),
        new TypedValue((int)DxfCode.Operator, "<OR"),
        new TypedValue((int)DxfCode.LayerName, "AGV_*"), new TypedValue((int)DxfCode.BlockName, "AGV_*," + Conventions.Asset3dBlockPrefix + "*"),
        new TypedValue((int)DxfCode.Operator, "OR>"), new TypedValue((int)DxfCode.Operator, "AND>"),
    };
    static readonly HashSet<Database> _checked = new HashSet<Database>(), _filterOff = new HashSet<Database>();

    static bool IsAsh(Entity? e, Transaction tr)
    {
        if (e == null || e.IsErased) return false;
        if (e.Layer.StartsWith("AGV_", StringComparison.OrdinalIgnoreCase)) return true;
        if (!(e is BlockReference br)) return false;
        // the filter matches the reference's own block name; a dynamic block's reference names its anonymous copy, so compare that one
        var name = ((BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead)).Name;
        return name.StartsWith("AGV_", StringComparison.OrdinalIgnoreCase) || name.StartsWith(Conventions.Asset3dBlockPrefix, StringComparison.OrdinalIgnoreCase);
    }

    // null = no filter here (another drawing than the active one, or the selection failed or matched nothing): the caller walks model space instead
    static List<ObjectId>? Selected(Database db, TypedValue[] filter)
    {
        try
        {
            var doc = ZwSoft.ZwCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            if (doc == null || doc.Database != db) return null;
            var r = doc.Editor.SelectAll(new ZwSoft.ZwCAD.EditorInput.SelectionFilter(filter));
            return r.Status == ZwSoft.ZwCAD.EditorInput.PromptStatus.OK ? r.Value.GetObjectIds().ToList() : null;
        }
        catch (System.Exception ex) { PluginLog.Write("ASH 개체 선택 필터", ex); return null; }
    }

    /// <summary>Every model-space object, opened by nobody: for the rare caller that needs non-ASH objects too.</summary>
    internal static List<ObjectId> AllModelSpace(Database db, Transaction tr)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        return ms.Cast<ObjectId>().Where(i => !i.IsErased).ToList();
    }

    internal static string BlockName(BlockReference br, Transaction tr) =>
        ((BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead)).Name;

    internal static Dictionary<string, string> Attributes(BlockReference br, Transaction tr)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ObjectId aid in br.AttributeCollection)
            if (tr.GetObject(aid, OpenMode.ForRead) is AttributeReference ar && !ar.IsErased) d[ar.Tag] = ar.TextString ?? "";
        return d;
    }

    internal static Point2 Xy(ZwSoft.ZwCAD.Geometry.Point3d p) => new Point2(p.X, p.Y);
    internal static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Get(Dictionary<string, string> a, string tag) => a.TryGetValue(tag, out var v) ? v.Trim() : "";
    private static int ParseCap(string s) => ASH.Core.Traffic.CpTypes.TryParseCap(s, out var c) ? c : 1;
}
