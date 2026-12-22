using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ASH.Core.Geometry;

namespace ASH.Core.Layout;

/// <summary>A grid over the layout's path segments, so <see cref="LayoutChecker.Project"/> and the check's block-touch test look only at the segments near a
/// point or rectangle instead of every segment of every path (a 2,000-path drawing's check spent 0.35 s there). The answers are exactly those of the brute-force
/// walk: the same segments are measured with the same arithmetic and the first one in path and segment order wins a tie, as the walk's strict "&lt;" did.
/// One index per <see cref="Layout"/>, kept while its paths and segments are the same objects (any change of a path, its list or a segment builds a new one).
/// Thread-safe.</summary>
internal sealed class PathIndex
{
    static readonly ConditionalWeakTable<Layout, PathIndex> Cache = new ConditionalWeakTable<Layout, PathIndex>();
    static readonly object Gate = new object();

    // below this many segments the walk is as fast and nothing is built
    const int MinSegments = 64;

    readonly LayoutPath[] _paths;
    readonly List<Segment>[] _lists;
    readonly Segment[][] _segs;
    readonly double[][] _offsets; // length of the path before each segment, summed in order as the walk does
    readonly double _minX, _minY, _cell;
    readonly int _nx, _ny;
    readonly List<long>[] _cells; // segment numbers (path << 20 | segment) per cell
    readonly (double X0, double Y0, double X1, double Y1)[][] _boxes;

    PathIndex(Layout l)
    {
        int n = l.Paths.Count;
        _paths = l.Paths.ToArray();
        _lists = new List<Segment>[n];
        _segs = new Segment[n][];
        _offsets = new double[n][];
        _boxes = new (double, double, double, double)[n][];
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        int total = 0;
        for (int i = 0; i < n; i++)
        {
            _lists[i] = _paths[i].Segments;
            var segs = _segs[i] = _lists[i].ToArray();
            var off = _offsets[i] = new double[segs.Length];
            var boxes = _boxes[i] = new (double, double, double, double)[segs.Length];
            double o = 0;
            for (int k = 0; k < segs.Length; k++)
            {
                off[k] = o;
                o += segs[k].Length;
                var b = boxes[k] = Box(segs[k]);
                x0 = Math.Min(x0, b.Item1); y0 = Math.Min(y0, b.Item2); x1 = Math.Max(x1, b.Item3); y1 = Math.Max(y1, b.Item4);
                total++;
            }
        }
        Segments = total;
        if (total == 0) { _cells = Array.Empty<List<long>>(); return; }
        _minX = x0; _minY = y0;
        double w = Math.Max(x1 - x0, 0), h = Math.Max(y1 - y0, 0);
        // about two segments per cell on a spread-out layout
        double cell = Math.Sqrt(Math.Max(w * h, 1e-12) / Math.Max(1, total / 2.0));
        if (!(cell > 0) || double.IsInfinity(cell)) cell = 1;
        // a thin layout (one long row) would want millions of tiny cells: at most about four per segment
        while ((w / cell + 1) * (h / cell + 1) > 4.0 * total + 1024) cell *= 1.5;
        _cell = cell;
        _nx = (int)(w / _cell) + 1;
        _ny = (int)(h / _cell) + 1;
        _cells = new List<long>[_nx * _ny];
        for (int i = 0; i < n; i++)
            for (int k = 0; k < _segs[i].Length; k++)
            {
                var b = _boxes[i][k];
                int cx0 = Cx(b.X0), cx1 = Cx(b.X1), cy0 = Cy(b.Y0), cy1 = Cy(b.Y1);
                for (int cy = cy0; cy <= cy1; cy++)
                    for (int cx = cx0; cx <= cx1; cx++)
                        (_cells[cy * _nx + cx] ??= new List<long>()).Add((long)i << 20 | (long)k);
            }
    }

    public int Segments { get; }

    /// <summary>Tests: this thread walks every path, as before the index, to compare the answers.</summary>
    [ThreadStatic] internal static bool Off;

    /// <summary>The layout's index, built on first use; null when the walk should be used (few segments, more than 2^20 segments in a path, a coordinate that is
    /// not a finite number).</summary>
    public static PathIndex? For(Layout l)
    {
        if (Off) return null;
        lock (Gate)
        {
            if (Cache.TryGetValue(l, out var have) && have.Matches(l)) return have.Segments == 0 ? null : have;
        }
        int total = 0;
        foreach (var p in l.Paths)
        {
            if (p.Segments.Count >= 1 << 20) return null;
            foreach (var s in p.Segments)
            {
                if (!Finite(s)) return null;
                total++;
            }
        }
        if (total < MinSegments) return null;
        var made = new PathIndex(l);
        lock (Gate)
        {
            Cache.Remove(l);
            Cache.Add(l, made);
        }
        return made;
    }

