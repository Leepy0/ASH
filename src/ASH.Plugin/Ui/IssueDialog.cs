using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using ASH.Core.Diagnostics;

namespace ASH.Plugin.Ui;

/// <summary>
/// "이슈 보내기": one or two lines from the user (the issue title), what else goes in (PC and drawing name can be left out), and the text itself, then
/// "브라우저로 열기" opens GitHub's new-issue page with it filled in and puts the whole log on the clipboard to paste below. No token, nothing is sent
/// until the user presses "Submit new issue" in the browser. Touches no ZWCAD type; the caller shows it (ShowModalDialog).
/// </summary>
public sealed class IssueDialog : Form
{
    readonly IssueFacts _facts;
    readonly IReadOnlyList<LogEntry> _session;
    readonly string? _profile;
    readonly InputBox _what = new InputBox(hint: "예: 엑셀 갱신 누르니 멈춤 → 강제 종료", maxLength: 300, multiline: true) { Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 56, Margin = new Padding(0, 0, 0, 8) };
    readonly CheckBox _pc, _drawing;
    readonly TextBox _preview = new TextBox
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Height = 220,
        Margin = new Padding(0, 0, 0, 8),
        Font = new Font("Consolas", 8.5f), BackColor = Theme.Soft, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, TabStop = false,
    };
    IssueDraft? _draft;

    /// <summary>True after the page was opened.</summary>
    public bool Opened { get; private set; }

    /// <param name="intro">A line above the input, e.g. why the window came up ("지난번 ZWCAD가 정상적으로 닫히지 않았습니다 …"); "" for none.</param>
    public IssueDialog(IssueFacts facts, IReadOnlyList<LogEntry> session, string? profile, string intro = "")
    {
        _facts = facts;
        _session = session;
        _profile = profile;
        Text = "LSH 이슈 보내기";
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(600, 640); // 96 dpi; FitHeight sets the height

        _pc = Check($"PC 이름 포함 ({Or(facts.Pc)})", facts.Pc.Length > 0);
        _drawing = Check($"도면 이름 포함 ({Or(facts.Drawing)})", facts.Drawing.Length > 0);

        // one column of auto-sized rows (sizes at 96 dpi: ScaleToDpi scales them)
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Theme.Panel, Padding = new Padding(24, 16, 24, 8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Add(Control c) => table.Controls.Add(c, 0, table.Controls.Count);
        if (intro.Length > 0) Add(Line(intro, Theme.BodyBold, Theme.Text, 8));
        Add(Line("무엇을 하다가 어떻게 됐나요? (이슈 제목)", Theme.Body, Theme.Text, 4));
        Add(_what);
        Add(_pc);
        Add(_drawing);
        Add(Line("• 공개 저장소: 누구나 이 이슈를 볼 수 있음\n• 회사·고객 이름이 든 도면 이름·PC 이름이면 체크 해제\n• 사용자 폴더 경로는 %USERPROFILE%로 가림", Theme.Note, Theme.Warning, 12));
        Add(Line("보낼 내용 (자동: 버전, 마지막 오류, 최근 로그)", Theme.BodyBold, Theme.Text, 4));
        Add(_preview);
        Add(Line("• 브라우저로 열기 → GitHub 새 이슈 화면 (GitHub 로그인 필요)\n• 전체 로그는 클립보드에 복사됨 → 본문 맨 아래에 Ctrl+V\n• 'Submit new issue'를 눌러야 올라감", Theme.Note, Theme.Muted, 0));

        var open = new DialogButton("브라우저로 열기", true);
        open.Click += (o, e) => Open();
        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        Controls.Add(table); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, open, cancel));

        _what.Inner.TextChanged += (o, e) => Rebuild();
        _pc.CheckedChanged += (o, e) => Rebuild();
        _drawing.CheckedChanged += (o, e) => Rebuild();
        Rebuild();
        Load += (o, e) => { Theme.FitHeight(this, table); _what.Inner.Focus(); };
    }

    static string Or(string s) => s.Length > 0 ? s : "없음";

    static CheckBox Check(string text, bool on) => new CheckBox
    {
        Text = text, Checked = on, Enabled = on, AutoSize = true, Font = Theme.Body, ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 4),
    };

    static Label Line(string text, Font font, Color color, int below) =>
        new Label { Text = text, Font = font, ForeColor = color, AutoSize = true, MaximumSize = new Size(550, 0), Margin = new Padding(0, 0, 0, below) };

    void Rebuild()
    {
        var f = _facts with { Pc = _pc.Checked ? _facts.Pc : "", Drawing = _drawing.Checked ? _facts.Drawing : "" };
        _draft = IssueReport.Build(f, _what.Text, _session, _profile);
        _preview.Text = ("제목: " + _draft.Title + "\n\n" + _draft.Body).Replace("\n", "\r\n");
    }

    void Open()
    {
        if (_draft == null) return;
        try { Clipboard.SetText(_draft.FullLog); }
        catch (Exception ex) { PluginLog.Write("issue clipboard", ex); } // the page still opens; the body has the last error and lines
        try { Process.Start(new ProcessStartInfo(IssueReport.Url(_draft.Title, _draft.Body)) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            PluginLog.Write("issue browser", ex);
            MessageBox.Show(this, "브라우저를 열지 못했습니다: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Opened = true;
        DialogResult = DialogResult.OK;
    }
}
