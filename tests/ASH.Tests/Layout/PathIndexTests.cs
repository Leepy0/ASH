using System;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Geometry;
using ASH.Core.Layout;
using ASH.Core.Traffic;
using ASH.Core.Cause;
using Xunit;

namespace ASH.Tests.Layout;

/// <summary>The index behind LayoutChecker.Project and the check's block-touch test must answer exactly as walking every path did (2026-12-22, 0.3 s rule).</summary>
public class PathIndexTests
{
    static ASH.Core.Layout.Layout Random(int seed, int paths, bool arcs)
    {
        var r = new Random(seed);
        var l = new ASH.Core.Layout.Layout();
        for (int i = 0; i < paths; i++)
        {
            var p = new LayoutPath("P" + i);
            var at = new Point2(r.NextDouble() * 500, r.NextDouble() * 300);
            int n = 1 + r.Next(4);
            for (int k = 0; k < n; k++)
            {
                if (arcs && r.Next(3) == 0)
                {
                    var c = new Point2(at.X + r.NextDouble() * 20 - 10, at.Y + r.NextDouble() * 20 - 10);
                    var a = new ArcSeg(c, at, r.NextDouble() * 300 - 150);
                    p.Segments.Add(a);
                    at = a.End;
                }
                else
                {
                    // grid-aligned ends now and then, so ties (two segments equally near) happen
                    var to = r.Next(4) == 0 ? new Point2(Math.Round(at.X / 10) * 10 + 10, Math.Round(at.Y / 10) * 10) : new Point2(at.X + r.NextDouble() * 60 - 30, at.Y + r.NextDouble() * 60 - 30);
                    if (r.Next(10) == 0) to = at; // zero length
                    p.Segments.Add(new LineSeg(at, to));
                    at = to;
                }
            }
            l.Paths.Add(p);
        }
        return l;
    }

    static (LayoutPath, double, double)? Walk(ASH.Core.Layout.Layout l, Point2 p) => LayoutChecker.ProjectWalk(l, p);

    [Theory, InlineData(1, false), InlineData(2, true), InlineData(3, true), InlineData(4, false)]
    public void Project_Is_The_Walk(int seed, bool arcs)
    {
        var l = Random(seed, 400, arcs);
        Assert.NotNull(PathIndex.For(l));
        var r = new Random(seed * 7);
        var points = Enumerable.Range(0, 3000).Select(_ => new Point2(r.NextDouble() * 900 - 200, r.NextDouble() * 700 - 200))
            .Concat(l.Paths.SelectMany(p => p.Segments).Select(s => s.Start)) // on a segment: ties between the ones meeting there
            .Concat(Enumerable.Range(0, 60).Select(i => new Point2(i * 10, Math.Round(r.NextDouble() * 30) * 10)))
            .Append(new Point2(1e7, -1e7));
        foreach (var p in points)
        {
            var a = LayoutChecker.Project(l, p);
            var b = Walk(l, p);
            Assert.True(a.HasValue == b.HasValue, p.ToString());
            Assert.Same(b!.Value.Item1, a!.Value.Path);
            Assert.Equal(b.Value.Item2, a.Value.Dist);
            Assert.Equal(b.Value.Item3, a.Value.Offset);
        }
    }

    [Fact]
    public void A_Changed_Path_Builds_A_New_Index()
    {
        var l = Random(5, 200, false);
        var first = PathIndex.For(l);
        Assert.Same(first, PathIndex.For(l));
        l.Paths[3].Segments[0] = new LineSeg(new Point2(-50, -50), new Point2(-40, -50));
        Assert.NotSame(first, PathIndex.For(l));
        var p = new Point2(-45, -49);
        Assert.Same(l.Paths[3], LayoutChecker.Project(l, p)!.Value.Path);
        l.Paths.Add(L.Line("new", -45, -48.5, -44, -48.5));
        Assert.Equal("new", LayoutChecker.Project(l, p)!.Value.Path.Name);
    }

    [Fact]
    public void Thin_And_Empty_Layouts()
    {
        var row = new ASH.Core.Layout.Layout();
        for (int i = 0; i < 300; i++) row.Paths.Add(L.Line("R" + i, i * 10, 0, i * 10 + 10, 0)); // one long row: zero height
        foreach (var p in new[] { new Point2(55, 3), new Point2(-5, 0), new Point2(3005, -1), new Point2(1500, 1e6) })
            Assert.Equal(Walk(row, p), LayoutChecker.Project(row, p));
        Assert.Null(LayoutChecker.Project(new ASH.Core.Layout.Layout(), new Point2(0, 0)));
    }

