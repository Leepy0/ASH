using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Layout;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;

namespace ASH.Plugin.Cad;

public static class DrawingWriter
{
    public static ObjectId AddCp(Database db, Transaction tr, LayoutCp cp)
    {
        var id = InsertBlock(db, tr, Conventions.CpBlockName, Conventions.LayerCpFor(cp.Type, cp.Cap), cp.Position, 0, new Dictionary<string, string>
        {
            ["NAME"] = cp.Name, ["TYPE"] = cp.Type, ["GROUP"] = cp.Group,
            ["CAP"] = ASH.Core.Traffic.CpTypes.FormatCap(cp.Cap),
        });
        if (cp.RouteId.Length > 0) XData.WriteCpRoute((Entity)tr.GetObject(id, OpenMode.ForWrite), cp.RouteId, tr); // AGVCPROUTE: AGVEXCEL builds route rows from it
        return id;
    }

    /// <summary>Moves traffic CPs between AGV_CP_TRAFFIC and AGV_CP_TRAFFIC_CAP1 to match their CAP (a CAP edited by hand, or a drawing older than the
    /// CAP 1 layer); other CPs are left where they are. Returns how many moved.</summary>
    public static int SyncTrafficCpLayers(Database db, Transaction tr)
    {
        int n = 0;
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
        {
            if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference br) || br.IsErased || !Conventions.IsCpLayer(br.Layer)
                || !DrawingReader.Eq(DrawingReader.BlockName(br, tr), Conventions.CpBlockName)) continue;
            var a = DrawingReader.Attributes(br, tr);
            var type = a.TryGetValue("TYPE", out var t) ? t.Trim() : "";
            if (!DrawingReader.Eq(type, "traffic")) continue;
            var cap = a.TryGetValue("CAP", out var c) && ASH.Core.Traffic.CpTypes.TryParseCap(c, out var v) ? v : 1;
            var layer = Conventions.LayerCpFor(type, cap);
            if (DrawingReader.Eq(br.Layer, layer)) continue;
            SetLayer(tr, id, layer);
            n++;
        }
        return n;
    }

    /// <summary>The block and its attribute texts move to the layer together.</summary>
    public static void SetLayer(Transaction tr, ObjectId id, string layer)
    {
        var br = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
        if (DrawingReader.Eq(br.Layer, layer)) return;
        br.Layer = layer;
        foreach (ObjectId aid in br.AttributeCollection)
            if (tr.GetObject(aid, OpenMode.ForWrite) is AttributeReference ar && !ar.IsErased) ar.Layer = layer;
    }

    /// <summary>Adds the closed rectangle (returned id) plus an AGV_BLOCK attribute tag at its centre.</summary>
    public static ObjectId AddBlock(Database db, Transaction tr, LayoutBlock b)
    {
        var pl = new Polyline { Layer = Conventions.LayerBlock, Closed = true, ColorIndex = Commands.InitCommands.ByLayer };
        var r = b.Rect;
        var corners = new[] { r.Min, new Point2(r.Max.X, r.Min.Y), r.Max, new Point2(r.Min.X, r.Max.Y) };
        for (int i = 0; i < 4; i++) pl.AddVertexAt(i, new Point2d(corners[i].X, corners[i].Y), 0, 0, 0);
        var id = Append(db, tr, pl);
        var c = new Point2((r.Min.X + r.Max.X) / 2, (r.Min.Y + r.Max.Y) / 2);
        InsertBlock(db, tr, Conventions.BlockBlockName, Conventions.LayerBlock, c, 0, new Dictionary<string, string>
        {
            ["NAME"] = b.Name, ["CAP"] = (b.Cap > 0 ? b.Cap : 1).ToString(CultureInfo.InvariantCulture),
        });
        return id;
    }

    /// <summary>Erases entities by handle and adds each path as a polyline (dir 0, vertices in travel order).</summary>
    public static List<ObjectId> ReplacePaths(Database db, Transaction tr, IEnumerable<string> removeIds, IEnumerable<LayoutPath> add)
    {
        foreach (var h in removeIds)
        {
            var id = FromHandle(db, h);
            if (id.IsNull || id.IsErased) continue;
            var e = tr.GetObject(id, OpenMode.ForWrite);
            // its arrows sit at its segment midpoints: they go with it in the command's arrow refresh
            if (_changes != null && e is Entity en && DrawingReader.Segments(en) is { } segs) _changes.Gone.AddRange(segs.Select(Mid));
            e.Erase();
        }
        var added = new List<ObjectId>();
        foreach (var p in add)
        {
            var pl = ToPolyline(p);
            ShowLayer(db, tr, pl.Layer);
            var id = Append(db, tr, pl);
            XData.WritePath(pl, p.Name, false, (p.IsSpur, p.IsTwoWay, p.IsCrab), tr);
            p.Id = pl.Handle.ToString();
            _changes?.Added.Add(p.Id);
            added.Add(id);
        }
        return added;
    }

    /// <summary>Lines, arcs and polylines on a path layer without ASH path data (moved there with the properties panel or LAYMCH instead of AGVCONVERT)
    /// get it: a free P### name, the layer's type, drawn direction. Without it they read as "?handle" paths that every check calls an invalid name.
    /// A copy of a path (COPY, paste: the path data comes along) gets a free name too; the oldest object (lowest handle) keeps the name.
    /// Objects on locked layers are left as they are. Returns the new names by handle.</summary>
    public static List<(string Handle, string Name)> NameUntaggedPaths(Database db, Transaction tr)
    {
        var tagged = new List<(ObjectId Id, long Handle, string Name)>();
        var untagged = new List<ObjectId>();
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
        {
            if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e.IsErased || !Conventions.PathLayers.Any(l => DrawingReader.Eq(e.Layer, l))) continue;
            if (DrawingReader.Segments(e) is not { Count: > 0 }) continue; // DrawingReader reads exactly these as paths
            if (XData.ReadPath(e) is { } x) tagged.Add((id, e.Handle.Value, x.Name));
            else untagged.Add(id);
        }
        var names = tagged.Select(t => t.Name).ToList();
        var copies = tagged.GroupBy(t => t.Name).Where(g => g.Count() > 1).SelectMany(g => g.OrderBy(t => t.Handle).Skip(1)).OrderBy(t => t.Handle).Select(t => t.Id);
        var res = new List<(string, string)>();
        foreach (var id in copies.Concat(untagged))
        {
            var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
            if (((LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead)).IsLocked) continue;
            var x = XData.ReadPath(e);
            var name = ASH.Core.Traffic.AutoNamer.Next("P", names);
            names.Add(name);
            e.UpgradeOpen();
            XData.WritePath(e, name, x?.Reversed ?? false, x.HasValue ? (x.Value.IsSpur, x.Value.IsTwoWay, x.Value.IsCrab) : Conventions.KindOfLayer(e.Layer), tr);
            res.Add((e.Handle.ToString(), name));
        }
        return res;
    }

    /// <summary>A path layer that is off or frozen is turned on and thawed before ASH puts a path on it: a new path there would look as if the source
    /// lines had vanished (AGVCONVERT erases them), even after REGEN. Logged, so plugin.log tells when this happened.</summary>
    static void ShowLayer(Database db, Transaction tr, string layer)
    {
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (!lt.Has(layer)) return;
        var l = (LayerTableRecord)tr.GetObject(lt[layer], OpenMode.ForRead);
        if (!l.IsOff && !l.IsFrozen) return;
        PluginLog.Write($"경로 레이어 {layer}: 꺼짐={l.IsOff}, 동결={l.IsFrozen} → 켜고 동결 해제");
        l.UpgradeOpen();
        l.IsOff = false;
        if (l.IsFrozen && l.ObjectId != db.Clayer) l.IsFrozen = false;
    }

    /// <summary>Paths a command added and the arrow positions of the ones it erased (by <see cref="ReplacePaths"/>), so only their arrows are redrawn.</summary>
    internal sealed class ArrowChanges
    {
        public readonly List<string> Added = new List<string>();
        public readonly List<Point2> Gone = new List<Point2>();
    }

    static ArrowChanges? _changes;

    /// <summary>Starts collecting ReplacePaths' changes for one command (PathCommands.Run); null stops.</summary>
    internal static void TrackArrows(ArrowChanges? changes) => _changes = changes;

    /// <summary>Redraws the arrows of the paths changed since tracking started (plus extra handles and positions), then starts over. No change: nothing.</summary>
    internal static void RefreshChangedArrows(Database db, Transaction tr, IEnumerable<string>? alsoHandles = null, IEnumerable<Point2>? alsoAt = null)
    {
        var handles = (_changes?.Added ?? new List<string>()).Concat(alsoHandles ?? Enumerable.Empty<string>()).Distinct().ToList();
        var gone = (_changes?.Gone ?? new List<Point2>()).Concat(alsoAt ?? Enumerable.Empty<Point2>()).ToList();
        _changes?.Added.Clear();
        _changes?.Gone.Clear();
        if (handles.Count > 0 || gone.Count > 0) RefreshDirectionArrows(db, tr, handles, gone);
    }

    static Point2 Mid(Segment s) => s.PointAt(s.Length / 2);

    public static Polyline ToPolyline(LayoutPath p)
    {
        var pl = new Polyline { Layer = Conventions.LayerFor(p.IsSpur, p.IsTwoWay, p.IsCrab), ColorIndex = Commands.InitCommands.ByLayer };
        int i = 0;
        foreach (var s in p.Segments.SelectMany(SplitWideArc))
        {
            double bulge = s is ArcSeg a ? Bulge.FromSweepDeg(a.SweepDeg) : 0;
            pl.AddVertexAt(i++, new Point2d(s.Start.X, s.Start.Y), bulge, 0, 0);
        }
        pl.AddVertexAt(i, new Point2d(p.End.X, p.End.Y), 0, 0, 0);
        return pl;
    }

    // bulge = tan(sweep/4) blows up at 360°; halve anything over 180°.
    private static IEnumerable<Segment> SplitWideArc(Segment s)
    {
        if (s is ArcSeg a && Math.Abs(a.SweepDeg) > 180)
        {
            var h = new ArcSeg(a.Center, a.Start, a.SweepDeg / 2);
            return new Segment[] { h, new ArcSeg(a.Center, h.End, a.SweepDeg / 2) };
        }
        return new[] { s };
    }

    /// <summary>Deletes every direction arrow and inserts one at each path segment midpoint, shaped by the path type (<see cref="Conventions.DirBlockFor"/>), and one at each conveyor segment midpoint.</summary>
    public static void RefreshDirectionArrows(Database db, Transaction tr)
    {
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
            if (tr.GetObject(id, OpenMode.ForRead) is BlockReference br && !br.IsErased &&
                (DrawingReader.Eq(br.Layer, Conventions.LayerDir) || Conventions.DirBlockNames.Any(n => DrawingReader.Eq(DrawingReader.BlockName(br, tr), n))))
            {
                br.UpgradeOpen();
                br.Erase();
            }
        var layout = DrawingReader.Read(db, tr);
        foreach (var p in layout.Paths) InsertArrows(db, tr, p.Segments, Conventions.DirBlockFor(p.IsSpur, p.IsTwoWay, p.IsCrab));
        // conveyors (AGV_CONV and picture-only AGV_3D_CONV) flow in drawing order: one-way arrows on the same layer; nothing reads arrows back
        foreach (var c in layout.Conveyors) InsertArrows(db, tr, c.Segments, Conventions.DirBlockName);
    }

    /// <summary>The arrows of the given paths and conveyors only: their arrows sit at their segment midpoints, so the ones there (and at alsoAt, where
    /// erased paths had theirs) are replaced and every other arrow stays. Handles that are no path or conveyor any more are skipped.</summary>
    public static void RefreshDirectionArrows(Database db, Transaction tr, IReadOnlyCollection<string> pathHandles, IEnumerable<Point2>? alsoAt = null)
    {
        var paths = new List<LayoutPath>();
        var convs = new List<LayoutConveyor>();
        foreach (var h in pathHandles)
        {
            if (!(FromHandle(db, h) is { IsNull: false, IsErased: false } id) || !(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
            if (Conventions.PathLayers.Any(l => DrawingReader.Eq(e.Layer, l)) && DrawingReader.ReadPath(e, Conventions.KindOfLayer(e.Layer)) is { } p) paths.Add(p);
            else if (e is Polyline cpl && (DrawingReader.Eq(e.Layer, Conventions.LayerConv) || DrawingReader.Eq(e.Layer, Conventions.Layer3dConv))
                && DrawingReader.ReadConveyor(cpl, DrawingReader.Eq(e.Layer, Conventions.Layer3dConv)) is { } c) convs.Add(c);
        }
        var mids = paths.SelectMany(p => p.Segments).Concat(convs.SelectMany(c => c.Segments)).Select(Mid).Concat(alsoAt ?? Enumerable.Empty<Point2>()).ToList();
        if (mids.Count == 0) return;
        double tol = 1e-6 * DrawingUnits.PerMeter;
        bool AtMid(Point2 q) => mids.Any(m => Math.Abs(m.X - q.X) <= tol && Math.Abs(m.Y - q.Y) <= tol);
        int erased = 0;
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
            if (tr.GetObject(id, OpenMode.ForRead) is BlockReference br && !br.IsErased && DrawingReader.Eq(br.Layer, Conventions.LayerDir) && AtMid(DrawingReader.Xy(br.Position)))
            {
                br.UpgradeOpen();
                br.Erase();
                erased++;
            }
        if (erased > 0)
        {
            // another path crossing right at that midpoint had its arrow there too: it gets it back
            var mine = new HashSet<string>(pathHandles);
            foreach (var p in DrawingReader.Read(db, tr).Paths.Where(p => !mine.Contains(p.Id)))
                InsertArrows(db, tr, p.Segments.Where(s => AtMid(Mid(s))), Conventions.DirBlockFor(p.IsSpur, p.IsTwoWay, p.IsCrab));
        }
        foreach (var p in paths) InsertArrows(db, tr, p.Segments, Conventions.DirBlockFor(p.IsSpur, p.IsTwoWay, p.IsCrab));
        foreach (var c in convs) InsertArrows(db, tr, c.Segments, Conventions.DirBlockName);
    }

    static void InsertArrows(Database db, Transaction tr, IEnumerable<Segment> segs, string block)
    {
        foreach (var s in segs)
        {
            var mid = s.PointAt(s.Length / 2);
            double ang;
            if (s is ArcSeg a) ang = Math.Atan2(mid.Y - a.Center.Y, mid.X - a.Center.X) + (a.SweepDeg >= 0 ? Math.PI / 2 : -Math.PI / 2);
            else ang = Math.Atan2(s.End.Y - s.Start.Y, s.End.X - s.Start.X);
            // ArrowSize meters, but at most 80% of the piece so arrows on short arcs do not pile up
            double lenM = s.Length / DrawingUnits.PerMeter, sizeM = Math.Min(DrawingUnits.ArrowMeters, 0.8 * lenM);
            if (sizeM <= 0) continue;
            InsertBlock(db, tr, block, Conventions.LayerDir, mid, ang, null, sizeM / Conventions.ArrowDefMeters);
        }
    }

    /// <summary>Block definitions are drawn for meters; the reference is scaled by DrawingUnits.PerMeter so symbols keep their real size in mm drawings.</summary>
    public static ObjectId InsertBlock(Database db, Transaction tr, string blockName, string layer, Point2 pos, double rotation, IDictionary<string, string>? attrs, double sizeFactor = 1.0)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (!bt.Has(blockName)) throw new InvalidOperationException($"블록 정의 '{blockName}'이 없습니다. AGVINIT을 먼저 실행하세요.");
        var defId = bt[blockName];
        var br = new BlockReference(new Point3d(pos.X, pos.Y, 0), defId) { Layer = layer, Rotation = rotation, ScaleFactors = new Scale3d(DrawingUnits.PerMeter * sizeFactor), ColorIndex = Commands.InitCommands.ByLayer };
        var id = Append(db, tr, br);
        if (attrs == null) return id;
        var def = (BlockTableRecord)tr.GetObject(defId, OpenMode.ForRead);
        foreach (ObjectId eid in def)
        {
            if (!(tr.GetObject(eid, OpenMode.ForRead) is AttributeDefinition ad) || ad.Constant) continue;
            var ar = new AttributeReference();
            ar.SetAttributeFromBlock(ad, br.BlockTransform);
            ar.Layer = br.Layer;
            ar.ColorIndex = Commands.InitCommands.ByLayer;
            ar.TextString = attrs.TryGetValue(ad.Tag, out var v) ? v ?? "" : ad.TextString;
            try { br.AttributeCollection.AppendAttribute(ar); } catch { ar.Dispose(); throw; }
            tr.AddNewlyCreatedDBObject(ar, true);
        }
        return id;
    }

    /// <summary>Sets one attribute of a block reference; false when it has no such tag.</summary>
    public static bool SetAttribute(Transaction tr, ObjectId brId, string tag, string value)
    {
        var br = (BlockReference)tr.GetObject(brId, OpenMode.ForRead);
        foreach (ObjectId aid in br.AttributeCollection)
            if (tr.GetObject(aid, OpenMode.ForRead) is AttributeReference ar && !ar.IsErased && string.Equals(ar.Tag, tag, StringComparison.OrdinalIgnoreCase))
            {
                ar.UpgradeOpen();
                ar.TextString = value;
                return true;
            }
        return false;
    }

    public static ObjectId FromHandle(Database db, string handle)
    {
        if (!long.TryParse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h)) return ObjectId.Null;
        return db.TryGetObjectId(new Handle(h), out var id) ? id : ObjectId.Null;
    }

    /// <summary>The one way ASH adds an object to model space: it is counted, so the command ends with the selection that makes ZWCAD draw it
    /// (<see cref="DrawingReader.SyncAppended"/>). Added past this, it exists but may stay invisible.</summary>
    internal static ObjectId Append(Database db, Transaction tr, Entity e)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        ObjectId id;
        try { id = ms.AppendEntity(e); } catch { e.Dispose(); throw; } // not database-resident yet: nobody else will dispose it
        tr.AddNewlyCreatedDBObject(e, true);
        DrawingReader.NoteAppended(db, id);
        return id;
    }
}
