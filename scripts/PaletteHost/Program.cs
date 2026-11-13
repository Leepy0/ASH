using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

// Usage: PaletteHost.exe <out.png> [step 1..7 | 3D] [width] [--list 0..4] [--sample] [--settings] [--send [--old]].Constructing the palette touches no ZWCAD type, so no ZWCAD dlls are needed.
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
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
        f.Shown += (s, e) =>
        {
            try
            {
                c.ShowStep(step);
                c.ShowList(openList, fill: false); // after Sample: a check result opens the problem list by itself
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

    static void Invoke(string type, string field, params object[] a)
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