    [Theory, InlineData(10), InlineData(25)]
    public void Check_Finds_The_Same_With_And_Without_The_Index(int n)
    {
        var l = new ASH.Core.Layout.Layout();
        for (int i = 0; i <= n; i++) { l.Paths.Add(L.Line("h" + i, 0, i * 10, n * 10, i * 10)); l.Paths.Add(L.Line("v" + i, i * 10, 0, i * 10, n * 10)); }
        l.Paths = PathSplitter.SplitAll(l.Paths, 0.001).Paths;
        l.Blocks.AddRange(BlockGenerator.Generate(l, new(2, 1)).Blocks);
        l.Cps.AddRange(TrafficCpGenerator.Generate(l, new(2, 1)).Cps);
        // some that the check objects to: off the path, a block away from every path, a stop CP in a block
        l.Cps.Add(L.Cp("X1", 3, 4, "load", "G1"));
        l.Cps.Add(L.Cp("X2", -30, 5, "unload", "G1"));
        l.Blocks.Add(L.Block("BX", -100, -100, -90, -90));
        l.Blocks.Add(L.Block("BY", 9, 9, 11, 11));
        var with = LayoutChecker.Check(l, new CheckOptions(CpMaxOffset: 0.5));
        List<Finding> without;
        PathIndex.Off = true;
        try { without = LayoutChecker.Check(l, new CheckOptions(CpMaxOffset: 0.5)); }
        finally { PathIndex.Off = false; }
        Assert.Equal(without.Select(f => f.ToString()), with.Select(f => f.ToString()));
        Assert.Contains(with, f => f.Code == FindingCode.BlockTouchesNoPath);
        Assert.Contains(with, f => f.Code == FindingCode.CpOffPath);
    }

    [Fact]
    public void Generators_Give_The_Same_With_And_Without_The_Index()
    {
        var l = new ASH.Core.Layout.Layout();
        for (int i = 0; i <= 12; i++) { l.Paths.Add(L.Line("h" + i, 0, i * 10, 120, i * 10)); l.Paths.Add(L.Line("v" + i, i * 10, 0, i * 10, 120)); }
        l.Paths = PathSplitter.SplitAll(l.Paths, 0.001).Paths;
        string Run()
        {
            var b = BlockGenerator.Generate(l, new(2, 1));
            var copy = new ASH.Core.Layout.Layout { Paths = l.Paths, Blocks = b.Blocks, Tolerance = l.Tolerance };
            var c = TrafficCpGenerator.Generate(copy, new(2, 1));
            return string.Join("\n", b.Blocks.Select(x => x.Name + " " + x.Rect)) + "\n--\n" + string.Join("\n", c.Cps.Select(x => x.Name + " " + x.Position));
        }
        var with = Run();
        PathIndex.Off = true;
        string without;
        try { without = Run(); }
        finally { PathIndex.Off = false; }
        Assert.Equal(without, with);
    }
}

/// <summary>TrafficCpGenerator.Generate keeps its answer since names and the near-CP test became running state (2026-12-22): the walk it replaced, kept here.</summary>
public class TrafficCpGeneratorSameTests
{
    static CpProposal Before(ASH.Core.Layout.Layout l, TrafficParams p)
    {
        var cps = new List<LayoutCp>();
        var warns = new List<string>();
        var names = l.Cps.Select(c => c.Name).ToList();
        double dup = l.Tolerance * 10;
        void Add(Point2 pos)
        {
            if (l.Cps.Concat(cps).Any(c => c.Position.DistanceTo(pos) <= dup)) return;
            var n = AutoNamer.Next("T", names);
            names.Add(n);
            cps.Add(new LayoutCp { Name = n, Type = "traffic", Cap = CpTypes.DefaultCap("traffic"), Position = pos });
        }
        if (l.Blocks.Count == 0) warns.Add("block이 없습니다. AGVBLOCKAUTO를 먼저 실행하세요.");
        foreach (var b in l.Blocks)
            foreach (var path in l.Paths.SelectMany(TrafficCpGenerator.Directions))
            {
                if (path.Segments.All(sg => sg is LineSeg ls && TrafficCpGenerator.Outside(ls, b.Rect, l.Tolerance))) continue;
                var entries = TrafficCpGenerator.Entries(path, b.Rect, l.Tolerance, out var insideOnly);
                if (insideOnly && entries.Count == 0) { warns.Add($"{path.Name}: 경로가 {b.Name} 안에서만 존재하여 CP를 배치하지 않았습니다"); continue; }
                foreach (var d in entries)
                {
                    double at = d - p.EffectiveClaimDist;
                    if (at < 0) { at = l.Tolerance; warns.Add($"{path.Name}: ClaimDist 부족, {(d - at).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)} m에 배치"); }
                    Add(path.PointAt(at));
                }
            }
        if (p.SpacingCps && p.CpSpacing <= 0) warns.Add("CpSpacing는 0보다 커야 합니다");
        foreach (var path in l.Paths)
        {
            if (p.SpacingCps && p.CpSpacing > 0)
                for (double d = p.CpSpacing; d < path.Length - 1e-9; d += p.CpSpacing) Add(path.PointAt(d));
            if (p.CurveCps)
                foreach (var a in path.Segments.OfType<ArcSeg>()) { Add(a.Start); Add(a.End); }
        }
        return new CpProposal(cps, warns);
    }

