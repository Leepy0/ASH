using System;
using System.Linq;
using ASH.Core.Diagnostics;

namespace ASH.Tests.Diagnostics;

public class IssueReportTests
{
    const string Log =
        "2026-12-15 09:00:00.000  Initialize C:\\Users\\kim\\AppData\\Roaming\\ASH\\ASH.Plugin.dll (LSH 0.39.0)\n" +
        "2026-12-15 09:00:01.000  명령 시작 AGVPATH\n" +
        "2026-12-15 09:00:02.000  ExcelCom: Excel (pid 12) did not exit after Quit, ended it\n" +
        "2026-12-15 09:00:03.000  명령 끝 AGVPATH\n" +
        "2026-12-15 10:00:00.000  Initialize C:\\Users\\kim\\AppData\\Roaming\\ASH\\ASH.Plugin.dll (LSH 0.39.1)\n" +
        "2026-12-15 10:00:01.000  명령 시작 AGVEXCEL\n" +
        "2026-12-15 10:00:02.000  시간 AGVEXCEL 엑셀로 읽기: 1200 ms\n" +
        "2026-12-15 10:00:03.000  AGVEXCEL failed: System.IO.FileLoadException: Could not load file or assembly 'System.Memory'\n" +
        "   at ASH.Plugin.ExcelCom.Open(String path)\n" +
        "   at C:\\Users\\kim\\src\\x.cs:line 5\n" +
        "2026-12-15 10:00:04.000  명령 끝 AGVEXCEL\n";

    static readonly IssueFacts Facts = new("0.39.1", "ZWCAD 2026", "DESKTOP-1", "plan.dwg", new DateTime(2026, 12, 15, 10, 5, 0));

    [Fact]
    public void Parse_keeps_stack_lines_with_their_entry()
    {
        var e = IssueReport.Parse(Log);
        Assert.Equal(9, e.Count);
        var err = e[7];
        Assert.StartsWith("AGVEXCEL failed: System.IO.FileLoadException", err.Text);
        Assert.Equal(3, err.Text.Split('\n').Length);
        Assert.Equal(new DateTime(2026, 12, 15, 10, 0, 3), err.Time);
    }

    [Fact]
    public void Parse_survives_a_cut_file_and_crlf()
    {
        var e = IssueReport.Parse("   at Foo()\r\n2026-12-15 10:00:00.000  hello\r\n");
        Assert.Equal(2, e.Count);
        Assert.Equal(DateTime.MinValue, e[0].Time);
        Assert.Equal("hello", e[1].Text);
    }

    [Fact]
    public void Session_is_the_latest_start_and_last_error_is_found()
    {
        var s = IssueReport.Session(IssueReport.Parse(Log));
        Assert.Equal(5, s.Count);
        Assert.Contains("FileLoadException", IssueReport.LastError(s)!.Text);
    }

    [Fact]
    public void Session_by_time_range_picks_an_older_run()
    {
        var all = IssueReport.Parse(Log);
        var s = IssueReport.Session(all, new DateTime(2026, 12, 15, 9, 0, 0), new DateTime(2026, 12, 15, 9, 30, 0));
        Assert.Equal(4, s.Count);
        Assert.Contains("did not exit", s[2].Text);
    }

    [Fact]
    public void Recent_adds_the_previous_run_when_this_one_has_no_error()
    {
        var clean = Log + "2026-12-15 11:00:00.000  Initialize x (LSH 0.39.1)\n2026-12-15 11:00:01.000  명령 시작 AGVPATH\n";
        var r = IssueReport.Recent(IssueReport.Parse(clean));
        Assert.Contains(r, e => e.Text.Contains("FileLoadException"));
        Assert.Equal(7, r.Count);
        Assert.Equal(5, IssueReport.Recent(IssueReport.Parse(Log)).Count); // this run has its own error
    }

    [Fact]
    public void Build_fills_title_environment_error_and_masks_the_profile()
    {
        var d = IssueReport.Build(Facts, "엑셀 갱신하다 오류", IssueReport.Session(IssueReport.Parse(Log)), @"C:\Users\kim");
        Assert.Equal("[LSH 0.39.1] 엑셀 갱신하다 오류", d.Title);
        Assert.Contains("- LSH: 0.39.1", d.Body);
        Assert.Contains("- PC: DESKTOP-1", d.Body);
        Assert.Contains("- 도면: plan.dwg", d.Body);
        Assert.Contains("## 마지막 오류 (10:00:03)", d.Body);
        Assert.Contains("FileLoadException", d.Body);
        Assert.Contains("10:00:02  시간 AGVEXCEL 엑셀로 읽기: 1200 ms", d.Body);
        Assert.DoesNotContain(@"C:\Users\kim", d.Body);
        Assert.DoesNotContain(@"c:\users\kim", d.FullLog.ToLowerInvariant());
        Assert.Contains("%USERPROFILE%", d.FullLog);
        Assert.StartsWith("<details>", d.FullLog);
    }

