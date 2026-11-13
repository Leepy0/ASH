using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ASH.Plugin.Ui;

/// <summary>Dialog bottom button, 112 x 36 at 96 dpi, same size everywhere; <paramref name="primary"/> = the window's one blue button.
/// A real Button (not <see cref="FlatButton"/>) so AcceptButton, CancelButton and DialogResult keep working.</summary>
public sealed class DialogButton : Button
{
    private readonly bool _primary;
    private bool _hot;

    public DialogButton(string text, bool primary)
    {
        _primary = primary;
        Text = text;
        Size = new Size(112, 36);
        Font = primary ? Theme.Strong : Theme.Button;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color face = _primary ? (_hot ? ControlPaint.Dark(Theme.Accent, 0.1f) : Theme.Accent) : _hot ? Theme.Soft : Theme.Panel;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Round(r, Theme.Corner))
        {
            using (var b = new SolidBrush(face)) g.FillPath(b, path);
            using (var p = new Pen(_primary ? face : Theme.Line)) g.DrawPath(p, path);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Theme.Px(3), -Theme.Px(3)));
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? (_primary ? Color.White : Theme.Text) : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

/// <summary>One 32 px input: line border (blue while focused), hint text inside while empty, unit at the right. Multiline = taller memo box.
/// <see cref="Text"/> is the typed text. Focus the inner box through <see cref="Inner"/>.</summary>
public sealed class InputBox : Panel
{
    public TextBox Inner { get; }
    private readonly Label _hint, _unit;
    private bool _readOnly;

    public InputBox(string unit = "", string hint = "", int maxLength = 0, bool multiline = false)
    {
        Margin = new Padding(0, 4, 0, 4);
        BackColor = Theme.Panel;
        Inner = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Theme.Panel, ForeColor = Theme.Text, Multiline = multiline, WordWrap = multiline, MaxLength = maxLength };
        _hint = new Label { Text = hint, Font = new Font(Theme.Body, FontStyle.Italic), ForeColor = Theme.Muted, BackColor = Theme.Panel, AutoSize = true, Cursor = Cursors.IBeam, Visible = hint.Length > 0 };
        _unit = new Label { Text = unit, Font = Theme.Body, ForeColor = Theme.Muted, BackColor = Theme.Panel, AutoSize = true, Visible = unit.Length > 0 };
        _hint.Click += (o, e) => Inner.Focus();
        Inner.TextChanged += (o, e) => { _hint.Visible = _hint.Text.Length > 0 && Inner.Text.Length == 0; };
        Inner.Enter += (o, e) => Invalidate();
        Inner.Leave += (o, e) => Invalidate();
        Controls.AddRange(new Control[] { Inner, _unit });
        Inner.Controls.Add(_hint); // a child of the text box: a sibling would sit behind its window
        Height = multiline ? 80 : 32;
    }

    public override string Text { get => Inner.Text; set => Inner.Text = value; }

    public bool ReadOnly
    {
        get => _readOnly;
        set { _readOnly = value; Inner.ReadOnly = value; Inner.BackColor = _hint.BackColor = _unit.BackColor = value ? Theme.Soft : Theme.Panel; Invalidate(); }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = Theme.Px(12), vpad = Inner.Multiline ? Theme.Px(8) : 0;
        int unitW = _unit.Visible ? _unit.PreferredWidth + pad : 0;
        _unit.Location = new Point(Width - pad - _unit.PreferredWidth, (Height - _unit.Height) / 2);
        if (Inner.Multiline) Inner.SetBounds(pad, vpad, Width - pad * 2, Height - vpad * 2);
        else Inner.SetBounds(pad, (Height - Inner.PreferredHeight) / 2, Width - pad * 2 - unitW, Inner.PreferredHeight);
        _hint.Location = new Point(0, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Round(r, Theme.Corner);
        using (var b = new SolidBrush(_readOnly ? Theme.Soft : Theme.Panel)) g.FillPath(b, path);
        using var p = new Pen(Inner.Focused ? Theme.Accent : Theme.Line);
        g.DrawPath(p, path);
    }
}

/// <summary>Factories shared by the dialogs: section title, combo box, bottom bar.</summary>
public static class DialogUi
{
    /// <summary>13 bold section title.</summary>
    public static Label Section(string text) =>
        new Label { Text = text, Font = Theme.Strong, ForeColor = Theme.Text, AutoSize = true, Margin = new Padding(0, 16, 0, 8) };

    public static Label Field(string text) =>
        new Label { Text = text, Font = Theme.Body, ForeColor = Theme.Text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 16, 0) };

    public static Label Note(string text) =>
        new Label { Text = text, Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    private const int CbSetCueBanner = 0x1703;

    /// <summary>Combo with the 32 px input height (owner-drawn so the height follows ItemHeight). <paramref name="cue"/> = faint text while nothing is chosen (editable only).</summary>
    public static ComboBox Combo(bool editable, string cue = "")
    {
        var c = new ComboBox
        {
            DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, FlatStyle = FlatStyle.Standard,
            Font = Theme.Body, ItemHeight = Theme.Px(26), IntegralHeight = false, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 4, 0, 4),
            BackColor = Theme.Panel, ForeColor = Theme.Text,
        };
        c.DrawItem += (o, e) =>
        {
            if (e.Index < 0) return;
            bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var b = new SolidBrush(hot ? Theme.Soft : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            var text = c.GetItemText(c.Items[e.Index]);
            TextRenderer.DrawText(e.Graphics, text, Theme.Body, new Rectangle(e.Bounds.X + Theme.Px(8), e.Bounds.Y, e.Bounds.Width - Theme.Px(8), e.Bounds.Height), c.Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        };
        if (cue.Length > 0) c.HandleCreated += (o, e) => SendMessage(c.Handle, CbSetCueBanner, IntPtr.Zero, cue);
        return c;
    }

    /// <summary>Bottom bar: <paramref name="left"/> at the left edge, <paramref name="right"/> from the right edge inwards (list them left to right); 16 px edge, 8 px gaps.</summary>
    public static Panel Bar(Control? left, params Button[] right)
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 68, BackColor = Theme.Bg };
        if (left != null) bar.Controls.Add(left);
        bar.Controls.AddRange(right);
        bar.Paint += (o, e) => { using var p = new Pen(Theme.Line); e.Graphics.DrawLine(p, 0, 0, bar.Width, 0); };
        bar.Layout += (o, e) =>
        {
            int x = bar.ClientSize.Width - Theme.Px(16);
            for (int i = right.Length - 1; i >= 0; i--)
            {
                if (!right[i].Visible) continue;
                x -= right[i].Width;
                right[i].Location = new Point(x, (bar.ClientSize.Height - right[i].Height) / 2);
                x -= Theme.Px(8);
            }
            if (left != null) left.Location = new Point(Theme.Px(16), (bar.ClientSize.Height - left.Height) / 2);
        };
        return bar;
    }
}
