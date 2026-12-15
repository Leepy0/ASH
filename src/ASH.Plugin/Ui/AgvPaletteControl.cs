using System;
using ASH.Core.Layout;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Traffic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace ASH.Plugin.Ui;

/// <summary>Side palette (design 2026-11-13): header, step strip (1..7 + 3D), the chosen step's body, the list tabs, status line.
/// Every control is created once here; choosing a step or a list only changes visibility. No ZWCAD type is touched until a click.</summary>
public sealed class AgvPaletteControl : UserControl
{
    private readonly ToolTip _tip = new ToolTip();
    private readonly StepStrip _strip;
    private readonly Panel _body;
    private readonly Rows[] _pages = new Rows[CommandTable.Step3D];
    private readonly Label[] _summaries = new Label[CommandTable.Step3D];
    private readonly FlatButton[] _todos = new FlatButton[CommandTable.Step3D];
    private readonly ListArea _lists;
    private readonly StatusLine _status;
    private IReadOnlyList<StepStatus> _steps = new StepStatus[0];
    private int _problemRows;
    private int _step = 1;

    public AgvPaletteControl()
    {
        DoubleBuffered = true;
        BackColor = Theme.Bg;
        Font = Theme.Body;
        ForeColor = Theme.Text;
        MinimumSize = new Size(260, 0);

        _strip = new StepStrip { Dock = DockStyle.Top };
        _strip.Picked += n => { ShowStep(n); if (n == 5) NextStepsPanel.Recount(); }; // §3: opening the check step counts again
        _strip.NamesChanged += () => ShowSummary();
        _body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
        _body.Layout += (o, e) => { foreach (var p in _pages) if (p.Width != _body.ClientSize.Width) p.Width = _body.ClientSize.Width; };
        for (int n = 1; n <= CommandTable.Step3D; n++) _pages[n - 1] = Page(n);
        _body.Controls.AddRange(_pages);

        _lists = new ListArea { Dock = DockStyle.Bottom };
        _lists.Add("문제", ProblemList());
        _lists.Add("찾기", FinderList());
        _lists.Add("그룹", GroupList());
        _lists.Add("루트", RouteList());
        _lists.Add("원인", CausePanel.List(n => { _lists.SetCount(ListArea.Cause, n); if (n > 0) _lists.Open(ListArea.Cause); }));
        _status = new StatusLine { Dock = DockStyle.Bottom };
        _status.ChipClicked += () =>
        {
            _lists.Open(ListArea.Problems);
            // a count without its list (after a command or a save only numbers come): AGVCHECK fills it
            if (_problemRows == 0 && (_status.Unknown || _status.Total > 0)) AgvPalette.Send("AGVCHECK");
        };

        Controls.Add(_body); // Fill first: later Top/Bottom controls dock before it
        Controls.Add(_lists);
        Controls.Add(_status);
        Controls.Add(_strip);
        Controls.Add(Header(out var file));

        PaletteStatus.Line = t => OnUi(() => _status.SetText(t, false));
        PaletteStatus.Busy = () => OnUi(() => _status.SetText("다른 명령 실행 중", true));
        PaletteStatus.Check = (e, w) => OnUi(() => _status.SetCheck(e, w));
        Action cleared = () => OnUi(() => _status.ClearCheck());
        PaletteStatus.Cleared += cleared;
        Disposed += (o, e) => PaletteStatus.Cleared -= cleared;
        NextStepsPanel.Show = (steps, name) => OnUi(() =>
        {
            _steps = steps;
            file.Text = name;
            _strip.SetStates(steps);
            ShowSummary();
        });
        ShowStep(1);
    }

    /// <summary>Shows step <paramref name="step"/> (1..7, 8 = 3D). Also what PaletteHost calls for its pictures.</summary>
    public void ShowStep(int step)
    {
        _step = Math.Max(1, Math.Min(CommandTable.Step3D, step));
        _strip.Current = _step;
        _body.SuspendLayout();
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = i == _step - 1;
        _body.ResumeLayout();
        _body.AutoScrollPosition = Point.Empty;
        ShowSummary();
    }

    /// <summary>Opens list tab <paramref name="index"/> (0 문제 .. 4 원인); -1 folds the lists. fill = ask the drawing for the list as a click on the tab does
    /// (PaletteHost passes false: it has no ZWCAD to ask).</summary>
    public void ShowList(int index, bool fill = true)
    {
        if (index < 0) _lists.Close(); else _lists.Open(index, fill);
    }

