using System;
using System.Linq;
using ASH.Core.Layout;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.DatabaseServices;
using static ASH.Plugin.Tests.User;
using DialogResult = System.Windows.Forms.DialogResult;

namespace ASH.Plugin.Tests;

/// <summary>Walls, 3D symbols, conveyors and arrows.</summary>
public class ShapeUseTests
{
    [Fact]
    public void Walls_And_Symbols_Of_The_Tutorial()
    {
        using var u = TutorialTests.Drawn();
        Line3dSettings.Pending = Line3dSettings.Wall;
        u.Run("AGV3DLINE", (-6000.0, -8000.0), (46000.0, -8000.0), (46000.0, 22000.0), (-6000.0, 22000.0), "Close").Says("벽 추가");
        u.Run("AGV3D", "COLUMN", (10000.0, 8000.0), 0, (30000.0, 8000.0), Enter, (10000.0, -6000.0), Enter, (30000.0, -6000.0), Enter, Enter).Says("4개 배치");
        u.Run("AGV3D", "RACK", (26000.0, -3000.0), Math.PI / 2, Enter);
        var l = u.Read();
        var wall = l.Assets.Single(a => a.Kind == AssetKinds.Wall);
        Assert.Equal((4, 0.2), (wall.Segments!.Count, Math.Round(wall.WidthM, 6)));
        Assert.Equal(4, l.Assets.Count(a => a.Kind == "COLUMN"));
        Assert.Equal(90, l.Assets.Single(a => a.Kind == "RACK").RotDeg, 6);
        Assert.All(l.Assets.Where(a => a.Kind == "COLUMN"), a => Assert.Equal(1, a.Sx, 6));
        // the background's own wall lines moved to the layer are walls too
        u.ToLayer("AGV_3D_WALL", u.Line((0, 30000), (9000, 30000), "A-WALL"));
        Assert.Equal(2, u.Read().Assets.Count(a => a.Kind == AssetKinds.Wall));
        u.Run("AGVTRAFFIC").Run("AGVEXCEL").Run("AGVMODEL").Says("모델 파일을 만들었습니다");
    }

    [Fact]
    public void Wall_Undo_And_Esc()
    {
        using var u = new User();
        u.Run("AGV3DLINE", "Wall", (0.0, 0.0), (1000.0, 0.0), (1000.0, 1000.0), "Undo", (2000.0, 0.0), Enter);
        var pl = (Polyline)u.On("AGV_3D_WALL").Single();
        Assert.Equal((3, 2000.0), (pl.NumberOfVertices, pl.EndPoint.X));
        u.Run("AGV3DLINE", "Fence", (0.0, 0.0), (1000.0, 0.0), Esc);
        Assert.Empty(u.On("AGV_3D_FENCE"));
        u.Run("AGV3DLINE", "Wall", (0.0, 0.0), Enter); // one point only
        Assert.Single(u.On("AGV_3D_WALL"));
    }

    [Fact]
    public void Conveyors_Are_Named_Copied_And_Marked()
    {
        using var u = new User();
        u.Run("AGV3DLINE", "Conv", (0.0, 0.0), (10000.0, 0.0), Enter).Says("컨베이어 CV001 추가");
        Assert.Equal("CV001", u.Read().Conveyors.Single().Name);
        u.Copy(0, 3000, u.Id("CV001"));
        u.Run("AGVCONV", Later(u.Everything)).Says("새 이름 1개, 이름 유지 1개");
        Assert.Equal(new[] { "CV001", "CV002" }, u.Read().Conveyors.Select(c => c.Name).OrderBy(n => n));
        u.Run("AGVCONVUSE", u.Click("CV001", (4000, 100))).Says("시작에서 4 m");
        u.Run("AGVCONVUSE", u.Click("CV001", (6000, 0)));
        Assert.Equal(6, u.Read().Conveyors.Single(c => c.Name == "CV001").ConsumeAtM!.Value, 6);
        Assert.Single(u.On("AGV_CONV_USE").OfType<Line>());
        Assert.Single(u.On("AGV_CONV_USE").OfType<DBText>());
        u.Run("AGVCONVUSE", u.Click(u.Line((0, 0), (1, 1), "벽")), u.Click(u.Polyline("벽", false, (0, 0), (1, 1)))).Says("폴리선이 아닙니다");
    }

    [Fact]
    public void Arrow_Size_Changes_Every_Arrow()
    {
        using var u = TutorialTests.Drawn();
        u.Run("AGVARROW", 1.5);
        Assert.All(u.On("AGV_DIR").Cast<BlockReference>(), a => Assert.Equal(1000 * 1.5 / 0.6, a.ScaleFactors.X, 3));
        Assert.Contains("ArrowSize\t1.5", u.FileText("lsh.settings.tsv"));
        u.Move(1000, 1000, "P003"); // moved with ZWCAD's own tool: the arrow stays behind until 전체 갱신
        u.Run("AGVARROWALL");
        Assert.Equal(7, u.On("AGV_DIR").Count);
        Assert.Contains(u.On("AGV_DIR").Cast<BlockReference>(), a => Math.Abs(a.Position.X - 41000) < 1e-6);
    }

    [Fact]
    public void Layer_Colour_Chosen_Stays_On_The_Next_Command()
    {
        using var u = new User(saved: false);
        u.Run("AGVINIT").OnDialog<LayerColorDialog>(d => d.Overrides = new System.Collections.Generic.Dictionary<string, short> { ["AGV_PATH"] = 6 }).Run("AGVLAYERCOLOR").Says("바꾼 레이어 1개");
        short Now() => ((LayerTableRecord)u.Db.Layers["AGV_PATH"].Object!).Color.ColorIndex;
        Assert.Equal(6, Now());
        u.Run("AGVPATH", Enter, Pline((0, 0), (1000, 0)));
        Assert.Equal(6, Now());
        u.OnDialog<LayerColorDialog>(d => d.Overrides = new System.Collections.Generic.Dictionary<string, short>()).Run("AGVLAYERCOLOR");
        Assert.NotEqual(6, Now());
    }

    [Fact]
    public void Init_Twice_Asks_And_Cancel_Changes_Nothing()
    {
        using var u = new User();
        u.Run("AGVINIT");
        int n = u.Db.Layers.Cast<ObjectId>().Count();
        u.OnDialog(DialogResult.Cancel).Run("AGVINIT");
        u.OnDialog(DialogResult.OK).Run("AGVINIT").Says("새로 만든 항목 0개");
        Assert.Equal(n, u.Db.Layers.Cast<ObjectId>().Count());
    }
}
