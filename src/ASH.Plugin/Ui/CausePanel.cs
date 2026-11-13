using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ASH.Core.Cause;
using ASH.Core.Runner;

namespace ASH.Plugin.Ui;

/// <summary>One finding of the server's cause analysis as the palette lists it. X, Y, Width are drawing units (the place to zoom to; Width = the view width).</summary>
public sealed class CauseRow
{
    public CauseRow(CauseInfo item, int number, double x, double y, double width)
    {
        Item = item; Number = number; X = x; Y = y; Width = width;
    }
    public CauseInfo Item { get; }
    /// <summary>The marker number in the drawing; 0 = the finding has no place.</summary>
    public int Number { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public bool HasLocation => Number > 0;
}

/// <summary>The "원인" list: AGVCAUSE fills it from the server, a click zooms to the marker and selects the finding's CPs, paths and blocks.</summary>
internal static class CausePanel
{
    /// <summary>Fills the palette list (no-op until a palette exists). The text is the line above it: job and run.</summary>
    internal static Action<IReadOnlyList<CauseRow>, string>? Show;

    /// <summary>Read by AGVCAUSEGO; the palette cannot touch the drawing itself, so it leaves the row here and runs the command.</summary>
    internal static CauseRow? Pending;

    public static void Set(IReadOnlyList<CauseRow> rows, string caption) => Show?.Invoke(rows, caption);

    /// <summary>The list of the palette's 원인 tab (the commands are step 7's 원인 menu); <paramref name="shown"/> gets the row count after each fill.</summary>
    internal static Control List(Action<int> shown)
    {
        var caption = Theme.Words("", Theme.Note, Theme.Muted);
        var list = new RowList(("정도", 64), ("#", 28), ("제목", 110), ("조치", 100));
        list.Picked += item =>
        {
            if (!(item.Tag is CauseRow r)) return;
            Pending = r;
            AgvPalette.Send("AGVCAUSEGO");
        };
        Show = (rows, text) =>
        {
            void Fill()
            {
                caption.Text = rows.Count == 0 ? "원인 없음" : text;
                list.BeginUpdate();
                list.Items.Clear();
                foreach (var r in rows)
                {
                    var i = r.Item;
                    var tip = string.Join(" · ", new[] { i.Where, i.Detail, i.Fix.Length > 0 ? "조치 " + i.Fix : "" }.Where(t => t.Length > 0));
                    list.Items.Add(new ListViewItem(new[] { CauseMarks.SeverityName(i.Severity), r.Number > 0 ? r.Number.ToString() : "", i.Title, i.Fix })
                    {
                        Tag = r, ToolTipText = tip, ForeColor = i.Severity >= 2 ? Theme.Error : i.Severity == 1 ? Theme.Warning : Theme.Muted,
                    });
                }
                list.EndUpdate();
                shown(rows.Count);
            }
            if (list.InvokeRequired) list.BeginInvoke((Action)Fill); else Fill();
        };
        var top = new AgvPaletteControl.Rows { Dock = DockStyle.Top };
        top.Add(0, caption);
        return AgvPaletteControl.Stack(top, list);
    }
}

/// <summary>Picks one finished job from the server's analyses (AGVCAUSE without a remembered job, or "작업 고르기").</summary>
internal sealed class JobPickDialog : Form
{
    private readonly ListBox _list = new ListBox
    {
        Dock = DockStyle.Fill, Font = Theme.Body, IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        ItemHeight = Theme.H(28, Theme.Body), BackColor = Theme.Panel, ForeColor = Theme.Text,
    };
    public string JobId { get; private set; } = "";

    private sealed class Item
    {
        public string Id = "", Text = "";
        public override string ToString() => Text;
    }

    public JobPickDialog(IReadOnlyList<AnalysisSummary> analyses)
    {
        Text = "ASH 작업 고르기";
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 340); // 96 dpi
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        foreach (var a in analyses)
            foreach (var p in a.Plans)
                foreach (var j in p.Jobs)
                    _list.Items.Add(new Item { Id = j.Id, Text = $"{a.Name} · {p.Name} v{j.Version}{(j.Selected ? " · 선정" : "")}  ({j.Id})" });
        // 28 px rows like the palette lists: the chosen one on the soft face, the job id muted after the name
        _list.DrawItem += (o, e) =>
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Theme.Soft : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            var text = _list.Items[e.Index].ToString();
            int cut = text.LastIndexOf("  (", StringComparison.Ordinal);
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var r = new Rectangle(e.Bounds.X + Theme.Px(12), e.Bounds.Y, e.Bounds.Width - Theme.Px(24), e.Bounds.Height);
            var head = cut > 0 ? text.Substring(0, cut) : text;
            TextRenderer.DrawText(e.Graphics, head, sel ? Theme.BodyBold : Theme.Body, r, Theme.Text, flags | TextFormatFlags.EndEllipsis);
            if (cut > 0)
            {
                int w = TextRenderer.MeasureText(e.Graphics, head, sel ? Theme.BodyBold : Theme.Body, Size.Empty, flags).Width + Theme.Px(8);
                TextRenderer.DrawText(e.Graphics, text.Substring(cut + 2), Theme.Body, new Rectangle(r.X + w, r.Y, Math.Max(0, r.Width - w), r.Height), Theme.Muted, flags | TextFormatFlags.EndEllipsis);
            }
            using var line = new Pen(Theme.Soft);
            e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        };
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(24, 16, 24, 16) };
        var box = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(1) };
        box.Paint += (o, e) => { using var p = new Pen(Theme.Line); e.Graphics.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1); };
        box.Controls.Add(_list);
        frame.Controls.Add(box);
        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        var ok = new DialogButton("보기", true) { DialogResult = DialogResult.OK };
        Controls.Add(frame); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, cancel, ok));
        AcceptButton = ok; CancelButton = cancel;
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _list.DoubleClick += (o, e) => { if (_list.SelectedItem != null) DialogResult = DialogResult.OK; };
    }

    public bool HasJobs => _list.Items.Count > 0;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (DialogResult == DialogResult.OK) JobId = (_list.SelectedItem as Item)?.Id ?? "";
        base.OnClosing(e);
    }
}
