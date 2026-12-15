using ASH.Core.Layout;

namespace ASH.Tests.Layout;

public class WorkGroupsTests
{
    static StepStatus S(int step, params NextStep[] left) => new StepStatus(step, left.Length == 0 ? StepState.Done : StepState.Todo, "", left);

    [Fact]
    public void Path_Cp_Traffic_And_3D_Share_The_Layout_Group()
    {
        Assert.Equal(WorkGroups.Prep, WorkGroups.Of(1));
        foreach (var n in new[] { 2, 3, 4, 8 }) Assert.Equal(WorkGroups.Layout, WorkGroups.Of(n));
        foreach (var n in new[] { 5, 6, 7 }) Assert.Equal(WorkGroups.Run, WorkGroups.Of(n));
        Assert.Equal(WorkGroups.Prep, WorkGroups.Of(42));
    }

    [Fact]
    public void Every_Step_Is_In_Exactly_One_Group()
    {
        var all = WorkGroups.Steps.SelectMany(g => g).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }, all);
        Assert.Equal(WorkGroups.Steps.Length, WorkGroups.Names.Length);
    }

    [Fact]
    public void First_Left_Follows_Screen_Order_And_Prefers_A_Runnable_Item()
    {
        var steps = new[]
        {
            S(1),
            S(2),
            S(3, new NextStep("G1 · 대기 CP 없음"), new NextStep("G1 · 언로딩 없음")),
            S(4, new NextStep("block 없음", "AGVTRAFFIC")),
            S(5), S(6, new NextStep("입력 파일 없음", "AGVEXCEL")), S(7, new NextStep("미전송", "AGVSEND")),
        };
        var first = WorkGroups.FirstLeft(steps, WorkGroups.Layout);
        Assert.NotNull(first);
        Assert.Equal(4, first!.Value.Step);
        Assert.Equal("AGVTRAFFIC", first.Value.Item.Command);
        Assert.Equal(3, WorkGroups.LeftCount(steps, WorkGroups.Layout));

        Assert.Equal("AGVEXCEL", WorkGroups.FirstLeft(steps, WorkGroups.Run)!.Value.Item.Command);
        Assert.Null(WorkGroups.FirstLeft(steps, WorkGroups.Prep));
        Assert.Equal(0, WorkGroups.LeftCount(steps, WorkGroups.Prep));
    }

    [Fact]
    public void Without_A_Runnable_Item_The_First_One_Is_Still_Shown()
    {
        var steps = new[] { S(3, new NextStep("그룹 없음"), new NextStep("G1 · 로딩 없음")) };
        var first = WorkGroups.FirstLeft(steps, WorkGroups.Layout);
        Assert.Equal("그룹 없음", first!.Value.Item.Text);
        Assert.Null(WorkGroups.FirstLeft(steps, 7));
    }
}
