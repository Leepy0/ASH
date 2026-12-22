using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Input;
using ASH.Core.Layout;
using ASH.Core.Traffic;

namespace ASH.Core;

/// <summary>Runs the check, the traffic generators, the cause analysis and the Excel input once on a small made-up layout, so the first real command of a
/// session does not pay for compiling that code and loading the Excel library (0.3 to 0.9 s on the first check or AGVEXCEL, 2026-12-22). For a worker thread
/// at plugin start: touches no drawing and no shared state; a temporary file in <paramref name="tempDir"/> is removed. Never throws.</summary>
public static class Warmup
{
    public static void Run(string tempDir, Action<string>? log = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Step(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { log?.Invoke($"미리 준비 {name}: {ex.GetType().Name}: {ex.Message}"); }
        }
        var l = new Layout.Layout();
        // a 9 x 9 grid of 10 m paths, two-way every third, with an arc: more than the index's threshold, so its code runs too
        for (int i = 0; i <= 8; i++)
        {
            l.Paths.Add(new LayoutPath("h" + i) { Segments = { new LineSeg(new Point2(0, i * 10), new Point2(80, i * 10)) } });
            l.Paths.Add(new LayoutPath("v" + i) { Segments = { new LineSeg(new Point2(i * 10, 0), new Point2(i * 10, 80)) } });
        }
        l.Paths.Add(new LayoutPath("a") { Segments = { new ArcSeg(new Point2(-5, 0), new Point2(0, 0), 180) } });
        Step("경로", () =>
        {
            l.Paths = PathSplitter.SplitAll(l.Paths, 0.001).Paths;
            for (int i = 0; i < l.Paths.Count; i += 3) l.Paths[i].IsTwoWay = true;
            PathRenamer.Plan(l.Paths);
        });
        var p = new TrafficParams(2, 1);
        Step("교통제어", () =>
        {
            l.Blocks.AddRange(BlockGenerator.Generate(l, p).Blocks);
            l.Cps.AddRange(TrafficCpGenerator.Generate(l, p).Cps);
            l.Cps.Add(new LayoutCp { Name = "L001", Type = "load", Group = "G1", Position = new Point2(5, 0) });
            l.Cps.Add(new LayoutCp { Name = "U001", Type = "unload", Group = "G1", Position = new Point2(5, 80) });
            l.Cps.Add(new LayoutCp { Name = "S001", Type = "standby", Group = "G1", Position = new Point2(0, 45) });
        });
        Step("검증", () =>
        {
            var findings = LayoutChecker.Check(l, new CheckOptions());
            foreach (var f in findings) ObjectIndex.HandleOf(l, f.EntityId, f.Where);
            ObjectIndex.Build(l, 1);
            Cause.CauseFrame.StaticOf(l, new Settings.ProjectSettings(Scale: 1), null);
        });
        var xlsx = Path.Combine(tempDir, "lsh-warmup-" + Guid.NewGuid().ToString("N") + ".xlsx");
        Step("엑셀", () =>
        {
            ExcelTemplate.Write(xlsx, l, null, 1);
            ExcelTemplate.Update(xlsx, l, null, 1);
            using var wb = ExcelReader.Open(xlsx);
            var input = ExcelReader.Read(wb, out _);
            var marks = InputValidator.Validate(input, l.Cps.Select(c => c.Name).ToList());
            ExcelMarks.Apply(wb, marks);
            using var dump = new MemoryStream();
            wb.SaveAs(dump);
        });
        try { if (File.Exists(xlsx)) File.Delete(xlsx); } catch (Exception) { }
        log?.Invoke($"미리 준비 {sw.ElapsedMilliseconds} ms");
    }
}
