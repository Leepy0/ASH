using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Core.Traffic;

namespace ASH.Plugin.Ui;

/// <summary>Flat palette look: colours, fonts and control factories. Touches no ZWCAD type until a button is clicked.</summary>
public static class Theme
{
    // design 2026-11-13 §4: the 14 colours
    public static readonly Color Bg = ColorTranslator.FromHtml("#F7F8FA");
    public static readonly Color Panel = ColorTranslator.FromHtml("#FFFFFF");
    public static readonly Color Line = ColorTranslator.FromHtml("#D9DDE3");
    public static readonly Color Soft = ColorTranslator.FromHtml("#EEF0F3");
    public static readonly Color Text = ColorTranslator.FromHtml("#1F2328");
    public static readonly Color Muted = ColorTranslator.FromHtml("#6B7280");
    public static readonly Color Icon = ColorTranslator.FromHtml("#4B5563");
    /// <summary>Ribbon icon colour for the ZWCAD COLORTHEME value (palette icons keep <see cref="Icon"/>).</summary>
    public static Color RibbonIcon(object? colorTheme) => ColorTranslator.FromHtml(ASH.Core.Settings.RibbonTheme.IconHex(colorTheme));
    public static readonly Color Accent = ColorTranslator.FromHtml("#2F6FED");
    public static readonly Color Ok = ColorTranslator.FromHtml("#1E7B34");
    /// <summary>Warning text (cause findings in the problem list).</summary>
    public static readonly Color Warning = ColorTranslator.FromHtml("#8A5A00");
    /// <summary>Error text (problem list).</summary>
    public static readonly Color Error = ColorTranslator.FromHtml("#B42318");
    public static readonly Color OkBg = ColorTranslator.FromHtml("#E6F4EA");
    public static readonly Color WarningBg = ColorTranslator.FromHtml("#FFF4D6");
    public static readonly Color ErrorBg = ColorTranslator.FromHtml("#FDECEA");

    public static readonly Color Hover = ColorTranslator.FromHtml("#E8EEFB");
    public static readonly Font Base = new Font("Segoe UI", 9.5f);
    public static readonly Font Small = new Font("Segoe UI", 8.25f, FontStyle.Bold);

    // §4 type sizes, 96 dpi pixels as points (px x 0.75) so Windows scaling enlarges them like any other text
    public static readonly Font Title = new Font("Segoe UI", 11.25f, FontStyle.Bold);   // 15 bold
    public static readonly Font Strong = new Font("Segoe UI", 9.75f, FontStyle.Bold);   // 13 bold
    public static readonly Font Button = new Font("Segoe UI", 9.75f);                   // 13
    public static readonly Font Body = new Font("Segoe UI", 9f);                        // 12
    public static readonly Font BodyBold = new Font("Segoe UI", 9f, FontStyle.Bold);
    public static readonly Font Note = new Font("Segoe UI", 8.25f);                     // 11
    // status marks (error = circled X, warning = triangle, rejected = circled slash, left = dotted circle) until the icon set has them
    public static readonly Font Symbol = new Font("Segoe UI Symbol", 9f);

    /// <summary>Screen pixels per 96-dpi pixel, from the font's own height: the palette does not AutoScale, so every size goes through <see cref="Px"/>.</summary>
    public static readonly float K = Math.Max(1f, Body.GetHeight() / Body.GetHeight(96f));
    public static int Px(int px96) => (int)Math.Round(px96 * K);

    /// <summary>§4 height token, never shorter than <paramref name="font"/>'s text with 4 px above and below (the CP grid's measured-row rule).</summary>
    public static int H(int px96, Font font) => Math.Max(Px(px96), TextRenderer.MeasureText("가Ag", font).Height + Px(8));

    public static int Corner => Px(6);

