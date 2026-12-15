using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ASH.Core.Diagnostics;

/// <summary>One plugin.log entry: "2026-12-15 20:31:05.123  text", plus the lines under it that carry no time (an exception's stack).</summary>
public sealed record LogEntry(DateTime Time, string Text)
{
    public string FirstLine => Text.Split('\n')[0].TrimEnd('\r');
}

/// <summary>What goes into an issue besides the log. Null or empty fields are left out.</summary>
public sealed record IssueFacts(
    string Version,
    string Cad = "",
    string Pc = "",
    string Drawing = "",
    DateTime? At = null,
    bool Abnormal = false, // the run being reported ended without ZWCAD closing normally (killed, crashed)
    string Command = "", // a command was still running when that run ended: suspected hang
    string Step = "",
    int StepSeconds = 0);

/// <summary>The issue as it is sent: title and body for the new-issue page, and the whole log for the clipboard.</summary>
public sealed record IssueDraft(string Title, string Body, string FullLog);

/// <summary>
/// "이슈 보내기": builds a GitHub new-issue page link prefilled from plugin.log, so a user reports a problem without typing the details.
/// No token: the browser opens github.com/…/issues/new?title=…&amp;body=… (offices block api.github.com but open github.com).
/// A link holds about 8 KB, so the body carries the last error and the last lines; the whole log goes to the clipboard to paste.
/// </summary>
public static class IssueReport
{
    public const string Repo = Update.GitHubManifestCheck.DefaultRepo;

    /// <summary>Longest link we open: GitHub answers 414 past about 8 KB, and some browsers cut earlier.</summary>
    public const int MaxUrl = 7000;

    /// <summary>The clipboard text stays well under GitHub's 65 536-character body limit, with the body above it.</summary>
    public const int MaxFullLog = 50000;

    /// <summary>Lines of recent log in the body (fewer when the link would get too long).</summary>
    public const int RecentLines = 40;