    [Fact]
    public void Left_out_pc_and_drawing_are_not_in_the_body()
    {
        var d = IssueReport.Build(Facts with { Pc = "", Drawing = "" }, "x", IssueReport.Session(IssueReport.Parse(Log)));
        Assert.DoesNotContain("DESKTOP-1", d.Body);
        Assert.DoesNotContain("plan.dwg", d.Body);
    }

    [Fact]
    public void Empty_description_falls_back_to_hang_then_error()
    {
        var s = IssueReport.Session(IssueReport.Parse(Log));
        Assert.Equal("[LSH 0.39.1] AGVEXCEL 멈춤", IssueReport.Title(Facts with { Command = "AGVEXCEL" }, " ", IssueReport.LastError(s)));
        Assert.StartsWith("[LSH 0.39.1] AGVEXCEL failed: System.IO.FileLoadException", IssueReport.Title(Facts, "", IssueReport.LastError(s)));
        Assert.Equal("[LSH 0.39.1] 문제 보고", IssueReport.Title(Facts, "", null));
    }

    [Fact]
    public void Hang_and_abnormal_end_are_marked()
    {
        var f = Facts with { Abnormal = true, Command = "AGVEXCEL", Step = "엑셀로 읽기", StepSeconds = 95 };
        Assert.Equal("멈춤 의심: AGVEXCEL · 마지막 단계 엑셀로 읽기 (95초째)", IssueReport.HangLine(f));
        var d = IssueReport.Build(f, "멈춤", IssueReport.Session(IssueReport.Parse(Log)));
        Assert.Contains("**비정상 종료**", d.Body);
        Assert.Contains("**멈춤 의심: AGVEXCEL", d.Body);
    }

    [Fact]
    public void A_long_log_still_fits_in_the_link()
    {
        var sb = new System.Text.StringBuilder("2026-12-15 10:00:00.000  Initialize x\n");
        for (int i = 0; i < 500; i++) sb.Append($"2026-12-15 10:{i / 60 % 60:00}:{i % 60:00}.000  시간 AGVEXCEL 엑셀 시트 갱신 단계 번호 {i}: {i} ms 한글이 길게 들어간 줄입니다\n");
        sb.Append("2026-12-15 11:00:00.000  AGVEXCEL failed: System.InvalidOperationException: 실패\n");
        for (int i = 0; i < 200; i++) sb.Append($"   at ASH.Plugin.Some.Long.Namespace.Method{i}(String argument, Int32 other) in 경로\\파일{i}.cs:line {i}\n");
        var d = IssueReport.Build(Facts, "긴 로그", IssueReport.Session(IssueReport.Parse(sb.ToString())));
        Assert.True(IssueReport.Url(d.Title, d.Body).Length <= IssueReport.MaxUrl);
        Assert.Contains("InvalidOperationException", d.Body);
        Assert.Contains("줄 생략", d.Body);
        Assert.Contains("단계 번호 499", d.FullLog);
    }

    [Fact]
    public void Url_points_at_the_new_issue_page()
    {
        var u = IssueReport.Url("[LSH 0.39.1] 멈춤 & 오류", "본문");
        Assert.StartsWith("https://github.com/Leepy0/ASH/issues/new?labels=bug&title=", u);
        Assert.DoesNotContain("& 오류", u);
        Assert.Equal("[LSH 0.39.1] 멈춤 & 오류", Uri.UnescapeDataString(u.Split(new[] { "title=" }, StringSplitOptions.None)[1].Split('&')[0]));
    }

    [Fact]
    public void Full_log_is_capped()
    {
        var big = string.Concat(Enumerable.Range(0, 3000).Select(i => $"2026-12-15 10:00:00.000  줄 {i} " + new string('x', 30) + "\n"));
        var full = IssueReport.FullLog(IssueReport.Parse(big));
        Assert.True(full.Length < IssueReport.MaxFullLog + 500);
        Assert.Contains("앞부분 생략", full);
        Assert.Contains("줄 2999", full);
    }
}
