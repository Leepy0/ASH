using System.Linq;
using ASH.Core.Layout;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;
using static ASH.Plugin.Tests.User;

namespace ASH.Plugin.Tests;

/// <summary>Drawing and editing paths, in the orders and with the slips a user makes.</summary>
public class PathUseTests
{
    static (double, double)[] P(double a, double b, double c, double d) => new[] { (a * 1000, b * 1000), (c * 1000, d * 1000) };
    static bool Near(ASH.Core.Geometry.Point2 p, double x, double y) => System.Math.Abs(p.X - x) < 1e-6 && System.Math.Abs(p.Y - y) < 1e-6;

    [Fact]
    public void One_Polyline_Becomes_A_Path_Per_Segment()
    {
        using var u = new User();
        u.Run("AGVPATH", "T", Pline((0, 0), (10000, 0), (10000, 10000))).Says("경로 P001 ~ P002 2개 추가 (양방향)");
        Assert.All(u.Read().Paths, p => Assert.True(p.IsTwoWay));
        Assert.Equal(2, u.On("AGV_PATH_TWO").Count);
    }

    [Fact]
    public void Esc_At_The_Kind_Or_While_Drawing_Leaves_Nothing()
    {
        using var u = new User();
        u.Run("AGVPATH", Esc).Run("AGVPATH", Enter, Esc);
        Assert.Empty(u.PathNames);
        Assert.Empty(u.Alive());
    }

    [Fact]
    public void Unsaved_Drawing_Draws_Paths_And_Says_To_Save()
    {
        using var u = new User(saved: false);
        u.Run("AGVINIT").Says("도면을 먼저 저장하세요");
        u.Run("AGVPATH", Enter, Pline((0, 0), (10000, 0))).Says("도면을 먼저 저장하세요");
        Assert.Equal(new[] { "P001" }, u.PathNames);
        u.Run("AGVTRAFFIC").Says("도면을 먼저 저장하세요");
        u.Run("AGVEXCEL").Says("도면을 먼저 저장하세요");
        u.Run("AGVMODEL").Says("도면을 먼저 저장하세요");
    }

