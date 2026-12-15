using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Media = System.Windows.Media;

namespace ASH.Plugin.Ui;

/// <summary>One icon per command (design 2026-11-13 §4). The Tabler names are in <see cref="Glyphs"/>'s table.</summary>
public enum GlyphKind
{
    Template, Settings, Server, Lite, LiteAdjust, LayerColor, Ribbon,
    Path, Tidy, Reverse, Offset, Flow, Connect, Join, Fillet, Split, Convert, Array, ArrowSize, PathType, Brush,
    Cp, CpRoute, CpEdit, Renumber, CpMove, Detail,
    Traffic, Block, BlockDraw, TrafficCp, BlockNum,
    Check,
    Excel, Input, ExcelDiff,
    Send, Job, Model, Run, ResultUp, Cause, CauseJob, Erase,
    Cube, Wall, ConvName, ConvUse,
    Palette, List, Notice, NoticeNew, Update, Issue,
}

/// <summary>Tabler Icons (MIT, third_party/tabler-icons) outline paths, embedded at build time, stroked 2/24 wide with round ends like the originals.</summary>
public static class Glyphs
{
    private static readonly Dictionary<GlyphKind, string> Names = new Dictionary<GlyphKind, string>
    {
        [GlyphKind.Template] = "template", [GlyphKind.Settings] = "settings", [GlyphKind.Server] = "server-cog", [GlyphKind.Lite] = "feather",
        [GlyphKind.LiteAdjust] = "adjustments-horizontal", [GlyphKind.LayerColor] = "palette", [GlyphKind.Ribbon] = "layout-navbar",
        [GlyphKind.Path] = "route", [GlyphKind.Tidy] = "wand", [GlyphKind.Reverse] = "arrows-exchange", [GlyphKind.Offset] = "equal",
        [GlyphKind.Flow] = "arrows-right", [GlyphKind.Connect] = "plug-connected", [GlyphKind.Join] = "link", [GlyphKind.Fillet] = "border-corner-rounded",
        [GlyphKind.Split] = "scissors", [GlyphKind.Convert] = "transform", [GlyphKind.Array] = "layout-distribute-horizontal",
        [GlyphKind.ArrowSize] = "arrow-autofit-width", [GlyphKind.PathType] = "switch-horizontal", [GlyphKind.Brush] = "brush",
        [GlyphKind.Cp] = "map-pin", [GlyphKind.CpRoute] = "map-pins", [GlyphKind.CpEdit] = "pencil", [GlyphKind.Renumber] = "sort-ascending-numbers",
        [GlyphKind.CpMove] = "arrow-move-right", [GlyphKind.Detail] = "list-details",
        [GlyphKind.Traffic] = "traffic-lights", [GlyphKind.Block] = "square-dashed", [GlyphKind.BlockDraw] = "square-plus", [GlyphKind.TrafficCp] = "map-pin-plus", [GlyphKind.BlockNum] = "hash",
        [GlyphKind.Check] = "list-check",
        [GlyphKind.Excel] = "file-spreadsheet", [GlyphKind.Input] = "table-options", [GlyphKind.ExcelDiff] = "file-diff",
        [GlyphKind.Send] = "cloud-upload", [GlyphKind.Job] = "external-link", [GlyphKind.Model] = "building-factory-2", [GlyphKind.Run] = "player-play",
        [GlyphKind.ResultUp] = "file-upload", [GlyphKind.Cause] = "zoom-question", [GlyphKind.CauseJob] = "list-search", [GlyphKind.Erase] = "eraser",
        [GlyphKind.Cube] = "cube-3d-sphere", [GlyphKind.Wall] = "wall", [GlyphKind.ConvName] = "tag", [GlyphKind.ConvUse] = "target-arrow",
        [GlyphKind.Palette] = "layout-sidebar", [GlyphKind.List] = "list", [GlyphKind.Notice] = "bell", [GlyphKind.NoticeNew] = "bell", [GlyphKind.Update] = "refresh", [GlyphKind.Issue] = "bug",
    };

    private static readonly Dictionary<string, Geometry> Cache = new Dictionary<string, Geometry>();

    /// <summary>The Tabler file name (without .svg) for <paramref name="kind"/>.</summary>
    public static string Name(GlyphKind kind) => Names[kind];

    /// <summary>WinForms image, <paramref name="px"/> screen pixels square.</summary>
    public static Bitmap Draw(GlyphKind kind, int px, System.Drawing.Color color)
    {
        var src = Render(kind, px, color, 96);
        var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, px, px), ImageLockMode.WriteOnly, bmp.PixelFormat);
        try { src.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * px, data.Stride); }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    /// <summary>WPF image (the ribbon): <paramref name="size96"/> at 96 dpi, drawn with <paramref name="scale"/> pixels per 96-dpi pixel so 125-150 % screens stay sharp.</summary>
    public static BitmapSource Source(GlyphKind kind, int size96, System.Drawing.Color color, float scale)
    {
        int px = (int)Math.Round(size96 * scale);
        var src = Render(kind, px, color, 96.0 * px / size96);
        src.Freeze();
        return src;
    }

    private static RenderTargetBitmap Render(GlyphKind kind, int px, System.Drawing.Color color, double dpi)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var pen = new Media.Pen(new SolidColorBrush(Media.Color.FromArgb(color.A, color.R, color.G, color.B)), 2)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            double k = px / 24.0 * 96 / dpi; // 24 icon units = px pixels
            dc.PushTransform(new ScaleTransform(k, k));
            dc.DrawGeometry(null, pen, Shape(Names[kind]));
            if (kind == GlyphKind.NoticeNew) dc.DrawEllipse(Media.Brushes.Crimson, null, new System.Windows.Point(19, 5), 4.5, 4.5); // unseen notices
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(px, px, dpi, dpi, PixelFormats.Pbgra32);
        bmp.Render(dv);
        return bmp;
    }

    private static Geometry Shape(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var g)) return g;
            using var s = typeof(Glyphs).Assembly.GetManifestResourceStream("tabler." + name + ".svg") ?? throw new InvalidOperationException("icon missing: " + name);
            var svg = new StreamReader(s).ReadToEnd();
            var group = new GeometryGroup();
            // "<path d=" skips the file's own frame `<path stroke="none" d="M0 0h24v24H0z"/>`
            foreach (Match m in Regex.Matches(svg, "<path d=\"([^\"]+)\"")) group.Children.Add(Geometry.Parse(m.Groups[1].Value));
            group.Freeze();
            return Cache[name] = group;
        }
    }
}
