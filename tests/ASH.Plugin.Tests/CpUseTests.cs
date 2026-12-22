using System.Collections.Generic;
using System.Linq;
using ASH.Core.Layout;
using ASH.Core.Traffic;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using static ASH.Plugin.Tests.User;
using DialogResult = System.Windows.Forms.DialogResult;

namespace ASH.Plugin.Tests;

/// <summary>Placing and changing CPs, traffic blocks, group view and the finder.</summary>
public class CpUseTests
{
    static (double, double)[] P(double a, double b, double c, double d) => new[] { (a * 1000, b * 1000), (c * 1000, d * 1000) };
    static User Loop()
    {
        var u = new User();
        return u.Paths(P(0, 0, 20, 0), P(20, 0, 20, 10), P(20, 10, 0, 10), P(0, 10, 0, 0));
    }

    [Fact]
    public void Too_Far_A_Click_Asks_Again_And_A_Near_One_Snaps()
    {
        using var u = Loop();
        u.Cps("load", (5000, 300), (6000, 30));
        u.Says("경로에서 너무 멉니다 (허용 0.05 m)");
        Assert.Equal((6000.0, 0.0), (u.Cp("L001").Position.X, u.Cp("L001").Position.Y));
        Assert.Single(u.CpNames);
    }

    [Fact]
    public void Without_Paths_Placing_Says_So()
    {
        using var u = new User();
        u.Run("AGVCP").Says("경로가 없습니다");
        u.Run("AGVCPROUTE").Says("경로가 없습니다");
        u.Run("AGVCPMOVE").Says("경로가 없습니다");
        u.Run("AGVCPRENUM").Says("CP가 없습니다");
        u.Run("AGVTRAFFIC").Says("block 0개").Says("CP 0개");
    }

    [Fact]
    public void Detailed_Mode_Asks_Again_For_Bad_Answers()
    {
        using var u = Loop();
        u.Cps("load", (2000, 0));
        CpSettings.Current.DetailedMode = true;
        CpSettings.Current.Type = "load";
        u.Run("AGVCP", (5000.0, 0.0), "L001", "입고1", "laod", "load", "G 1", "G2", "3", Enter).Says("이미 있는 이름입니다").Says("TYPE은");
        var cp = u.Cp("입고1");
        Assert.Equal(("load", "G2", 3), (cp.Type, cp.Group, cp.Cap));
    }

    [Fact]
    public void Bad_Capacity_In_Detailed_Mode_Is_Not_Taken_Silently()
    {
        using var u = Loop();
        CpSettings.Current.DetailedMode = true;
        CpSettings.Current.Type = "load";
        u.Run("AGVCP", (5000.0, 0.0), Enter, Enter, Enter, "두대", "2", Enter);
        Assert.Equal(2, u.Cp("L001").Cap);
    }

    [Fact]
    public void Route_Placement_Goes_Through_The_Steps_With_Repeat_Enter_And_Skip()
    {
        using var u = Loop();
        u.Run("AGVCPROUTE", "G2", (0.0, 5000.0), (3000.0, 0.0), (6000.0, 0.0), Enter, (3000.0, 10000.0), Enter, "S", "S", (10000.0, 10000.0));
        Assert.Equal(new[] { "F001", "L001", "L002", "S001", "U001" }, u.CpNames);
        Assert.All(u.Read().Cps, c => Assert.Equal("G2", c.Group));
        Assert.Single(u.Read().Cps.Select(c => c.RouteId).Distinct());
    }

    [Fact]
    public void Route_Placement_Esc_Keeps_What_Is_Placed()
    {
        using var u = Loop();
        u.Run("AGVCPROUTE", Enter, (0.0, 5000.0), (3000.0, 0.0), Esc);
        Assert.Equal(new[] { "L001", "S001" }, u.CpNames);
    }

    [Fact]
    public void Edit_Many_At_Once()
    {
        using var u = Loop();
        u.Cps("load", (3000, 0), (6000, 0), (9000, 0)).Cps("unload", (3000, 10000));
        u.Selected("L001", "L002").OnDialog<CpEditDialog>(d => { Assert.Equal((2, "G1", "load"), (d.Count, d.SharedGroup, d.SharedType)); d.Group = "G2"; d.Type = "unload"; d.Rename = true; }).Run("AGVCPEDIT");
        Assert.Equal(new[] { "L003", "U001", "U002", "U003" }, u.CpNames);
        Assert.Equal(3, u.On("AGV_CP_UNLOAD").Count);
        Assert.Contains("L001\tU002", System.Windows.Forms.Clipboard.Text);
        u.Run("AGVCPEDIT", Enter).Says("CP를 선택하지 않았습니다");
        u.OnDialog(DialogResult.Cancel).Run("AGVCPEDIT", u.Everything());
    }

