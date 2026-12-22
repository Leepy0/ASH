using System.Collections.Generic;
using System.IO;
using System.Linq;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using static ASH.Plugin.Tests.User;
using DialogResult = System.Windows.Forms.DialogResult;

namespace ASH.Plugin.Tests;

/// <summary>Less common drawings and mixed-up orders of work.</summary>
public class MixedUseTests
{
    static (double, double)[] P(double a, double b, double c, double d) => new[] { (a * 1000, b * 1000), (c * 1000, d * 1000) };
    static bool Near(ASH.Core.Geometry.Point2 p, double x, double y, double tol = 1e-6) => System.Math.Abs(p.X - x) < tol && System.Math.Abs(p.Y - y) < tol;

    [Fact]
    public void Path_With_An_Arc_Drawn_Reversed_Split_And_Offset()
    {
        using var u = new User();
        double q = System.Math.Tan(System.Math.PI / 8); // quarter circle, left turn
        u.Run("AGVPATH", Enter, PlineArc((0, 0, 0), (10000, 0, q), (12000, 2000, 0), (12000, 10000, 0))).Says("P001 ~ P003");
        var arc = u.Path_("P002");
        Assert.Equal(System.Math.PI * 1000, arc.Length, 3);
        u.Selected("P002").Run("AGVREVERSE").Selected("P002").Run("AGVREVERSE");
        Assert.True(Near(u.Path_("P002").Start, 10000, 0));
        var mid = arc.PointAt(arc.Length / 2);
        u.Run("AGVSPLIT", "P", (mid.X, mid.Y));
        Assert.Equal(arc.Length / 2, u.Path_("P002_1").Length, 3);
        u.Run("AGVOFFSET", u.Click("P002_1"), (10000.0, 0.0), "500", "N"); // left of a left turn: smaller radius
        Assert.Equal(1500 * System.Math.PI / 4, u.Read().Paths.Single(p => !p.Name.StartsWith("P00") || p.Name == "P004").Length, 3);
        u.Selected("P002_1", "P002_2").Run("AGVJOIN");
        Assert.Contains(u.Read().Paths, p => System.Math.Abs(p.Length - arc.Length) < 1e-3);
        u.Run("AGVCHECK").SaysNot("UnsplitIntersection").SaysNot("오류:");
    }

    [Fact]
    public void Closed_Rectangle_Converts_To_A_Loop()
    {
        using var u = new User();
        var r = u.Polyline("설계", true, (0, 0), (20000, 0), (20000, 10000), (0, 10000));
        u.Run("AGVCONVERT", Enter, u.Click(r)).Says("4개");
        Assert.Contains("끊긴 끝 없음", u.Status);
        u.Run("AGVCHECK").Says("검사 결과 0건");
    }

    [Theory, InlineData(UnitsValue.Centimeters, 100), InlineData(UnitsValue.Undefined, 1000), InlineData(UnitsValue.Inches, 1 / 0.0254)]
    public void Other_Drawing_Units(UnitsValue units, double k)
    {
        using var u = new User(units);
        u.Paths(new[] { (0.0, 0.0), (20 * k, 0.0) }, new[] { (20 * k, 0.0), (20 * k, 10 * k) }, new[] { (20 * k, 10 * k), (0.0, 0.0) });
        u.Cps("standby", (2 * k, 0.03 * k)).Cps("load", (5 * k, 0)).Cps("unload", (20 * k, 5 * k));
        u.Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        Assert.Matches(@"at\s", "at ");
        var arrow = (BlockReference)u.On("AGV_DIR")[0];
        Assert.InRange(arrow.ScaleFactors.X / k, 1, 5);
    }

    [Fact]
    public void Far_From_The_Origin_As_Survey_Drawings_Are()
    {
        using var u = new User();
        const double X = 3.2e8, Y = 4.1e9;
        u.Paths(new[] { (X, Y), (X + 20000, Y) }, new[] { (X + 20000, Y), (X + 20000, Y + 10000) }, new[] { (X + 20000, Y + 10000), (X, Y) });
        u.Cps("load", (X + 5000, Y)).Run("AGVCHECK").Says("검사 결과 0건");
        u.Paths(new[] { (X + 10000, Y - 5000), (X + 10000, Y + 2000) }).Run("AGVSPLIT", Enter);
        Assert.Equal(6, u.PathNames.Length);
    }

