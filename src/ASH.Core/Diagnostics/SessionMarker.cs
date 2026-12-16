using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ASH.Core.Diagnostics;

/// <summary>
/// One running ZWCAD with the plugin: %APPDATA%\ASH\sessions\&lt;pid&gt;.tsv, "key\tvalue" lines. Written at start, on every command start/end and
/// step, and every 30 s from a background timer (<see cref="Alive"/>, which keeps beating while the main thread hangs); deleted when ZWCAD closes normally.
/// A file whose process is gone was left by a run that was killed or crashed: the next start offers to report it (<see cref="ShouldOffer"/>).
/// Times are UTC.
/// </summary>
public sealed record SessionMarker(
    int Pid,
    DateTime ProcessStart,
    DateTime Started,
    DateTime Alive,
    string Version = "",
    string Drawing = "",
    string Command = "",
    string Step = "",
    DateTime? StepSince = null,
    int Errors = 0)
{
    public const string Folder = "sessions";

    /// <summary>How soon after the old run ended the new one must start for the question: "강제 종료하고 몇 분 만에 다시 실행".</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(30);

    public static string DirIn(string appData) => Path.Combine(ASH.Core.Settings.AppFolders.UserDir(appData), Folder);

    public static string PathFor(string dir, int pid) => Path.Combine(dir, pid.ToString(CultureInfo.InvariantCulture) + ".tsv");

    public string ToText()
    {
        var sb = new StringBuilder();
        void Line(string k, string v) => sb.Append(k).Append('\t').Append(v.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
        Line(nameof(Pid), Pid.ToString(CultureInfo.InvariantCulture));
        Line(nameof(ProcessStart), Iso(ProcessStart));
        Line(nameof(Started), Iso(Started));
        Line(nameof(Alive), Iso(Alive));
        Line(nameof(Version), Version);
        Line(nameof(Drawing), Drawing);
        Line(nameof(Command), Command);
        Line(nameof(Step), Step);
        Line(nameof(StepSince), StepSince is DateTime s ? Iso(s) : "");
        Line(nameof(Errors), Errors.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>Null for text that is not a marker (no pid or no start time).</summary>
    public static SessionMarker? Parse(string text)
    {
        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            int tab = line.IndexOf('\t');
            if (tab > 0) kv[line.Substring(0, tab)] = line.Substring(tab + 1);
        }
        string S(string k) => kv.TryGetValue(k, out var v) ? v : "";
        if (!int.TryParse(S(nameof(Pid)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0) return null;
        var started = Time(S(nameof(Started)));
        if (started == null) return null;
        int.TryParse(S(nameof(Errors)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var errors);
        return new SessionMarker(pid, Time(S(nameof(ProcessStart))) ?? DateTime.MinValue, started.Value, Time(S(nameof(Alive))) ?? started.Value,
            S(nameof(Version)), S(nameof(Drawing)), S(nameof(Command)), S(nameof(Step)), Time(S(nameof(StepSince))), Math.Max(0, errors));
    }

    /// <summary>
    /// A marker left by a run that did not close normally, recent enough to ask about. <paramref name="stillRunning"/> = a process with the marker's
    /// pid and start time exists (another ZWCAD still open, not a dead run).
    /// </summary>
    public bool ShouldOffer(DateTime nowUtc, bool stillRunning) => !stillRunning && nowUtc - Alive <= RecentWindow && nowUtc >= Alive.AddMinutes(-5);

    /// <summary>What the next start says about this run: "지난번 LSH 실행이 비정상 종료됐습니다 (AGVEXCEL 실행 중, 마지막 단계 엑셀로 읽기)".</summary>
    public string Summary()
    {
        var s = "지난번 ZWCAD가 정상적으로 닫히지 않았습니다";
        if (Command.Length > 0) s += $" ({Command} 실행 중" + (Step.Length > 0 ? ", 마지막 단계 " + Step : "") + ")";
        else if (Errors > 0) s += $" (오류 {Errors}건 기록)";
        return s + ".";
    }

    /// <summary>The facts for the issue about this (dead) run.</summary>
    public IssueFacts Facts(string version, string cad, string pc) => new IssueFacts(
        Version.Length > 0 ? Version : version, cad, pc, Drawing, SeoulTime.FromUtc(Alive), Abnormal: true, Command: Command, Step: Step,
        StepSeconds: StepSince is DateTime s && Command.Length > 0 ? (int)Math.Max(0, (Alive - s).TotalSeconds) : 0);

    /// <summary>Every readable marker in <paramref name="dir"/> except this process's own. Unreadable files are skipped.</summary>
    public static List<(string Path, SessionMarker Marker)> ReadOthers(string dir, int ownPid)
    {
        var r = new List<(string, SessionMarker)>();
        if (!Directory.Exists(dir)) return r;
        foreach (var f in Directory.GetFiles(dir, "*.tsv"))
        {
            try
            {
                var m = Parse(File.ReadAllText(f));
                if (m != null && m.Pid != ownPid) r.Add((f, m));
                else if (m == null) File.Delete(f); // junk
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
        return r.OrderByDescending(x => x.Item2.Alive).ToList();
    }

    static string Iso(DateTime utc) => utc == DateTime.MinValue ? "" : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    static DateTime? Time(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null;
}