    static readonly Regex Stamp = new Regex(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3})  ", RegexOptions.Compiled);

    // an exception's text ("System.IO.IOException: …"), a "… failed" line, or a Korean "오류" line
    static readonly Regex ErrorText = new Regex(@"(\w+Exception\b|\bfailed\b|오류)", RegexOptions.Compiled);

    /// <summary>Entries in file order. Lines before the first stamp (a cut file) are kept under DateTime.MinValue.</summary>
    public static List<LogEntry> Parse(string text)
    {
        var list = new List<LogEntry>();
        DateTime t = DateTime.MinValue;
        var sb = new StringBuilder();
        bool any = false;
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var m = Stamp.Match(raw);
            if (m.Success)
            {
                if (any) list.Add(new LogEntry(t, sb.ToString().TrimEnd()));
                t = DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                sb.Clear().Append(raw.Substring(m.Length));
                any = true;
            }
            else if (raw.Length > 0)
            {
                if (any) sb.Append('\n');
                sb.Append(raw);
                any = true;
            }
        }
        if (any && sb.Length > 0) list.Add(new LogEntry(t, sb.ToString().TrimEnd()));
        return list;
    }

    /// <summary>The plugin's start line (PluginLog at Initialize).</summary>
    public static bool IsStart(LogEntry e) => e.Text.StartsWith("Initialize ", StringComparison.Ordinal);

    /// <summary>Entries of the latest plugin start, or of the start at or after <paramref name="from"/> up to <paramref name="to"/> (another run's lines in between are kept: ZWCAD can run twice).</summary>
    public static List<LogEntry> Session(IReadOnlyList<LogEntry> all, DateTime? from = null, DateTime? to = null)
    {
        int start = 0;
        if (from is DateTime f)
        {
            // the run's own start line is written a moment after the marker's start time
            start = all.Count;
            for (int i = 0; i < all.Count; i++) if (all[i].Time >= f.AddSeconds(-5)) { start = i; break; }
        }
        else
        {
            for (int i = all.Count - 1; i >= 0; i--) if (IsStart(all[i])) { start = i; break; }
        }
        var r = new List<LogEntry>();
        for (int i = start; i < all.Count; i++)
        {
            if (to is DateTime t && all[i].Time > t) break;
            r.Add(all[i]);
        }
        return r;
    }

    /// <summary>What "이슈 보내기" reports by hand: this run, and the run before it as well when this one logged no error yet (the problem was likely there).</summary>
    public static List<LogEntry> Recent(IReadOnlyList<LogEntry> all)
    {
        var starts = new List<int>();
        for (int i = 0; i < all.Count; i++) if (IsStart(all[i])) starts.Add(i);
        int from = starts.Count > 0 ? starts[starts.Count - 1] : 0;
        var now = all.Skip(from).ToList();
        if (LastError(now) == null && starts.Count > 1) return all.Skip(starts[starts.Count - 2]).ToList();
        return now;
    }

    public static bool IsError(LogEntry e) => ErrorText.IsMatch(e.Text);

    public static LogEntry? LastError(IReadOnlyList<LogEntry> entries)
    {
        for (int i = entries.Count - 1; i >= 0; i--) if (IsError(entries[i])) return entries[i];
        return null;
    }

    /// <summary>Hides the user's profile folder ("C:\Users\kim" → "%USERPROFILE%") wherever it appears.</summary>
    public static string Mask(string text, string? profile)
    {
        if (string.IsNullOrEmpty(profile) || profile!.Length < 4) return text;
        return Regex.Replace(text, Regex.Escape(profile.TrimEnd('\\')), "%USERPROFILE%", RegexOptions.IgnoreCase);
    }

    /// <summary>"멈춤 의심: AGVEXCEL · 마지막 단계 엑셀로 읽기 (95초째)", or "" when no command was left running.</summary>
    public static string HangLine(IssueFacts f)
    {
        if (f.Command.Length == 0) return "";
        var s = "멈춤 의심: " + f.Command;
        if (f.Step.Length > 0) s += " · 마지막 단계 " + f.Step + (f.StepSeconds > 0 ? $" ({f.StepSeconds}초째)" : "");
        return s;
    }

    /// <summary>"[LSH 0.39.1] 엑셀 갱신하다 멈춤". An empty description falls back to the hang, the error or "문제 보고".</summary>
    public static string Title(IssueFacts f, string described, LogEntry? error)
    {
        var d = (described ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (d.Length == 0) d = f.Command.Length > 0 ? f.Command + " 멈춤" : error != null ? Short(error.FirstLine, 80) : f.Abnormal ? "비정상 종료" : "문제 보고";
        return $"[LSH {f.Version}] {Short(d, 120)}";
    }

    /// <summary>The prefilled issue. <paramref name="session"/> = the run being reported (see <see cref="Session"/>); <paramref name="profile"/> is masked everywhere.</summary>
    public static IssueDraft Build(IssueFacts f, string described, IReadOnlyList<LogEntry> session, string? profile = null)
    {
        var error = LastError(session);
        var title = Mask(Title(f, described, error), profile);
        string Body(int recent, int errorLines)
        {
            var b = new StringBuilder();
            b.Append("## 상황\n").Append(string.IsNullOrWhiteSpace(described) ? "(설명 없음)" : described.Trim()).Append("\n\n");
            b.Append("## 환경\n");
            b.Append("- LSH: ").Append(f.Version).Append('\n');
            if (f.Cad.Length > 0) b.Append("- CAD: ").Append(f.Cad).Append('\n');
            if (f.Pc.Length > 0) b.Append("- PC: ").Append(f.Pc).Append('\n');
            if (f.Drawing.Length > 0) b.Append("- 도면: ").Append(f.Drawing).Append('\n');
            if (f.At is DateTime at) b.Append("- 시각: ").Append(at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" (한국)\n");
            if (f.Abnormal) b.Append("- **비정상 종료**: 이 실행은 ZWCAD가 정상적으로 닫히지 않고 끝남 (강제 종료·충돌)\n");
            var hang = HangLine(f);
            if (hang.Length > 0) b.Append("- **").Append(hang).Append("**\n");
            b.Append('\n');
            if (error != null)
            {
                var lines = error.Text.Split('\n');
                var shown = lines.Take(errorLines).Select(l => Short(l.TrimEnd('\r'), 300)).ToList();
                if (lines.Length > shown.Count) shown.Add($"… ({lines.Length - shown.Count}줄 생략, 전체 로그에 있음)");
                b.Append("## 마지막 오류 (").Append(Clock(error.Time)).Append(")\n```text\n").Append(string.Join("\n", shown)).Append("\n```\n\n");
            }
            var tail = session.Skip(Math.Max(0, session.Count - recent)).Select(e => Clock(e.Time) + "  " + Short(e.FirstLine, 200)).ToList();
            if (tail.Count > 0) b.Append("## 최근 로그 (마지막 ").Append(tail.Count).Append("줄)\n```text\n").Append(string.Join("\n", tail)).Append("\n```\n\n");
            b.Append("<!-- 전체 로그가 클립보드에 있습니다. 이 줄 아래에 붙여 넣기(Ctrl+V) -->\n");
            return Mask(b.ToString(), profile);
        }

        // shrink until the link fits: fewer recent lines first, then a shorter stack
        int r = RecentLines, el = 60;
        var body = Body(r, el);
        while (Url(title, body).Length > MaxUrl && (r > 0 || el > 3))
        {
            if (r > 10) r -= 5;
            else if (el > 12) el -= 8;
            else if (r > 0) r -= 2;
            else el -= 3;
            body = Body(Math.Max(0, r), Math.Max(3, el));
        }
        return new IssueDraft(title, body, Mask(FullLog(session), profile));
    }

    /// <summary>The run's whole log, folded so it does not fill the issue page; the newest part when it is too long.</summary>
    public static string FullLog(IReadOnlyList<LogEntry> session)
    {
        var text = string.Join("\n", session.Select(e => (e.Time == DateTime.MinValue ? "" : e.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  ") + e.Text));
        if (text.Length > MaxFullLog) text = "…(앞부분 생략)\n" + text.Substring(text.Length - MaxFullLog);
        return "<details><summary>전체 로그 (plugin.log, " + session.Count + "건)</summary>\n\n```text\n" + text.Replace("```", "'''") + "\n```\n</details>\n";
    }

    /// <summary>The new-issue page with title and body filled in.</summary>
    public static string Url(string title, string body) =>
        Repo + "/issues/new?labels=bug&title=" + Uri.EscapeDataString(title) + "&body=" + Uri.EscapeDataString(body);

    static string Clock(DateTime t) => t == DateTime.MinValue ? "--:--:--" : t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    static string Short(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";
}
