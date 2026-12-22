using System;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Geometry;

namespace ASH.Core.Layout;

public static class LayoutChecker
{
    static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "name", "type", "at", "two", "spur", "crab", "piece", "item", "cap", "align", "begx", "begy", "endx", "endy", "cenx", "ceny", "upz", "angle" };

    /// <summary>Usable as a single .asy token: non-empty, no whitespace, not a reserved keyword (case-insensitive), not "?..." (DrawingReader's untagged placeholder).</summary>
    public static bool IsValidName(string n) => n.Length > 0 && n[0] != '?' && !n.Any(char.IsWhiteSpace) && !Reserved.Contains(n);

    public static List<Finding> Check(Layout l, CheckOptions o)
    {
        var res = new List<Finding>();
        var g = PathGraph.Build(l);

        // a two-way path's free end is a turnaround (the vehicle drives back out), like a spur: only a one-way dead end traps vehicles
        foreach (var (path, atStart) in g.DanglingEnds)
            if (!path.IsSpur && !path.IsTwoWay)
                res.Add(new Finding(FindingCode.DanglingEnd, $"경로 {path.Name}의 {(atStart ? "시작점" : "끝점")}이 다른 경로와 이어지지 않음",
                    atStart ? path.Start : path.End, path.Name));

        foreach (var n in g.Nodes)
            if (n.Degree >= 2 && (n.InCount == 0 || n.OutCount == 0))
                res.Add(new Finding(FindingCode.DeadEndNode,
                    n.InCount == 0 ? "나가는 경로만 있는 점: 차량이 들어올 수 없음" : "들어오는 경로만 있는 점: 차량이 나갈 수 없음", n.Position, null));

        var pathNames = l.Paths.GroupBy(p => p.Name).Where(x => x.Count() > 1).Select(x => x.Key);
        var dupPaths = new HashSet<string>(pathNames);
        foreach (var p in l.Paths)
        {
            var at = p.Segments.Count > 0 ? p.Start : default;
            if (dupPaths.Contains(p.Name)) res.Add(new Finding(FindingCode.DuplicatePathName, $"경로 이름 {p.Name} 중복", at, p.Name));
            if (!IsValidName(p.Name)) res.Add(new Finding(FindingCode.InvalidName, $"경로 이름 '{p.Name}'은(는) 쓸 수 없음(공백·예약어·'?')", at, p.Name));
        }
        var dupBlocks = new HashSet<string>(l.Blocks.GroupBy(b => b.Name).Where(x => x.Count() > 1).Select(x => x.Key));
        foreach (var b in l.Blocks)
        {
            if (!IsValidName(b.Name)) res.Add(new Finding(FindingCode.InvalidName, b.Name.Length == 0 ? "block에 이름 없음" : $"block 이름 '{b.Name}'은(는) 쓸 수 없음(공백·예약어·'?')", b.Rect.Min, b.Name));
            else if (dupBlocks.Contains(b.Name)) res.Add(new Finding(FindingCode.DuplicateBlockName, $"block 이름 {b.Name} 중복", b.Rect.Min, b.Name));
        }

        var dupCps = new HashSet<string>(l.Cps.GroupBy(c => c.Name ?? "").Where(x => x.Count() > 1).Select(x => x.Key));
        foreach (var c in l.Cps)
        {
            string id = string.IsNullOrWhiteSpace(c.Name) ? c.Id : c.Name;
            if (string.IsNullOrWhiteSpace(c.Name))
                res.Add(new Finding(FindingCode.UnnamedCp, "CP에 이름 없음", c.Position, id));
            else if (!IsValidName(c.Name))
                res.Add(new Finding(FindingCode.InvalidName, $"CP 이름 '{c.Name}'은(는) 쓸 수 없음(공백·예약어·'?')", c.Position, id));
            else if (dupCps.Contains(c.Name))
                res.Add(new Finding(FindingCode.DuplicateCpName, $"CP 이름 {c.Name} 중복", c.Position, id));

            var pr = Project(l, c.Position);
            if (pr == null || pr.Value.Offset > o.CpMaxOffset)
                res.Add(new Finding(FindingCode.CpOffPath, $"CP {id}이(가) 경로 위에 있지 않음", c.Position, id));
        }

        var index = PathIndex.For(l); // near segments only: the same answer as walking every path, much sooner on a big layout
        foreach (var b in l.Blocks)
            if (index != null ? !index.Near(b.Rect, l.Tolerance).Any(s => Touches(b.Rect, s, l.Tolerance)) : !l.Paths.Any(p => p.Segments.Any(s => Touches(b.Rect, s, l.Tolerance))))
                res.Add(new Finding(FindingCode.BlockTouchesNoPath, $"block {b.Name}에 닿는 경로 없음", b.Rect.Min, b.Name));

        // a vehicle that stops in a block (loading, parking) holds it the whole time; a parked one holds it until called, which locks the area
        foreach (var b in l.Blocks)
            foreach (var c in l.Cps.Where(c => c.Type != "traffic" && b.Rect.Contains(c.Position)))
                res.Add(new Finding(FindingCode.StopCpInBlock, $"CP {c.Name}({ASH.Core.Traffic.CpTypes.Korean(c.Type)})이 block {b.Name} 안에 있음: 차량이 서 있는 동안 block을 계속 잡음", c.Position, c.Name));

        foreach (var pt in PathSplitter.FindUnsplitIntersections(l.Paths, l.Tolerance))
            res.Add(new Finding(FindingCode.UnsplitIntersection, "경로가 교차하는데 나뉘어 있지 않음", pt, null));

        if (o.RouteCpNames != null)
        {
            var have = new HashSet<string>(l.Cps.Select(c => c.Name));
            foreach (var n in o.RouteCpNames.Distinct().Where(n => !have.Contains(n)))
                res.Add(new Finding(FindingCode.RouteCpMissing, $"루트의 CP {n}이(가) 도면에 없음", default, n));
        }
        return res;
    }

    /// <summary>Nearest point on any path; a tie goes to the first segment in path order. Looks only near p on a big layout (<see cref="PathIndex"/>), with the
    /// same answer as <see cref="ProjectWalk"/>.</summary>
    public static (LayoutPath Path, double Dist, double Offset)? Project(Layout l, Point2 p) =>
        PathIndex.For(l) is { } index ? index.Project(p) : ProjectWalk(l, p);

    /// <summary>Nearest point on any path. Brute force over all segments (small layouts, and the reference the index is tested against).</summary>
    internal static (LayoutPath Path, double Dist, double Offset)? ProjectWalk(Layout l, Point2 p)
    {
        (LayoutPath, double, double)? best = null;
        foreach (var path in l.Paths)
        {
            double off = 0;
            foreach (var s in path.Segments)
            {
                if (best != null && s is LineSeg ls && BoxDist(ls, p) >= best.Value.Item3) { off += s.Length; continue; } // can't beat best
                double d = s.DistanceAlong(p); // clamped for lines; arcs snap to the nearer end outside the sweep
                double perp = p.DistanceTo(s.PointAt(d));
                if (best == null || perp < best.Value.Item3) best = (path, off + d, perp);
                off += s.Length;
            }
        }
        return best;
    }

    private static double BoxDist(LineSeg s, Point2 p)
    {
        double dx = Math.Max(Math.Max(Math.Min(s.Start.X, s.End.X) - p.X, 0), p.X - Math.Max(s.Start.X, s.End.X));
        double dy = Math.Max(Math.Max(Math.Min(s.Start.Y, s.End.Y) - p.Y, 0), p.Y - Math.Max(s.Start.Y, s.End.Y));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static bool Touches(Rect2 r, Segment s, double tol)
    {
        if (s is LineSeg ls &&
            (Math.Max(ls.Start.X, ls.End.X) < r.Min.X - tol || Math.Min(ls.Start.X, ls.End.X) > r.Max.X + tol ||
             Math.Max(ls.Start.Y, ls.End.Y) < r.Min.Y - tol || Math.Min(ls.Start.Y, ls.End.Y) > r.Max.Y + tol)) return false; // bbox disjoint
        if (r.Contains(s.Start)) return true;
        Point2 a = r.Min, b = new(r.Max.X, r.Min.Y), c = r.Max, d = new(r.Min.X, r.Max.Y);
        foreach (var e in new[] { new LineSeg(a, b), new LineSeg(b, c), new LineSeg(c, d), new LineSeg(d, a) })
            if (Intersections.SegSeg(s, e, tol).Count > 0) return true;
        return false;
    }
}
