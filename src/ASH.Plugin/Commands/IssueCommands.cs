using System;
using System.Diagnostics;
using ASH.Core;
using ASH.Core.Diagnostics;
using ASH.Plugin.Diagnostics;
using ASH.Plugin.Ui;
using ASH.Plugin.Update;
using ZwSoft.ZwCAD.Runtime;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(ASH.Plugin.Commands.IssueCommands))]

namespace ASH.Plugin.Commands;

/// <summary>
/// "이슈 보내기" (AGVISSUE, the palette's bug icon, an error window's button, the question after a killed run): GitHub's new-issue page filled in
/// from plugin.log (see <see cref="IssueReport"/>). Never throws.
/// </summary>
public sealed class IssueCommands
{
    [CommandMethod("AGVISSUE")]
    public void AgvIssue()
    {
        try { Show(Facts(), IssueReport.Recent(IssueReport.Parse(PluginLog.ReadAll())), ""); }
        catch (System.Exception ex) { PluginLog.Write("AGVISSUE failed", ex); Say("AGVISSUE 오류: " + ex.Message); }
    }

    /// <summary>A command's catch-all: the error in a window with "이슈로 보내기". The caller has logged it already.</summary>
    internal static void OfferError(string cmd, System.Exception ex)
    {
        try
        {
            using var d = new ErrorDialog($"{cmd} 오류", $"{PaletteStatus.NameOf(cmd)} 중 오류가 났습니다.\n{ex.GetType().Name}: {First(ex.Message)}",
                "이슈로 보내면 오류 내용과 최근 로그가 채워진 GitHub 이슈 화면이 열립니다.");
            if (Application.ShowModalDialog(d) != System.Windows.Forms.DialogResult.OK || !d.Report) return;
            Show(Facts(), IssueReport.Session(IssueReport.Parse(PluginLog.ReadAll())), "");
        }
        catch (System.Exception e) { PluginLog.Write("issue offer", e); }
    }

    /// <summary>Once, when ZWCAD is idle after start: the last run was killed or crashed a few minutes ago, so ask whether to report it.</summary>
    internal static void OfferLeftover()
    {
        var m = SessionWatch.TakeLeftover();
        if (m == null) return;
        try
        {
            using var d = new ErrorDialog("LSH 지난 실행", m.Summary(), "이슈로 보내면 그 실행의 로그가 채워진 GitHub 이슈 화면이 열립니다.");
            if (Application.ShowModalDialog(d) != System.Windows.Forms.DialogResult.OK || !d.Report) { PluginLog.Write("지난 실행 이슈 보내기: 안 함"); return; }
            var all = IssueReport.Parse(PluginLog.ReadAll());
            var run = IssueReport.Session(all, SeoulTime.FromUtc(m.Started), SeoulTime.FromUtc(m.Alive).AddMinutes(1));
            Show(m.Facts(Version(), Cad(), Environment.MachineName), run, m.Summary());
        }
        catch (System.Exception e) { PluginLog.Write("issue leftover", e); }
    }

    static void Show(IssueFacts facts, System.Collections.Generic.IReadOnlyList<LogEntry> run, string intro)
    {
        using var d = new IssueDialog(facts, run, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), intro);
        if (Application.ShowModalDialog(d) == System.Windows.Forms.DialogResult.OK && d.Opened)
        {
            PluginLog.Write("이슈 보내기: 브라우저로 열었음");
            Say("이슈 보내기: 브라우저에 GitHub 새 이슈 화면을 열었습니다. 본문 맨 아래에 Ctrl+V(전체 로그) 후 'Submit new issue'를 누르세요.");
        }
    }

    static IssueFacts Facts()
    {
        string drawing = "";
        try { var doc = Application.DocumentManager.MdiActiveDocument; if (doc != null) drawing = System.IO.Path.GetFileName(doc.Name); } catch (System.Exception) { }
        return new IssueFacts(Version(), Cad(), Environment.MachineName, drawing, SeoulTime.Now);
    }

    /// <summary>"ZWCAD 2026 26.0.x" from the running exe; "" when it cannot be read.</summary>
    static string Cad()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            var v = p.MainModule?.FileVersionInfo;
            if (v == null) return "";
            var name = string.IsNullOrWhiteSpace(v.ProductName) ? System.IO.Path.GetFileNameWithoutExtension(v.FileName) : v.ProductName.Trim();
            return (name + " " + (v.ProductVersion ?? "").Trim()).Trim();
        }
        catch (System.Exception) { return ""; }
    }

    /// <summary>"0.39.1" (build metadata such as +sha dropped).</summary>
    internal static string Version() => UpdateNotifier.CurrentVersion.Split('+')[0];

    static string First(string s) { var l = (s ?? "").Split('\n')[0].Trim(); return l.Length > 200 ? l.Substring(0, 199) + "…" : l; }

    static void Say(string text)
    {
        try { Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + text); } catch (System.Exception) { }
        PaletteStatus.Set(text);
    }
}