    static string Text(CpProposal p) => string.Join("\n", p.Cps.Select(c => c.Name + " " + c.Position)) + "\n--\n" + string.Join("\n", p.Warnings);

    [Theory, InlineData(8, false), InlineData(15, true), InlineData(6, true)]
    public void Same_As_Before(int n, bool twoWayAndArcs)
    {
        var l = new ASH.Core.Layout.Layout();
        for (int i = 0; i <= n; i++) { l.Paths.Add(L.Line("h" + i, 0, i * 10, n * 10, i * 10)); l.Paths.Add(L.Line("v" + i, i * 10, 0, i * 10, n * 10)); }
        l.Paths = PathSplitter.SplitAll(l.Paths, 0.001).Paths;
        if (twoWayAndArcs)
        {
            for (int i = 0; i < l.Paths.Count; i += 3) l.Paths[i].IsTwoWay = true;
            l.Paths.Add(new LayoutPath("arc") { Segments = { new ArcSeg(new Point2(-5, 0), new Point2(0, 0), 180) } });
        }
        l.Blocks.AddRange(BlockGenerator.Generate(l, new(2, 1)).Blocks);
        l.Blocks.Add(L.Block("in", 1, 1, 9, 9)); // paths around it, none through
        l.Cps.Add(L.Cp("T007", 0, 0)); // numbering continues after the highest
        l.Cps.Add(L.Cp("T12x", 50, 50));
        foreach (var p in new[] { new TrafficParams(2, 1), new TrafficParams(2, 1, ClaimDist: 30), new TrafficParams(2, 1, CpSpacing: 3, SpacingCps: true, CurveCps: true), new TrafficParams(2, 1, CpSpacing: 0, SpacingCps: true) })
            Assert.Equal(Text(Before(l, p)), Text(TrafficCpGenerator.Generate(l, p)));
    }
}

/// <summary>DeadlockRisk's block grid (2026-12-22) leaves the succession of blocks as it was.</summary>
public class DeadlockRiskGridTests
{
    static string Text(Dictionary<string, Dictionary<string, double>> next) =>
        string.Join("\n", next.Select(kv => kv.Key + ": " + string.Join(", ", kv.Value.Select(x => x.Key + "=" + x.Value.ToString("R")))));

    [Theory, InlineData(6, 0.5), InlineData(14, 3), InlineData(20, 8)]
    public void Same_With_And_Without_The_Grid(int n, double need)
    {
        var l = new ASH.Core.Layout.Layout();
        for (int i = 0; i <= n; i++) { l.Paths.Add(L.Line("h" + i, 0, i * 10, n * 10, i * 10)); l.Paths.Add(L.Line("v" + i, i * 10, 0, i * 10, n * 10)); }
        l.Paths = PathSplitter.SplitAll(l.Paths, 0.001).Paths;
        for (int i = 0; i < l.Paths.Count; i += 4) l.Paths[i].IsTwoWay = true;
        l.Blocks.AddRange(BlockGenerator.Generate(l, new(2, 1)).Blocks);
        l.Blocks.Add(L.Block("big", -5, -5, n * 5, n * 5)); // one over a quarter of the layout
        l.Blocks.Add(L.Block("far", 1e6, 1e6, 1e6 + 1, 1e6 + 1));
        var with = Text(DeadlockRisk.Succession(l, need));
        DeadlockRisk.NoGrid = true;
        string without;
        try { without = Text(DeadlockRisk.Succession(l, need)); }
        finally { DeadlockRisk.NoGrid = false; }
        Assert.Equal(without, with);
        Assert.Contains("=", with);
    }
}
