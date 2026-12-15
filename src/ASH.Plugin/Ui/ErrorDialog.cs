using System.Drawing;
using System.Windows.Forms;

namespace ASH.Plugin.Ui;

/// <summary>A command failed, or the last run did not close normally: what happened in a line or two, and "이슈로 보내기" next to "닫기".
/// Closing (Enter, Esc, X) sends nothing. Touches no ZWCAD type.</summary>
public sealed class ErrorDialog : Form
{
    /// <summary>True when the user chose "이슈로 보내기".</summary>
    public bool Report { get; private set; }

    public ErrorDialog(string title, string message, string note)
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
        ClientSize = new Size(460, 200); // 96 dpi; FitHeight below sets the height

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(24, 20, 24, 8), AutoSize = true };
        table.Controls.Add(new Label { Text = message, Font = Theme.Body, ForeColor = Theme.Text, AutoSize = true, MaximumSize = new Size(410, 0), Margin = new Padding(0, 0, 0, 12) });
        if (note.Length > 0) table.Controls.Add(new Label { Text = note, Font = Theme.Note, ForeColor = Theme.Muted, AutoSize = true, MaximumSize = new Size(410, 0), Margin = new Padding(0, 0, 0, 8) });

        var report = new DialogButton("이슈로 보내기", true);
        report.Click += (o, e) => { Report = true; DialogResult = DialogResult.OK; };
        var close = new DialogButton("닫기", false) { DialogResult = DialogResult.Cancel };
        AcceptButton = close; // a stray Enter only closes
        CancelButton = close;
        Controls.Add(table);
        Controls.Add(DialogUi.Bar(null, report, close));
        Load += (o, e) => { Theme.FitHeight(this, table); close.Focus(); };
    }
}