    private void OnUi(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    // summary line and "남은 일" line of the shown step; the step's name goes in front when the strip has no room for the names
    private void ShowSummary()
    {
        int i = _step - 1;
        var st = i < _steps.Count ? _steps[i] : null;
        var name = _strip.NamesShown ? "" : (_step == CommandTable.Step3D ? "" : _step + " ") + CommandTable.StepNames[i];
        var text = st?.Summary ?? "";
        var left = st?.Left ?? new NextStep[0];
        // a summary that only repeats the one thing left is said once, by the clickable line
        if (left.Count == 1 && left[0].Text == text) text = "";
        _summaries[i].Text = name.Length > 0 && text.Length > 0 ? name + " · " + text : name + text;
        _summaries[i].Visible = _summaries[i].Text.Length > 0;
        var todo = _todos[i];
        todo.Visible = left.Count > 0;
        if (left.Count > 0)
        {
            todo.Text = left[0].Text + (left.Count > 1 ? $" 외 {left.Count - 1}" : "");
            todo.Tag = left[0].Command;
            _tip.SetToolTip(todo, string.Join("\n", left.Select(x => x.Text)));
        }
        _pages[i].PerformLayout();
    }

    // ---- header ----

    private Control Header(out Label file)
    {
        var header = new Panel { Dock = DockStyle.Top, Height = Theme.H(36, Theme.Title), BackColor = Theme.Panel };
        var title = new Label { Text = "LSH", Font = Theme.Title, ForeColor = Theme.Text, AutoSize = true };
        var name = Theme.Words("", Theme.Body, Theme.Muted);
        file = name;
        // icon-only: the header fits the 260 px minimum width
        var update = IconButton(GlyphKind.Update, "업데이트 (AGVUPDATE)", "AGVUPDATE");
        var notice = IconButton(GlyphKind.Notice, "공지 (AGVNOTICE)", "AGVNOTICE");
        var issue = IconButton(GlyphKind.Issue, "이슈 보내기 (AGVISSUE)", "AGVISSUE");
        bool unseen = false;
        notice.Paint += (o, e) =>
        {
            if (!unseen) return; // a dot in the accent colour while unseen notices exist
            int d = Theme.Px(8);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(Theme.Accent);
            e.Graphics.FillEllipse(b, notice.Width - d - Theme.Px(4), Theme.Px(4), d, d);
        };
        PaletteStatus.NoticeMark = on => OnUi(() => { unseen = on; notice.Invalidate(); });
        PaletteStatus.NoticeMark(PaletteStatus.NoticeUnseen);
        _tip.SetToolTip(name, "도면");
        header.Controls.AddRange(new Control[] { title, name, issue, notice, update });
        header.Layout += (o, e) =>
        {
            int pad = Theme.Px(12), s = header.Height - Theme.Px(8);
            update.SetBounds(header.Width - Theme.Px(4) - s, Theme.Px(4), s, s);
            notice.SetBounds(update.Left - Theme.Px(4) - s, Theme.Px(4), s, s);
            issue.SetBounds(notice.Left - Theme.Px(4) - s, Theme.Px(4), s, s);
            title.Location = new Point(pad, (header.Height - title.Height) / 2);
            name.SetBounds(title.Right + Theme.Px(8), (header.Height - name.Height) / 2, Math.Max(0, issue.Left - Theme.Px(8) - title.Right - Theme.Px(8)), name.Height);
        };
        header.Paint += (o, e) => { using var p = new Pen(Theme.Line); e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1); };
        return header;
    }

    private Button IconButton(GlyphKind glyph, string tip, string cmd)
    {
        var b = new Button { FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, Cursor = Cursors.Hand, Image = Glyphs.Draw(glyph, Theme.Px(20), Theme.Icon), UseVisualStyleBackColor = false, TabStop = true };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.Soft;
        b.FlatAppearance.MouseDownBackColor = Theme.Line;
        b.AccessibleName = tip;
        _tip.SetToolTip(b, tip);
        b.Click += (o, e) => AgvPalette.Send(cmd);
        return b;
    }

    // ---- step pages ----

    private Rows Page(int step)
    {
        var page = new Rows { Visible = false };
        var summary = Theme.Words("", Theme.Body, Theme.Muted);
        var todo = Theme.TodoRow();
        // a table command runs as its button does (설정 opens the window directly); QSAVE and the like are sent
        todo.Click += (o, e) => { if (todo.Tag is string c && c.Length > 0) _ = CommandTable.All.FirstOrDefault(x => x.Cmd == c)?.Execute() ?? AgvPalette.Send(c); };
        _summaries[step - 1] = summary;
        _todos[step - 1] = todo;
        page.Add(Theme.Px(8), summary);
        page.Add(Theme.Px(8), todo);

        var items = CommandTable.All.Where(c => c.Step == step).ToList();
        var primary = items.First(c => c.Role == CmdRole.Primary);
        if (step == 3) CpInputs(page);
        if (step == CommandTable.Step3D) Inputs3d(page);
        page.Add(Theme.Px(8), Button(primary, Theme.Primary(primary.Text, primary.Glyph)));

        var cells = new List<Control>();
        foreach (var c in items.Where(c => c.Role == CmdRole.Secondary)) cells.Add(Button(c, Theme.Normal(c.Text, c.Glyph)));
        foreach (var menu in items.Where(c => c.Role == CmdRole.Menu).Select(c => c.Menu).Distinct())
            cells.Add(MenuButton(step, menu, items.Where(c => c.Menu == menu)));
        for (int i = 0; i < cells.Count; i += 2) page.Add(Theme.Px(8), cells[i], i + 1 < cells.Count ? cells[i + 1] : null); // an odd last button keeps half the width
        return page;
    }

    private FlatButton Button(CmdItem c, FlatButton b)
    {
        _tip.SetToolTip(b, c.Tip);
        b.Click += (o, e) => c.Execute();
        return b;
    }

    private FlatButton MenuButton(int step, string name, IEnumerable<CmdItem> items)
    {
        var menu = Theme.Menu();
        menu.ImageScalingSize = new Size(Theme.Px(16), Theme.Px(16));
        var checks = new List<(ToolStripMenuItem Item, Func<bool> On)>();
        foreach (var c in items)
        {
            if (c.Separator) menu.Items.Add(new ToolStripSeparator());
            var mi = new ToolStripMenuItem(c.Text, Glyphs.Draw(c.Glyph, Theme.Px(16), Theme.Icon)) { ToolTipText = c.Tip, AutoToolTip = false };
            mi.Click += (o, e) => c.Execute();
            if (c.Checked != null) checks.Add((mi, c.Checked));
            menu.Items.Add(mi);
        }
        menu.Opening += (o, e) => { foreach (var (mi, on) in checks) mi.Checked = on(); };
        var b = Theme.MenuButton(name, CommandTable.MenuGlyph(step, name), menu);
        _tip.SetToolTip(b, name);
        return b;
    }