    static bool Finite(Segment s)
    {
        static bool F(Point2 p) => !double.IsNaN(p.X) && !double.IsInfinity(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.Y);
        if (!F(s.Start) || !F(s.End)) return false;
        if (s is ArcSeg a) return F(a.Center) && !double.IsNaN(a.SweepDeg) && !double.IsInfinity(a.SweepDeg);
        return true;
    }

    // the same path objects, lists and segments as when built
    bool Matches(Layout l)
    {
        if (l.Paths.Count != _paths.Length) return false;
        for (int i = 0; i < _paths.Length; i++)
        {
            var p = l.Paths[i];
            if (!ReferenceEquals(p, _paths[i]) || !ReferenceEquals(p.Segments, _lists[i]) || p.Segments.Count != _segs[i].Length) return false;
            var segs = _segs[i];
            for (int k = 0; k < segs.Length; k++) if (!ReferenceEquals(p.Segments[k], segs[k])) return false;
        }
        return true;
    }

    // a box that holds every point of the segment: a line's ends, an arc's whole circle
    static (double, double, double, double) Box(Segment s)
    {
        if (s is ArcSeg a)
        {
            double r = a.Radius;
            return (Math.Min(a.Center.X - r, Math.Min(a.Start.X, a.End.X)), Math.Min(a.Center.Y - r, Math.Min(a.Start.Y, a.End.Y)),
                Math.Max(a.Center.X + r, Math.Max(a.Start.X, a.End.X)), Math.Max(a.Center.Y + r, Math.Max(a.Start.Y, a.End.Y)));
        }
        return (Math.Min(s.Start.X, s.End.X), Math.Min(s.Start.Y, s.End.Y), Math.Max(s.Start.X, s.End.X), Math.Max(s.Start.Y, s.End.Y));
    }

    int Cx(double x) => Math.Max(0, Math.Min(_nx - 1, (int)Math.Floor((x - _minX) / _cell)));
    int Cy(double y) => Math.Max(0, Math.Min(_ny - 1, (int)Math.Floor((y - _minY) / _cell)));

    static double BoxDist((double X0, double Y0, double X1, double Y1) b, Point2 p)
    {
        double dx = Math.Max(Math.Max(b.X0 - p.X, 0), p.X - b.X1), dy = Math.Max(Math.Max(b.Y0 - p.Y, 0), p.Y - b.Y1);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>As <see cref="LayoutChecker.Project"/>'s walk: the nearest point on any path, the first segment in order winning a tie.</summary>
    public (LayoutPath Path, double Dist, double Offset)? Project(Point2 p)
    {
        double r = _cell;
        var seen = new HashSet<long>();
        var cand = new List<(long Id, double Along, double Perp)>();
        double m = double.MaxValue;
        while (true)
        {
            int cx0 = Cx(p.X - r), cx1 = Cx(p.X + r), cy0 = Cy(p.Y - r), cy1 = Cy(p.Y + r);
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    var list = _cells[cy * _nx + cx];
                    if (list == null) continue;
                    foreach (long id in list)
                    {
                        if (!seen.Add(id)) continue;
                        var s = _segs[(int)(id >> 20)][(int)(id & 0xFFFFF)];
                        double d = s.DistanceAlong(p);
                        double perp = p.DistanceTo(s.PointAt(d));
                        cand.Add((id, d, perp));
                        if (perp < m) m = perp;
                    }
                }
            bool all = cx0 == 0 && cy0 == 0 && cx1 == _nx - 1 && cy1 == _ny - 1;
            // every segment within m of p has its nearest point inside the square, so it was measured
            if (m <= r || all) break;
            r *= 2;
        }
        if (cand.Count == 0) return null;
        long best = -1;
        double along = 0;
        foreach (var c in cand)
            if (c.Perp == m && (best < 0 || c.Id < best)) { best = c.Id; along = c.Along; }
        if (best < 0) // NaN everywhere: not built for such segments, but never guess
            return null;
        int pi = (int)(best >> 20), si = (int)(best & 0xFFFFF);
        return (_paths[pi], _offsets[pi][si] + along, m);
    }

    /// <summary>Segments whose box comes within the rectangle grown by tol, in path and segment order.</summary>
    public IEnumerable<Segment> Near(Rect2 r, double tol)
    {
        int cx0 = Cx(r.Min.X - tol), cx1 = Cx(r.Max.X + tol), cy0 = Cy(r.Min.Y - tol), cy1 = Cy(r.Max.Y + tol);
        var ids = new SortedSet<long>();
        for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++)
                if (_cells[cy * _nx + cx] is { } list)
                    foreach (long id in list)
                    {
                        var b = _boxes[(int)(id >> 20)][(int)(id & 0xFFFFF)];
                        if (b.X1 >= r.Min.X - tol && b.X0 <= r.Max.X + tol && b.Y1 >= r.Min.Y - tol && b.Y0 <= r.Max.Y + tol) ids.Add(id);
                    }
        foreach (long id in ids) yield return _segs[(int)(id >> 20)][(int)(id & 0xFFFFF)];
    }
}