    [Fact]
    public void Traffic_Capacity_One_Moves_Layer_Both_By_Dialog_And_By_Hand()
    {
        using var u = Loop();
        u.Cps("traffic", (3000, 0), (6000, 0));
        u.Selected("T001").OnDialog<CpEditDialog>(d => d.Cap = 1).Run("AGVCPEDIT");
        Assert.Single(u.On("AGV_CP_TRAFFIC_CAP1"));
        u.SetAttribute(u.Id("T002"), "CAP", "1").Cps("load", (9000, 0));
        Assert.Equal(2, u.On("AGV_CP_TRAFFIC_CAP1").Count);
        u.SetAttribute(u.Id("T002"), "CAP", "INF").Cps("load", (12000, 0));
        Assert.Single(u.On("AGV_CP_TRAFFIC"));
    }

    [Fact]
    public void Renumber_Follows_Travel_Order()
    {
        using var u = Loop();
        u.Cps("load", (15000, 0), (5000, 0), (10000, 0));
        u.OnDialog(DialogResult.Cancel).Run("AGVCPRENUM", Enter, (0.0, 0.0));
        Assert.Equal(15000, u.Cp("L001").Position.X, 6);
        u.OnDialog(DialogResult.OK).Run("AGVCPRENUM", "load", (0.0, 0.0));
        Assert.Equal(new[] { 5000.0, 10000, 15000 }, new[] { "L001", "L002", "L003" }.Select(n => u.Cp(n).Position.X));
        u.Run("AGVCPRENUM", "load", (0.0, 0.0)).Says("이미 순서대로");
    }

