using System;
using System.IO;
using System.Linq;
using ASH.Core.Input;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using static ASH.Plugin.Tests.User;
using DialogResult = System.Windows.Forms.DialogResult;

namespace ASH.Plugin.Tests;

/// <summary>Excel input, checks, route view and the model files.</summary>
public class ModelUseTests
{
    static User Ready() => TutorialTests.Drawn().Run("AGVTRAFFIC").Run("AGVEXCEL");

    [Fact]
    public void Excel_Opened_Again_Keeps_What_Was_Typed()
    {
        using var u = Ready();
        u.Excel("Materials", "M001", "TaktTime", 40).Excel("AGV_Groups", "G1", "MaxCount", 4);
        u.Run("AGVEXCEL", Enter);
        Assert.Equal(40, u.Input.Materials[0].TaktTime);
        u.Cps("load", (24000, 0)).Cps("unload", (24000, 16000));
        u.Run("AGVEXCEL", "U").Says("M003");
        Assert.Equal(40, u.Input.Materials[0].TaktTime);
        Assert.Equal(4, u.Input.Groups[0].MaxCount);
        Assert.Equal(3, u.Input.Materials.Count);
        u.Run("AGVEXCEL", "U").Says("추가할 내용이 없습니다");
        u.Run("AGVEXCEL", "W", Enter);
        Assert.Equal(40, u.Input.Materials[0].TaktTime);
        u.Run("AGVEXCEL", "W", "Y").Says("기존 파일 백업");
        Assert.Equal(60, u.Input.Materials[0].TaktTime);
        u.Run("AGVEXCEL", Esc);
    }

    [Fact]
    public void Diff_Tells_Excel_And_Drawing_Apart()
    {
        using var u = Ready();
        u.Excel("AGV_Groups", "G1", "FinishCP", "F001").Run("AGVEXCELDIFF").Says("일치합니다"); // the tutorial's one cell to pick
        u.Erase("U002").Run("AGVEXCELDIFF").Says("U002");
        Assert.Contains(u.Problems, p => p.Target.Contains("U002") || p.Message.Contains("U002"));
    }

    [Fact]
    public void Wrong_Values_Stop_The_Model_And_Are_Marked()
    {
        using var u = Ready();
        u.Excel("Materials", "M001", "TaktTime", -5).Excel("Materials", "M002", "SupplyFromCP", "L009").Excel("AGV_Groups", "G1", "MaxCount", 0);
        u.Run("AGVMODEL").Says("입력 오류가 있어 모델을 만들지 않았습니다").Says("L009");
        Assert.True(u.Said.Count(l => l.StartsWith("[InputError]")) >= 3, string.Join("\n", u.Said));
        Assert.Contains("오류", u.Status);
        u.Excel("Materials", "M001", "TaktTime", 60).Excel("Materials", "M002", "SupplyFromCP", "L002").Excel("AGV_Groups", "G1", "MaxCount", 3);
        u.Run("AGVMODEL").Says("모델 파일을 만들었습니다").Says("엑셀 표시: 없음");
    }

    [Fact]
    public void Text_Where_A_Number_Goes_Names_The_Cell()
    {
        using var u = Ready();
        u.Excel("Materials", "M001", "TaktTime", "육십");
        u.Run("AGVMODEL").Says("TaktTime");
        Assert.Contains(u.Said, l => l.Contains("Materials") && l.Contains("3"));
    }

    [Fact]
    public void Drawing_Errors_Ask_Before_The_Model()
    {
        using var u = Ready();
        u.Paths(new[] { (60000.0, 0.0), (70000.0, 0.0) });
        u.Run("AGVMODEL", Enter);
        Assert.False(Directory.Exists(Path.Combine(u.Dir, "model.arc")));
        u.Run("AGVMODEL", "Y").Says("모델 파일을 만들었습니다");
    }