    // 3 CP: GROUP, prefix and CAP, then one cell per type (CpTypes.PaletteOrder); the blue button places a CP of the chosen type
    private void CpInputs(Rows page)
    {
        var s = CpSettings.Current;
        var group = Field(s.Group, v => s.Group = v);
        var prefix = Field(s.Prefix, v => s.Prefix = v);
        var cap = Field(Cap(s.Cap), v => { if (TryCap(v, out var c)) s.Cap = c; });
        cap.Box.Leave += (o, e) => cap.Box.Text = Cap(s.Cap); // show the value AGVCP will actually use
        page.Add(Theme.Px(8), Labelled("그룹", group), Labelled("접두어", prefix), Labelled("수용 대수", cap));

        var cells = new Dictionary<string, FlatButton>();
        void ShowType()
        {
            foreach (var kv in cells)
            {
                kv.Value.Selected = kv.Key == s.Type;
                _tip.SetToolTip(kv.Value, $"{CpTypes.Korean(kv.Key)} · 이름 {AutoNamer.PatternFor(kv.Key)} · 레이어 {Conventions.LayerCpFor(kv.Key, kv.Key == s.Type ? s.Cap : CpTypes.DefaultCap(kv.Key))} (AGVCP)");
            }
            page.PerformLayout(); // the chosen cell's bold words may no longer fit beside the glyphs of its row
        }
        foreach (var t in CpTypes.PaletteOrder)
        {
            var b = Theme.KindCell(CpTypes.Korean(t), GlyphKind.Cp);
            cells[t] = b;
            b.Click += (o, e) => s.Place(t); // the same type again keeps an edited prefix/CAP; a refused send leaves all three as they were
        }
        var order = CpTypes.PaletteOrder;
        for (int i = 0; i < order.Length; i += 2) page.Add(i + 2 < order.Length ? Theme.Px(4) : Theme.Px(8), cells[order[i]], cells[order[i + 1]]);
        prefix.Box.TextChanged += (o, e) => ShowType();
        cap.Box.Leave += (o, e) => ShowType();
        ShowType();
        // the colour dialog (AGVLAYERCOLOR) changed a layer colour: the cells show no layer colour (grey icons, design §2), only their tips are made again
        Action recolor = ShowType;
        Theme.LayerColorsChanged += recolor;
        Disposed += (o, e) => Theme.LayerColorsChanged -= recolor;
        // a new type from a cell here or from the ribbon's CP list: its default prefix and CAP
        Action typed = () => OnUi(() => { prefix.Box.Text = s.Prefix; cap.Box.Text = Cap(s.Cap); ShowType(); });
        s.TypeChanged += typed;
        Disposed += (o, e) => s.TypeChanged -= typed;
    }

    // 3D: the kind goes to AGV3D as its keyword answer (design 2026-10-26 §8); wall and conveyor widths for AGV3DLINE
    private void Inputs3d(Rows page)
    {
        var kind = Combo(AssetKinds.Blocks.Select(k => ASH.Core.Cel.AssetShapes.Label(k)));
        kind.SelectedIndex = Math.Max(0, Array.IndexOf(AssetKinds.Blocks, Line3dSettings.Kind));
        kind.SelectedIndexChanged += (o, e) => Line3dSettings.SetKind(AssetKinds.Blocks[Math.Max(0, kind.SelectedIndex)]);
        Action kept = () => OnUi(() => kind.SelectedIndex = Array.IndexOf(AssetKinds.Blocks, Line3dSettings.Kind)); // the ribbon's 3D list chose one
        Line3dSettings.KindChanged += kept;
        Disposed += (o, e) => Line3dSettings.KindChanged -= kept;
        page.Add(Theme.Px(8), Labelled("종류", kind));
        var wallW = Field(Line3dSettings.WallM.ToString(CultureInfo.CurrentCulture), v => { if (Line3dSettings.TryParseM(v, out var m)) Line3dSettings.WallM = m; });
        var convW = Field(Line3dSettings.ConvM.ToString(CultureInfo.CurrentCulture), v => { if (Line3dSettings.TryParseM(v, out var m)) Line3dSettings.ConvM = m; });
        wallW.Box.Leave += (o, e) => wallW.Box.Text = Line3dSettings.WallM.ToString(CultureInfo.CurrentCulture); // show the value AGV3DLINE will use
        convW.Box.Leave += (o, e) => convW.Box.Text = Line3dSettings.ConvM.ToString(CultureInfo.CurrentCulture);
        _tip.SetToolTip(wallW.Box, "m · 점 클릭 · Enter 끝 · C 닫기 · U 되돌리기");
        _tip.SetToolTip(convW.Box, "m · 점 클릭 · Enter 끝 · C 닫기 · U 되돌리기");
        page.Add(Theme.Px(8), Labelled("벽 두께", wallW), Labelled("컨베이어 폭", convW));
        _tip.SetToolTip(kind, "크기: 블록 X/Y 배율 (1 = 기본 크기)");
    }

    private static string Cap(int cap) => cap == CpTypes.Infinity ? "무제한" : CpTypes.FormatCap(cap);
    private static bool TryCap(string v, out int cap)
    {
        if (v.Trim() == "무제한") { cap = CpTypes.Infinity; return true; }
        return CpTypes.TryParseCap(v, out cap);
    }

    // ---- lists ----