    /// <summary>36 px flat button, 20 px glyph left of the text. Empty cmd = caller wires Click itself.</summary>
    public static Button Make(string text, GlyphKind glyph, string cmd)
    {
        var b = new Button
        {
            Text = "  " + text, Height = 36, // leading spaces = gap after the glyph (ImageBeforeText has none)
            Font = Base, ForeColor = Text, BackColor = Panel, Cursor = Cursors.Hand,
            FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft, ImageAlign = ContentAlignment.MiddleLeft,
            TextImageRelation = TextImageRelation.ImageBeforeText, Image = Glyphs.Draw(glyph, 20, Accent),
            Padding = new Padding(8, 0, 0, 0), Margin = new Padding(0, 0, 0, 2), UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Hover;
        b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(Hover, 0.05f);
        if (cmd.Length > 0) b.Click += (o, e) => AgvPalette.Send(cmd);
        return b;
    }

    // ---- palette factories (design 2026-11-13 §2, §4) ----

    /// <summary>The step's one blue button: 36 high, 13 bold, white glyph.</summary>
    public static FlatButton Primary(string text, GlyphKind glyph) => new FlatButton(FlatKind.Primary, text, glyph) { Height = H(36, Strong) };

    /// <summary>Secondary button: white face, line border, grey glyph.</summary>
    public static FlatButton Normal(string text, GlyphKind? glyph) => new FlatButton(FlatKind.Normal, text, glyph) { Height = H(36, Button) };

    /// <summary>Menu button: soft face and a chevron; a click opens <paramref name="menu"/> under it.</summary>
    public static FlatButton MenuButton(string text, GlyphKind glyph, ContextMenuStrip menu)
    {
        var b = new FlatButton(FlatKind.Menu, text, glyph) { Height = H(36, Button) };
        b.Click += (o, e) => menu.Show(b, new Point(0, b.Height));
        return b;
    }

    /// <summary>CP type / view mode cell: 32 high, 12; <see cref="FlatButton.Selected"/> = thick border, bold text and a check.</summary>
    /// <summary>A tool cell: the glyph above short words (two lines at most), five side by side in the 레이아웃 group.</summary>
    public static FlatButton Tool(string text, GlyphKind glyph) =>
        new FlatButton(FlatKind.Tool, text, glyph) { Height = Px(6) + Px(20) + Px(2) + 2 * TextRenderer.MeasureText("가Ag", Note).Height + Px(4) };

    public static FlatButton KindCell(string text, GlyphKind? glyph) => new FlatButton(FlatKind.Kind, text, glyph) { Height = H(32, Body) };

    /// <summary>The "남은 일" line: soft face, dotted-circle mark, 28 high, a chevron.</summary>
    public static FlatButton TodoRow() => new FlatButton(FlatKind.Todo, "", null) { Height = H(28, Body) };

    /// <summary>Popup menu in the palette's look; items are added by the caller.</summary>
    public static ContextMenuStrip Menu() => new ContextMenuStrip { Font = Body, ShowImageMargin = true, BackColor = Panel, ForeColor = Text, Renderer = new ToolStripProfessionalRenderer(new MenuColors()) };

    public static Label Words(string text, Font font, Color color) => new Label { Text = text, Font = font, ForeColor = color, AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Height = TextRenderer.MeasureText("가Ag", font).Height + Px(4) };

    /// <summary>Validation chip state: null = not counted since the drawing was opened.</summary>
    public static (string Mark, string Text, Color Fore, Color Back) Chip(int? errors, int warnings) =>
        errors == null ? ("—", "미검증", Muted, Panel)
        : errors > 0 ? ("⊗", $"오류 {errors}", Error, ErrorBg)
        : warnings > 0 ? ("⚠", $"경고 {warnings}", Warning, WarningBg)
        : ("✓", "문제 없음", Ok, OkBg);

    /// <summary>A small chevron in the icon colour, centred in <paramref name="r"/>: down (menu) or right (a line that goes somewhere).</summary>
    public static void Chevron(Graphics g, Rectangle r, bool down)
    {
        float s = Px(4), cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        var pts = down ? new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) }
                       : new[] { new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s) };
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(Icon, Math.Max(1f, K * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
        g.SmoothingMode = mode;
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Soft;
        public override Color MenuItemBorder => Soft;
        public override Color MenuBorder => Line;
        public override Color ToolStripDropDownBackground => Panel;
        public override Color ImageMarginGradientBegin => Panel;
        public override Color ImageMarginGradientMiddle => Panel;
        public override Color ImageMarginGradientEnd => Panel;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Panel;
        public override Color CheckBackground => Soft;
        public override Color CheckSelectedBackground => Soft;
    }

    // this PC's layer colour changes (ash.user.tsv), read once; ReloadLayerColors re-reads them after the colour dialog
    private static IReadOnlyDictionary<string, short> _layerColors = LoadLayerColors();

    /// <summary>Raised after <see cref="ReloadLayerColors"/>: whatever shows a CP colour repaints it.</summary>
    public static event Action? LayerColorsChanged;

    private static IReadOnlyDictionary<string, short> LoadLayerColors()
    {
        try { return LayerColors.Parse(UserSettings.Load(UserSettings.DefaultPath).LayerColors); }
        catch (Exception) { return new Dictionary<string, short>(); } // unreadable file: the defaults
    }

    public static void ReloadLayerColors()
    {
        _layerColors = LoadLayerColors();
        LayerColorsChanged?.Invoke();
    }

    /// <summary>Screen colour of a CP type: the colour of its layer (default or this PC's choice) as AutoCAD would draw it on white. Muted for an unknown type.</summary>
    public static Color CpColor(string type)
    {
        var t = (type ?? "").ToLowerInvariant();
        if (Array.IndexOf(CpTypes.All, t) < 0) return Muted;
        var (r, g, b) = AciColors.OnWhite(LayerColors.Effective(_layerColors, Conventions.LayerCpFor(t)));
        return Color.FromArgb(r, g, b);
    }

    /// <summary>Dialogs: pixel sizes (ClientSize, buttons, columns, margins) follow Windows scaling the way the fonts do. Without it a DPI-aware host (ZWCAD)
    /// draws larger text into the same pixel boxes and clips it. Set the sizes at 96 dpi, call this before them, and <see cref="FitHeight"/> last.</summary>
    public static void ScaleToDpi(Form f)
    {
        f.AutoScaleDimensions = new SizeF(96f, 96f);
        f.AutoScaleMode = AutoScaleMode.Dpi;
    }

    /// <summary>Scales now (so what is measured is in final pixels), then sets the client height to what <paramref name="content"/> needs plus the docked bars, at most
    /// the work area (content scrolls beyond that), and centres the form again. Null content = keep the height, only cap it.
    /// For a measuring dialog call it from the Load event, not the constructor, so the controls are measured with their windows in place.</summary>
    public static void FitHeight(Form f, Control? content)
    {
        f.PerformAutoScale();
        f.PerformLayout();
        int h = f.ClientSize.Height;
        if (content != null)
        {
            int bars = f.Controls.Cast<Control>().Where(c => c != content && (c.Dock == DockStyle.Top || c.Dock == DockStyle.Bottom)).Sum(c => c.Height);
            // the rows as laid out at the real width (the preferred size of a table counts a wrapping label as one line)
            int need = content is TableLayoutPanel t ? t.GetRowHeights().Sum() + t.Padding.Vertical : content.GetPreferredSize(new Size(f.ClientSize.Width, 0)).Height;
            h = need + bars;
        }
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        f.ClientSize = new Size(f.ClientSize.Width, Math.Min(h, wa.Height - (f.Height - f.ClientSize.Height) - 8));
        if (f.StartPosition == FormStartPosition.CenterScreen) f.Location = new Point(wa.Left + (wa.Width - f.Width) / 2, wa.Top + (wa.Height - f.Height) / 2);
    }

    public static Label Section(string text) =>
        new Label { Text = text, Font = Small, ForeColor = Muted, AutoSize = true, Margin = new Padding(2, 12, 0, 4) };

    public static Label Caption(string text) =>
        new Label { Text = text, Font = Base, ForeColor = Muted, AutoSize = true, Margin = new Padding(2, 6, 0, 2) };
}

