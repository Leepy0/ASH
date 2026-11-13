using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ASH.Core.Analysis;
using ASH.Core.Runner;

namespace ASH.Plugin.Ui;

/// <summary>Asks which analysis and plan a job goes to, plus a version note, before AGVSEND/AGVRESULTUP uploads. "새 분석…"/"새 안…" name one the server then creates.
/// <c>analyses</c> null = the server gave no analysis list (0.18 or the call failed): the job goes unclassified and the dialog says so. Touches no ZWCAD type.</summary>
public sealed class SendDialog : Form
{
    private const string NewAnalysis = "새 분석…", NewPlan = "새 안…";

    private readonly IReadOnlyList<AnalysisSummary>? _analyses;
    private readonly ComboBox _analysis = DialogUi.Combo(false), _plan = DialogUi.Combo(false);
    // the server's NameMax/NoteMax: longer text is a 400, not a silent cut
    private readonly InputBox _analysisName = new InputBox(maxLength: 100), _planName = new InputBox(maxLength: 100), _note = new InputBox(hint: AnalysisNames.PlanNotePlaceholder, maxLength: 200, multiline: true);
    private readonly ComboBox _corp = TagBox(), _productLine = TagBox(), _line = TagBox();
    private readonly Label _analysisNameLabel = DialogUi.Field("이름"), _planNameLabel = DialogUi.Field("이름");
    private readonly Label _next = new Label { Font = Theme.Note, ForeColor = Theme.Muted, BackColor = Theme.Soft, AutoSize = true, Padding = new Padding(8, 4, 8, 4), Anchor = AnchorStyles.Right, Margin = new Padding(8, 0, 0, 0) };
    private readonly ToolTip _tip = new ToolTip { AutoPopDelay = 20000 };

    public SendChoice Choice { get; private set; } = new SendChoice();
    public string Note { get; private set; } = "";
    public string Corp { get; private set; } = "";
    public string ProductLine { get; private set; } = "";
    public string Line { get; private set; } = "";

