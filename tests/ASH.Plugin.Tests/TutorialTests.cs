using System.IO;
using System.Linq;
using ASH.Core.Input;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using static ASH.Plugin.Tests.User;

namespace ASH.Plugin.Tests;

/// <summary>docs/manual/02-tutorial.md typed in as written: what the manual promises on screen is what comes out.</summary>
public class TutorialTests
{
    /// <summary>Steps 1 to 3 of the tutorial; k = drawing units per metre.</summary>
    internal static User Drawn(UnitsValue units = UnitsValue.Millimeters)
    {
        double k = units == UnitsValue.Meters ? 1 : 1000;
        var u = new User(units).Run("AGVINIT");
        (double, double)[] P(double a, double b, double c, double d) => new[] { (a * k, b * k), (c * k, d * k) };
        u.Paths(P(0, 0, 20, 0), P(20, 0, 40, 0), P(40, 0, 40, 16), P(40, 16, 20, 16), P(20, 16, 0, 16), P(0, 16, 0, 0), P(20, 16, 20, 0));
        return u.Cps("standby", (20 * k, 5 * k)).Cps("finish", (20 * k, 13 * k)).Cps("load", (26 * k, 0), (34 * k, 0)).Cps("unload", (30 * k, 16 * k), (10 * k, 16 * k));
    }

    [Theory, InlineData(UnitsValue.Millimeters), InlineData(UnitsValue.Meters)]
    public void Draw_Place_Traffic_Check_Is_Clean(UnitsValue units)
    {
        double k = units == UnitsValue.Meters ? 1 : 1000;
        using var u = Drawn(units);
        Assert.Equal(new[] { "P001", "P002", "P003", "P004", "P005", "P006", "P007" }, u.PathNames);
        Assert.Equal(new[] { "F001", "L001", "L002", "S001", "U001", "U002" }, u.CpNames);
        Assert.Contains("Scale\t" + (units == UnitsValue.Meters ? "1" : "0.001"), u.FileText("lsh.settings.tsv"));
        Assert.Empty(u.On("AGV_PATH_GAP"));
        Assert.Equal(7, u.On("AGV_DIR").Count);

        u.Run("AGVTRAFFIC").Says("block 2개 생성: B001, B002.").Says("CP 3개 생성: T001, T002, T003.");
        var l = u.Read();
        var b1 = l.Blocks.Single(b => b.Name == "B001").Rect; var b2 = l.Blocks.Single(b => b.Name == "B002").Rect;
        Assert.Equal((19, -0.5, 21, 1), (b1.Min.X / k, b1.Min.Y / k, b1.Max.X / k, b1.Max.Y / k));
        Assert.Equal((19, 15, 21, 16.5), (b2.Min.X / k, b2.Min.Y / k, b2.Max.X / k, b2.Max.Y / k));
        Assert.Equal((18.5, 0), (u.Cp("T001").Position.X / k, u.Cp("T001").Position.Y / k));
        Assert.Equal((20, 1.5), (u.Cp("T002").Position.X / k, u.Cp("T002").Position.Y / k));
        Assert.Equal((21.5, 16), (u.Cp("T003").Position.X / k, u.Cp("T003").Position.Y / k));

        u.Run("AGVCHECK").Says("검사 결과 0건");
        Assert.Equal((0, 0), u.Chip);
    }

    [Fact]
    public void Gap_Message_Follows_The_Drawing()
    {
        using var u = new User();
        u.Paths(new[] { (0.0, 0.0), (20000.0, 0.0) }).Says("경로 P001 추가 (단방향).").Says("끊긴 끝 2개");
        Assert.Equal(2, u.On("AGV_PATH_GAP").Count);
        u.Paths(new[] { (20000.0, 0.0), (20000.0, 16000.0) }).Says("끊긴 끝 2개");
        u.Paths(new[] { (20000.0, 16000.0), (0.0, 0.0) }).Says("끊긴 끝 없음");
        Assert.Empty(u.On("AGV_PATH_GAP"));
    }

    [Fact]
    public void Excel_Then_Model()
    {
        using var u = Drawn();
        u.Run("AGVTRAFFIC").Run("AGVEXCEL").Says("Materials: M001 호출 임계 3 (제안)").Says("입력 필요 없음");
        var input = ExcelReader.Read(Path.Combine(u.Dir, "input.xlsx"));
        Assert.Equal(new[] { "M001", "M002" }, input.Materials.Select(m => m.Material));
        u.Run("AGVMODEL").Says("모델 파일을 만들었습니다");
        Assert.True(File.Exists(Path.Combine(u.Dir, "model.arc", "agv.asy")));
    }
}
