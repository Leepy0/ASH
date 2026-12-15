using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ASH.Core.Layout;
using ASH.Core.Traffic;

namespace ASH.Plugin.Ui;

/// <summary>Command results for the palette status line. No-op until a palette exists.</summary>
public static class PaletteStatus
{
    internal static Action<string>? Line;
    /// <summary>The check's errors and warnings (validation chip).</summary>
    internal static Action<int, int>? Check;
    /// <summary>A palette or ribbon click was refused: another command waits for input.</summary>
    internal static Action? Busy;

    internal static Action<IReadOnlyList<FindingRow>>? Findings;
    internal static Action<IReadOnlyList<FoundObject>>? Objects;
    internal static Action<IReadOnlyList<CpGroupInfo>>? Groups;

    // "숨긴 그룹 N개" stays in front of every status text while the drawing has hidden CPs (set from the group list after each ASH command)
    private static string _hidden = "";

    // dot on the palette's notice button while unseen notices exist (set by the startup check / AGVNOTICE; a palette built later reads it)
    internal static Action<bool>? NoticeMark;
    internal static bool NoticeUnseen { get; private set; }
    public static void SetNoticeUnseen(bool on) { NoticeUnseen = on; NoticeMark?.Invoke(on); }

    public static void SetFindings(IReadOnlyList<FindingRow> rows) => Findings?.Invoke(rows);
    public static void SetObjects(IReadOnlyList<FoundObject> items) => Objects?.Invoke(items);

    /// <summary>True once a palette listens, so the commands skip the scan of the drawing when nobody shows it.</summary>
    internal static bool WantsGroups => Groups != null;

    public static void SetGroups(IReadOnlyList<CpGroupInfo> groups)
    {
        int n = CpGroupView.HiddenGroups(groups);
        _hidden = n > 0 ? $"숨긴 그룹 {n}개 · " : "";
        Groups?.Invoke(groups);
    }

    public static void Set(string text)
    {
        _running = null;
        Line?.Invoke(_hidden + Words(text));
    }

    // done in a blink and say nothing themselves: the line keeps what it showed (e.g. the finder's count while 이동 jumps between rows)
    private static readonly HashSet<string> Quiet = new HashSet<string> { "AGVGOTO", "AGVCAUSEGO", "AGVPALETTE", "AGVRIBBON" };

    // the command whose "실행 중" the status line shows until the command sets its own result
    private static string? _running;

    /// <summary>A palette/ribbon click sent <paramref name="cmd"/>, or a typed ASH command starts: the status line says so at once (0.3 s rule), before the
    /// command reads anything. Main thread.</summary>
    internal static void Started(string cmd)
    {
        var c = cmd.Split(' ')[0].ToUpperInvariant();
        if (_running == c || Quiet.Contains(c)) return;
        _running = c;
        Line?.Invoke(_hidden + NameOf(c) + " 실행 중…");
    }

    /// <summary>The command ended without a result of its own (a dialog, a cancelled prompt): the "실행 중" line must not stay. how = 완료, 취소, 실패.</summary>
    internal static void Ended(string cmd, string how)
    {
        var c = cmd.ToUpperInvariant();
        if (_running != c) return;
        _running = null;
        Line?.Invoke(_hidden + NameOf(c) + " " + how);
    }

    /// <summary>Raised when the palette must forget the last drawing's lists and counts (another drawing became active, or none is open).</summary>
    internal static event Action? Cleared;
    internal static void Clear() => Cleared?.Invoke();

    // names the status line uses for commands the palette and ribbon have no button for, or several buttons share
    private static readonly Dictionary<string, string> Extra = new Dictionary<string, string>
    {
        ["AGVFIND"] = "찾기", ["AGVROUTE"] = "루트", ["AGVCPVIEW"] = "그룹 보기", ["AGVEXPORT"] = "내보내기", ["AGVGOTO"] = "이동", ["AGVCAUSEGO"] = "원인 이동",
        ["AGVLITESTAT"] = "경량화 통계", ["AGVSUPPLY"] = "공급 설정", ["AGVPBRUSH"] = "종류 붓", ["AGV3DLINE"] = "3D 선", ["AGVSETTINGS"] = "설정",
    };
    private static Dictionary<string, string>? _names;

    /// <summary>The Korean name of a command for the status line (설계 §5): the palette button's name, else <see cref="Extra"/>, else the command itself.</summary>
    internal static string NameOf(string cmd)
    {
        _names ??= CommandTable.All.Where(c => c.Cmd.Length > 0).GroupBy(c => c.Cmd.Split(' ')[0]).ToDictionary(g => g.Key, g => g.First().Text);
        return Extra.TryGetValue(cmd, out var n) || _names.TryGetValue(cmd, out n) ? n : cmd;
    }

    /// <summary>Status text without command names (design 2026-11-13 T7): a leading "AGVXXX" becomes its Korean name, "(AGVXXX)" goes, an inline "AGVXXX로" becomes
    /// "'이름'(으)로". The command line keeps its own wording.</summary>
    internal static string Words(string text)
    {
        var t = Regex.Replace(text, @"\s*\(AGV[A-Z0-9]+\)", "");
        t = Regex.Replace(t, @"^AGV[A-Z0-9]+", m => NameOf(m.Value));
        return Regex.Replace(t, @"AGV[A-Z0-9]+(로)?", m =>
        {
            var name = NameOf(m.Value.EndsWith("로") ? m.Value.Substring(0, m.Value.Length - 1) : m.Value);
            if (!m.Value.EndsWith("로")) return "'" + name + "'";
            char last = name[name.Length - 1];
            int jong = last >= '가' && last <= '힣' ? (last - '가') % 28 : 0;
            return "'" + name + "'" + (jong == 0 || jong == 8 ? "로" : "으로"); // no final consonant or ㄹ: 로
        });
    }
    public static void SetCheck(int errors, int warnings = 0)
    {
        Check?.Invoke(errors, warnings);
        NextStepsPanel.Recheck(errors, warnings);
    }

    /// <summary>True once the finder showed its list, so the idle refresh after a command fills it again.</summary>
    internal static bool WantsObjects;
}
