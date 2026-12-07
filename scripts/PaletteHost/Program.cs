using System;
using System.Drawing;
using System.Linq;
using System.Drawing.Imaging;
using System.Windows.Forms;

// Usage: PaletteHost.exe <out.png> [step 1..7 | 3D] [width] [--list 0..4] [--find text] [--sample] [--noinput] [--settings] [--send [--old]], or <out.txt> --ribbon. Constructing the palette touches no ZWCAD type, so no ZWCAD dlls are needed.
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (Array.IndexOf(args, "--ribbon") >= 0) return Ribbon(args[0]);
        int step = args.Length > 1 ? (args[1].Equals("3D", StringComparison.OrdinalIgnoreCase) ? ASH.Plugin.Ui.CommandTable.Step3D : int.Parse(args[1])) : 1;
        int width = args.Length > 2 ? int.Parse(args[2]) : 280;
        if (Array.IndexOf(args, "--settings") >= 0) // the settings dialog instead of the palette (default values, sample server address)
        {
            using var d = new ASH.Plugin.Ui.SettingsDialog(@"D:\project\ash.settings.tsv", new ASH.Core.Settings.ProjectSettings(), "http://server:8082") { StartPosition = FormStartPosition.Manual, Location = new Point(-2000, 0) };
            d.Shown += (s, e) =>
            {
                Application.DoEvents();
                using var bmp = new Bitmap(d.Width, d.Height);
                d.DrawToBitmap(bmp, new Rectangle(0, 0, d.Width, d.Height));
                bmp.Save(args[0], ImageFormat.Png);
                d.Close();
            };
            d.ShowDialog();
            return 0;
        }
        if (Array.IndexOf(args, "--send") >= 0) // the send dialog with a sample server list (--old = a server without /api/analyses)
        {
            static ASH.Core.Runner.AnalysisSummary A(string id, string name, params ASH.Core.Runner.PlanSummary[] plans) => new ASH.Core.Runner.AnalysisSummary { Id = id, Name = name, Plans = new System.Collections.Generic.List<ASH.Core.Runner.PlanSummary>(plans) };
            static ASH.Core.Runner.PlanSummary P(string id, string name, int next) => new ASH.Core.Runner.PlanSummary { Id = id, Name = name, NextVersion = next };
            var list = new[] { A("a1", "공장A 증설", P("p1", "기본안", 1), P("p2", "B안", 3)), A("a2", "공장B", P("p3", "기본안", 2)) };
            var pick = ASH.Core.Analysis.SendChoice.Default(list, "공장A 증설", "B안", null);
            using var d = new ASH.Plugin.Ui.SendDialog("ASH 서버로 보내기", "서버 대기 2건 · 예상 시작 14:20 · 보통 12.5분 걸림", "보내기", Array.IndexOf(args, "--old") >= 0 ? null : list, pick) { StartPosition = FormStartPosition.Manual, Location = new Point(-2000, 0) };
            d.Shown += (s, e) =>
            {
                Application.DoEvents();
                using var bmp = new Bitmap(d.Width, d.Height);
                d.DrawToBitmap(bmp, new Rectangle(0, 0, d.Width, d.Height));
                bmp.Save(args[0], ImageFormat.Png);
                d.Close();
            };
            d.ShowDialog();
            return 0;
        }
        if (Array.IndexOf(args, "--lite") >= 0) // the AGVLITEX dialog with made-up levels and layers
        {
            using var d = new ASH.Plugin.Ui.LiteDialog("공장A_레이아웃.dwg", @"lite\공장A_레이아웃_lite.dxf", LiteLevels(), LiteLayers(), 3, false) { StartPosition = FormStartPosition.Manual, Location = new Point(-2000, 0) };
            d.Shown += (s, e) =>
            {
                Application.DoEvents();
                using var bmp = new Bitmap(d.Width, d.Height);
                d.DrawToBitmap(bmp, new Rectangle(0, 0, d.Width, d.Height));
                bmp.Save(args[0], ImageFormat.Png);
                d.Close();
            };
            d.ShowDialog();
            return 0;
        }
        int li = Array.IndexOf(args, "--list"), openList = li >= 0 && li + 1 < args.Length ? int.Parse(args[li + 1]) : -1;
        var f = new Form { ClientSize = new Size(width, 760), FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-2000, 0), ShowInTaskbar = false };
        var c = new ASH.Plugin.Ui.AgvPaletteControl { Dock = DockStyle.Fill };
        f.Controls.Add(c);
        if (Array.IndexOf(args, "--sample") >= 0) Sample();
        if (Array.IndexOf(args, "--noinput") >= 0) { Invoke("RouteRequest", "Materials", new object?[] { null }); ASH.Plugin.Ui.PaletteStatus.Set("AGVROUTE: 입력 파일 없음"); } // a drawing folder without input.xlsx
        f.Shown += (s, e) =>
        {
            try
            {
                c.ShowStep(step);
                c.ShowList(openList, fill: false); // after Sample: a check result opens the problem list by itself
                int fi = Array.IndexOf(args, "--find"); // typed into the first text box on screen (the finder's, with a step that has none)
                if (fi >= 0) Boxes(c).First(t => t.Visible).Text = args[fi + 1];
                Application.DoEvents();
                using var bmp = new Bitmap(c.Width, c.Height);
                c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
                bmp.Save(args[0], ImageFormat.Png);
                f.Close();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Environment.Exit(1); // never leave the capture script waiting on an error dialog
            }
        };
        Application.Run(f);
        return 0;
    }

    // made-up estimates (one over 10 MB, one over 5 MB) and layers (two off or frozen, one half-excluded) for the AGVLITEX dialog
    static System.Collections.Generic.List<ASH.Core.Lite.LiteLevelEstimate> LiteLevels() => new()
    {
        new(41_900_000, 0), new(18_200_000, 0), new(9_400_000, 42), new(4_700_000, 118), new(2_100_000, 230),
    };

    static System.Collections.Generic.List<ASH.Plugin.Ui.LiteLayerRow> LiteLayers() => new()
    {
        new("0", "", true), new("A-GRID", "", false), new("A-WALL", "", true), new("A-COLUMN", "", true), new("OLD_LAYOUT", "동결", false),
        new("XREF-BASE|A-WALL", "", true), new("공정_라인", "", true), new("설비_로봇", "", true), new("통로", "", true), new("표제란", "꺼짐", false),
    };

    // the ribbon plan as text, and each step's buttons in the plan against the palette's: same names, same order (exit 1 and the differences otherwise)
    static int Ribbon(string outPath)
    {
        var plan = ASH.Plugin.Ui.RibbonPlan.Build();
        var lines = new System.Collections.Generic.List<string> { ASH.Plugin.Ui.RibbonPlan.Describe(plan) };
        var palette = new ASH.Plugin.Ui.AgvPaletteControl();
        var body = palette.Controls.OfType<Panel>().First(p => p.AutoScroll);
        var kinds = ASH.Core.Traffic.CpTypes.PaletteOrder.Select(ASH.Core.Traffic.CpTypes.Korean).ToList();
        bool same = true;
        for (int step = 1; step <= ASH.Plugin.Ui.CommandTable.Step3D; step++)
        {
            var shown = body.Controls[step - 1].Controls.OfType<ASH.Plugin.Ui.FlatButton>().Select(b => b.Text).Where(t => t.Length > 0 && !kinds.Contains(t)).ToList();
            var ribbon = plan[step - 1].Entries.Select(e => e.Text).ToList();
            bool ok = shown.SequenceEqual(ribbon);
            same &= ok;
            lines.Add($"{(ok ? "같음" : "다름")} {plan[step - 1].Title}: 팔레트 [{string.Join(", ", shown)}] / 리본 [{string.Join(", ", ribbon)}]");
        }

        // the ribbon icon colour: dark and light differ, and unreadable/missing COLORTHEME falls back to dark
        bool themes = ASH.Plugin.Ui.Theme.RibbonIcon(0) != ASH.Plugin.Ui.Theme.RibbonIcon(1) && ASH.Plugin.Ui.Theme.RibbonIcon(null) == ASH.Plugin.Ui.Theme.RibbonIcon(0);
        same &= themes;
        lines.Add((themes ? "같음" : "다름") + " 리본 아이콘 색: 어두움 / 밝음");

        // every table command is a real command, and the commands without a button are only the allowed ones
        var commands = Commands();
        var table = ASH.Plugin.Ui.CommandTable.All.Where(c => c.Cmd.Length > 0).Select(c => c.Cmd.Split(' ')[0]).Distinct().ToList();
        var allowed = new[] { "AGVCPVIEW", "AGVFIND", "AGVROUTE", "AGVEXPORT", "AGVGOTO", "AGVCAUSEGO", "AGVLITESTAT", "AGVSUPPLY" };
        var unknown = table.Except(commands).ToList();
        var unlisted = commands.Except(table).Except(allowed).ToList();
        same &= unknown.Count == 0 && unlisted.Count == 0;
        lines.Add($"{(unknown.Count == 0 ? "같음" : "다름")} 표의 명령이 실제 명령: 없는 것 [{string.Join(", ", unknown)}] (명령 {commands.Count}개)");
        lines.Add($"{(unlisted.Count == 0 ? "같음" : "다름")} 표 밖 명령은 허용 목록뿐: 그 밖 [{string.Join(", ", unlisted)}]");

        // the status line's words (T7): command names become their Korean names
        var words = typeof(ASH.Plugin.Ui.PaletteStatus).GetMethod("Words", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var (raw, want) in new[]
        {
            ("AGVROUTE: 입력 파일 없음", "루트: 입력 파일 없음"), ("AGVINIT 완료: 새 항목 3개", "양식 초기화 완료: 새 항목 3개"),
            ("검증: 오류 1 · 경고 2 (AGVCHECK)", "검증: 오류 1 · 경고 2"), ("서버 주소가 없습니다. AGVSERVER로 설정하세요.", "서버 주소가 없습니다. '서버 설정'으로 설정하세요."),
            ("먼저 모델 생성(AGVMODEL)을 실행하세요.", "먼저 모델 생성을 실행하세요."), ("먼저 AGVEXCEL로 양식을", "먼저 '엑셀 양식'으로 양식을"),
        })
        {
            var got = (string)words.Invoke(null, new object[] { raw })!;
            same &= got == want;
            lines.Add($"{(got == want ? "같음" : "다름")} 상태 줄 \"{raw}\" → \"{got}\"");
        }
        // every icon is embedded and draws something (a missing or empty Tabler file shows as a blank button)
        var blank = Enum.GetValues(typeof(ASH.Plugin.Ui.GlyphKind)).Cast<ASH.Plugin.Ui.GlyphKind>().Where(k =>
        {
            try { using var b = ASH.Plugin.Ui.Glyphs.Draw(k, 16, Color.Black); for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) if (b.GetPixel(x, y).A > 0) return false; return true; }
            catch (Exception) { return true; }
        }).ToList();
        same &= blank.Count == 0;
        lines.Add($"{(blank.Count == 0 ? "같음" : "다름")} 아이콘 {Enum.GetValues(typeof(ASH.Plugin.Ui.GlyphKind)).Length}개 그려짐: 빈 것 [{string.Join(", ", blank)}]");
        System.IO.File.WriteAllLines(outPath, lines);
        return same ? 0 : 1;
    }

    // CommandMethod names in ASH.Plugin, read without running ZWCAD: reflection-only, its references from the ZWCAD NuGet package
    static System.Collections.Generic.List<string> Commands()
    {
        var plugin = typeof(ASH.Plugin.Ui.CommandTable).Assembly.Location;
        var zw = System.IO.Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE")!, @".nuget\packages\zwcad.netapi\20.26.0\lib\net47");
        AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += (s, e) =>
        {
            var name = new System.Reflection.AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in new[] { System.IO.Path.GetDirectoryName(plugin)!, zw })
                if (System.IO.File.Exists(System.IO.Path.Combine(dir, name))) return System.Reflection.Assembly.ReflectionOnlyLoadFrom(System.IO.Path.Combine(dir, name));
            return System.Reflection.Assembly.ReflectionOnlyLoad(e.Name);
        };
        var asm = System.Reflection.Assembly.ReflectionOnlyLoadFrom(plugin);
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
        return types.SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(m => m.GetCustomAttributesData())
            .Where(a => a.AttributeType.Name == "CommandMethodAttribute" && a.ConstructorArguments.Count > 0)
            .Select(a => (string)a.ConstructorArguments[0].Value).Distinct().OrderBy(n => n).ToList();
    }

    static System.Collections.Generic.IEnumerable<TextBox> Boxes(Control c) =>
        c.Controls.Cast<Control>().SelectMany(x => x is TextBox t ? new[] { t } : Boxes(x));

    static void Invoke(string type, string field, params object?[] a)
    {
        var t = typeof(ASH.Plugin.Ui.PaletteStatus).Assembly.GetType("ASH.Plugin.Ui." + type)!;
        var d = (Delegate?)t.GetField(field, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.GetValue(null);
        d?.DynamicInvoke(a);
    }

    // sample steps, check rows, finder, groups, routes and causes, so every screen can be shown without a drawing
    static void Sample()
    {
        static ASH.Core.Layout.StepStatus S(int n, ASH.Core.Layout.StepState st, string sum, params ASH.Core.Layout.NextStep[] left) => new(n, st, sum, left);
        static ASH.Core.Layout.NextStep N(string t, string c = "") => new(t, c);
        var done = ASH.Core.Layout.StepState.Done;
        var todo = ASH.Core.Layout.StepState.Todo;
        Invoke("NextStepsPanel", "Show", new System.Collections.Generic.List<ASH.Core.Layout.StepStatus>
        {
            S(1, done, "양식 있음"), S(2, done, "경로 7"), S(3, todo, "CP 9 · 그룹 1", N("G1 · 언로딩 없음"), N("G1 · 대기 CP 없음")),
            S(4, done, "block 2 · 교통 CP 3"), S(5, ASH.Core.Layout.StepState.Problem, "오류 2 · 경고 1", N("오류 2건", "AGVCHECK")),
            S(6, todo, "입력 파일 없음", N("입력 파일 없음", "AGVEXCEL")), S(7, todo, "모델 없음", N("미전송", "AGVSEND")),
        }, "example.dwg");
        ASH.Plugin.Ui.PaletteStatus.Set("경로 P005 추가");
        ASH.Plugin.Ui.PaletteStatus.SetCheck(2, 1);
        ASH.Plugin.Ui.PaletteStatus.SetFindings(new[]
        {
            new ASH.Plugin.Ui.FindingRow("끊긴 끝", "P003", "끝점이 다른 경로와 이어지지 않음", 1200, 800, true),
            new ASH.Plugin.Ui.FindingRow("경로 밖", "L002", "CP가 경로에서 벗어남", 5400, 300, true),
            new ASH.Plugin.Ui.FindingRow("정차 CP 포함", "B001", "block 안에 정차 CP", 2000, 2000, true, warning: true),
        });
        ASH.Plugin.Ui.PaletteStatus.SetGroups(new[] { new ASH.Core.Traffic.CpGroupInfo("G1", 6, 0, 0), new ASH.Core.Traffic.CpGroupInfo("", 3, 0, 0) });
        Invoke("RouteRequest", "Materials", new System.Collections.Generic.List<(string, string)> { ("M001", "G1"), ("M002", "G1") });
        var causes = new System.Collections.Generic.List<ASH.Plugin.Ui.CauseRow>
        {
            new(new ASH.Core.Runner.CauseInfo { Severity = 2, Title = "B001 늦은 해제", Fix = "block 나누기" }, 1, 0, 0, 10),
            new(new ASH.Core.Runner.CauseInfo { Severity = 1, Title = "P002 간격 0.6 m", Fix = "간격 넓히기" }, 2, 0, 0, 10),
        };
        Invoke("CausePanel", "Show", causes, "작업 214 · 대수 4");
        var at = new ASH.Core.Geometry.Point2(0, 0);
        ASH.Plugin.Ui.PaletteStatus.SetObjects(new[]
        {
            new ASH.Core.Layout.FoundObject("경로", "P001", "단방향 · 12.4 m", at, "1A", new[] { "경로 전체", "경로 · 단방향" }),
            new ASH.Core.Layout.FoundObject("경로", "P002", "양방향 · 8 m", at, "1B", new[] { "경로 전체", "경로 · 양방향" }),
            new ASH.Core.Layout.FoundObject("경로", "P003", "지선 · 3.2 m", at, "1C", new[] { "경로 전체", "경로 · 지선" }),
            new ASH.Core.Layout.FoundObject("CP", "T001", "traffic · - · CAP 1", at, "2A", new[] { "CP 전체", "CP · traffic" }),
            new ASH.Core.Layout.FoundObject("CP", "L001", "load · G1 · CAP INF", at, "2B", new[] { "CP 전체", "CP · load" }),
            new ASH.Core.Layout.FoundObject("block", "B001", "CAP 1", at, "3A", new[] { "block" }),
        });
    }
}