    [Fact]
    public void Move_Slides_Along_The_Network_And_Esc_Keeps_It()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0));
        u.Run("AGVCPMOVE", u.Click("L001"), (21500.0, 4000.0), Later(() => u.Click("L001")), Esc, Enter).Says("경로 P002");
        Assert.Equal((20000.0, 4000.0), (u.Cp("L001").Position.X, u.Cp("L001").Position.Y));
        // the name text goes with it
        var br = (BlockReference)u.On("AGV_CP_LOAD").Single();
        Assert.All(br.AttributeCollection.Cast<ObjectId>(), i => Assert.InRange(((AttributeReference)i.Object!).Position.X, 19000, 22000));
        u.Run("AGVCPMOVE", u.Click("P001"), Enter).Says("CP가 아닙니다");
    }

    [Fact]
    public void Copied_Cps_Are_Reported_And_Renumbering_Fixes_Them()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0));
        u.Copy(3000, 0, u.Id("L001"));
        u.Run("AGVCHECK").Says("DuplicateCpName");
        u.OnDialog(DialogResult.OK).Run("AGVCPRENUM", "load", (0.0, 0.0));
        Assert.Equal(new[] { "L001", "L002" }, u.CpNames);
        u.Run("AGVCHECK").SaysNot("DuplicateCpName");
    }

    [Fact]
    public void Cp_Dragged_Off_Its_Path_Is_A_Problem_With_A_Place_To_Go()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0)).Move(0, 700, "L001").Run("AGVCHECK").Says("CpOffPath");
        var row = Assert.Single(u.Problems, p => p.Kind == FindingText.Label(FindingCode.CpOffPath));
        Assert.Equal((5000.0, 700.0), (row.X, row.Y));
        Assert.Equal(u.Id("L001").Handle.ToString(), row.Handle);
    }

    // v0.39.5: L001 right at the junction of three paths was "unreachable" from U001
    [Theory, InlineData(0), InlineData(30), InlineData(-30)]
    public void Cp_At_A_Junction_Reaches_Every_Way_Out(double off)
    {
        using var u = new User();
        u.Paths(P(0, 0, 20, 0), P(20, 0, 40, 0), P(40, 0, 40, 10), P(40, 10, 20, 10), P(20, 10, 0, 10), P(0, 10, 0, 0), P(20, 0, 20, 10));
        u.Cps("standby", (0, 5000)).Cps("load", (20000 + off, 0)).Cps("unload", (20000, 5000), (30000, 10000));
        u.Run("AGVEXCEL").Run("AGVMODEL").SaysNot("도달").SaysNot("입력 오류").Says("모델 파일을 만들었습니다");
        RouteRequest.Pending = new RouteRequest.Request(RouteRequest.Kind.Show, "M001");
        u.Run("AGVROUTE").Says("L001→U001").SaysNot("도달");
    }

    // ---------- traffic ----------

    [Fact]
    public void Second_Traffic_Run_Does_Not_Pile_Up_Blocks()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVTRAFFIC");
        var (b, c) = (u.Read().Blocks.Count, u.CpNames.Length);
        u.Run("AGVTRAFFIC").Says("block 0개").Says("CP 0개");
        Assert.Equal((b, c), (u.Read().Blocks.Count, u.CpNames.Length));
    }

    [Fact]
    public void Close_Junctions_Ask_To_Merge()
    {
        User Two()
        {
            var u = new User();
            return u.Paths(P(0, 0, 10, 0), P(10, 0, 12, 0), P(12, 0, 30, 0), P(10, 10, 10, 0), P(12, 0, 12, 10));
        }
        using (var u = Two()) { u.Run("AGVBLOCKAUTO", Enter); Assert.Single(u.Read().Blocks); }
        using (var u = Two()) { u.Run("AGVBLOCKAUTO", "N"); Assert.Equal(2, u.Read().Blocks.Count); }
        using (var u = Two()) { u.Run("AGVBLOCKAUTO", Esc); Assert.Empty(u.Read().Blocks); Assert.Contains("취소", u.Status); }
    }

    [Fact]
    public void Block_Drawn_By_Hand_Gets_Traffic_Cps_And_Numbers()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0));
        u.Run("AGVBLOCKDRAW", (6000.0, 1000.0), (4000.0, -1000.0), (0.0, 0.0), (0.0, 5000.0), (12000.0, -1000.0), (14000.0, 1000.0), Enter)
            .Says("정차 CP L001").Says("폭이나 높이가 0").Says("block 2개 그림: B001, B002");
        u.Run("AGVCPAUTO").Says("교통 CP 2개 생성");
        u.Polyline("AGV_BLOCK", true, (-1000, -1000), (1000, -1000), (1000, 1000), (-1000, 1000));
        u.OnDialog(DialogResult.OK).Run("AGVBLOCKNUM").Says("태그 없던 1개에 태그 추가");
        Assert.Equal(new[] { "B001", "B002", "B003" }, u.Read().Blocks.Select(b => b.Name).OrderBy(n => n));
        Assert.Equal(0, u.Read().Blocks.Single(b => b.Name == "B001").Rect.Min.X + 1000, 6);
    }

    // ---------- group view, finder ----------

    [Theory, InlineData(false), InlineData(true)]
    public void Group_View_Hides_Or_Greys_Others_And_Puts_Them_Back(bool grey)
    {
        using var u = Loop();
        u.Cps("load", (5000, 0));
        CpSettings.Current.Group = "G2";
        u.Cps("unload", (9000, 0));
        IReadOnlyList<CpGroupInfo>? groups = null;
        PaletteStatus.Groups = g => groups = g;
        try
        {
            Assert.True(CpViewRequest.Go(grey ? CpViewMode.Highlight : CpViewMode.Hide, new HashSet<string> { "G1" }));
            u.Run("AGVCPVIEW");
            var (g1, g2) = ((Entity)u.Id("L001").Object!, (Entity)u.Id("U001").Object!);
            Assert.True(g1.Visible && g1.ColorIndex == 256);
            Assert.True(grey ? g2.Visible && g2.ColorIndex != 256 : !g2.Visible);
            Assert.Equal(2, groups!.Count);
            u.Run("AGVCHECK"); // hidden ones are still read
            Assert.Equal(2, u.CpNames.Length);
            CpViewRequest.Go(CpViewMode.Hide, null);
            u.Run("AGVCPVIEW");
            Assert.True(((Entity)u.Id("U001").Object!).Visible && ((Entity)u.Id("U001").Object!).ColorIndex == 256);
        }
        finally { PaletteStatus.Groups = null; }
        u.Run("AGVCPVIEW").Says("그룹 보기");
    }

    [Fact]
    public void Init_Shows_Hidden_Cps_Again()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0));
        CpViewRequest.Go(CpViewMode.Hide, new HashSet<string> { "없음" });
        u.Run("AGVCPVIEW");
        Assert.False(((Entity)u.Id("L001").Object!).Visible);
        u.OnDialog(DialogResult.OK).Run("AGVINIT");
        Assert.True(((Entity)u.Id("L001").Object!).Visible);
    }

    [Fact]
    public void Finder_Lists_And_Goes_There()
    {
        using var u = Loop();
        u.Cps("load", (5000, 0)).Run("AGVBLOCKDRAW", (12000.0, -1000.0), (14000.0, 1000.0), Enter).Run("AGVFIND");
        Assert.Contains(u.Objects, o => o.Name == "P003");
        var cp = u.Objects.Single(o => o.Name == "L001");
        u.Doc.Editor.View.Width = 7777;
        Navigator.Go(cp.At.X, cp.At.Y, cp.Handle);
        u.Run("AGVGOTO");
        Assert.Equal((5000.0, 0.0, 7777.0), (u.Doc.Editor.View.CenterPoint.X, u.Doc.Editor.View.CenterPoint.Y, u.Doc.Editor.View.Width));
        Assert.Equal(u.Id("L001"), Assert.Single(u.Doc.Editor.Implied));
        u.Erase("L001");
        Navigator.Go(cp.At.X, cp.At.Y, cp.Handle); // erased since: still goes to the spot, selects nothing
        u.Run("AGVGOTO");
    }

    [Fact]
    public void Flow_Shows_Every_Path()
    {
        using var u = Loop();
        u.Run("AGVFLOW");
        Assert.Equal(4, Cad.FlowPreview.Shown);
    }
}
