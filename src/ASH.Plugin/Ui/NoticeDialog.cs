using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ASH.Core.Update;

namespace ASH.Plugin.Ui;

/// <summary>What the user chose in <see cref="NoticeDialog"/>. Closing the window with the X counts as Later.</summary>
public enum NoticeChoice { Later, Ok, Update }

/// <summary>"ASH 공지": the notices in one scrollable read-only list, a "v0.31.0 · 제목" header and "•" lines per notice (NoticeFeed.Sections).
/// Touches no ZWCAD type; the caller marks things seen and starts the update.</summary>
public sealed class NoticeDialog : Form
{
    public NoticeChoice Choice { get; private set; } = NoticeChoice.Later;

    /// <param name="canUpdate">The server has a newer version than this PC: shows "지금 업데이트".</param>
    /// <param name="viewAll">AGVNOTICE (everything, seen or not): the close button reads "닫기" instead of "나중에".</param>
    public NoticeDialog(IEnumerable<Notice> notices, bool canUpdate, bool viewAll)
    {
        Text = "ASH 공지";
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 460); // 96 dpi; the list scrolls, FitHeight below only keeps it on the screen

        var list = new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Panel, Font = Theme.Base,
            ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = false, TabStop = false,
        };
        var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 8, 8), BackColor = Theme.Panel };
        holder.Controls.Add(list);
        bool first = true;
        foreach (var (header, bullets) in NoticeFeed.Sections(notices))
        {
            if (!first) list.AppendText("\r\n");
            first = false;
            list.SelectionFont = new Font(Theme.Base, FontStyle.Bold);
            list.AppendText(header + "\r\n");
            list.SelectionFont = Theme.Base;
            foreach (var b in bullets) list.AppendText(b + "\r\n");
        }
        list.Select(0, 0);

        var ok = new DialogButton("확인", true);
        ok.Click += (o, e) => { Choice = NoticeChoice.Ok; DialogResult = DialogResult.OK; };
        var update = new DialogButton("지금 업데이트", false);
        update.Visible = canUpdate;
        update.Click += (o, e) => { Choice = NoticeChoice.Update; DialogResult = DialogResult.Yes; };
        var later = new DialogButton(viewAll ? "닫기" : "나중에", false);
        later.DialogResult = DialogResult.Cancel;

        AcceptButton = ok;
        CancelButton = later;
        Controls.Add(holder); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, ok, update, later));
        Theme.FitHeight(this, null);
    }
}