public enum FlatKind { Primary, Normal, Menu, Kind, Todo, Tool }

/// <summary>One owner-drawn palette button (rounded face, glyph, text, optional chevron or check). Keyboard: Space/Enter click it.</summary>
public sealed class FlatButton : Control
{
    private readonly FlatKind _kind;
    private readonly Bitmap? _glyph;
    private bool _hot, _selected;

    public FlatButton(FlatKind kind, string text, GlyphKind? glyph)
    {
        _kind = kind;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = kind == FlatKind.Primary ? Theme.Strong : kind == FlatKind.Kind || kind == FlatKind.Todo ? Theme.Body : kind == FlatKind.Tool ? Theme.Note : Theme.Button;
        if (glyph is GlyphKind g) _glyph = Glyphs.Draw(g, Theme.Px(kind == FlatKind.Kind ? 16 : 20), kind == FlatKind.Primary ? Color.White : Theme.Icon);
        AccessibleRole = AccessibleRole.PushButton;
    }

    /// <summary>Kind cells: the chosen one.</summary>
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    /// <summary>Set by the row the button sits in, so buttons side by side all keep or all drop their glyph; null = this button alone decides.</summary>
    public bool? GlyphShown { get => _glyphShown; set { if (_glyphShown != value) { _glyphShown = value; Invalidate(); } } }
    private bool? _glyphShown;

