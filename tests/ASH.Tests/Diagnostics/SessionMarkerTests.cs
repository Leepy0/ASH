using System;
using System.IO;
using ASH.Core.Diagnostics;

namespace ASH.Tests.Diagnostics;

public class SessionMarkerTests
{
    static readonly DateTime T0 = new DateTime(2026, 12, 15, 1, 0, 0, DateTimeKind.Utc);

    static SessionMarker Running => new(1234, T0.AddSeconds(-2), T0, T0.AddMinutes(10), "0.39.1", "plan.dwg", "AGVEXCEL", "엑셀로 읽기", T0.AddMinutes(8), 2);

    [Fact]
    public void Round_trips_through_text()
    {
        var back = SessionMarker.Parse(Running.ToText());
        Assert.Equal(Running, back);
    }

    [Fact]
    public void Junk_is_not_a_marker()
    {
        Assert.Null(SessionMarker.Parse(""));
        Assert.Null(SessionMarker.Parse("Pid\tx\nStarted\t2026-12-15T01:00:00Z"));
        Assert.Null(SessionMarker.Parse("Pid\t5\n"));
    }

    [Fact]
    public void Offers_only_a_dead_recent_run()
    {
        var m = Running;
        Assert.True(m.ShouldOffer(T0.AddMinutes(13), stillRunning: false)); // killed, restarted 3 minutes later
        Assert.False(m.ShouldOffer(T0.AddMinutes(13), stillRunning: true)); // another ZWCAD still open
        Assert.False(m.ShouldOffer(T0.AddMinutes(10) + SessionMarker.RecentWindow + TimeSpan.FromSeconds(1), false)); // next morning
    }

    [Fact]
    public void Summary_and_facts_name_the_running_command()
    {
        var m = Running;
        Assert.Equal("지난번 ZWCAD가 정상적으로 닫히지 않았습니다 (AGVEXCEL 실행 중, 마지막 단계 엑셀로 읽기).", m.Summary());
        var f = m.Facts("0.39.2", "ZWCAD", "PC1");
        Assert.Equal("0.39.1", f.Version); // the dead run's version
        Assert.True(f.Abnormal);
        Assert.Equal(120, f.StepSeconds);
        Assert.Equal("plan.dwg", f.Drawing);
        Assert.Equal("지난번 ZWCAD가 정상적으로 닫히지 않았습니다 (오류 2건 기록).", (m with { Command = "" }).Summary());
    }

    [Fact]
    public void ReadOthers_skips_own_and_removes_junk()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ash-marker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(SessionMarker.PathFor(dir, 1234), Running.ToText());
            File.WriteAllText(SessionMarker.PathFor(dir, 99), (Running with { Pid = 99 }).ToText());
            File.WriteAllText(Path.Combine(dir, "bad.tsv"), "nothing");
            var others = SessionMarker.ReadOthers(dir, ownPid: 99);
            Assert.Single(others);
            Assert.Equal(1234, others[0].Marker.Pid);
            Assert.False(File.Exists(Path.Combine(dir, "bad.tsv")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