    [Fact]
    public void Model_Without_Excel_Exports_The_Layout()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVMODEL").Says("input.xlsx이 없어 경로·CP만 내보냅니다");
        Assert.True(File.Exists(Path.Combine(u.Dir, "model.arc", "agv.asy")));
        u.Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
    }

    [Fact]
    public void Export_Without_A_Standby_Cp_Says_Which_Group()
    {
        using var u = TutorialTests.Drawn();
        u.Erase("S001").Run("AGVEXPORT").Says("그룹 G1 대기·버퍼 CP 없음");
    }

    [Fact]
    public void Korean_Cp_Names_Are_Handled_From_Drawing_To_Model()
    {
        using var u = TutorialTests.Drawn();
        u.SetAttribute(u.Id("L001"), "NAME", "입고1").Run("AGVEXCEL").Run("AGVMODEL");
        if (u.Said.Any(l => l.Contains("모델 파일을 만들었습니다")))
            Assert.DoesNotContain("?", u.FileText("model.arc/agv.asy"));
        else Assert.Contains(u.Said, l => l.Contains("입고1"));
    }

    [Fact]
    public void Supply_Settings_Table_Saves_Cells()
    {
        using var u = Ready();
        u.OnDialog<InputDialog>(d =>
        {
            Assert.Equal(new[] { "L001", "L002" }, d.CpsByType["load"].OrderBy(n => n));
            int col = InputSchema.Of("Materials").ToList().FindIndex(c => c.Name == "TaktTime") + 1;
            d.Save(new CellEdit("Materials", 3, col, "33"));
        }).Run("AGVSUPPLY").Says("1칸 저장");
        Assert.Equal(33, u.Input.Materials[0].TaktTime);
        File.Delete(Path.Combine(u.Dir, "input.xlsx"));
        u.Run("AGVINPUT").Says("먼저 AGVEXCEL");
    }

    // ---------- route view ----------

    [Fact]
    public void Route_Is_Drawn_Replaced_And_Cleared()
    {
        using var u = Ready();
        u.Run("AGVROUTE", "M001").Says("L001→U001");
        int n = u.On("AGV_ROUTE").Count;
        Assert.True(n > 5);
        u.Run("AGVROUTE", "M002").Says("L002→U002");
        Assert.InRange(u.On("AGV_ROUTE").Count, n - 3, n + 3);
        u.Run("AGVROUTE", "지우기");
        Assert.Empty(u.On("AGV_ROUTE"));
        u.Run("AGVROUTE", Enter);
        u.Excel("Materials", "M001", "SupplyFromCP", "L002"); // the edited file is read again
        File.SetLastWriteTimeUtc(Path.Combine(u.Dir, "input.xlsx"), DateTime.UtcNow.AddSeconds(5));
        u.Run("AGVROUTE", "M001").Says("L002→U001");
    }

    [Fact]
    public void Route_Over_A_One_Way_The_Wrong_Way_Is_A_Problem()
    {
        using var u = Ready();
        u.Selected("P003").Run("AGVREVERSE").Run("AGVROUTE", "M001");
        Assert.Contains("문제", u.Status);
    }

    // ---------- save check, colours, settings ----------

    [Fact]
    public void Save_Shows_The_Check_In_The_Status_Line()
    {
        using var u = TutorialTests.Drawn();
        SaveCheck.Hook();
        try
        {
            u.Save();
            Assert.Equal("검증: 문제 없음", u.Status);
            u.Erase("P003").Save();
            Assert.Contains("오류", u.Status);
        }
        finally { SaveCheck.Unhook(); }
    }

    [Fact]
    public void Millimetre_Drawing_With_Scale_One_Warns()
    {
        using var u = new User();
        u.Run("AGVINIT");
        var f = Path.Combine(u.Dir, "lsh.settings.tsv");
        File.WriteAllText(f, File.ReadAllText(f).Replace("Scale\t0.001", "Scale\t1"));
        u.Run("AGVCHECK").Says("Scale=1");
        File.WriteAllText(f, File.ReadAllText(f).Replace("Scale\t1", "Scale\t영점영영일"));
        u.Run("AGVCHECK").Says("설정 파일 오류");
        u.Run("AGVTRAFFIC").Says("설정 파일 오류");
        Assert.Contains("설정 파일", u.Status);
    }

    [Fact]
    public void Drawing_From_Before_Lsh_Opens_And_Goes_On()
    {
        using var u = new User();
        ASH.Core.Settings.SettingsFile.Save(new ASH.Core.Settings.ProjectSettings(Scale: 0.001, ArrowSize: 2), Path.Combine(u.Dir, "ash.settings.tsv"));
        u.Paths(new[] { (0.0, 0.0), (20000.0, 0.0) });
        Assert.False(File.Exists(Path.Combine(u.Dir, "ash.settings.tsv")));
        Assert.Contains("ArrowSize\t2", u.FileText("lsh.settings.tsv"));
        Assert.Equal(1000 * 2 / 0.6, ((BlockReference)u.On("AGV_DIR").Single()).ScaleFactors.X, 3);
    }
}