    /// <summary>True when the words fit beside the glyph at <paramref name="width"/> (always, without a glyph).</summary>
    public bool FitsWithGlyph(int width)
    {
        if (_glyph == null || _kind == FlatKind.Tool) return true; // a tool cell puts its words under the glyph
        int pad = Theme.Px(8), x = pad + (_kind == FlatKind.Todo ? Theme.Px(16) + pad : 0) + _glyph.Width + pad;
        int tail = _kind == FlatKind.Menu || _kind == FlatKind.Todo || _selected ? Theme.Px(16) + pad : 0;
        var font = _selected ? (_kind == FlatKind.Kind ? Theme.BodyBold : Theme.Strong) : Font;
        return x + TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width <= width - pad - tail;
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _down = Keys.None; Invalidate(); base.OnLostFocus(e); }
    // a key whose press began elsewhere (Enter closing a dialog this button opened) must not click it on release
    private Keys _down;
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) _down = e.KeyCode;
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && e.KeyCode == _down) { _down = Keys.None; OnClick(EventArgs.Empty); }
        base.OnKeyUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color face = _kind switch
        {
            FlatKind.Primary => _hot ? ControlPaint.Dark(Theme.Accent, 0.1f) : Theme.Accent,
            FlatKind.Menu or FlatKind.Todo => _hot ? ControlPaint.Dark(Theme.Soft, 0.03f) : Theme.Soft,
            _ => _hot ? Theme.Soft : Theme.Panel,
        };
        Color border = _kind == FlatKind.Primary ? face : _kind == FlatKind.Todo ? face : _selected ? Theme.Text : Theme.Line;
        int bw = _selected ? Theme.Px(2) : 1;
        var r = new Rectangle(bw / 2, bw / 2, Width - bw, Height - bw);
        using (var path = Theme.Round(r, Theme.Corner))
        {
            using (var b = new SolidBrush(face)) g.FillPath(b, path);
            using (var p = new Pen(border, bw)) g.DrawPath(p, path);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Theme.Px(3), -Theme.Px(3)));

        int pad = Theme.Px(8), x = pad;
        var fore = _kind == FlatKind.Primary ? Color.White : Theme.Text;
        if (_kind == FlatKind.Tool)
        {
            int top = Theme.Px(6);
            if (_glyph != null) { g.DrawImage(_glyph, (Width - _glyph.Width) / 2, top, _glyph.Width, _glyph.Height); top += _glyph.Height + Theme.Px(2); }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.Px(2), top, Math.Max(0, Width - Theme.Px(4)), Height - top - Theme.Px(2)), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return;
        }
        if (_kind == FlatKind.Todo)
        {
            var m = new Rectangle(x, 0, Theme.Px(16), Height);
            TextRenderer.DrawText(g, "◌", Theme.Symbol, m, Theme.Icon, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += m.Width + pad;
        }
        int glyphX = x;
        if (_glyph != null) x += _glyph.Width + pad;
        // chevron (menu, todo) or check (selected kind cell) on the right
        int tailW = 0;
        if (_kind == FlatKind.Menu || _kind == FlatKind.Todo || _selected)
        {
            tailW = Theme.Px(16);
            var t = new Rectangle(Width - pad - tailW, 0, tailW, Height);
            if (_selected) TextRenderer.DrawText(g, "✓", Theme.Symbol, t, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            else Theme.Chevron(g, t, _kind == FlatKind.Menu);
            tailW += pad;
        }
        var font = _selected ? (_kind == FlatKind.Kind ? Theme.BodyBold : Theme.Strong) : Font;
        // a narrow palette: the glyph gives its room to the words rather than cut them
        if (_glyph != null && !(GlyphShown ?? FitsWithGlyph(Width))) x -= _glyph.Width + pad;
        if (_glyph != null && x > glyphX) g.DrawImage(_glyph, glyphX, (Height - _glyph.Height) / 2, _glyph.Width, _glyph.Height);
        TextRenderer.DrawText(g, Text, font, new Rectangle(x, 0, Math.Max(0, Width - x - pad - tailW), Height), fore,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _glyph?.Dispose();
        base.Dispose(disposing);
    }
}
