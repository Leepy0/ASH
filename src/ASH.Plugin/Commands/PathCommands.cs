using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Core.Traffic;
using ASH.Plugin.Cad;
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Runtime;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;
using CoreLayout = ASH.Core.Layout.Layout;

[assembly: CommandClass(typeof(ASH.Plugin.Commands.PathCommands))]

namespace ASH.Plugin.Commands;

public sealed class PathCommands
{
    // ---------- AGVPATH: PLINE inside the command, then tag the new polyline(s) ----------

    [CommandMethod("AGVPATH")]
    public void AgvPath()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        var key = Keyword(ed, KindPrompt, "O", "O", "T", "S", "C");
        if (key == null) return;
        var kind = KindOf(key);
        var db = doc.Database;
        ObjectId ms;
        using (var t = db.TransactionManager.StartTransaction()) ms = ModelSpaceId(db, t);
        // a layout sheet or the block editor would hand over sheet or block-local coordinates, which land as paths around 0,0 in model space
        if (db.CurrentSpaceId != ms) { ed.WriteMessage("\n경로는 모델 공간에서만 그립니다. 모델 탭(또는 레이아웃의 뷰포트 안)에서 다시 실행하세요."); return; }
        var added = new List<ObjectId>();
        // only model space: other commands (INSERT, paste, ASH's own block definitions) append polylines to block definitions in local coordinates
        ObjectEventHandler onAppend = (s, e) => { if (e.DBObject is Polyline pl && pl.OwnerId == ms) added.Add(pl.ObjectId); };
        db.ObjectAppended += onAppend;
        var inline = true;
        try
        {
            // PLINE runs INSIDE this command, so the command that Enter repeats is AGVPATH (with its type question), not a bare PLINE
            ed.Command("_.PLINE");
        }
        catch (ZwSoft.ZwCAD.Runtime.Exception ex) when (ex.ErrorStatus == ErrorStatus.UserBreak) { } // Esc during PLINE: keep what was drawn
        catch (System.Exception ex) when (added.Count == 0)
        {
            PluginLog.Write("AGVPATH: Editor.Command(PLINE) failed, starting PLINE after this command instead", ex);
            inline = false;
        }
        // Command returned but PLINE is still running: this ZWCAD does not wait for the user, so tag when PLINE ends instead
        var stillDrawing = inline && added.Count == 0 && (Application.GetSystemVariable("CMDNAMES") as string ?? "").IndexOf("PLINE", StringComparison.OrdinalIgnoreCase) >= 0;
        if (stillDrawing) PluginLog.Write("AGVPATH: Editor.Command(PLINE) returned while PLINE is running, tagging when it ends");
        if (inline && !stillDrawing) db.ObjectAppended -= onAppend;
        if (inline && !stillDrawing) TagNewPaths(doc, added, kind);
        else AgvPathDeferred(doc, added, onAppend, kind, startPline: !stillDrawing && !inline);
    }

    // Fallback when Editor.Command is not available: PLINE is queued, and the paths are tagged when it ends (Enter then repeats a bare PLINE).
    private static void AgvPathDeferred(Document doc, List<ObjectId> added, ObjectEventHandler onAppend, (bool Spur, bool Two, bool Crab) kind, bool startPline)
    {
        var db = doc.Database;
        CommandEventHandler? onEnd = null, onStart = null;
        var done = false;
        void Finish()
        {
            if (done) return;
            done = true;
            db.ObjectAppended -= onAppend;
            doc.CommandEnded -= onEnd;
            doc.CommandCancelled -= onEnd;
            doc.CommandFailed -= onEnd;
            doc.CommandWillStart -= onStart;
            TagNewPaths(doc, added, kind);
        }
        static bool IsPline(CommandEventArgs e) => e.GlobalCommandName.IndexOf("PLINE", StringComparison.OrdinalIgnoreCase) >= 0;
        onEnd = (s, e) => { if (IsPline(e)) Finish(); };
        // the PLINE end was missed (a nested PLINE may not report it): the next other command ends the watch, so it never collects that command's polylines
        onStart = (s, e) => { if (!IsPline(e)) Finish(); };
        doc.CommandEnded += onEnd;
        doc.CommandCancelled += onEnd;
        doc.CommandFailed += onEnd;
        doc.CommandWillStart += onStart;
        if (startPline) doc.SendStringToExecute("_.PLINE ", true, false, false);
    }

    private static void TagNewPaths(Document doc, List<ObjectId> added, (bool Spur, bool Two, bool Crab) kind)
    {
        var ed = doc.Editor;
        var label = PathKinds.Label(kind.Spur, kind.Two, kind.Crab);
        Run(doc, "AGVPATH", (d, tr) =>
        {
            var names = DrawingReader.Read(d, tr).Paths.Select(p => p.Name).ToList();
            var ms = ModelSpaceId(d, tr);
            var made = new List<string>();
            foreach (var id in added.Where(i => !i.IsErased).ToList())
            {
                var pl = (Polyline)tr.GetObject(id, OpenMode.ForWrite);
                if (pl.OwnerId != ms) continue;
                var drawn = DrawingReader.ReadPath(pl, kind); // its straight lines and arcs, in the order drawn
                if (drawn == null) continue;
                // PLINE joins consecutive segments into one polyline; each line (or arc) becomes a path of its own
                var pieces = PathConvert.Pieces(drawn.Segments, kind, names);
                DrawingWriter.ReplacePaths(d, tr, new[] { pl.Handle.ToString() }, pieces);
                made.AddRange(pieces.Select(p => p.Id));
                ed.WriteMessage(pieces.Count == 1
                    ? $"\n경로 {pieces[0].Name} 추가 ({label})."
                    : $"\n경로 {pieces[0].Name} ~ {pieces[pieces.Count - 1].Name} {pieces.Count}개 추가 ({label}).");
            }
            AutoConnect(d, tr, ed, made);
            return made.Count > 0;
        }, nameUntagged: false); // the just-drawn PLINE may sit on a path layer (the current layer): it becomes pieces below, not a named path
    }

    // ---------- AGVCONVERT: lines/polylines drawn with ordinary tools -> one-way paths, then split at every crossing ----------

    [CommandMethod("AGVCONVERT", CommandFlags.UsePickSet)]
    public void AgvConvert() => Run(Doc, "AGVCONVERT", (db, tr) =>
    {
        var ids = ConvertTargets(Ed, db, tr);
        if (ids == null) return false;
        var (_, made) = ConvertPaths(db, tr, Ed, ids);
        if (made.Count == 0) { FinalStatus = "AGVCONVERT: 변환할 선·폴리선 없음"; return false; }
        AutoConnect(db, tr, Ed, made);
        var layout = DrawingReader.Read(db, tr); // every path, new and old, as AGVSPLIT with Enter
        SplitCuts(db, tr, Ed, layout.Paths, layout.Tolerance);
        Ed.WriteMessage("\n" + PathConvert.Guidance);
        return true;
    });

    /// <summary>Turns the lines/polylines among ids into one-way paths and prints the summary (what was skipped, and why). Returns how many objects were
    /// converted and the ids of the new paths (empty when nothing converted: the drawing is untouched then).</summary>
    private static (int Sources, List<string> Made) ConvertPaths(Database db, Transaction tr, Editor ed, ObjectId[] ids)
    {
        var names = DrawingReader.Read(db, tr).Paths.Select(p => p.Name).ToList();
        var skipped = new Dictionary<string, int>();
        var sources = new List<string>();
        var made = new List<LayoutPath>();
        var ms = ModelSpaceId(db, tr);
        foreach (var id in ids)
        {
            if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e.IsErased) continue;
            var locked = ((LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead)).IsLocked;
            // a layout's or a block's objects are in sheet or block-local coordinates: as paths they would land around 0,0
            var why = e.OwnerId != ms ? "모델 공간 밖(레이아웃·블록 편집기)" : PathConvert.SkipReason(ConvertType(e), e.Layer, locked, Conventions.PathLayers);
            // drawn order, XData ignored: every converted path is one-way from the start point to the end point
            var segs = why != null ? null : e is Polyline2d p2 ? DrawingReader.Segments(p2, tr) : DrawingReader.Segments(e);
            if (why == null && (segs == null || segs.Count == 0)) why = "길이 0";
            if (why != null) { skipped[why] = (skipped.TryGetValue(why, out var n) ? n : 0) + 1; continue; }
            made.AddRange(PathConvert.Pieces(segs!, (false, false, false), names));
            sources.Add(e.Handle.ToString());
        }
        ed.WriteMessage("\n" + PathConvert.Summary(sources.Count, made.Count, skipped));
        if (made.Count == 0) return (0, new List<string>());
        var added = DrawingWriter.ReplacePaths(db, tr, sources, made);
        // the "lines vanish" report: whether the new paths are there, and where
        PluginLog.Write($"변환: 원본 {sources.Count}개 지움, 경로 {added.Count}개 추가 ({string.Join(", ", made.Take(3).Select(p => p.Id + " " + p.Start.X.ToString("0.###", CultureInfo.InvariantCulture) + "," + p.Start.Y.ToString("0.###", CultureInfo.InvariantCulture)))}{(made.Count > 3 ? " …" : "")})");
        return (sources.Count, made.Select(p => p.Id).ToList());
    }

    // ---------- AGVTIDY: convert, connect end gaps, split at crossings, check -- the usual first clean-up of a drawn layout in one step ----------

    [CommandMethod("AGVTIDY", CommandFlags.UsePickSet)]
    public void AgvTidy() => Run(Doc, "AGVTIDY", (db, tr) =>
    {
        var ids = TidyTargets(Ed, db, tr);
        if (ids == null) return false; // Esc: nothing happened
        // the order of AGVCONVERT: connect before splitting, so an end that overshoots another path is pulled back instead of left as a stub
        var (sources, made) = ConvertPaths(db, tr, Ed, ids);
        int linked = 0, cuts = 0;
        if (made.Count > 0)
        {
            linked = AutoConnect(db, tr, Ed, made);
            var layout = DrawingReader.Read(db, tr);
            cuts = SplitCuts(db, tr, Ed, layout.Paths, layout.Tolerance);
        }
        // the check as AGVCHECK prints it (list in the palette, zoom to the first problem), without its questions
        var check = DrawingReader.Read(db, tr);
        var findings = CheckCommands.Report(Ed, check);
        CheckCommands.Publish(Ed, check, findings);
        var line = $"변환 {sources} · 분할 {cuts} · 연결 {linked} · 오류 {findings.Count(f => ModelCommands.Blocking.Contains(f.Code))}";
        Ed.WriteMessage("\n" + line);
        FinalStatus = "AGVTIDY: " + line;
        return made.Count > 0;
    });

    // Already selected, a selection, or Enter for everything on the layer of one picked object. Null: Esc.
    private static ObjectId[]? TidyTargets(Editor ed, Database db, Transaction tr)
    {
        var imp = Implied(ed);
        if (imp != null) return imp;
        var sel = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n정리할 선·폴리선 선택 (Enter: 레이어 전체)" });
        if (sel.Status == PromptStatus.OK) return sel.Value.GetObjectIds();
        // Enter on an empty selection (ZWCAD reports it as None or Error, depending on the build); Esc is Cancel
        return sel.Status == PromptStatus.None || sel.Status == PromptStatus.Error ? LayerObjects(ed, db, tr, "\n정리할 레이어의 객체 하나 선택") : null;
    }

    internal static ObjectId ModelSpaceId(Database db, Transaction tr) => ((BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))[BlockTableRecord.ModelSpace];

    // PICKFIRST: what was selected before the command; the selection is cleared so it does not linger.
    private static ObjectId[]? Implied(Editor ed)
    {
        var imp = ed.SelectImplied();
        if (imp.Status != PromptStatus.OK || imp.Value.Count == 0) return null;
        ed.SetImpliedSelection(new ObjectId[0]);
        return imp.Value.GetObjectIds();
    }

    // Everything on the layer of one picked object. Never the whole drawing: walls are lines too.
    private static ObjectId[]? LayerObjects(Editor ed, Database db, Transaction tr, string msg)
    {
        var pick = ed.GetEntity(msg);
        if (pick.Status != PromptStatus.OK) return null;
        var layer = ((Entity)tr.GetObject(pick.ObjectId, OpenMode.ForRead)).Layer;
        var all = DrawingReader.OnLayer(db, layer)?.ToArray() ?? DrawingReader.AllModelSpace(db, tr)
            .Where(i => tr.GetObject(i, OpenMode.ForRead) is Entity e && DrawingReader.Eq(e.Layer, layer)).ToArray();
        ed.WriteMessage($"\n레이어 {layer}: 객체 {all.Length}개");
        return all;
    }

    // Already selected, a selection, or everything on the layer of one picked object.
    private static ObjectId[]? ConvertTargets(Editor ed, Database db, Transaction tr)
    {
        var imp = Implied(ed);
        if (imp != null) return imp;
        var mode = Keyword(ed, "\n변환 대상 [선택(S)/레이어(L)] <선택>", "S", "S", "L");
        if (mode == null) return null;
        if (mode == "S")
        {
            // no type filter: splines and other objects are selected too, so the summary can say they were skipped
            var sel = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n경로로 바꿀 선·폴리선 선택" });
            return sel.Status == PromptStatus.OK ? sel.Value.GetObjectIds() : null;
        }
        return LayerObjects(ed, db, tr, "\n변환할 레이어의 객체 하나 선택");
    }

    private static string ConvertType(Entity e) => e switch
    {
        Line _ => "LINE",
        Arc _ => "ARC",
        Polyline _ => "LWPOLYLINE",
        Polyline2d p => p.PolyType == Poly2dType.SimplePoly ? "POLYLINE2D" : PathConvert.FittedPolyline2d,
        Polyline3d _ => "3D POLYLINE",
        _ => e.GetRXClass().DxfName,
    };

    // ---------- path type ----------

    private const string KindPrompt = "\n경로 종류 [단방향(O)/양방향(T)/지선(S)/크랩(C)] <단방향>";

    /// <summary>O one-way, T two-way, S spur, C crab (the four AutoMod path types).</summary>
    private static (bool Spur, bool Two, bool Crab) KindOf(string key) => key switch
    {
        "T" => (false, true, false),
        "S" => (true, false, false),
        "C" => (false, false, true),
        _ => (false, false, false),
    };

    [CommandMethod("AGVPTYPE", CommandFlags.UsePickSet)]
    public void AgvPType() => Run(Doc, "AGVPTYPE", (db, tr) =>
    {
        var ids = SelectPaths(Ed, tr, "\n종류를 바꿀 경로 선택");
        if (ids.Count == 0) return false;
        var key = Keyword(Ed, KindPrompt, "O", "O", "T", "S", "C");
        if (key == null) return false;
        var kind = KindOf(key);
        foreach (var id in ids) SetKind((Entity)tr.GetObject(id, OpenMode.ForWrite), kind, tr);
        ArrowScope = ids.Select(i => i.Handle.ToString()).ToList();
        Ed.WriteMessage($"\n경로 {ids.Count}개를 {PathKinds.Label(kind.Spur, kind.Two, kind.Crab)}(으)로 변경.");
        return true;
    });

    private static void SetKind(Entity e, (bool Spur, bool Two, bool Crab) kind, Transaction tr)
    {
        var x = XData.ReadPath(e);
        e.Layer = Conventions.LayerFor(kind.Spur, kind.Two, kind.Crab);
        XData.WritePath(e, x?.Name ?? "?" + e.Handle, x?.Reversed ?? false, kind, tr);
    }

    // Type brush: pick the type once, then click a path or drag a window/crossing box over many, again and again; each pick is committed at once
    // (Esc keeps the picks so far). Non-path objects in the pick are skipped. Enter or Esc ends.
    [CommandMethod("AGVPBRUSH")]
    public void AgvPBrush()
    {
        var key = Keyword(Ed, KindPrompt, "O", "O", "T", "S", "C");
        if (key == null) return;
        var kind = KindOf(key);
        var label = PathKinds.Label(kind.Spur, kind.Two, kind.Crab);
        int n = 0;
        while (true)
        {
            // no selection filter: a filtered-out click would end the pick like Enter and stop the brush; non-paths are skipped below instead.
            // SingleOnly: one click or one box ends the pick, so the change shows at once without an extra Enter
            var r = Ed.GetSelection(new PromptSelectionOptions
            {
                MessageForAdding = $"\n{label}(으)로 바꿀 경로 클릭 또는 범위 선택 (Enter 끝)",
                SingleOnly = true,
                RejectObjectsOnLockedLayers = true,
            });
            if (r.Status != PromptStatus.OK || r.Value == null) break;
            var ids = r.Value.GetObjectIds();
            if (ids.Length == 0) continue;
            Run(Doc, "AGVPBRUSH", (db, tr) =>
            {
                var changed = new List<string>();
                foreach (var id in ids)
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not Entity e || e.IsErased) continue;
                    if (!Conventions.PathLayers.Any(l => DrawingReader.Eq(e.Layer, l))) continue;
                    e.UpgradeOpen();
                    SetKind(e, kind, tr);
                    changed.Add(e.Handle.ToString());
                }
                if (changed.Count == 0) { Ed.WriteMessage(ids.Length == 1 ? "\n경로가 아닙니다." : "\n범위 안에 경로가 없습니다."); return false; }
                n += changed.Count;
                ArrowScope = changed;
                FinalStatus = $"종류 붓: {label} {n}개";
                return true;
            });
        }
        if (n > 0) Ed.WriteMessage($"\n경로 {n}개를 {label}(으)로 변경.");
    }

    // ---------- connect, gaps, flow ----------

    /// <summary>Snaps the free ends of the given paths (null: every path) onto path ends or middles within the JoinGap setting; a middle is split there.
    /// Prints each connection; returns how many there were.</summary>
    private static int AutoConnect(Database db, Transaction tr, Editor ed, ICollection<string>? ids, ICollection<string>? avoid = null)
    {
        var layout = DrawingReader.Read(db, tr);
        double gap = DrawingUnits.JoinGapMeters * DrawingUnits.PerMeter;
        if (!(gap > layout.Tolerance)) return 0;
        var r = PathConnect.Connect(layout.Paths, ids, gap, layout.Tolerance, avoid);
        if (r.Notes.Count == 0) return 0;
        DrawingWriter.ReplacePaths(db, tr, r.Removed, r.Added);
        foreach (var note in r.Notes) ed.WriteMessage("\n연결: " + note);
        return r.Notes.Count;
    }

    [CommandMethod("AGVCONNECT", CommandFlags.UsePickSet)]
    public void AgvConnect() => Run(Doc, "AGVCONNECT", (db, tr) =>
    {
        if (!(DrawingUnits.JoinGapMeters > 0)) { FinalStatus = "AGVCONNECT: 연결 거리 0 (설정 JoinGap)"; Ed.WriteMessage("\n설정의 경로 자동 연결 거리(JoinGap)가 0입니다."); return false; }
        var ids = Preselected(Ed, tr);
        if (ids.Count == 0)
        {
            var mode = Keyword(Ed, "\n연결 대상 [선택(S)] <전체>", "", "S");
            if (mode == null) return false;
            if (mode == "S" && (ids = SelectPaths(Ed, tr, "\n끝을 이을 경로 선택")).Count == 0) return false;
        }
        int n = AutoConnect(db, tr, Ed, ids.Count == 0 ? null : ids.Select(i => i.Handle.ToString()).ToList());
        FinalStatus = n == 0 ? "AGVCONNECT: 연결 없음" : $"AGVCONNECT: 연결 {n}곳";
        Ed.WriteMessage($"\n연결 {n}곳 (거리 {DrawingUnits.JoinGapMeters:0.###} m 안).");
        return true; // also when nothing joined: the gap markers are redrawn
    });

    // Commands after which the gap markers (AGV_PATH_GAP) are redrawn and counted in the status line.
    private static readonly HashSet<string> PathEditCommands = new HashSet<string>
        { "AGVPATH", "AGVCONVERT", "AGVTIDY", "AGVPTYPE", "AGVPBRUSH", "AGVREVERSE", "AGVOFFSET", "AGVARRAY", "AGVSPLIT", "AGVJOIN", "AGVFILLET", "AGVCONNECT" };

    /// <summary>Erases the old gap markers and circles every dangling end (layer colour) and one-way dead end (orange). Returns the status text.</summary>
    private static string RefreshGapMarkers(Database db, Transaction tr)
    {
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
            if (tr.GetObject(id, OpenMode.ForRead) is Entity e && !e.IsErased && DrawingReader.Eq(e.Layer, Conventions.LayerPathGap))
            {
                e.UpgradeOpen();
                e.Erase();
            }
        var gaps = PathConnect.Gaps(DrawingReader.Read(db, tr));
        double r = 0.25 * DrawingUnits.ArrowMeters * DrawingUnits.PerMeter;
        foreach (var g in gaps)
        {
            var c = new Circle(new ZwSoft.ZwCAD.Geometry.Point3d(g.At.X, g.At.Y, 0), ZwSoft.ZwCAD.Geometry.Vector3d.ZAxis, r) { Layer = Conventions.LayerPathGap, ColorIndex = g.Flow ? 30 : InitCommands.ByLayer };
            DrawingWriter.Append(db, tr, c);
        }
        int free = gaps.Count(g => !g.Flow), flow = gaps.Count - free;
        return (free > 0 ? $"끊긴 끝 {free}개" : "끊긴 끝 없음") + (flow > 0 ? $" · 흐름 막힘 {flow}곳" : "");
    }

    [CommandMethod("AGVFLOW")]
    public void AgvFlow()
    {
        List<LayoutPath>? paths = null;
        double size = 0;
        Run(Doc, "AGVFLOW", (db, tr) =>
        {
            paths = DrawingReader.Read(db, tr).Paths;
            size = DrawingUnits.ArrowMeters * DrawingUnits.PerMeter;
            FinalStatus = paths.Count == 0 ? "AGVFLOW: 경로 없음" : $"흐름 보기: 경로 {paths.Count}개";
            return false;
        }, refreshArrows: false);
        if (paths != null && paths.Count > 0) FlowPreview.Start(Doc, paths, size);
    }

    // ---------- edits ----------

    [CommandMethod("AGVREVERSE", CommandFlags.UsePickSet)]
    public void AgvReverse() => Run(Doc, "AGVREVERSE", (db, tr) =>
    {
        var ids = SelectPaths(Ed, tr, "\n방향을 뒤집을 경로 선택");
        foreach (var id in ids)
        {
            var e = (Entity)tr.GetObject(id, OpenMode.ForWrite);
            var x = XData.ReadPath(e);
            var kind = x is { } t ? (t.IsSpur, t.IsTwoWay, t.IsCrab) : Conventions.KindOfLayer(e.Layer);
            XData.WritePath(e, x?.Name ?? "?" + e.Handle, !(x?.Reversed ?? false), kind, tr);
        }
        ArrowScope = ids.Select(i => i.Handle.ToString()).ToList();
        Ed.WriteMessage($"\n경로 {ids.Count}개 방향 반전.");
        return ids.Count > 0;
    });

    // Three questions: base point, displacement (pick a point or type a value), reverse the new path's direction.
    // The side is the side of the picked point (typed value: the side of the base point) relative to the path's direction of travel.
    [CommandMethod("AGVOFFSET", CommandFlags.UsePickSet)]
    public void AgvOffset() => Run(Doc, "AGVOFFSET", (db, tr) =>
    {
        var layout = DrawingReader.Read(db, tr);
        var picked = Preselected(Ed, tr).Select(i => i.Handle.ToString()).ToHashSet();
        var paths = layout.Paths.Where(q => picked.Contains(q.Id)).ToList();
        if (paths.Count == 0)
        {
            var one = PickPath(Ed, layout, "\n복제할 경로 선택");
            if (one == null) return false;
            paths.Add(one);
        }
        var bp = Ed.GetPoint("\n기준점");
        if (bp.Status != PromptStatus.OK) return false;
        var dr = Ed.GetPoint(new PromptPointOptions("\n변위 (점을 찍거나 값을 입력)") { UseBasePoint = true, BasePoint = bp.Value, AllowArbitraryInput = true, AllowNone = false });
        double dist;
        var sidePoint = new Point2(bp.Value.X, bp.Value.Y);
        if (dr.Status == PromptStatus.OK)
        {
            dist = bp.Value.DistanceTo(dr.Value);
            sidePoint = new Point2(dr.Value.X, dr.Value.Y);
        }
        else if (dr.Status == PromptStatus.Keyword || dr.Status == PromptStatus.Other)
        {
            if (!double.TryParse(dr.StringResult, NumberStyles.Float, CultureInfo.InvariantCulture, out dist)) { Ed.WriteMessage("\n변위는 점을 찍거나 숫자를 입력하세요."); return false; }
        }
        else return false;
        if (!(dist > 0)) { Ed.WriteMessage("\n변위는 0보다 커야 합니다."); return false; }
        var rev = Keyword(Ed, "\n새 경로의 진행 방향을 뒤집을까요? [예(Y)/아니오(N)] <예>", "Y", "Y", "N");
        if (rev == null) return false;

        var taken = layout.Paths.Select(q => q.Name).ToList();
        var made = new List<LayoutPath>();
        foreach (var src in paths)
        {
            int side = PathOps.SideOf(src, sidePoint, layout.Tolerance);
            if (side == 0) side = 1; // base point on the path and a typed value: left of travel
            LayoutPath o;
            try { o = PathOps.Offset(src, side * dist, rev == "Y"); }
            catch (ArgumentException ex) { Ed.WriteMessage($"\n{src.Name}: {ex.Message}"); continue; }
            o.Name = AutoNamer.Next("P", taken);
            taken.Add(o.Name);
            made.Add(o);
            Ed.WriteMessage($"\n경로 {o.Name} 추가 ({src.Name}의 {(side > 0 ? "왼쪽" : "오른쪽")} {dist:0.###}).");
        }
        if (made.Count == 0) return false;
        DrawingWriter.ReplacePaths(db, tr, new string[0], made);
        var copies = made.Select(p => p.Id).ToList();
        AutoConnect(db, tr, Ed, copies, copies.Concat(paths.Select(p => p.Id)).ToList()); // never onto the source or another copy
        return true;
    });

    [CommandMethod("AGVARRAY", CommandFlags.UsePickSet)]
    public void AgvArray() => Run(Doc, "AGVARRAY", (db, tr) =>
    {
        ObjectId[] chosen;
        var imp = Ed.SelectImplied(); // already selected: use it right away
        if (imp.Status == PromptStatus.OK && imp.Value.Count > 0)
        {
            chosen = imp.Value.GetObjectIds();
            Ed.SetImpliedSelection(new ObjectId[0]);
        }
        else
        {
            var sel = Ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n배열 복제할 경로·CP·block 선택" });
            if (sel.Status != PromptStatus.OK) return false;
            chosen = sel.Value.GetObjectIds();
        }
        var picked = new HashSet<string>(chosen.Select(i => i.Handle.ToString()));
        var b = Ed.GetPoint("\n간격 기준점");
        if (b.Status != PromptStatus.OK) return false;
        var t = Ed.GetPoint(new PromptPointOptions("\n간격 끝점") { UseBasePoint = true, BasePoint = b.Value });
        if (t.Status != PromptStatus.OK) return false;
        var n = Ed.GetInteger(new PromptIntegerOptions("\n복제 개수") { LowerLimit = 1, DefaultValue = 1, UseDefaultValue = true });
        if (n.Status != PromptStatus.OK) return false;
        double dx = t.Value.X - b.Value.X, dy = t.Value.Y - b.Value.Y;

        var layout = DrawingReader.Read(db, tr);
        var pathNames = layout.Paths.Select(p => p.Name).ToList();
        var newPaths = new List<LayoutPath>();
        foreach (var p in layout.Paths.Where(p => picked.Contains(p.Id)))
            foreach (var c in PathOps.Array(p, dx, dy, n.Value))
            {
                if (pathNames.Contains(c.Name)) c.Name = AutoNamer.Next("P", pathNames);
                pathNames.Add(c.Name);
                newPaths.Add(c);
            }
        DrawingWriter.ReplacePaths(db, tr, new string[0], newPaths);
        var copies = newPaths.Select(p => p.Id).ToList();
        AutoConnect(db, tr, Ed, copies, copies.Concat(picked).ToList()); // never onto the source or another copy

        var cpNames = layout.Cps.Select(c => c.Name).ToList();
        int cps = 0;
        foreach (var cp in layout.Cps.Where(c => picked.Contains(c.Id)))
            for (int k = 1; k <= n.Value; k++)
            {
                var name = AutoNamer.Next(Prefix(cp.Name, AutoNamer.PrefixFor(cp.Type)), cpNames);
                cpNames.Add(name);
                DrawingWriter.AddCp(db, tr, new LayoutCp
                {
                    Name = name, Type = cp.Type, Group = cp.Group, Cap = cp.Cap,
                    Position = new Point2(cp.Position.X + dx * k, cp.Position.Y + dy * k),
                });
                cps++;
            }

        var blockNames = layout.Blocks.Select(x => x.Name).ToList();
        int blocks = 0;
        foreach (var bl in layout.Blocks.Where(x => picked.Contains(x.Id)))
            for (int k = 1; k <= n.Value; k++)
            {
                var name = AutoNamer.Next(Prefix(bl.Name, "B"), blockNames);
                blockNames.Add(name);
                double vx = dx * k, vy = dy * k;
                DrawingWriter.AddBlock(db, tr, new LayoutBlock
                {
                    Name = name, Cap = bl.Cap,
                    Rect = new Rect2(new Point2(bl.Rect.Min.X + vx, bl.Rect.Min.Y + vy), new Point2(bl.Rect.Max.X + vx, bl.Rect.Max.Y + vy)),
                });
                blocks++;
            }
        Ed.WriteMessage($"\n배열 복제: 경로 {newPaths.Count}개, CP {cps}개, block {blocks}개.");
        return newPaths.Count + cps + blocks > 0;
    });

    [CommandMethod("AGVSPLIT", CommandFlags.UsePickSet)]
    public void AgvSplit() => Run(Doc, "AGVSPLIT", (db, tr) =>
    {
        var layout = DrawingReader.Read(db, tr);
        var pre = Preselected(Ed, tr).Select(i => i.Handle.ToString()).ToHashSet();
        if (pre.Count > 0) // selected paths: split them at every crossing right away
            return SplitPaths(db, tr, Ed, layout.Paths.Where(q => pre.Contains(q.Id)).ToList(), layout.Tolerance);
        var mode = Keyword(Ed, "\n분할 대상 [선택(S)/점(P)] <전체>", "", "S", "P");
        if (mode == null) return false;
        if (mode == "P")
        {
            var pr = Ed.GetPoint("\n분할할 점");
            if (pr.Status != PromptStatus.OK) return false;
            var hit = LayoutChecker.Project(layout, new Point2(pr.Value.X, pr.Value.Y));
            if (hit == null) { Ed.WriteMessage("\n경로가 없습니다."); return false; }
            if (hit.Value.Offset > 10 * layout.Tolerance) { Ed.WriteMessage($"\n찍은 점이 가장 가까운 경로 {hit.Value.Path.Name}에서 {hit.Value.Offset:0.###} 떨어져 있습니다. 경로 위의 점을 찍으세요."); return false; }
            var pieces = PathSplitter.SplitAt(hit.Value.Path, new[] { hit.Value.Dist }, layout.Tolerance);
            if (pieces.Count < 2) { Ed.WriteMessage("\n경로 끝점이라 분할하지 않았습니다."); return false; }
            var taken = new HashSet<string>(layout.Paths.Select(q => q.Name));
            int k = 1;
            foreach (var piece in pieces)
            {
                while (!taken.Add(hit.Value.Path.Name + "_" + k)) k++; // same suffix skipping as PathSplitter.SplitAll
                piece.Name = hit.Value.Path.Name + "_" + k++;
            }
            DrawingWriter.ReplacePaths(db, tr, new[] { hit.Value.Path.Id }, pieces);
            Ed.WriteMessage($"\n경로 {hit.Value.Path.Name} → {string.Join(", ", pieces.Select(q => q.Name))}");
            return true;
        }
        var paths = layout.Paths;
        if (mode == "S")
        {
            var ids = new HashSet<string>(SelectPaths(Ed, tr, "\n분할할 경로 선택").Select(i => i.Handle.ToString()));
            paths = paths.Where(q => ids.Contains(q.Id)).ToList();
        }
        return SplitPaths(db, tr, Ed, paths, layout.Tolerance);
    });

    /// <summary>Splits the given paths at every intersection and rewrites the drawing. True when anything changed.</summary>
    internal static bool SplitPaths(Database db, Transaction tr, Editor ed, IReadOnlyList<LayoutPath> paths, double tol) => SplitCuts(db, tr, ed, paths, tol) > 0;

    /// <summary>As <see cref="SplitPaths"/>; returns how many cuts were made (every cut adds one piece).</summary>
    private static int SplitCuts(Database db, Transaction tr, Editor ed, IReadOnlyList<LayoutPath> paths, double tol)
    {
        var r = PathSplitter.SplitAll(paths, tol);
        var split = r.Paths.Where(p => p.Id.Contains("#")).ToList(); // pieces carry "<original id>#k"
        var removed = split.Select(p => p.Id.Substring(0, p.Id.IndexOf('#'))).Distinct().ToList();
        DrawingWriter.ReplacePaths(db, tr, removed, split);
        ed.WriteMessage($"\n교차 {r.IntersectionCount}개, 경로 {paths.Count}개 → {r.Paths.Count}개");
        return split.Count - removed.Count;
    }

    [CommandMethod("AGVJOIN", CommandFlags.UsePickSet)]
    public void AgvJoin() => Run(Doc, "AGVJOIN", (db, tr) =>
    {
        var layout = DrawingReader.Read(db, tr);
        var pre = Preselected(Ed, tr).Select(i => i.Handle.ToString()).ToHashSet();
        var sel = layout.Paths.Where(q => pre.Contains(q.Id)).ToList();
        LayoutPath? a, b;
        if (sel.Count == 2) (a, b) = InOrder(sel[0], sel[1], layout.Tolerance); // two selected: the order is found from where they touch
        else
        {
            a = PickPath(Ed, layout, "\n앞 경로 선택");
            b = a == null ? null : PickPath(Ed, layout, "\n뒤 경로 선택");
        }
        if (a == null || b == null || a == b) return false;
        var j = PathOps.Join(a, b, layout.Tolerance);
        if (j == null) { Ed.WriteMessage("\n앞 경로의 끝점과 뒤 경로의 시작점이 맞닿지 않습니다."); return false; }
        DrawingWriter.ReplacePaths(db, tr, new[] { a.Id, b.Id }, new[] { j });
        Ed.WriteMessage($"\n경로 {a.Name} + {b.Name} → {j.Name}");
        return true;
    });

    /// <summary>x then y when x ends where y starts, y then x when the other way round, else as given.</summary>
    private static (LayoutPath, LayoutPath) InOrder(LayoutPath x, LayoutPath y, double tol) =>
        x.End.DistanceTo(y.Start) <= tol ? (x, y) : y.End.DistanceTo(x.Start) <= tol ? (y, x) : (x, y);

    private const double DefaultFilletM = 1.2; // offered when no radius was ever entered: 1200 in a millimetre drawing

    // The last radius is kept per PC in ash.user.tsv, in meters so it means the same in drawings with other units.
    private static double SavedFillet()
    {
        try { var m = UserSettings.Load(UserSettings.DefaultPath).FilletRadiusM; return (m > 0 ? m : DefaultFilletM) * DrawingUnits.PerMeter; }
        catch (IOException) { return DefaultFilletM * DrawingUnits.PerMeter; }
        catch (UnauthorizedAccessException) { return DefaultFilletM * DrawingUnits.PerMeter; }
    }

    private static void SaveFillet(double radius)
    {
        try { var path = UserSettings.DefaultPath; (UserSettings.Load(path) with { FilletRadiusM = radius / DrawingUnits.PerMeter }).Save(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // What is rounded depends on what is selected: one path = every corner inside it, two paths = the corner where they meet.
    // Nothing selected: click a path near the corner (a one-segment path then asks for the path that continues it).
    [CommandMethod("AGVFILLET", CommandFlags.UsePickSet)]
    public void AgvFillet() => Run(Doc, "AGVFILLET", (db, tr) =>
    {
        var layout = DrawingReader.Read(db, tr);
        var pre = Preselected(Ed, tr).Select(i => i.Handle.ToString()).ToHashSet();
        var sel = layout.Paths.Where(q => pre.Contains(q.Id)).ToList();
        LayoutPath? a = null, b = null;
        Point2? near = null;
        if (sel.Count == 1) a = sel[0];
        else if (sel.Count == 2) (a, b) = InOrder(sel[0], sel[1], layout.Tolerance);
        else if (sel.Count == 0)
        {
            var pr = Ed.GetEntity("\n필렛할 경로 선택 (모서리 가까이를 클릭)");
            if (pr.Status != PromptStatus.OK) return false;
            a = layout.Paths.FirstOrDefault(q => q.Id == pr.ObjectId.Handle.ToString());
            if (a == null) { Ed.WriteMessage("\nAGV_PATH 계열 레이어의 경로가 아닙니다."); return false; }
            near = new Point2(pr.PickedPoint.X, pr.PickedPoint.Y);
            if (a.Segments.Count < 2)
            {
                b = PickPath(Ed, layout, "\n이어지는 경로 선택");
                if (b == null) return false;
                (a, b) = InOrder(a, b, layout.Tolerance);
                near = null;
            }
        }
        else { Ed.WriteMessage("\n경로를 1개(안의 모든 모서리) 또는 2개(두 경로, 떨어져 있어도 연장해 필렛)만 선택하세요."); return false; }

        double def = SavedFillet();
        var rr = Ed.GetDistance(new PromptDistanceOptions("\n반경") { AllowNegative = false, AllowZero = false, DefaultValue = def, UseDefaultValue = true });
        if (rr.Status != PromptStatus.OK) return false;
        SaveFillet(rr.Value);

        if (b == null) // corners inside one path (a polyline drawn with AGVPATH)
        {
            var r = PathOps.FilletCorners(a!, rr.Value, layout.Tolerance, near);
            if (r == null) { Ed.WriteMessage("\n둥글릴 모서리가 없습니다 (직선 두 개가 꺾여 만나는 곳이어야 합니다)."); return false; }
            var (path, rounded, skipped) = r.Value;
            if (rounded == 0) { Ed.WriteMessage($"\n반경 {rr.Value:0.###}에 비해 모서리 앞뒤 직선이 짧아 필렛할 수 없습니다: {string.Join(", ", skipped)}"); return false; }
            DrawingWriter.ReplacePaths(db, tr, new[] { a!.Id }, new[] { path });
            Ed.WriteMessage($"\n경로 {a.Name}: 작업 완료 (모서리 {rounded}개)" + (skipped.Count > 0 ? $", 반경에 비해 짧아 건너뜀 {skipped.Count}개: {string.Join(", ", skipped)}." : "."));
            return true;
        }

        // touching ends first; else (a gap, or crossing past each other) the two lines are extended to where they meet
        var f = PathOps.Fillet(a!, b, rr.Value, layout.Tolerance) ?? PathOps.FilletExtended(a!, b, rr.Value, layout.Tolerance);
        if (f == null) { Ed.WriteMessage("\n필렛 불가: 맞닿는 끝의 구간이 직선, 평행 아님, 연장선 교점이 두 경로 바깥 끝 사이, 반경에 비해 충분한 길이여야 합니다."); return false; }
        var names = new HashSet<string>(layout.Paths.Select(q => q.Name));
        string baseName = f.Value.Fillet.Name;
        for (int k = 1; names.Contains(f.Value.Fillet.Name); k++) f.Value.Fillet.Name = baseName + "_" + k;
        DrawingWriter.ReplacePaths(db, tr, new[] { a!.Id, b.Id }, new[] { f.Value.A, f.Value.Fillet, f.Value.B });
        Ed.WriteMessage($"\n작업 완료 (원호 경로 {f.Value.Fillet.Name}).");
        return true;
    });

    // ---------- arrows ----------

    // Saves the arrow length (meters) in ash.settings.tsv and redraws every arrow now. Enter keeps the length and just redraws (after editing the file by hand).
    [CommandMethod("AGVARROW")]
    public void AgvArrow()
    {
        var doc = Doc;
        if (!ExportCommands.TryLoadSettings(doc.Editor, out var s, out var dir)) return;
        var r = doc.Editor.GetDouble(new PromptDoubleOptions("\n방향표 길이 (m)") { DefaultValue = s.ArrowSize, UseDefaultValue = true, AllowNegative = false, AllowZero = false });
        if (r.Status != PromptStatus.OK) return;
        if (Math.Abs(r.Value - s.ArrowSize) > 1e-12) SettingsFile.Save(s with { ArrowSize = r.Value }, ASH.Core.Settings.ProjectFiles.Pick(dir, ExportCommands.SettingsFileName));
        // Run reads the length back from the file, so the redraw below uses the new value
        Run(doc, "AGVARROW", (db, tr) => FullArrows = true, unitsPerMeter: UnitScale.FromSettings(s));
    }

    // Other commands redraw only the arrows of the paths they change: this one deletes and redraws every path and conveyor arrow in the drawing
    // (after edits made with ZWCAD's own tools, e.g. a path stretched by its grips, or arrows left behind).
    [CommandMethod("AGVARROWALL")]
    public void AgvArrowAll() => Run(Doc, "AGVARROWALL", (db, tr) =>
    {
        // also redraws paths and conveyors that v0.38.2 ~ 0.38.6 left undrawn (they exist, the 찾기 tab selects them, but the screen shows nothing)
        int n = 0;
        foreach (var id in DrawingReader.ModelSpace(db, tr, OpenMode.ForRead))
            if (tr.GetObject(id, OpenMode.ForRead) is Entity e && !e.IsErased
                && (Conventions.PathLayers.Any(l => DrawingReader.Eq(e.Layer, l)) || DrawingReader.Eq(e.Layer, Conventions.LayerConv) || DrawingReader.Eq(e.Layer, Conventions.Layer3dConv))
                && !((LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead)).IsLocked)
            {
                e.UpgradeOpen();
                e.RecordGraphicsModified(true);
                n++;
            }
        Ed.WriteMessage($"\n경로·컨베이어 {n}개 다시 그림.");
        return FullArrows = true;
    });

    // ---------- helpers ----------

    private static Document Doc => Application.DocumentManager.MdiActiveDocument;
    private static Editor Ed => Doc.Editor;

    /// <summary>Runs body in one locked transaction; when it returns true, refreshes arrows (unless refreshArrows is false) and commits. Errors go to the command line.
    /// unitsPerMeter comes from settings the caller already loaded; null loads (or creates) ash.settings.tsv via ExportCommands.UnitsPerMeter.</summary>
    /// <summary>A body may set this for its final status line instead of "변경 없음" (returns false) or "완료" (returns true).</summary>
    internal static string? FinalStatus;

    /// <summary>A body that keeps path geometry (type, direction) or names conveyors sets the handles it changed. Paths added or erased through
    /// DrawingWriter.ReplacePaths are tracked without it. Only those arrows are redrawn; the whole drawing's only with FullArrows (AGVARROW, AGVARROWALL).</summary>
    internal static List<string>? ArrowScope;

    /// <summary>A body sets it to delete and redraw every arrow in the drawing (also arrows left behind by edits made with ZWCAD's own tools).</summary>
    internal static bool FullArrows;

    internal static void Run(Document doc, string cmd, Func<Database, Transaction, bool> body, bool refreshArrows = true, double? unitsPerMeter = null, bool nameUntagged = true)
    {
        DrawingUnits.PerMeter = unitsPerMeter ?? ExportCommands.UnitsPerMeter(doc.Editor);
        var saved = ExportCommands.SavedSettings();
        DrawingUnits.ArrowMeters = saved.ArrowSize;
        DrawingUnits.JoinGapMeters = saved.JoinGap;
        try
        {
            using (doc.LockDocument())
            using (DrawingReader.ShareScans(doc.Database)) // the body, arrows, CP layers and gap markers each scan model space: one selection for all
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                using (PluginLog.Time(cmd + " 준비")) InitCommands.Init(doc.Database, tr); // layers/blocks must exist before any Layer set or block insert
                FinalStatus = null;
                ArrowScope = null;
                FullArrows = false;
                bool changed;
                DrawingWriter.TrackArrows(new DrawingWriter.ArrowChanges());
                // lines put on a path layer by hand, and copies of paths: named before the body, so its reads, checks and new names see real paths
                List<(string Handle, string Name)> named;
                using (PluginLog.Time(cmd + " 이름 없는 경로")) named = nameUntagged ? DrawingWriter.NameUntaggedPaths(doc.Database, tr) : new List<(string Handle, string Name)>();
                if (named.Count > 0)
                    doc.Editor.WriteMessage(named.Count == 1
                        ? $"\n이름 없는(경로 레이어로 옮긴) 선 또는 복사로 이름이 겹친 경로에 새 이름 {named[0].Name} 부여."
                        : $"\n이름 없는(경로 레이어로 옮긴) 선 또는 복사로 이름이 겹친 경로 {named.Count}개에 새 이름 {named[0].Name} ~ {named[named.Count - 1].Name} 부여.");
                try { using (PluginLog.Time(cmd + " 본문")) changed = body(doc.Database, tr); }
                catch { DrawingWriter.TrackArrows(null); throw; }
                using (PluginLog.Time(cmd + " 그룹 목록")) RefreshCpGroups(doc.Database, tr);
                QueueNextSteps(changed || named.Count > 0 || cmd == "AGVEXCEL" || cmd == "AGVMODEL"); // these two write input.xlsx / the model beside the drawing
                if (!changed && named.Count == 0) { DrawingWriter.TrackArrows(null); Ui.PaletteStatus.Set(FinalStatus ?? $"{cmd}: 변경 없음"); FinalStatus = null; return; }
                var namedHandles = named.Select(n => n.Handle).ToList();
                using (PluginLog.Time(cmd + " 화살표"))
                    if (refreshArrows && changed && FullArrows) DrawingWriter.RefreshDirectionArrows(doc.Database, tr);
                    else if (refreshArrows && changed) DrawingWriter.RefreshChangedArrows(doc.Database, tr, (ArrowScope ?? new List<string>()).Concat(namedHandles));
                    else if (namedHandles.Count > 0) DrawingWriter.RefreshDirectionArrows(doc.Database, tr, namedHandles); // a body that changed nothing (or draws its own arrows): the named paths' arrows only
                DrawingWriter.TrackArrows(null);
                // a CAP typed in the properties panel, or a drawing older than the CAP 1 layer
                using (PluginLog.Time(cmd + " CP 레이어")) DrawingWriter.SyncTrafficCpLayers(doc.Database, tr);
                string? gaps = null;
                // markers only: a locked AGV_PATH_GAP layer or the like must not undo the edit
                try { if (PathEditCommands.Contains(cmd)) using (PluginLog.Time(cmd + " 끊긴 끝")) gaps = RefreshGapMarkers(doc.Database, tr); }
                catch (System.Exception ex) { PluginLog.Write("gap markers", ex); }
                using (PluginLog.Time(cmd + " 화면 반영"))
                {
                    DrawingReader.SyncAppended(doc.Database);
                    tr.TransactionManager.QueueForGraphicsFlush();
                }
                tr.Commit();
                try { doc.TransactionManager.FlushGraphics(); } catch (System.Exception ex) { PluginLog.Write(cmd + " graphics flush", ex); }
                if (gaps != null) doc.Editor.WriteMessage("\n" + gaps);
                Ui.PaletteStatus.Set((FinalStatus ?? $"{cmd} 완료") + (gaps != null ? " · " + gaps : ""));
                FinalStatus = null;
            }
        }
        catch (OperationCanceledException)
        {
            // Esc in a nested prompt: abort without committing
            Ui.PaletteStatus.Set($"{cmd} 취소");
        }
        catch (ZwSoft.ZwCAD.Runtime.Exception ex) when (ex.ErrorStatus == ErrorStatus.OnLockedLayer)
        {
            SayLocked(doc, cmd, ex);
        }
        catch (System.Exception ex)
        {
            doc.Editor.WriteMessage($"\n{cmd} 오류: {ex.GetType().Name}: {ex.Message}");
            PluginLog.Write(cmd + " failed", ex);
            Ui.PaletteStatus.Set($"{cmd} 오류: {ex.Message}");
            IssueCommands.OfferError(cmd, ex);
        }
        finally
        {
            DrawingUnits.PerMeter = 1.0;
        }
    }

    /// <summary>A command stopped at an object on a locked layer: the user's own lock, not a fault of the program, so the message names the layers to
    /// unlock instead of offering to report an error. Nothing was changed.</summary>
    internal static void SayLocked(Document doc, string cmd, System.Exception ex)
    {
        PluginLog.Write(cmd + " locked layer", ex);
        List<string> locked;
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            locked = ((LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead)).Cast<ObjectId>().Select(i => (LayerTableRecord)tr.GetObject(i, OpenMode.ForRead))
                .Where(l => l.IsLocked && l.Name.StartsWith("AGV_", StringComparison.OrdinalIgnoreCase)).Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var names = locked.Count > 0 ? ": " + string.Join(", ", locked) : "";
        doc.Editor.WriteMessage($"\n{Ui.PaletteStatus.NameOf(cmd)} 중단: 잠긴 레이어의 객체는 바꿀 수 없어 도면을 그대로 두었습니다. 레이어 잠금을 풀고 다시 하세요{names}");
        Ui.PaletteStatus.Set($"{cmd} 중단: 레이어 잠금을 푸세요{names}");
    }

    /// <summary>Hands the palette's "그룹 보기" list the CP groups as the command left them (also feeds the status line's hidden-group count). Never fails the command.</summary>
    private static void RefreshCpGroups(Database db, Transaction tr)
    {
        if (!Ui.PaletteStatus.WantsGroups) return;
        try { Ui.PaletteStatus.SetGroups(CpViewer.Scan(db, tr)); }
        catch (System.Exception ex) { PluginLog.Write("CP group list", ex); }
    }

    static bool _nextQueued, _nextFilled;

    /// <summary>The palette's "다음 할 일" list is refilled once the command is over and ZWCAD is idle (a full read and check of the drawing must not
    /// lengthen the command), coalescing several commands into one read, and only after a command that changed the drawing (or the first time).</summary>
    private static void QueueNextSteps(bool changed)
    {
        if (!Ui.NextStepsPanel.Wanted || (!changed && _nextFilled) || _nextQueued) return;
        _nextQueued = true;
        Application.Idle += NextStepsOnIdle;
    }

    /// <summary>The same idle read whether or not the drawing changed: step 5 opened, or a command wrote a file beside the drawing (settings, input.xlsx, model, job).</summary>
    internal static void RecountNextSteps()
    {
        _nextFilled = false;
        QueueNextSteps(false);
    }

    /// <summary>Hooked for the plugin's life (PluginEntry): another drawing made active is counted afresh, a closed last one clears the palette.</summary>
    internal static void HookDocuments()
    {
        Application.DocumentManager.DocumentActivated += OnActivated;
        Application.DocumentManager.DocumentDestroyed += OnDestroyed;
    }

    internal static void UnhookDocuments()
    {
        Application.DocumentManager.DocumentActivated -= OnActivated;
        Application.DocumentManager.DocumentDestroyed -= OnDestroyed;
        StopWaiting();
    }

    private static void OnActivated(object sender, DocumentCollectionEventArgs e)
    {
        try
        {
            if (!Ui.NextStepsPanel.Wanted) return;
            Ui.NextStepsPanel.Forget();
            RecountNextSteps();
        }
        catch (System.Exception ex) { PluginLog.Write("drawing activated", ex); }
    }

    private static void OnDestroyed(object sender, DocumentDestroyedEventArgs e)
    {
        try { if (Ui.NextStepsPanel.Wanted) RecountNextSteps(); } // the idle read clears the palette when no drawing is left
        catch (System.Exception ex) { PluginLog.Write("drawing closed", ex); }
    }

    // a command waited for input when the idle read came: the read waits for that command to end (once, not on every idle meanwhile)
    static Document? _waitDoc;

    private static void WaitForCommand(Document doc)
    {
        if (_waitDoc == doc) return;
        StopWaiting();
        _waitDoc = doc;
        doc.CommandEnded += AfterCommand;
        doc.CommandCancelled += AfterCommand;
        doc.CommandFailed += AfterCommand;
    }

    private static void StopWaiting()
    {
        var d = _waitDoc;
        _waitDoc = null;
        if (d == null) return;
        try
        {
            d.CommandEnded -= AfterCommand;
            d.CommandCancelled -= AfterCommand;
            d.CommandFailed -= AfterCommand;
        }
        catch (System.Exception ex) { PluginLog.Write("command wait unhook", ex); } // a closed drawing
    }

    private static void AfterCommand(object sender, CommandEventArgs e)
    {
        StopWaiting();
        RecountNextSteps();
    }

    // the newest idle refresh: a slower older one's result (still being checked off the main thread) is dropped
    static int _nextGen;

    /// <summary>On the main thread only what needs the drawing (one filtered selection and the read of ASH objects, plus the CP group list); the layout
    /// check, the files beside the drawing and the finder's index run on a worker, so a click right after a command is not kept waiting (0.3 s rule).
    /// The "작업 중" window shows if even the read takes long.</summary>
    private static void NextStepsOnIdle(object sender, EventArgs e)
    {
        Application.Idle -= NextStepsOnIdle;
        _nextQueued = false;
        if (!Ui.NextStepsPanel.Wanted) return;
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) { _nextGen++; Ui.NextStepsPanel.Forget(); return; }
        // reading and locking the drawing while another command waits for input would get in its way (as SaveCheck)
        if (!string.IsNullOrEmpty(Application.GetSystemVariable("CMDNAMES") as string)) { WaitForCommand(doc); return; }
        var before = DrawingUnits.PerMeter;
        int gen = ++_nextGen;
        try
        {
            double perMeter = UnitScale.FromSettings(ExportCommands.SavedSettings()); // the check's CP offset limit and the finder's lengths are in metres
            DrawingUnits.PerMeter = perMeter;
            CoreLayout layout;
            bool hasTemplate;
            using (Ui.BusyPopup.Work("목록 갱신"))
            using (PluginLog.Time("다음 할 일 읽기"))
            using (doc.LockDocument())
            using (DrawingReader.ShareScans(doc.Database, afterCommand: true)) // the command's own selection: no second walk of a 200 MB drawing
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                layout = DrawingReader.Read(doc.Database, tr);
                hasTemplate = SaveCheck.HasAshLayers(doc.Database, tr);
                RefreshCpGroups(doc.Database, tr); // another drawing made active has other groups
                tr.Commit();
            }
            _nextFilled = true;
            var name = doc.Name;
            bool objects = Ui.PaletteStatus.WantsObjects;
            Ui.MainThread.Background(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var steps = Ui.NextStepsPanel.Compute(name, layout, hasTemplate, perMeter);
                var items = objects ? ObjectIndex.Build(layout, perMeter) : null;
                PluginLog.Write($"시간 다음 할 일 검사(백그라운드) {sw.ElapsedMilliseconds} ms");
                return (steps, items);
            }, r =>
            {
                // a newer refresh, another drawing, or none: this one is out of date
                if (gen != _nextGen || Application.DocumentManager.MdiActiveDocument?.Name != name) return;
                Ui.NextStepsPanel.Apply(r.steps);
                if (r.items != null) Ui.PaletteStatus.SetObjects(r.items);
            }, "다음 할 일 목록");
        }
        catch (System.Exception ex) { PluginLog.Write("다음 할 일 목록", ex); } // never fails anything: the list just stays as it was
        finally { DrawingUnits.PerMeter = before; }
    }

    /// <summary>Paths that were already selected when the command started (PICKFIRST). The selection is cleared so it does not linger.</summary>
    private static List<ObjectId> Preselected(Editor ed, Transaction tr)
    {
        var res = new List<ObjectId>();
        var imp = ed.SelectImplied();
        if (imp.Status != PromptStatus.OK || imp.Value.Count == 0) return res;
        foreach (var id in imp.Value.GetObjectIds())
            if (tr.GetObject(id, OpenMode.ForRead) is Entity e && Conventions.PathLayers.Any(l => DrawingReader.Eq(e.Layer, l))) res.Add(id);
        if (res.Count > 0) ed.SetImpliedSelection(new ObjectId[0]);
        return res;
    }

    /// <summary>The selected paths if there are any, otherwise a prompt.</summary>
    private static List<ObjectId> SelectPaths(Editor ed, Transaction tr, string msg)
    {
        var pre = Preselected(ed, tr);
        if (pre.Count > 0) return pre;
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.LayerName, string.Join(",", Conventions.PathLayers)) });
        var r = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = msg }, filter);
        return r.Status == PromptStatus.OK ? r.Value.GetObjectIds().ToList() : new List<ObjectId>();
    }

    private static LayoutPath? PickPath(Editor ed, CoreLayout layout, string msg)
    {
        var r = ed.GetEntity(new PromptEntityOptions(msg));
        if (r.Status != PromptStatus.OK) return null;
        var p = layout.Paths.FirstOrDefault(q => q.Id == r.ObjectId.Handle.ToString());
        if (p == null) ed.WriteMessage("\nAGV_PATH 계열 레이어(AGV_PATH, _TWO, _SPUR, _CRAB)의 경로가 아닙니다.");
        return p;
    }

    /// <summary>Keyword prompt; Enter returns def. Null on cancel.</summary>
    internal static string? Keyword(Editor ed, string msg, string def, params string[] keys)
    {
        var o = new PromptKeywordOptions(msg) { AllowNone = true, AppendKeywordsToMessage = false };
        foreach (var k in keys) o.Keywords.Add(k);
        var r = ed.GetKeywords(o);
        if (r.Status == PromptStatus.None) return def;
        return r.Status == PromptStatus.OK ? (string.IsNullOrEmpty(r.StringResult) ? def : r.StringResult) : null;
    }

    // "T012" -> "T"; empty name -> fallback.
    private static string Prefix(string name, string fallback)
    {
        var p = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return p.Length > 0 ? p : fallback;
    }
}