    private Control ProblemList()
    {
        var list = new RowList(("구분", 64), ("대상", 56), ("내용", 120));
        list.Picked += item => { if (item.Tag is FindingRow r && (r.HasLocation || r.Handle != null)) Navigator.Go(r.X, r.Y, r.Handle, zoom: true, at: r.HasLocation); }; // zoom in on the spot and select the object it names
        PaletteStatus.Findings = rows => OnUi(() =>
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var r in rows)
                list.Items.Add(new ListViewItem(new[] { r.Note ? "참고" : r.Warning ? "경고" : "오류", r.Target, r.Kind + " · " + r.Message })
                    { Tag = r, ForeColor = r.Note ? Theme.Muted : r.Warning ? Theme.Warning : Theme.Error, ToolTipText = r.Kind + " · " + r.Message });
            list.EndUpdate();
            _problemRows = rows.Count;
            _lists.SetCount(ListArea.Problems, rows.Count(r => !r.Note)); // the chip's count: 참고 rows are listed, not counted
            _lists.Open(ListArea.Problems); // §1: the end of a check opens the problem list
        });
        Action cleared = () => OnUi(() =>
        {
            list.Items.Clear();
            _problemRows = 0;
            _lists.SetCount(ListArea.Problems, 0);
        });
        PaletteStatus.Cleared += cleared;
        Disposed += (o, e) => PaletteStatus.Cleared -= cleared;
        return list;
    }

    // Finder: pick a category (path type, CP type, block ...), narrow with text, click a row to centre the drawing on it (zoom unchanged).
    private Control FinderList()
    {
        var all = new List<FoundObject>();
        var loaded = false;
        var category = Combo(ObjectIndex.Categories.Select(Ko), ObjectIndex.StartsSection); // a line where the kind changes: 전체 | 경로 | CP | block | 스테이션
        var text = Field("", _ => { });
        _tip.SetToolTip(text.Box, "이름·정보 검색");
        var count = Theme.Words("", Theme.Note, Theme.Muted);
        var list = new RowList(("이름", 72), ("정보", 140));
        // per loaded list, made once: each row's shown words and its ListViewItem, so a keystroke only filters (0.3 s rule with thousands of objects)
        var words = new List<string>();
        var rows = new List<ListViewItem>();
        void Load(List<FoundObject> items)
        {
            all = items;
            words = all.Select(o => Ko(o.Kind + " " + o.Name + " " + o.Info)).ToList();
            rows = all.Select(o => new ListViewItem(new[] { o.Name, Ko(o.Kind + " · " + o.Info) }) { Tag = o, ToolTipText = o.Name + "  " + Ko(o.Info) }).ToList();
        }
        void Apply()
        {
            var cat = category.SelectedIndex >= 0 ? ObjectIndex.Categories[category.SelectedIndex] : ObjectIndex.All;
            var q = text.Box.Text.Trim();
            var shown = new List<ListViewItem>();
            // the words shown (로딩, 수용 대수 ...) find a row as well as the drawing's own values (load, CAP ...)
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (ObjectIndex.Matches(o, cat, q) || ObjectIndex.Matches(o, cat, "") && words[i].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) shown.Add(rows[i]);
            }
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(shown.ToArray()); // one call: adding rows one by one redrew per row
            list.EndUpdate();
            count.Text = loaded ? $"{list.Items.Count} / {all.Count}" : "";
        }
        category.SelectedIndexChanged += (o, e) => Apply();
        text.Box.TextChanged += (o, e) => Apply();
        list.Picked += item => { if (item.Tag is FoundObject f) Navigator.Go(f.At.X, f.At.Y, f.Handle); };
        PaletteStatus.Objects = items => OnUi(() => { Load(items.ToList()); loaded = true; PaletteStatus.WantsObjects = true; Apply(); });
        _lists.Opened += i => { if (i == ListArea.Finder) AgvPalette.Send("AGVFIND"); }; // every visit fills the list afresh
        Action cleared = () => OnUi(() => { Load(new List<FoundObject>()); loaded = false; Apply(); });
        PaletteStatus.Cleared += cleared;
        Disposed += (o, e) => PaletteStatus.Cleared -= cleared;
        var top = new Rows { Dock = DockStyle.Top };
        top.Add(Theme.Px(4), category, text);
        top.Add(0, count);
        return Stack(top, list);
    }

    // F1 group view: the ticked groups stay as they are, the others turn grey (강조) or disappear (숨김). AGVCPVIEW does it in the drawing.
    // The list is filled after every ASH command (PaletteStatus.SetGroups) and every visit of the tab asks for one.
    private Control GroupList()
    {
        var mode = CpViewMode.Highlight;
        var busy = false; // a refill of the list or a take-back of a refused click must not send again
        var highlight = Theme.KindCell("강조", null);
        var hide = Theme.KindCell("숨김", null);
        var showAll = Theme.KindCell("모두 표시", null);
        highlight.Selected = true;
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Theme.Panel };
        var info = Theme.Words("", Theme.Note, Theme.Muted);
        _tip.SetToolTip(list, "체크한 그룹은 그대로, 나머지는 강조(회색) 또는 숨김 (AGVCPVIEW)");
        _tip.SetToolTip(showAll, "모두 표시 (AGVCPVIEW)");

        HashSet<string> Ticked(int index, CheckState state)
        {
            var set = new HashSet<string>();
            for (int i = 0; i < list.Items.Count; i++)
                if (i == index ? state == CheckState.Checked : list.GetItemChecked(i)) set.Add(((GroupItem)list.Items[i]).Info.Group);
            return set;
        }
        list.ItemCheck += (o, e) =>
        {
            if (busy) return;
            if (!CpViewRequest.Go(mode, Ticked(e.Index, e.NewValue))) e.NewValue = e.CurrentValue; // refused: the box stays as the drawing is
        };
        void SetMode(CpViewMode m)
        {
            if (busy || m == mode) return;
            var ticked = Ticked(-1, CheckState.Unchecked);
            // nothing is grey or hidden while every group is ticked, so only the mode changes then
            if (ticked.Count < list.Items.Count && !CpViewRequest.Go(m, ticked)) return;
            mode = m;
            highlight.Selected = m == CpViewMode.Highlight;
            hide.Selected = m == CpViewMode.Hide;
        }
        highlight.Click += (o, e) => SetMode(CpViewMode.Highlight);
        hide.Click += (o, e) => SetMode(CpViewMode.Hide);
        showAll.Click += (o, e) => CpViewRequest.Go(mode, null);

        PaletteStatus.Groups = groups => OnUi(() =>
        {
            busy = true;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var g in groups) list.Items.Add(new GroupItem(g), g.Shown);
            list.EndUpdate();
            busy = false;
            info.Text = groups.Count == 0 ? "그룹 없음" : $"그룹 {groups.Count} · CP {groups.Sum(g => g.Count)}";
        });
        _lists.Opened += i => { if (i == ListArea.Groups) AgvPalette.Send("AGVFIND"); }; // AGVFIND ends in Run, which fills the list
        Action cleared = () => OnUi(() => { busy = true; list.Items.Clear(); busy = false; info.Text = ""; });
        PaletteStatus.Cleared += cleared;
        Disposed += (o, e) => PaletteStatus.Cleared -= cleared;

        var top = new Rows { Dock = DockStyle.Top };
        top.Add(Theme.Px(4), highlight, hide, showAll);
        top.Add(0, info);
        var inset = new Panel { BackColor = Theme.Panel, Padding = new Padding(Theme.Px(12), 0, Theme.Px(12), 0) }; // the boxes line up with the row text of the other lists
        inset.Controls.Add(list);
        return Stack(top, inset);
    }

    private sealed class GroupItem
    {
        public GroupItem(CpGroupInfo info) { Info = info; }
        public CpGroupInfo Info { get; }
        public override string ToString() => $"{(Info.Group.Length > 0 ? Info.Group : "그룹 없음")}   CP {Info.Count}";
    }

    // Route view: the materials of the drawing's Excel input; a click draws that material's route on AGV_ROUTE (AGVROUTE), 루트 지우기 clears the layer.
    private Control RouteList()
    {
        var list = new RowList(("자재", 110), ("그룹", 90));
        var info = Theme.Words("새로고침을 누르면 엑셀에서 자재를 읽습니다", Theme.Note, Theme.Muted);
        var refresh = Theme.Normal("엑셀 새로고침", GlyphKind.Excel);
        refresh.Height = Theme.H(32, Theme.Body);
        _tip.SetToolTip(refresh, "엑셀 입력에서 자재 목록을 다시 읽음 (AGVROUTE)");
        refresh.Click += (o, e) => RouteRequest.Go(RouteRequest.Kind.List);
        var clear = Theme.Normal("루트 지우기", GlyphKind.Erase);
        clear.Height = Theme.H(32, Theme.Body);
        _tip.SetToolTip(clear, "루트 지우기 (AGVROUTE)");
        _tip.SetToolTip(list, "그 자재의 CP와 구간별 최단 경로를 AGV_ROUTE 레이어에 그림 (AGVROUTE)");
        clear.Click += (o, e) => RouteRequest.Go(RouteRequest.Kind.Clear);
        list.Picked += item => RouteRequest.Go(RouteRequest.Kind.Show, item.Text);
        RouteRequest.Materials = items => OnUi(() =>
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var (material, group) in items ?? new (string, string)[0]) list.Items.Add(new ListViewItem(new[] { material, group }));
            list.EndUpdate();
            info.Text = items == null ? "입력 파일 없음" : items.Count == 0 ? "자재 없음" : $"자재 {items.Count}";
        });
        Action cleared = () => OnUi(() => { list.Items.Clear(); info.Text = "새로고침을 누르면 엑셀에서 자재를 읽습니다"; });
        PaletteStatus.Cleared += cleared;
        Disposed += (o, e) => PaletteStatus.Cleared -= cleared;
        // opening the tab reads nothing (Excel through company encryption takes seconds): the list stays as the last read left it, 새로고침 reads again
        var top = new Rows { Dock = DockStyle.Top };
        top.Add(Theme.Px(4), refresh);
        top.Add(Theme.Px(4), clear);
        top.Add(0, info);
        return Stack(top, list);
    }

    internal static Control Stack(Control top, Control fill)
    {
        var p = new Panel { BackColor = Theme.Panel };
        fill.Dock = DockStyle.Fill;
        p.Controls.Add(fill); // Fill first: the Top panel then docks before it
        p.Controls.Add(top);
        return p;
    }

    // CP types and capacity words as the palette names them (design §5); the drawing's values stay as they are
    private static string Ko(string s) => string.Join(" ", s.Split(' ').Select(w =>
        Array.IndexOf(CpTypes.All, w) >= 0 ? CpTypes.Korean(w) : w == "CAP" ? "수용 대수" : w == "INF" ? "무제한" : w == "spur" ? "지선" : w == "crab" ? "크랩" : w));

    // ---- small inputs ----

    internal sealed class Boxed : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Theme.Panel, ForeColor = Theme.Text };
        public Boxed()
        {
            BackColor = Theme.Panel;
            Height = Theme.H(32, Theme.Body);
            Controls.Add(Box);
            Cursor = Cursors.IBeam;
            Click += (o, e) => Box.Focus();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Box.SetBounds(Theme.Px(8), (Height - Box.Height) / 2, Math.Max(0, Width - Theme.Px(16)), Box.Height);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.Corner);
            using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillPath(b, path);
            using (var p = new Pen(Box.Focused ? Theme.Text : Theme.Line)) e.Graphics.DrawPath(p, path);
        }
    }

    private static Boxed Field(string value, Action<string> set)
    {
        var f = new Boxed();
        f.Box.Text = value;
        f.Box.TextChanged += (o, e) => set(f.Box.Text.Trim());
        f.Box.GotFocus += (o, e) => f.Invalidate();
        f.Box.LostFocus += (o, e) => f.Invalidate();
        return f;
    }

    /// <param name="lineAbove">Entries of the open list that get a dividing line above them (a new kind starts there); null = none.</param>
    internal static ComboBox Combo(IEnumerable<string> items, Func<int, bool>? lineAbove = null)
    {
        var c = new FramedCombo { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, FlatStyle = FlatStyle.Flat, Font = Theme.Body, BackColor = Theme.Panel, ForeColor = Theme.Text };
        c.ItemHeight = Theme.H(32, Theme.Body) - 6; // the box is ItemHeight + its 3 px frame above and below
        c.Items.AddRange(items.Cast<object>().ToArray());
        if (c.Items.Count > 0) c.SelectedIndex = 0;
        c.DrawItem += (o, e) =>
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var b = new SolidBrush(sel ? Theme.Soft : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = new Rectangle(e.Bounds.X + Theme.Px(4), e.Bounds.Y, e.Bounds.Width - Theme.Px(4), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), Theme.Body, r, Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            // only in the open list, not in the closed box's own text
            if ((e.State & DrawItemState.ComboBoxEdit) == 0 && lineAbove != null && lineAbove(e.Index))
                using (var pen = new Pen(Theme.Line, Math.Max(1, Theme.Px(1))))
                    e.Graphics.DrawLine(pen, e.Bounds.X + Theme.Px(4), e.Bounds.Y, e.Bounds.Right - Theme.Px(4), e.Bounds.Y);
        };
        return c;
    }

    // a caption word above an input; Rows lays the pair out as one cell
    private static Control Labelled(string caption, Control input)
    {
        var label = Theme.Words(caption, Theme.Body, Theme.Muted);
        var p = new Panel { Height = label.Height + Theme.Px(4) + input.Height, BackColor = Theme.Bg };
        p.Controls.Add(input);
        p.Controls.Add(label);
        p.Layout += (o, e) =>
        {
            label.SetBounds(0, 0, p.Width, label.Height);
            input.SetBounds(0, label.Height + Theme.Px(4), p.Width, input.Height);
        };
        p.ParentChanged += (o, e) => p.BackColor = label.BackColor = p.Parent?.BackColor ?? Theme.Bg;
        return p;
    }

    /// <summary>Lays its rows out top-down: each row's cells share the width equally (a null cell keeps its column empty), gaps from §4, its height follows.</summary>
    internal sealed class Rows : Panel
    {
        private readonly List<(int Gap, Control?[] Cells)> _rows = new List<(int, Control?[])>();
        private bool _busy;

        public Rows() { Padding = new Padding(Theme.Px(12)); BackColor = Theme.Bg; DoubleBuffered = true; }

        public void Add(int gapAfter, params Control?[] cells)
        {
            _rows.Add((gapAfter, cells));
            Controls.AddRange(cells.Where(c => c != null).ToArray()!);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null && Parent.BackColor == Theme.Panel) BackColor = Theme.Panel;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_busy) return;
            _busy = true;
            int x0 = Padding.Left, w = Width - Padding.Horizontal, y = Padding.Top, gap = Theme.Px(8), last = 0;
            foreach (var (g, cells) in _rows)
            {
                if (!cells.Any(c => c != null && c.Visible)) continue;
                int n = cells.Length, cw = (w - gap * (n - 1)) / n, h = 0;
                for (int i = 0; i < n; i++)
                {
                    var c = cells[i];
                    if (c == null) continue;
                    c.SetBounds(x0 + i * (cw + gap), y, i == n - 1 ? w - i * (cw + gap) : cw, c.Height);
                    h = Math.Max(h, c.Height);
                }
                // side by side: every button keeps its glyph, or none does
                var buttons = cells.OfType<FlatButton>().ToList();
                bool? glyphs = n > 1 ? buttons.All(b => b.FitsWithGlyph(b.Width)) : null;
                foreach (var b in buttons) b.GlyphShown = glyphs;
                y += h + g;
                last = g;
            }
            int height = y - last + Padding.Bottom;
            if (Height != height) Height = height;
            _busy = false;
        }
    }

    // ---- step strip ----

    private sealed class StepStrip : Control
    {
        private readonly StepState?[] _states = new StepState?[CommandTable.Step3D];
        private int _current = 1;

        public event Action<int>? Picked;
        public event Action? NamesChanged;
        public bool NamesShown { get; private set; } = true;

        public StepStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            Cursor = Cursors.Hand;
            Height = StripHeight(true);
            AccessibleRole = AccessibleRole.PageTabList;
            AccessibleName = "작업 단계";
        }

        public int Current { get => _current; set { _current = value; Slots(); Invalidate(); } }

        private static int StripHeight(bool names) => Theme.Px(8) + Theme.Px(24) + (names ? Theme.Px(4) + TextRenderer.MeasureText("가", Theme.Body).Height : 0) + Theme.Px(8);

        public void SetStates(IReadOnlyList<StepStatus> steps)
        {
            Array.Clear(_states, 0, _states.Length); // an empty list (another drawing, not counted yet) leaves every circle plain
            foreach (var s in steps) _states[s.Step - 1] = s.State;
            Invalidate();
        }

        // names go under the circles when they fit with a 4 px gap, the strip's side margin giving 8 down to 4 for them
        private int[] Widths(out bool names, out int side)
        {
            int d = Theme.Px(24);
            var w = CommandTable.StepNames.Select((n, i) => Math.Max(d, TextRenderer.MeasureText(n, i + 1 == _current ? Theme.BodyBold : Theme.Body, Size.Empty, TextFormatFlags.NoPadding).Width)).ToArray();
            int need = w.Sum() + Theme.Px(4) * (w.Length - 1);
            side = need <= Width - 2 * Theme.Px(8) ? Theme.Px(8) : Theme.Px(4);
            names = need <= Width - 2 * side;
            if (!names) side = Theme.Px(8);
            return names ? w : w.Select(_ => d).ToArray();
        }

        // slot rectangles: fixed widths, the free space shared between them
        private Rectangle[] Slots()
        {
            var w = Widths(out var names, out var side);
            if (names != NamesShown) { NamesShown = names; Height = StripHeight(names); NamesChanged?.Invoke(); }
            int x = side, gap = (Width - 2 * side - w.Sum()) / (w.Length - 1);
            var r = new Rectangle[w.Length];
            for (int i = 0; i < w.Length; i++) { r[i] = new Rectangle(x, 0, w[i], Height); x += w[i] + gap; }
            return r;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Slots(); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var slots = Slots();
            for (int i = 0; i < slots.Length; i++)
                if (Rectangle.Inflate(slots[i], Theme.Px(2), 0).Contains(e.Location)) { Picked?.Invoke(i + 1); return; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var slots = Slots();
            int d = Theme.Px(24), top = Theme.Px(8);
            for (int i = 0; i < slots.Length; i++)
            {
                int n = i + 1;
                bool is3d = n == CommandTable.Step3D, cur = n == _current;
                var st = is3d ? null : _states[i];
                var c = new Rectangle(slots[i].X + (slots[i].Width - d) / 2, top, d, d);
                Color fill = Theme.Panel, line = Theme.Line, fore = Theme.Muted;
                string mark = is3d ? "3D" : n.ToString(CultureInfo.InvariantCulture);
                Font font = Theme.Note;
                if (st == StepState.Done && !cur) { fill = Theme.OkBg; line = Theme.OkBg; fore = Theme.Ok; mark = "✓"; font = Theme.Symbol; }
                if (st == StepState.Problem) { fill = Theme.ErrorBg; line = cur ? Theme.Text : Theme.ErrorBg; fore = Theme.Error; mark = "!"; font = Theme.BodyBold; }
                if (cur) { line = Theme.Text; if (st != StepState.Problem) fore = Theme.Text; if (font == Theme.Note) font = Theme.BodyBold; }
                using (var b = new SolidBrush(fill)) g.FillEllipse(b, c);
                using (var p = new Pen(line, cur ? Theme.Px(2) : 1) { DashStyle = is3d ? DashStyle.Dash : DashStyle.Solid })
                    g.DrawEllipse(p, Rectangle.Inflate(c, cur ? -Theme.Px(1) : 0, cur ? -Theme.Px(1) : 0));
                TextRenderer.DrawText(g, mark, font, c, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (NamesShown)
                {
                    var nr = new Rectangle(slots[i].X - Theme.Px(2), c.Bottom + Theme.Px(4), slots[i].Width + Theme.Px(4), Height - c.Bottom - Theme.Px(4));
                    TextRenderer.DrawText(g, CommandTable.StepNames[i], cur ? Theme.BodyBold : Theme.Body, nr, cur ? Theme.Text : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPadding);
                }
            }
            using var lp = new Pen(Theme.Line);
            g.DrawLine(lp, 0, Height - 1, Width, Height - 1);
        }
    }

    // ---- list tabs ----

    private sealed class ListArea : Panel
    {
        public const int Problems = 0, Finder = 1, Groups = 2, Routes = 3, Cause = 4;
        private readonly TabStrip _tabs;
        private readonly Panel _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Visible = false };
        private readonly List<Control> _pages = new List<Control>();

        public event Action<int>? Opened;

        public ListArea()
        {
            BackColor = Theme.Panel;
            _tabs = new TabStrip { Dock = DockStyle.Top };
            _tabs.Clicked += i => { if (_tabs.Open == i) Close(); else Open(i); };
            Controls.Add(_content);
            Controls.Add(_tabs);
            Height = _tabs.Height;
        }

        public void Add(string name, Control page)
        {
            _tabs.Names.Add(name);
            _tabs.Counts.Add(0);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _pages.Add(page);
            _content.Controls.Add(page);
        }

        public void SetCount(int i, int n) { _tabs.Counts[i] = n; _tabs.Invalidate(); }

        public void Open(int i, bool fill = true)
        {
            for (int k = 0; k < _pages.Count; k++) _pages[k].Visible = k == i;
            _content.Visible = true;
            _tabs.Open = i;
            Height = _tabs.Height + Theme.Px(220);
            if (fill) Opened?.Invoke(i);
        }

        public void Close()
        {
            _content.Visible = false;
            _tabs.Open = -1;
            Height = _tabs.Height;
        }
    }

    private sealed class TabStrip : Control
    {
        public readonly List<string> Names = new List<string>();
        public readonly List<int> Counts = new List<int>();
        private int _open = -1;
        public event Action<int>? Clicked;

        public TabStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Theme.H(32, Theme.Body);
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PageTabList;
            AccessibleName = "목록";
        }

        public int Open { get => _open; set { _open = value; Invalidate(); } }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (Names.Count > 0) Clicked?.Invoke(Math.Min(Names.Count - 1, e.X * Names.Count / Math.Max(1, Width)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Panel);
            using (var lp = new Pen(Theme.Line)) g.DrawLine(lp, 0, 0, Width, 0);
            for (int i = 0; i < Names.Count; i++)
            {
                int x0 = i * Width / Names.Count, x1 = (i + 1) * Width / Names.Count;
                var r = new Rectangle(x0, 0, x1 - x0, Height);
                bool on = i == _open;
                var text = Names[i] + (Counts[i] > 0 ? " " + Counts[i] : "");
                TextRenderer.DrawText(g, text, on ? Theme.BodyBold : Theme.Body, r, on ? Theme.Text : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                if (on) using (var b = new SolidBrush(Theme.Text)) g.FillRectangle(b, x0, Height - Theme.Px(2), x1 - x0, Theme.Px(2));
            }
            if (_open >= 0) using (var lp = new Pen(Theme.Soft)) g.DrawLine(lp, 0, Height - 1, Width, Height - 1);
        }
    }

    // ---- status line ----

    private sealed class StatusLine : Control
    {
        private string _text = "준비";
        private bool _busy;
        private int? _errors;
        private int _warnings;
        private Rectangle _chip;
        public event Action? ChipClicked;

        public StatusLine()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Theme.H(28, Theme.Note);
            AccessibleRole = AccessibleRole.StatusBar;
        }

        public void SetText(string text, bool busy) { _text = text; _busy = busy; AccessibleName = text; Invalidate(); }
        public void SetCheck(int errors, int warnings) { _errors = errors; _warnings = warnings; Invalidate(); }
        public void ClearCheck() { _errors = null; _warnings = 0; Invalidate(); }
        public bool Unknown => _errors == null;
        public int Total => (_errors ?? 0) + _warnings;

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = _chip.Contains(e.Location) ? Cursors.Hand : Cursors.Default; }
        protected override void OnMouseClick(MouseEventArgs e) { base.OnMouseClick(e); if (_chip.Contains(e.Location)) ChipClicked?.Invoke(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var lp = new Pen(Theme.Line)) g.DrawLine(lp, 0, 0, Width, 0);
            int pad = Theme.Px(12), gap = Theme.Px(4);
            var (mark, text, fore, back) = Theme.Chip(_errors, _warnings);
            var mw = TextRenderer.MeasureText(g, mark, Theme.Symbol, Size.Empty, TextFormatFlags.NoPadding).Width;
            var tw = TextRenderer.MeasureText(g, text, Theme.Note, Size.Empty, TextFormatFlags.NoPadding).Width;
            int ch = Theme.Px(20), cw = Theme.Px(8) + mw + gap + tw + Theme.Px(8);
            _chip = new Rectangle(Width - pad - cw, (Height - ch) / 2, cw, ch);
            using (var path = Theme.Round(_chip, ch / 2))
            {
                using (var b = new SolidBrush(back)) g.FillPath(b, path);
                using (var p = new Pen(_errors == null ? Theme.Line : back)) g.DrawPath(p, path);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, mark, Theme.Symbol, new Rectangle(_chip.X + Theme.Px(8), _chip.Y, mw, ch), fore, flags);
            TextRenderer.DrawText(g, text, Theme.Note, new Rectangle(_chip.X + Theme.Px(8) + mw + gap, _chip.Y, tw + 1, ch), fore, flags);

            int x = pad;
            if (_busy)
            {
                var bw = TextRenderer.MeasureText(g, "⊘", Theme.Symbol, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, "⊘", Theme.Symbol, new Rectangle(x, 0, bw, Height), Theme.Muted, flags);
                x += bw + gap;
            }
            TextRenderer.DrawText(g, _text, Theme.Note, new Rectangle(x, 0, Math.Max(0, _chip.X - Theme.Px(8) - x), Height), Theme.Muted, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

/// <summary>Palette list: 28 px rows, no header, one click = <see cref="Picked"/>. A row whose ForeColor is the error or warning colour leads with that mark in bold.</summary>
internal sealed class RowList : ListView
{
    public event Action<ListViewItem>? Picked;

    public RowList(params (string Title, int Width)[] columns)
    {
        View = View.Details; FullRowSelect = true; HideSelection = false; MultiSelect = false; HeaderStyle = ColumnHeaderStyle.None;
        BorderStyle = BorderStyle.None; Font = Theme.Body; BackColor = Theme.Panel; ShowItemToolTips = true; OwnerDraw = true;
        SmallImageList = new ImageList { ImageSize = new Size(1, Theme.H(28, Theme.Body)) }; // the row height
        foreach (var (t, w) in columns) Columns.Add(t, Theme.Px(w));
        Resize += (o, e) =>
        {
            int others = 0;
            for (int i = 0; i + 1 < Columns.Count; i++) others += Columns[i].Width;
            Columns[Columns.Count - 1].Width = Math.Max(Theme.Px(60), ClientSize.Width - others);
        };
        DrawSubItem += (o, e) => DrawRow(e);
        MouseClick += (o, e) => { var it = GetItemAt(e.X, e.Y); if (it != null) Picked?.Invoke(it); };
        KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter && SelectedItems.Count > 0) Picked?.Invoke(SelectedItems[0]); };
    }

    private void DrawRow(DrawListViewSubItemEventArgs e)
    {
        var g = e.Graphics;
        var r = e.Bounds;
        using (var b = new SolidBrush(e.Item.Selected ? Theme.Soft : Theme.Panel)) g.FillRectangle(b, r);
        using (var p = new Pen(Theme.Soft)) g.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
        int pad = Theme.Px(e.ColumnIndex == 0 ? 12 : 4);
        var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        bool last = e.ColumnIndex == Columns.Count - 1;
        int tail = last ? Theme.Px(24) : 0;
        var text = new Rectangle(r.X + pad, r.Y, Math.Max(0, r.Width - pad - tail), r.Height);
        var fore = e.Item.ForeColor;
        if (e.ColumnIndex == 0 && (fore == Theme.Error || fore == Theme.Warning))
        {
            var mark = fore == Theme.Error ? "⊗" : "⚠";
            var mw = TextRenderer.MeasureText(g, mark, Theme.Symbol, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, mark, Theme.Symbol, new Rectangle(text.X, r.Y, mw, r.Height), fore, flags);
            TextRenderer.DrawText(g, e.SubItem.Text, Theme.BodyBold, new Rectangle(text.X + mw + Theme.Px(4), r.Y, Math.Max(0, text.Width - mw - Theme.Px(4)), r.Height), fore, flags);
        }
        else TextRenderer.DrawText(g, e.SubItem.Text, e.ColumnIndex == 0 ? Theme.BodyBold : Theme.Body, text, e.ColumnIndex == 0 ? Theme.Text : Theme.Muted, flags);
        if (last) Theme.Chevron(g, new Rectangle(r.Right - tail, r.Y, tail - Theme.Px(8), r.Height), false);
    }
}
