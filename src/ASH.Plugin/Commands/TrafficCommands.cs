using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Core.Traffic;
using ASH.Plugin.Cad;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Runtime;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(ASH.Plugin.Commands.TrafficCommands))]

namespace ASH.Plugin.Commands;

public sealed class TrafficCommands
{
    [CommandMethod("AGVBLOCKAUTO")]
    public void AgvBlockAuto() => RunWithSettings("AGVBLOCKAUTO", (db, tr, ed, p) => Blocks(db, tr, ed, p));

    /// <summary>블록 그리기: two corners of a rectangle (like RECTANG) become a block at once: the closed rectangle on AGV_BLOCK and its tag
    /// with the next free name B### and CAP 1. Repeats until Enter or Esc; the rectangles drawn so far stay (one Ctrl+Z takes them all back).</summary>
    [CommandMethod("AGVBLOCKDRAW")]
    public void AgvBlockDraw()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        PathCommands.Run(doc, "AGVBLOCKDRAW", (db, tr) =>
        {
            var layout = DrawingReader.Read(db, tr);
            var names = layout.Blocks.Select(b => b.Name).ToList();
            var made = new List<string>();
            while (true)
            {
                var next = AutoNamer.Next("B", names);
                var first = ed.GetPoint(new PromptPointOptions($"\nblock {next} 첫 구석 (Enter 종료)") { AllowNone = true });
                if (first.Status != PromptStatus.OK) break;
                var second = ed.GetCorner(new PromptCornerOptions("\n반대 구석", first.Value));
                if (second.Status != PromptStatus.OK) break;
                var a = first.Value; var c = second.Value;
                var rect = new Rect2(new Point2(System.Math.Min(a.X, c.X), System.Math.Min(a.Y, c.Y)), new Point2(System.Math.Max(a.X, c.X), System.Math.Max(a.Y, c.Y)));
                if (rect.Max.X - rect.Min.X <= 1e-9 || rect.Max.Y - rect.Min.Y <= 1e-9) { ed.WriteMessage("\n폭이나 높이가 0입니다. 다시 그리세요."); continue; }
                DrawingWriter.AddBlock(db, tr, new LayoutBlock { Name = next, Cap = 1, Rect = rect });
                tr.TransactionManager.QueueForGraphicsFlush();
                doc.TransactionManager.FlushGraphics();
                names.Add(next);
                made.Add(next);
                // a vehicle stopping inside would hold the block forever (same warning as block 자동 생성)
                var stops = BlockGenerator.StopCpsIn(layout, rect);
                ed.WriteMessage($"\nblock {next} 생성 (CAP 1){(stops.Count > 0 ? $". 경고: 안에 정차 CP {string.Join(", ", stops)}, 교착 위험" : "")}.");
            }
            if (made.Count > 0)
            {
                ed.WriteMessage($"\nblock {made.Count}개 그림: {string.Join(", ", made)}. 수용 대수는 block 태그의 CAP 속성으로 고칩니다.");
                PathCommands.FinalStatus = $"AGVBLOCKDRAW: block {made.Count}개";
            }
            return made.Count > 0;
        }, refreshArrows: false);
    }

    [CommandMethod("AGVCPAUTO")]
    public void AgvCpAuto() => RunWithSettings("AGVCPAUTO", (db, tr, ed, p) => Cps(db, tr, ed, p));

    [CommandMethod("AGVTRAFFIC")]
    public void AgvTraffic() => RunWithSettings("AGVTRAFFIC", (db, tr, ed, p) => Blocks(db, tr, ed, p) | Cps(db, tr, ed, p)); // | : run both

    /// <summary>Renames every block on AGV_BLOCK B001.. from the drawing origin (BlockGenerator.Renumber), hand-drawn rects included: one without a
    /// tag gets one at its centre. Nothing else in the drawing stores block names (traffic.tsv is rebuilt from geometry on export).</summary>
    [CommandMethod("AGVBLOCKNUM")]
    public void AgvBlockNum()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var ed = doc.Editor;
        PathCommands.Run(doc, "AGVBLOCKNUM", (db, tr) =>
        {
            var blocks = DrawingReader.Read(db, tr).Blocks;
            if (blocks.Count == 0) { ed.WriteMessage($"\n{Conventions.LayerBlock} 레이어에 닫힌 사각형(block)이 없습니다."); return false; }
            if (!Ui.ConfirmDialog.Ask("block 채번", $"block {blocks.Count}개", $"이름 B001~B{blocks.Count:D3}로 다시 붙임, 이전 결과·보고서의 이름과 달라짐", "Ctrl+Z")) { PathCommands.FinalStatus = "AGVBLOCKNUM: 취소"; return false; }
            var tagged = new HashSet<string>();
            int added = 0;
            foreach (var (b, name) in BlockGenerator.Renumber(blocks))
            {
                // a tag can sit inside two nested rects; only the first keeps it, the other gets its own
                var id = b.TagId.Length > 0 && tagged.Add(b.TagId) ? DrawingWriter.FromHandle(db, b.TagId) : ObjectId.Null;
                if (!id.IsNull && DrawingWriter.SetAttribute(tr, id, "NAME", name)) continue;
                var c = new Point2((b.Rect.Min.X + b.Rect.Max.X) / 2, (b.Rect.Min.Y + b.Rect.Max.Y) / 2);
                DrawingWriter.InsertBlock(db, tr, Conventions.BlockBlockName, Conventions.LayerBlock, c, 0, new Dictionary<string, string>
                {
                    ["NAME"] = name, ["CAP"] = (b.Cap > 0 ? b.Cap : 1).ToString(CultureInfo.InvariantCulture),
                });
                added++;
            }
            ed.WriteMessage($"\nblock {blocks.Count}개 채번: B001~B{blocks.Count:D3}, 원점(0,0)에서 가까운 순" +
                $"{(added > 0 ? $" (태그 없던 {added}개에 태그 추가)" : "")}. 이전 실행 결과·보고서의 block 이름은 바뀌지 않습니다.");
            return true;
        }, refreshArrows: false);
    }

    private static void RunWithSettings(string cmd, System.Func<Database, Transaction, Editor, TrafficParams, bool> body)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (!ExportCommands.TryLoadSettings(doc.Editor, out var s, out _)) { Ui.PaletteStatus.Set($"{cmd} 중단: 설정 파일 확인 (명령줄 참고)"); return; }
        double u = UnitScale.FromSettings(s); // settings are meters, the drawing is in drawing units
        var p = new TrafficParams(s.VehicleLength * u, s.VehicleWidth * u, s.SafetyGap * u, s.BlockReach * u, s.ClaimDist * u, s.CpSpacing * u);
        PathCommands.Run(doc, cmd, (db, tr) => body(db, tr, doc.Editor, p), refreshArrows: false, unitsPerMeter: u);
    }

    private static bool Blocks(Database db, Transaction tr, Editor ed, TrafficParams p)
    {
        var layout = DrawingReader.Read(db, tr);
        var prop = BlockGenerator.Generate(layout, p);
        var blocks = prop.Blocks;
        foreach (var g in prop.OverlapGroups)
        {
            var members = blocks.Where(b => g.Contains(b.Name)).ToList();
            if (members.Count < 2) continue; // an earlier merge already took them
            var merged = BlockGenerator.Merge(members, members[0].Name);
            // the union box can swallow a load/standby CP between the junctions: a vehicle stopping there would hold the merged block forever
            var stops = BlockGenerator.StopCpsIn(layout, merged.Rect);
            var warn = stops.Count > 0 ? $" (정차 CP {string.Join(", ", stops)}가 안에 들어가 교착 위험)" : "";
            var ans = PathCommands.Keyword(ed, $"\n{string.Join(", ", g)} 가까워 합칠까요?{warn} [Y/N] <{(stops.Count > 0 ? "N" : "Y")}>", stops.Count > 0 ? "N" : "Y", "Y", "N");
            if (ans == null) throw new System.OperationCanceledException(); // Run aborts the whole command, AGVTRAFFIC included
            if (ans != "Y") continue;
            blocks.Insert(blocks.IndexOf(members[0]), merged);
            blocks.RemoveAll(members.Contains);
        }
        foreach (var b in blocks) DrawingWriter.AddBlock(db, tr, b);
        foreach (var w in prop.Warnings) ed.WriteMessage($"\n경고: {w}");
        ed.WriteMessage($"\nblock {blocks.Count}개 생성{(blocks.Count > 0 ? ": " + string.Join(", ", blocks.Select(b => b.Name)) : "")}.");
        return blocks.Count > 0;
    }

    // Re-reads the drawing so blocks made earlier in the same transaction are seen.
    private static bool Cps(Database db, Transaction tr, Editor ed, TrafficParams p)
    {
        var prop = TrafficCpGenerator.Generate(DrawingReader.Read(db, tr), p);
        foreach (var cp in prop.Cps) DrawingWriter.AddCp(db, tr, cp);
        foreach (var w in prop.Warnings) ed.WriteMessage($"\n경고: {w}");
        ed.WriteMessage($"\n교통 CP {prop.Cps.Count}개 생성{(prop.Cps.Count > 0 ? ": " + string.Join(", ", prop.Cps.Select(c => c.Name)) : "")}.");
        return prop.Cps.Count > 0;
    }
}
