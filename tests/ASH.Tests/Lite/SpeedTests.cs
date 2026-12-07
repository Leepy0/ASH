using ASH.Core.Cel;
using ASH.Core.Lite;

namespace ASH.Tests.Lite;

/// <summary>The speed-ups of AGVLITE change no output: the one-cell walk, the blob test skipped by box, the cleanings kept for AGVLITEX and the histogram off the thread.</summary>
public class SpeedTests
{
    static Line3 L3(double x1, double y1, double x2, double y2, string layer = "A") => new(layer, new Vec3(x1, y1, 0), new Vec3(x2, y2, 0));
    static Affine3 Xf(double a, double b, double c, double d, double e, double f) => new(a, b, 0, e, c, d, 0, f, 0, 0, 1, 0);
    static IEnumerable<Geo3> Robot(double x, double y, int n) => BlobsTests.Robot(x, y, "ROBOT", n).Cast<LiteLine>().Select(l => (Geo3)L3(l.X1, l.Y1, l.X2, l.Y2, l.Layer));

    /// <summary>WalkCells as it was before the one-cell shortcut.</summary>
    static void OldWalk(double x1, double y1, double x2, double y2, double cellSize, Action<long, long, double> cell)
    {
        double dx = x2 - x1, dy = y2 - y1, len = Math.Sqrt(dx * dx + dy * dy);
        if (!(len > 0) || double.IsInfinity(len)) return;
        if ((Math.Abs(dx) + Math.Abs(dy)) / cellSize > 4e6) return;
        long ax = (long)Math.Floor(Math.Min(x1, x2) / cellSize), bx = (long)Math.Floor(Math.Max(x1, x2) / cellSize);
        long ay = (long)Math.Floor(Math.Min(y1, y2) / cellSize), by = (long)Math.Floor(Math.Max(y1, y2) / cellSize);
        var ts = new List<double> { 0, 1 };
        if (dx != 0) for (long k = ax + 1; k <= bx; k++) { double t = (k * cellSize - x1) / dx; if (t > 0 && t < 1) ts.Add(t); }
        if (dy != 0) for (long k = ay + 1; k <= by; k++) { double t = (k * cellSize - y1) / dy; if (t > 0 && t < 1) ts.Add(t); }
        ts.Sort();
        for (int i = 0; i + 1 < ts.Count; i++)
        {
            double t0 = ts[i], t1 = ts[i + 1];
            if (t1 <= t0) continue;
            double tm = (t0 + t1) / 2;
            cell((long)Math.Floor((x1 + dx * tm) / cellSize), (long)Math.Floor((y1 + dy * tm) / cellSize), (t1 - t0) * len);
        }
    }