    [Fact]
    public void Ends_Within_The_Join_Gap_Are_Connected()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Run("AGVPATH", Enter, Pline((10200, 0), (10200, 8000))).Says("연결:");
        Assert.True(Near(u.Path_("P002").Start, 10000, 0), u.Path_("P002").Start.ToString());
    }

    [Fact]
    public void Connect_Again_Finds_Nothing_And_Still_Marks_The_Ends()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Erase(u.On("AGV_PATH_GAP").Select(e => e.ObjectId).ToArray());
        u.Run("AGVCONNECT", Enter).Says("연결 0곳");
        Assert.Equal(2, u.On("AGV_PATH_GAP").Count);
    }

    [Fact]
    public void End_On_The_Middle_Of_A_Path_Splits_It()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Run("AGVPATH", Enter, Pline((5000, 5000), (5000, 0)));
        u.Run("AGVCHECK").SaysNot("UnsplitIntersection").SaysNot("지금 분할");
        Assert.Equal(3, u.PathNames.Length);
    }

    [Fact]
    public void Crossing_Paths_Are_Split_On_Check()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(5, -5, 5, 5));
        u.Run("AGVCHECK", Enter).Says("UnsplitIntersection").Says("재검사");
        Assert.Equal(4, u.PathNames.Length);
        Assert.Equal(4, u.On("AGV_DIR").Count);
        u.Run("AGVCHECK").SaysNot("UnsplitIntersection");
    }

    [Fact]
    public void Kind_Changes_By_Brush_And_By_Selection()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(10, 0, 20, 0), P(20, 0, 30, 0));
        u.Line((0, 0), (1000, 1000), "벽");
        u.Run("AGVPBRUSH", "T", u.Click("P001"), Later(u.Everything), Enter).Says("경로 4개를 양방향");
        Assert.Equal(3, u.On("AGV_PATH_TWO").Count);
        u.Selected("P002").Run("AGVPTYPE", "S");
        Assert.True(u.Path_("P002").IsSpur);
        u.Run("AGVPTYPE", u.Pick("P003"), "C");
        Assert.True(u.Path_("P003").IsCrab);
        Assert.Equal(3, u.On("AGV_DIR").Count);
        Assert.Single(u.On("벽"));
    }

    [Fact]
    public void Reverse_Twice_Is_As_Before()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0));
        u.Selected("P001").Run("AGVREVERSE");
        Assert.True(Near(u.Path_("P001").Start, 10000, 0));
        Assert.Equal(System.Math.PI, System.Math.Abs(((BlockReference)u.On("AGV_DIR").Single()).Rotation), 6);
        u.Selected("P001").Run("AGVREVERSE");
        Assert.True(Near(u.Path_("P001").Start, 0, 0));
    }

    [Fact]
    public void Reversed_Path_Keeps_Direction_Through_Split_Join_Fillet_And_Copy()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Selected("P001").Run("AGVREVERSE");
        u.Copy(0, 5000, u.Id("P001"));
        u.Run("AGVSPLIT", "P", (4000.0, 0.0));
        Assert.True(Near(u.Path_("P001_1").Start, 10000, 0));
        Assert.Equal(2, u.Read().Paths.Count(p => p.Name.StartsWith("P001")));
        u.Run("AGVJOIN", u.Click("P001_1"), u.Click("P001_2"));
        Assert.Contains(u.Read().Paths, p => Near(p.Start, 10000, 0) && Near(p.End, 0, 0));
        Assert.Contains(u.Read().Paths, p => Near(p.Start, 10000, 5000) && Near(p.End, 0, 5000));
    }

    [Fact]
    public void Offset_By_Typed_Value_And_By_Point()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0));
        u.Selected("P001").Run("AGVOFFSET", (0.0, 0.0), "2000", Enter); // typed: left of travel, reversed
        Assert.True(Near(u.Path_("P002").Start, 10000, 2000), u.Path_("P002").Start.ToString());
        u.Run("AGVOFFSET", u.Click("P001"), (0.0, 0.0), (0.0, -3000.0), "N");
        Assert.True(Near(u.Path_("P003").Start, 0, -3000));
        u.Run("AGVOFFSET", u.Click("P001"), (0.0, 0.0), "가나").Says("숫자를 입력");
        u.Run("AGVOFFSET", u.Click("P001"), (0.0, 0.0), "0").Says("0보다 커야");
        Assert.Equal(3, u.PathNames.Length);
    }

    [Fact]
    public void Array_Copies_Paths_Cps_And_Blocks_With_New_Names()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Cps("load", (5000, 0)).Run("AGVBLOCKDRAW", (1000.0, -1000.0), (3000.0, 1000.0), Enter);
        u.Selected("P001", "L001", "B001").Run("AGVARRAY", (0.0, 0.0), (0.0, 5000.0), 3).Says("경로 3개, CP 3개, block 3개");
        Assert.Equal(new[] { "P001", "P001_1", "P001_2", "P001_3" }, u.PathNames);
        Assert.Equal(new[] { "L001", "L002", "L003", "L004" }, u.CpNames);
        Assert.Equal(4, u.Read().Blocks.Select(b => b.Name).Distinct().Count());
        Assert.Equal(15000, u.Cp("L004").Position.Y, 6);
    }

    [Fact]
    public void Fillet_Between_Two_Paths_Keeps_The_Way_Through()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(10, 0, 10, 10));
        u.Selected("P002", "P001").Run("AGVFILLET", 1500);
        var l = u.Read();
        Assert.Equal(3, l.Paths.Count);
        Assert.Contains(l.Paths, p => Near(p.Start, 8500, 0) && Near(p.End, 10000, 1500));
        Assert.Contains("끊긴 끝 2개", u.Status);
        u.Paths(P(0, 20, 10, 20), P(10, 20, 10, 30));
        u.Selected("P003", "P004").Run("AGVFILLET", Enter); // the last radius is offered
        Assert.Contains(u.Read().Paths, p => Near(p.Start, 8500, 20000));
    }

    [Fact]
    public void Too_Big_A_Radius_Says_Why_And_Changes_Nothing()
    {
        using var u = new User();
        u.Paths(P(0, 0, 1, 0), P(1, 0, 1, 1)).Selected("P001", "P002").Run("AGVFILLET", 5000).Says("필렛 불가");
        Assert.Equal(new[] { "P001", "P002" }, u.PathNames);
    }

    [Fact]
    public void Cad_Lines_Become_Paths_In_The_Order_Drawn()
    {
        using var u = new User();
        u.Line((0, 0), (10000, 0), "설계선"); u.Line((10000, 0), (10000, 10000), "설계선"); u.Line((10000, 10000), (0, 10000), "설계선"); u.Line((0, 10000), (0, 0), "설계선");
        u.Line((-5000, -5000), (15000, -5000), "벽");
        var pick = u.Click(u.On("설계선")[1].ObjectId);
        u.Run("AGVCONVERT", "L", pick);
        Assert.Equal(4, u.PathNames.Length);
        Assert.Empty(u.On("설계선"));
        Assert.Single(u.On("벽"));
        Assert.True(Near(u.Path_("P001").Start, 0, 0) && Near(u.Path_("P001").End, 10000, 0), "P001: " + u.Path_("P001").Start);
        Assert.Contains("끊긴 끝 없음", u.Status);
    }

    [Fact]
    public void Tidy_Converts_Connects_Splits_And_Checks()
    {
        using var u = new User();
        u.Line((0, 0), (20000, 0), "L"); u.Line((10000, 200), (10000, 8000), "L"); u.Line((5000, -3000), (5000, 3000), "L");
        u.Add(new Spline(), "L", true);
        u.Run("AGVTIDY", Enter, u.Click(u.On("L")[0].ObjectId)).Says("변환 3").Says("SPLINE");
        Assert.DoesNotContain(u.Problems, p => p.Kind.Contains("교차 미분할"));
        Assert.Equal(6, u.PathNames.Length);
    }

    [Fact]
    public void Lines_Moved_To_The_Path_Layer_By_Hand_Get_Names()
    {
        using var u = new User();
        u.Run("AGVINIT");
        u.Line((0, 0), (10000, 0), "AGV_PATH"); u.Line((10000, 0), (10000, 5000), "AGV_PATH_TWO");
        u.Run("AGVCHECK").Says("새 이름 P001 ~ P002").SaysNot("InvalidName");
        Assert.True(u.Path_("P002").IsTwoWay);
        Assert.Equal(2, u.On("AGV_DIR").Count);
    }

    [Fact]
    public void Copied_Path_Gets_Its_Own_Name_And_The_Original_Keeps_Its()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0));
        var first = u.Id("P001");
        u.Copy(0, 5000, first);
        u.Run("AGVCHECK").Says("새 이름 P002").SaysNot("DuplicatePathName");
        Assert.Equal(first, u.Id("P001"));
    }

    [Fact]
    public void Off_And_Frozen_Path_Layer_Comes_Back_For_New_Paths()
    {
        using var u = new User();
        u.Run("AGVINIT").Layer("AGV_PATH", off: true, frozen: true);
        u.Paths(P(0, 0, 10, 0));
        var l = (LayerTableRecord)u.Db.Layers["AGV_PATH"].Object!;
        Assert.False(l.IsOff || l.IsFrozen);
    }

    [Fact]
    public void Undo_Of_A_Command_Puts_Everything_Back()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(5, -5, 5, 5)).Run("AGVSPLIT", Enter);
        Assert.Equal(4, u.PathNames.Length);
        u.Undo();
        Assert.Equal(new[] { "P001", "P002" }, u.PathNames);
        Assert.Equal(2, u.On("AGV_DIR").Count);
        u.Run("AGVSPLIT", Enter);
        Assert.Equal(4, u.PathNames.Length);
    }

    [Theory]
    [InlineData("AGVREVERSE")] [InlineData("AGVPTYPE")] [InlineData("AGVSPLIT")] [InlineData("AGVFILLET")] [InlineData("AGVJOIN")] [InlineData("AGVPATH")] [InlineData("AGVCHECK")] [InlineData("AGVINIT")]
    public void A_Locked_Path_Layer_Says_So_In_Words(string cmd)
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0), P(10, 0, 10, 10), P(5, -5, 5, 5)).Layer("AGV_PATH", locked: true);
        if (cmd == "AGVREVERSE") u.Selected("P001").Try(cmd);
        else if (cmd == "AGVPTYPE") u.Selected("P001").Try(cmd, "T");
        else if (cmd == "AGVSPLIT") u.Try(cmd, Enter);
        else if (cmd == "AGVFILLET") u.Selected("P001", "P002").Try(cmd, 500);
        else if (cmd == "AGVJOIN") u.Selected("P001", "P002").Try(cmd);
        else if (cmd == "AGVPATH") u.Try(cmd, Enter, Pline((0, 9000), (3000, 9000)));
        else if (cmd == "AGVCHECK") u.Try(cmd, Enter);
        else u.OnDialog(System.Windows.Forms.DialogResult.OK).Try(cmd);
        u.SaysNot("eOnLockedLayer");
        if (cmd != "AGVPATH" && cmd != "AGVINIT") { u.Says("레이어 잠금을 풀고"); Assert.Contains("AGV_PATH", u.Status); }
        Assert.Empty(Commands.IssueCommands.Offered);
    }

    [Fact]
    public void Problem_Row_Click_Zooms_To_Metres_Not_Millimetres()
    {
        using var u = new User();
        u.Paths(P(0, 0, 10, 0)).Run("AGVCHECK");
        var p = u.Problems.First();
        Navigator.Go(p.X, p.Y, p.Handle, zoom: true);
        u.Run("AGVGOTO");
        Assert.InRange(u.Doc.Editor.View.Width, 10000, 50000);
        Assert.Equal(p.X, u.Doc.Editor.View.CenterPoint.X, 6);
    }
}