    public SendDialog(string title, string info, string okText, IReadOnlyList<AnalysisSummary>? analyses, SendChoice initial)
    {
        _analyses = analyses;
        Text = title;
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(480, 640); // 96 dpi; FitHeight below sets the height the content needs

        // scrolls if the screen is too short; right padding leaves room for the scroll bar (17 px at 96 dpi), so no horizontal one appears
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 3, BackColor = Theme.Panel, Padding = new Padding(24, 0, 24 + 17, 16) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // the name labels
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // the version chip
        int row = 0; // explicit cells: a hidden name row must not pull the version chip into its place
        void Span(Control c)
        {
            if (c is ComboBox) c.Anchor = AnchorStyles.Left | AnchorStyles.Right; // a combo has a height of its own, so it is anchored, not docked
            table.Controls.Add(c, 0, row++); table.SetColumnSpan(c, 3);
        }
        void Pair(Control label, Control box, Control? tail = null)
        {
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            table.Controls.Add(label, 0, row); table.Controls.Add(box, 1, row);
            if (tail != null) table.Controls.Add(tail, 2, row); else table.SetColumnSpan(box, 2);
            row++;
        }
        var infoLabel = DialogUi.Note(info);
        infoLabel.Margin = new Padding(0, 16, 0, 0);
        Span(infoLabel);
        if (analyses == null)
            Span(DialogUi.Note("분석 목록 없음 · 분류 없이 보냄"));
        else
        {
            Span(DialogUi.Section("분석"));
            Span(_analysis);
            Pair(_analysisNameLabel, _analysisName);
            _tip.SetToolTip(_analysisName, AnalysisNames.NameRuleHelp);
            _tip.SetToolTip(_analysisName.Inner, AnalysisNames.NameRuleHelp);
            var tags = DialogUi.Section("태그");
            _tip.SetToolTip(tags, "새 분석일 때만");
            Span(tags);
            foreach (var (box, name, pick) in new[] { (_corp, "법인", (Func<AnalysisSummary, string>)(a => a.Corp)), (_productLine, "제품군", a => a.ProductLine), (_line, "라인", a => a.Line) })
            {
                box.Items.AddRange(analyses.Select(pick).Where(v => v.Length > 0).Distinct().Cast<object>().ToArray());
                box.AccessibleName = name;
                var lab = DialogUi.Field(name);
                _tip.SetToolTip(lab, "새 분석일 때만");
                Pair(lab, box);
            }
            Span(DialogUi.Section("안"));
            Span(_plan);
            Pair(_planNameLabel, _planName, _next);
            _analysis.Items.AddRange(analyses.Select(a => (object)a.Name).Concat(new object[] { NewAnalysis }).ToArray());
            var ai = initial.AnalysisId.Length == 0 ? -1 : analyses.ToList().FindIndex(a => a.Id == initial.AnalysisId);
            _analysis.SelectedIndex = ai >= 0 ? ai : _analysis.Items.Count - 1;
            if (ai < 0) _analysisName.Text = initial.AnalysisName;
            FillPlans(initial.PlanId, initial.PlanName);
            _analysis.SelectedIndexChanged += (o, e) => FillPlans("", "");
            _plan.SelectedIndexChanged += (o, e) => Sync();
        }
        Span(DialogUi.Section("메모"));
        _tip.SetToolTip(_note, "선택");
        Span(_note);
        _note.Anchor = AnchorStyles.Left | AnchorStyles.Right;

        var ok = new DialogButton(okText, true);
        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        ok.Click += (o, e) => Accept();
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(table); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(null, cancel, ok));
        Load += (o, e) => Theme.FitHeight(this, table); // after the windows exist: see FitHeight
    }

    private AnalysisSummary? SelectedAnalysis => _analyses != null && _analysis.SelectedIndex >= 0 && _analysis.SelectedIndex < _analyses.Count ? _analyses[_analysis.SelectedIndex] : null;
    private PlanSummary? SelectedPlan => SelectedAnalysis is { } a && _plan.SelectedIndex >= 0 && _plan.SelectedIndex < a.Plans.Count ? a.Plans[_plan.SelectedIndex] : null;

    // plans of the chosen analysis; keeps the plan with this id, else "새 안…" holding this name
    private void FillPlans(string planId, string planName)
    {
        var plans = SelectedAnalysis?.Plans ?? new List<PlanSummary>();
        _plan.Items.Clear();
        _plan.Items.AddRange(plans.Select(p => (object)p.Name).Concat(new object[] { NewPlan }).ToArray());
        var pi = planId.Length == 0 ? -1 : plans.FindIndex(p => p.Id == planId);
        _plan.SelectedIndex = pi >= 0 ? pi : plans.Count;
        if (pi < 0) _planName.Text = planName.Length > 0 ? planName : AnalysisNames.NextPlanName(plans.Select(p => p.Name));
        Sync();
    }

    private void Sync()
    {
        _analysisName.Visible = _analysisNameLabel.Visible = SelectedAnalysis == null;
        _corp.Enabled = _productLine.Enabled = _line.Enabled = SelectedAnalysis == null;
        _planName.Visible = _planNameLabel.Visible = SelectedPlan == null;
        _next.Text = "버전 v" + Math.Max(1, SelectedPlan?.NextVersion ?? 1);
    }

    private void Accept()
    {
        Note = _note.Text.Trim();
        if (_analyses != null)
        {
            var a = SelectedAnalysis;
            var p = SelectedPlan;
            var an = a?.Name ?? _analysisName.Text.Trim();
            var pn = p?.Name ?? _planName.Text.Trim();
            if (an.Length == 0 || pn.Length == 0)
            {
                MessageBox.Show(this, "새 분석·안의 이름을 입력하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                (an.Length == 0 ? _analysisName : _planName).Inner.Focus();
                return;
            }
            if (a == null) { Corp = _corp.Text.Trim(); ProductLine = _productLine.Text.Trim(); Line = _line.Text.Trim(); }
            Choice = new SendChoice { AnalysisId = a?.Id ?? "", PlanId = p?.Id ?? "", AnalysisName = an, PlanName = pn };
        }
        DialogResult = DialogResult.OK;
    }

    private static ComboBox TagBox() { var c = DialogUi.Combo(true, "선택"); c.AutoCompleteMode = AutoCompleteMode.SuggestAppend; c.AutoCompleteSource = AutoCompleteSource.ListItems; c.MaxLength = 100; return c; }
}