    [Fact]
    public void WalkCells_Reports_Exactly_What_It_Did_Before()
    {
        var rnd = new Random(7);
        for (int i = 0; i < 20_000; i++)
        {
            double span = i % 3 == 0 ? 50 : i % 3 == 1 ? 400 : 5000; // mostly one cell, some two, some many
            double x1 = (rnd.NextDouble() - 0.5) * 1e6, y1 = (rnd.NextDouble() - 0.5) * 1e6;
            double x2 = x1 + (rnd.NextDouble() - 0.5) * span, y2 = i % 7 == 0 ? y1 : y1 + (rnd.NextDouble() - 0.5) * span;
            if (i % 11 == 0) (x1, x2) = (Math.Floor(x1 / 200) * 200, Math.Floor(x1 / 200) * 200 + 200); // on the cell edges
            var a = new List<(long, long, double)>();
            var b = new List<(long, long, double)>();
            OldWalk(x1, y1, x2, y2, 200, (x, y, l) => a.Add((x, y, l)));
            LiteStat.WalkCells(x1, y1, x2, y2, 200, (x, y, l) => b.Add((x, y, l)));
            Assert.Equal(a, b);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Child_Boxes_Change_Nothing_Blobs_Replace_Does(int level)
    {
        var t = LiteLevels.Get(level, 4);
        var own = BlobsTests.Robot(0, 0).ToList(); // a dense 2 m mesh: a selected blob
        var at = new List<(double X, double Y)> { (500, 500), (1990, 1990), (1900, 100), (2500, 0), (10_000, 10_000), (-3000, 500), (0, 2050) }; // inside, on the rim, across, near, far
        var children = at.Select(p => (Func<IEnumerable<LiteEntity>>)(() => BlobsTests.Robot(p.X, p.Y, "C", 10))).ToList();
        var boxes = children.Select(c => LiteBox.Of(c())).ToList();
        children.Add(() => Enumerable.Empty<LiteEntity>()); // a child that places nothing
        boxes.Add(LiteBox.Empty);

        var s1 = new LiteStats();
        var s2 = new LiteStats();
        var a = Blobs.Replace(own, children, out var keptA, t, 1, s1, null, long.MaxValue);
        var b = Blobs.Replace(own, children, out var keptB, t, 1, s2, null, long.MaxValue, boxes);
        Assert.Equal(keptA, keptB);
        Assert.Equal(a.Select(Key), b.Select(Key));
        Assert.Equal((s1.Blobs, s1.DroppedInstances, s1.Blob.Count, s1.Blob.Bytes), (s2.Blobs, s2.DroppedInstances, s2.Blob.Count, s2.Blob.Bytes));
        Assert.True(s1.DroppedInstances > 0); // the test means something: some children went into the blob, some stayed
        Assert.Contains(keptA!, i => i < at.Count);
    }

    /// <summary>Records compare a polyline's vertex list by reference: compare what it holds.</summary>
    static string Key(LiteEntity e) => e is LitePolyline p ? $"{p.Layer}|{p.Closed}|{string.Join(";", p.Vertices)}" : e.ToString();

    static LiteBlocks Plant()
    {
        // robots placed as children (the blob step streams them), turned and mirrored, some on a hidden layer, plus a wall
        var d = new LiteBlocks { InsUnits = 4 };
        d.Defs.Add(new BlockDef { Geo = new List<Geo3> { L3(-20_000, 0, 80_000, 0, "WALL") } });
        d.Defs.Add(new BlockDef { Geo = Robot(0, 0, 60).ToList() });
        d.Defs.Add(new BlockDef { Geo = Robot(0, 0, 8).ToList() });
        d.Defs[1].Uses.Add(new BlockUse(2, Xf(1, 0, 0, 1, 300, 300), "0"));
        d.Defs[1].Uses.Add(new BlockUse(2, Xf(1, 0, 0, 1, 5_000, 0), "0"));
        var rnd = new Random(3);
        for (int i = 0; i < 12; i++)
        {
            double a = rnd.NextDouble() * 2 * Math.PI, c = Math.Cos(a), s = Math.Sin(a);
            var xf = (i % 3) switch { 0 => Xf(c, -s, s, c, i * 7_000, 2_000), 1 => Xf(c, s, s, -c, i * 7_000, 9_000), _ => Xf(1, 0, 0, 1, i * 7_000, -5_000) };
            d.Defs[0].Uses.Add(new BlockUse(i % 4 == 0 ? 2 : 1, xf, i % 5 == 0 ? "HIDE" : "L" + (i % 2)));
        }
        d.Layers["HIDE"] = new LiteLayerState(7, true, false);
        return d;
    }

    static string Dxf(LiteBuild b, int level)
    {
        var w = new StringWriter();
        b.Write(w, level);
        return w.ToString();
    }

    [Fact]
    public void Kept_Cleanings_Write_What_A_Fresh_Build_Writes_At_Every_Level()
    {
        var d = Plant();
        var kept = new LiteBuild(d) { KeepRuns = true };
        var all = LiteJob.Measure(kept, default, _ => { })!;
        for (int level = LiteLevels.Max; level >= 0; level--) // any order: each comes back from the cache
        {
            var fresh = new LiteBuild(d);
            Assert.Equal(fresh.Total(level), kept.Total(level));
            Assert.Equal(all[level].Bytes, kept.Total(level));
            Assert.Equal(Dxf(fresh, level), Dxf(kept, level));
            Assert.Equal(fresh.Estimate(fresh.Thresholds(level)), kept.Estimate(kept.Thresholds(level)));
            Assert.Equal(fresh.Run(fresh.Thresholds(level)).Truncated, kept.Run(kept.Thresholds(level)).Truncated);
        }
        Assert.Equal(new LiteBuild(d).ChooseLevel(1), kept.ChooseLevel(1));
    }

    [Fact]
    public void A_Sheet_Made_Again_Counts_Its_Budget_Hit_Once()
    {
        var d = Plant();
        var b = new LiteBuild(d) { KeepRuns = true, Budget = 50 };
        b.Total(0);
        int once = b.Run(b.Thresholds(0)).Truncated;
        b.Total(1); // puts level 0 aside, its sheet dropped
        Dxf(b, 0);  // made again
        Assert.Equal(once, b.Run(b.Thresholds(0)).Truncated);
        Assert.True(b.Run(b.Thresholds(0)).Stats.Partial);
    }

    [Fact]
    public void The_Histogram_Off_The_Thread_Is_The_Histogram()
    {
        var d = Plant();
        var heard = new List<int>();
        var a = new LiteBuild(d).Histogram();
        var b = new LiteBuild(d) { Progress = heard.Add }.Histogram(default, false);
        Assert.Equal((a.Cells, a.P50, a.P90, a.P99, a.Max, a.TotalMm, a.Cut, a.Lines), (b.Cells, b.P50, b.P90, b.P99, b.Max, b.TotalMm, b.Cut, b.Lines));
        Assert.Equal(a.Bins, b.Bins);
        Assert.Empty(heard);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new LiteBuild(d).Histogram(stop.Token, false));
    }

    [Fact]
    public void The_Log_Names_Each_Step_With_Its_Level()
    {
        var lines = new List<string>();
        var b = new LiteBuild(Plant()) { Log = s => { lock (lines) lines.Add(s); } };
        b.Total(2);
        Dxf(b, 2);
        b.Histogram();
        Assert.Contains(lines, l => l.StartsWith("2단계 정리: ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("2단계 배치: ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("2단계 크기: ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("2단계 쓰기: ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("밀도: ", StringComparison.Ordinal));
    }
}