    [Fact]
    public void Same_Path_Names_From_Another_Program_Are_Tidied_On_Check()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(10, 0, 20, 0));
        var id = u.Id("P002");
        using (var tr = u.Db.TransactionManager.StartTransaction()) { Cad.XData.WritePath((Entity)tr.GetObject(id, OpenMode.ForWrite), "이름 공백", false, (false, false, false), tr); tr.Commit(); }
        u.Run("AGVCHECK", "N").Says("InvalidName");
        u.Run("AGVCHECK", Enter).SaysNot("오류").Says("재검사");
        Assert.DoesNotContain(u.PathNames, n => n.Contains(' '));
    }

    [Fact]
    public void Copied_Block_Is_A_Duplicate_Until_Numbered()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVTRAFFIC");
        var both = u.On("AGV_BLOCK").Select(e => e.ObjectId).ToArray();
        u.Copy(0, 40000, both);
        u.Run("AGVCHECK").Says("DuplicateBlockName");
        u.OnDialog(DialogResult.OK).Run("AGVBLOCKNUM").Run("AGVCHECK").SaysNot("DuplicateBlockName");
    }

    [Fact]
    public void Whole_Layout_Copied_Beside_Itself_Gets_Its_Own_Names()
    {
        using var u = TutorialTests.Drawn();
        u.Copy(60000, 0, u.Alive().Select(e => e.ObjectId).ToArray());
        u.Run("AGVCHECK").Says("새 이름 P008 ~ P014");
        Assert.Equal(14, u.PathNames.Distinct().Count());
        Assert.Equal(14, u.On("AGV_DIR").Count);
        u.OnDialog(DialogResult.OK).Run("AGVCPRENUM", Enter, Enter);
        Assert.Equal(12, u.CpNames.Distinct().Count());
        u.Run("AGVCHECK").Says("검사 결과 0건");
    }

    [Fact]
    public void Paths_Deleted_Before_Their_Cps_Say_Which_Cps_Hang()
    {
        using var u = TutorialTests.Drawn();
        u.Erase("P007").Run("AGVCHECK").Says("S001").Says("F001");
        u.Undo().Undo().Run("AGVCHECK").Says("검사 결과 0건");
    }

    [Fact]
    public void Two_Way_Spur_And_Crab_Through_To_The_Model()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVPATH", "S", Pline((40000, 8000), (45000, 8000))).Run("AGVPATH", "C", Pline((0, 8000), (20000, 8000)));
        u.Cps("load", (45000, 8000));
        u.Run("AGVCHECK").SaysNot("UnsplitIntersection").SaysNot("DanglingEnd");
        u.Run("AGVTRAFFIC").Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        var asy = u.FileText("model.arc/agv.asy");
        Assert.Contains("spur", asy);
        Assert.Contains("crab", asy);
    }

    [Fact]
    public void Return_Trip_And_Several_Unloads_By_Route_Placement()
    {
        using var u = new User();
        u.Paths(P(0, 0, 20, 0), P(20, 0, 20, 10), P(20, 10, 0, 10), P(0, 10, 0, 0));
        u.Run("AGVCPROUTE", Enter, (0.0, 5000.0), (3000.0, 0.0), Enter, (3000.0, 10000.0), (9000.0, 10000.0), Enter, (6000.0, 10000.0), Enter, (6000.0, 0.0), Enter, (0.0, 2000.0));
        u.Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        var m = u.Input.Materials;
        Assert.Equal(2, m.Count);
        Assert.All(u.Input.Routes, r => Assert.False(string.IsNullOrEmpty(r.ReturnFromCP)));
        Assert.Equal("F001", u.Input.Groups[0].FinishCP);
    }

    [Fact]
    public void Cycle_Supply_Group()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVTRAFFIC").Run("AGVEXCEL").Excel("AGV_Groups", "G1", "SupplyMode", "순환").Run("AGVMODEL").Says("1개만").Excel("Materials", "M002", "Use", "N").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        Assert.True(File.Exists(Path.Combine(u.Dir, "layout.tsv")));
    }

    [Fact]
    public void Two_Groups_On_One_Network()
    {
        using var u = TutorialTests.Drawn();
        CpSettings.Current.Group = "G2";
        u.Cps("standby", (20000, 9000)).Cps("load", (5000, 0)).Cps("unload", (35000, 16000));
        u.Run("AGVTRAFFIC").Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        Assert.Equal(new[] { "G1", "G2" }, u.Input.Groups.Select(g => g.Group).OrderBy(g => g));
        Assert.Equal("G2", u.Input.Materials.Single(m => u.Input.Routes.Single(r => r.Material == m.Material).SupplyFromCP == "L003").Group);
    }

    [Fact]
    public void Drawing_Not_Named_Dwg_And_Folder_With_Spaces_And_Korean()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Run("AGVEXPORT", Enter);
        Assert.Contains("변경 없음", u.Status);
        u.Run("AGVEXPORT", "Y");
    }

    // ---------- the palette's 남은 일 ----------

    [Fact]
    public void Next_Steps_Follow_The_Work()
    {
        IReadOnlyList<StepStatus> now = new List<StepStatus>();
        NextStepsPanel.Show = (s, _) => now = s;
        try
        {
            using var u = new User();
            string Step() => string.Join(" ", now.Select(s => s.ToString()));
            u.Run("AGVINIT"); var a = Step();
            u.Paths(P(0, 0, 20, 0), P(20, 0, 20, 10), P(20, 10, 0, 10), P(0, 10, 0, 0)); var b = Step();
            u.Cps("standby", (0, 5000)).Cps("load", (5000, 0)).Cps("unload", (5000, 10000)); var c = Step();
            u.Run("AGVCHECK").Run("AGVEXCEL"); var d = Step();
            u.Run("AGVMODEL"); var e = Step();
            Assert.Equal(5, new[] { a, b, c, d, e }.Distinct().Count());
        }
        finally { NextStepsPanel.Show = null; }
    }

    [Fact]
    public void Switching_And_Closing_Drawings()
    {
        using var u = TutorialTests.Drawn();
        var first = u.Doc;
        var other = new ZwSoft.ZwCAD.ApplicationServices.Document(Path.Combine(u.Dir, "다른도면.dwg"), UnitsValue.Millimeters);
        u.OpenAnother(other).Run("AGVFIND");
        Assert.Empty(u.Objects);
        u.Paths(P(0, 0, 5, 0));
        Assert.Equal(new[] { "P001" }, u.PathNames);
        u.OpenAnother(first).Run("AGVFIND");
        Assert.Equal(7, u.PathNames.Length);
        Assert.True(u.Objects.Count >= 13);
    }
}
