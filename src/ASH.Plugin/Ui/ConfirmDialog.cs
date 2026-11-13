using System.Drawing;
using System.Windows.Forms;

namespace ASH.Plugin.Ui;

/// <summary>Confirmation before a risky command (design 2026-11-13 §2): title, three lines (대상, 영향, 되돌리기), 취소 and 계속 of the same size. Cancel is the default: focus, Enter and Esc.
/// ZWCAD's own modal call shows it (as the other dialogs are); only <see cref="Ask"/> touches ZWCAD, so the form itself still draws outside it.</summary>
public sealed class ConfirmDialog : Form
{
    public static bool Ask(string title, string target, string effect, string undo)
    {
        using var d = new ConfirmDialog(title, target, effect, undo);
        return ZwSoft.ZwCAD.ApplicationServices.Application.ShowModalDialog(d) == DialogResult.OK;
    }

    private ConfirmDialog(string title, string target, string effect, string undo)
    {
        Text = title;
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(400, 200); // 96 dpi; FitHeight below sets the height

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Panel, Padding = new Padding(24, 24, 24, 8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        int row = 0;
        foreach (var (label, value) in new[] { ("대상", target), ("영향", effect), ("되돌리기", undo) })
        {
            table.Controls.Add(new Label { Text = label, Font = Theme.Body, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 0, 24, 12) }, 0, row);
            table.Controls.Add(new Label { Text = value, Font = Theme.Body, AutoSize = true, MaximumSize = new Size(260, 0), Margin = new Padding(0, 0, 0, 12) }, 1, row++);
        }

        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        var go = new DialogButton("계속", true) { DialogResult = DialogResult.OK };
        AcceptButton = cancel; // a stray Enter must not run the command
        CancelButton = cancel;
        Controls.Add(table); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, cancel, go));
        Load += (o, e) => { Theme.FitHeight(this, table); cancel.Focus(); };
    }
}
