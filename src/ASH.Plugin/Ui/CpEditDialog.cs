using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ASH.Core.Layout;
using ASH.Core.Traffic;

namespace ASH.Plugin.Ui;

/// <summary>AGVCPEDIT's form: group, CAP and type for all selected CPs at once. Only the ticked rows are applied (a row ticks itself when its value is edited);
/// "이름 다시 매기기" gives the CPs new names with the new type's prefix. The fields start with the value the selection shares. Touches no ZWCAD type.</summary>
public sealed class CpEditDialog : Form
{
    private readonly CheckBox _useGroup, _useCap, _useType, _rename;
    private readonly InputBox _group, _cap;
    private readonly ComboBox _type;
    private readonly ToolTip _tip = new ToolTip { AutoPopDelay = 20000 };

    /// <summary>Null = leave that property alone.</summary>
    public string? Group => _useGroup.Checked ? _group.Text.Trim() : null;
    public int? Cap => _useCap.Checked && CpTypes.TryParseCap(_cap.Text, out var c) ? c : (int?)null;
    public string? Type => _useType.Checked ? CpTypes.All[_type.SelectedIndex] : null;
    public bool Rename => _useType.Checked && _rename.Checked;

    public CpEditDialog(int count, string? sharedGroup, int? sharedCap, string? sharedType)
    {
        Text = "ASH CP 편집";
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(400, 300); // 96 dpi; FitHeight below keeps it on the screen

        _group = new InputBox { Text = sharedGroup ?? "", Anchor = AnchorStyles.Left | AnchorStyles.Right };
        _cap = new InputBox { Text = sharedCap == null ? "" : sharedCap.Value == CpTypes.Infinity ? "무제한" : CpTypes.FormatCap(sharedCap.Value), Width = 120, Anchor = AnchorStyles.Left };
        _type = DialogUi.Combo(false);
        _type.Width = 160; _type.Anchor = AnchorStyles.Left;
        _type.Items.AddRange(CpTypes.All.Select(t => (object)CpTypes.Korean(t)).ToArray());
        _type.SelectedIndex = Math.Max(0, Array.IndexOf(CpTypes.All, sharedType ?? ""));
        _useGroup = Tick("그룹");
        _useCap = Tick("수용 대수");
        _useType = Tick("종류");
        _rename = new CheckBox { Text = "이름 다시 매기기", Font = Theme.Body, AutoSize = true, Enabled = false, Margin = new Padding(2, 8, 0, 0) };
        _tip.SetToolTip(_rename, "새 접두어로. 이전→새 이름 표를 명령줄·클립보드로 보냅니다(엑셀은 직접 수정)");
        _tip.SetToolTip(_cap, "숫자 또는 무제한");
        _tip.SetToolTip(_cap.Inner, "숫자 또는 무제한");
        _useType.CheckedChanged += (o, e) => _rename.Enabled = _useType.Checked;
        _group.TextChanged += (o, e) => _useGroup.Checked = true;
        _cap.TextChanged += (o, e) => _useCap.Checked = true;
        _type.SelectedIndexChanged += (o, e) => _useType.Checked = true;

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, BackColor = Theme.Panel, Padding = new Padding(24, 0, 24, 16) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        int row = 0;
        void Span(Control c) { table.Controls.Add(c, 0, row++); table.SetColumnSpan(c, 2); }
        void Row(CheckBox tick, Control box) { table.Controls.Add(tick, 0, row); table.Controls.Add(box, 1, row++); }
        var head = DialogUi.Section($"선택한 CP {count}개");
        _tip.SetToolTip(head, "체크한 항목만 적용");
        Span(head);
        Row(_useGroup, _group);
        Row(_useCap, _cap);
        Row(_useType, _type);
        table.Controls.Add(_rename, 1, row++);

        var ok = new DialogButton("확인", true);
        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        ok.Click += (o, e) => { if (Valid()) DialogResult = DialogResult.OK; };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(table); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, cancel, ok));
        Theme.FitHeight(this, null);
    }

    private bool Valid()
    {
        string? err = null;
        if (!_useGroup.Checked && !_useCap.Checked && !_useType.Checked) err = "바꿀 항목을 체크하세요.";
        else if (_useGroup.Checked && _group.Text.Trim().Length > 0 && !LayoutChecker.IsValidName(_group.Text.Trim())) err = "그룹 이름에 공백·예약어·'?'로 시작하는 이름은 쓸 수 없습니다.";
        else if (_useCap.Checked && !CpTypes.TryParseCap(_cap.Text, out _)) err = "수용 대수는 숫자 또는 무제한입니다.";
        if (err == null) return true;
        MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    private static CheckBox Tick(string text) => new CheckBox { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Font = Theme.Body, Margin = new Padding(0, 0, 16, 0) };
}
