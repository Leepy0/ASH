using ASH.Core.Layout;

namespace ASH.Tests.Layout;

public class NextStepsTests
{
    static readonly NextStepFacts Done = new NextStepFacts(Saved: true, HasSettings: true, HasInput: true, ModelBuilt: true, HasTemplate: true, Sent: true);

    static StepStatus Step(ASH.Core.Layout.Layout l, NextStepFacts f, int n) => NextSteps.Steps(l, f)[n - 1];
    static string[] Left(ASH.Core.Layout.Layout l, NextStepFacts f, int n) => Step(l, f, n).Left.Select(s => s.Text).ToArray();

    // one lane, a standby, a load and an unload CP of G1, no junction
    static ASH.Core.Layout.Layout Ready()
    {
        var l = L.Of(L.Line("p1", 0, 0, 20, 0));
        l.Cps.Add(L.Cp("S1", 2, 0, "standby", "G1"));
        l.Cps.Add(L.Cp("L1", 10, 0, "load", "G1"));
        l.Cps.Add(L.Cp("U1", 18, 0, "unload", "G1"));
        return l;
    }

    [Fact]
    public void Everything_There_Marks_All_Seven_Steps_Done_With_Nothing_Left()
    {
        var steps = NextSteps.Steps(Ready(), Done);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, steps.Select(s => s.Step));
        Assert.All(steps, s => { Assert.Equal(StepState.Done, s.State); Assert.Empty(s.Left); });
    }

    [Fact]
    public void Step1_Unsaved_Asks_To_Save_Then_A_Missing_Template_Asks_For_Init()
    {
        var s = Step(Ready(), new NextStepFacts(false, false, false, false), 1);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal("새 도면", s.Summary);
        Assert.Equal(new NextStep("도면 저장", "QSAVE"), s.Left.Single());
        Assert.Equal(new NextStep("양식 초기화", "AGVINIT"), Step(Ready(), Done with { HasTemplate = false }, 1).Left.Single());
    }

    [Fact]
    public void Step2_Needs_One_Path()
    {
        var s = Step(new ASH.Core.Layout.Layout(), Done, 2);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal(new NextStep("경로 없음", "AGVPATH"), s.Left.Single());
        Assert.Equal("경로 1", Step(Ready(), Done, 2).Summary);
    }

    [Fact]
    public void Step3_Needs_Cps_And_Load_And_Unload_In_Every_Group()
    {
        Assert.Equal(StepState.Todo, Step(new ASH.Core.Layout.Layout(), Done, 3).State);
        Assert.Equal(new[] { "CP 없음" }, Left(new ASH.Core.Layout.Layout(), Done, 3));
        var l = L.Of(L.Line("p1", 0, 0, 20, 0));
        l.Cps.Add(L.Cp("T1", 5, 0));                          // traffic CP, no group: belongs to none
        l.Cps.Add(L.Cp("L1", 10, 0, "load", "G1"));           // G1: load, no unload
        l.Cps.Add(L.Cp("U2", 2, 0, "unload", "G2"));          // G2: unload, no load
        var s = Step(l, Done, 3);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal(new[] { "G1 · 대기 CP 없음", "G1 · 언로딩 없음", "G2 · 대기 CP 없음", "G2 · 로딩 없음" }, s.Left.Select(x => x.Text));
        Assert.All(s.Left, x => Assert.Equal("", x.Command)); // nothing to send for a group's missing type
        Assert.Equal("CP 3 · 그룹 2", s.Summary);
    }

    [Fact]
    public void Step3_No_Standby_Is_Said_But_Does_Not_Keep_The_Step_Open()
    {
        var l = Ready();
        l.Cps.RemoveAll(c => c.Type == "standby");             // a cycle group has no standby CP
        var s = Step(l, Done, 3);
        Assert.Equal(StepState.Done, s.State);
        Assert.Equal(new[] { "G1 · 대기 CP 없음" }, s.Left.Select(x => x.Text));
    }

    [Fact]
    public void Step3_Named_Group_Without_Cps_Needs_Load_And_Unload()
    {
        var s = Step(Ready(), Done with { ExtraGroups = new[] { "G1", "G3" } }, 3);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal(new[] { "G3 · 대기 CP 없음", "G3 · 로딩 없음", "G3 · 언로딩 없음" }, s.Left.Select(x => x.Text));
    }

    [Fact]
    public void Step4_Without_Junctions_Is_Done_And_With_One_Needs_A_Block()
    {
        Assert.Equal(StepState.Done, Step(Ready(), Done, 4).State);
        Assert.Equal(StepState.Todo, Step(new ASH.Core.Layout.Layout(), Done, 4).State); // no path: nothing to judge yet
        var l = Ready();
        l.Paths = new List<LayoutPath> { L.Line("a", 0, 0, 10, 0), L.Line("b", 10, 0, 20, 0), L.Line("c", 10, 0, 10, 10) }; // T junction: three path ends meet at (10,0)
        Assert.Equal(StepState.Todo, Step(l, Done, 4).State);
        Assert.Equal(new NextStep("block 없음", "AGVTRAFFIC"), Step(l, Done, 4).Left.Single());
        l.Blocks.Add(L.Block("B1", 9, -1, 11, 1));
        Assert.Equal(StepState.Done, Step(l, Done, 4).State);
        Assert.Equal("block 1 · 교통 CP 0", Step(l, Done, 4).Summary);
    }

    [Fact]
    public void Step5_Errors_Are_A_Problem_Warnings_Are_Not()
    {
        var s = Step(Ready(), Done with { CheckErrors = 2, CheckWarnings = 1 }, 5);
        Assert.Equal(StepState.Problem, s.State);
        Assert.Equal("오류 2 · 경고 1", s.Summary);
        Assert.Equal(new NextStep("오류 2건", "AGVCHECK"), s.Left.Single());
        var w = Step(Ready(), Done with { CheckWarnings = 3 }, 5);
        Assert.Equal(StepState.Done, w.State);
        Assert.Empty(w.Left);
        Assert.Equal("문제 없음", Step(Ready(), Done, 5).Summary);
    }

    [Fact]
    public void Step6_Needs_The_Input_File()
    {
        var s = Step(Ready(), Done with { HasInput = false }, 6);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal(new NextStep("입력 파일 없음", "AGVEXCEL"), s.Left.Single());
        Assert.Equal(StepState.Done, Step(Ready(), Done, 6).State);
        Assert.Equal(StepState.Todo, Step(Ready(), Done with { Saved = false }, 6).State); // no folder, no file
    }

    [Fact]
    public void Step7_Sent_Or_Model_Built_And_Nothing_Changed_Since()
    {
        Assert.Equal(StepState.Done, Step(Ready(), Done with { Sent = false }, 7).State);       // a model counts
        Assert.Equal(StepState.Done, Step(Ready(), Done with { ModelBuilt = false }, 7).State); // a send counts
        var none = Step(Ready(), Done with { Sent = false, ModelBuilt = false }, 7);
        Assert.Equal(StepState.Todo, none.State);
        Assert.Equal(new NextStep("미전송", "AGVSEND"), none.Left.Single());
        var changed = Step(Ready(), Done with { ChangedSinceRun = true }, 7);
        Assert.Equal(StepState.Todo, changed.State);
        Assert.Equal(new NextStep("변경 후 미전송", "AGVSEND"), changed.Left.Single());
    }

    [Fact]
    public void Step1_Template_Without_Settings_Asks_For_The_Settings_Not_A_Reinit()
    {
        Assert.Equal(new NextStep("설정 없음", "AGVSETTINGS"), Step(Ready(), Done with { HasSettings = false }, 1).Left.Single());
        Assert.Equal(new NextStep("양식 초기화", "AGVINIT"), Step(Ready(), Done with { HasSettings = false, HasTemplate = false }, 1).Left.Single());
    }

    [Fact]
    public void Step3_Cps_Without_Any_Group_Are_Not_Done()
    {
        var l = L.Of(L.Line("p1", 0, 0, 20, 0));
        l.Cps.Add(L.Cp("T1", 5, 0));                          // traffic CP only
        var s = Step(l, Done, 3);
        Assert.Equal(StepState.Todo, s.State);
        Assert.Equal(new[] { "그룹 없음" }, s.Left.Select(x => x.Text));
    }

    [Fact]
    public void Changed_Since_The_Run_Counts_Writes_Past_The_Two_Minute_Grace()
    {
        var t = new System.DateTime(2026, 11, 13, 9, 0, 0, System.DateTimeKind.Utc);
        Assert.False(NextSteps.ChangedSince(null, null, t, t));                                  // never sent nor built
        Assert.False(NextSteps.ChangedSince(t, null, t.AddMinutes(2), null));                    // within the grace (AGVMODEL's Excel marks)
        Assert.True(NextSteps.ChangedSince(t, null, t.AddMinutes(2).AddSeconds(1), null));       // drawing saved later
        Assert.True(NextSteps.ChangedSince(null, t, null, t.AddMinutes(5)));                     // input.xlsx edited after the model
        Assert.False(NextSteps.ChangedSince(t, t.AddMinutes(10), t.AddMinutes(5), null));        // the later run counts
        Assert.False(NextSteps.ChangedSince(t, null, null, null));                               // no file times
    }
}
