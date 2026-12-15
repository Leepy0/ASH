using System;
using System.Linq;

namespace ASH.Plugin.Ui;

public enum CmdRole { Primary, Secondary, Menu }

/// <summary>One command as the palette and the ribbon show it (design 2026-11-13 §2). Step 1..7, <see cref="CommandTable.Step3D"/> = 3D.
/// Menu items carry the name of their menu button (<see cref="Menu"/>) and a separator line above them (<see cref="Separator"/>).
/// <see cref="Run"/> replaces a plain send for the few that hand state over first; <see cref="Checked"/> makes a check item (상세 모드).</summary>
public sealed class CmdItem(int step, string text, GlyphKind glyph, string cmd, CmdRole role, string menu = "", bool separator = false)
{
    public int Step { get; } = step;
    public string Text { get; } = text;
    public GlyphKind Glyph { get; } = glyph;
    public string Cmd { get; } = cmd;
    public CmdRole Role { get; } = role;
    public string Menu { get; } = menu;
    public bool Separator { get; } = separator;
    public Func<bool>? Run { get; set; }
    public Func<bool>? Checked { get; set; }

    /// <summary>What a click does; false = nothing was sent (another command is running).</summary>
    public bool Execute() => Run?.Invoke() ?? AgvPalette.Send(Cmd);

    public string Tip => Cmd.Length > 0 ? $"{Text} ({Cmd.Split(' ')[0]})" : Text;
}

/// <summary>Every palette/ribbon command in step order. The palette and the ribbon (RibbonPlan) build their buttons from it.</summary>
public static class CommandTable
{
    public const int Step3D = 8;
    /// <summary>The ribbon's own ASH panel (the palette shows these in its header and list tabs instead).</summary>
    public const int StepAsh = 9;

    /// <summary>Step names by step number - 1 (index 7 = 3D).</summary>
    public static readonly string[] StepNames = { "준비", "경로", "CP", "교통제어", "검증", "입력", "실행", "3D" };

    /// <summary>CP 배치 and 3D 배치 run with the type/kind the palette and the ribbon share (CpSettings, Line3dSettings).</summary>
    public static readonly CmdItem[] All =
    {
        new(1, "양식 초기화", GlyphKind.Template, "AGVINIT", CmdRole.Primary),
        new(1, "설정", GlyphKind.Settings, "AGVSETTINGS", CmdRole.Secondary) { Run = () => { Commands.ExportCommands.OpenSettings(); return true; } },
        new(1, "서버 설정", GlyphKind.Server, "AGVSERVER", CmdRole.Secondary),
        new(1, "도면 경량화", GlyphKind.Lite, "AGVLITE", CmdRole.Secondary),
        new(1, "경량화 조정", GlyphKind.LiteAdjust, "AGVLITEX", CmdRole.Secondary),
        new(1, "레이어 색상", GlyphKind.LayerColor, "AGVLAYERCOLOR", CmdRole.Secondary), // the command shows the dialog and recolours the drawing
        new(1, "리본 탭", GlyphKind.Ribbon, "AGVRIBBON", CmdRole.Secondary),

        new(2, "경로 그리기", GlyphKind.Path, "AGVPATH", CmdRole.Primary),
        new(2, "경로 정리", GlyphKind.Tidy, "AGVTIDY", CmdRole.Secondary),
        new(2, "방향 반전", GlyphKind.Reverse, "AGVREVERSE", CmdRole.Secondary),
        new(2, "평행 복제", GlyphKind.Offset, "AGVOFFSET", CmdRole.Secondary),
        new(2, "흐름 보기", GlyphKind.Flow, "AGVFLOW", CmdRole.Secondary),
        new(2, "끝 연결", GlyphKind.Connect, "AGVCONNECT", CmdRole.Menu, "편집"),
        new(2, "경로 잇기", GlyphKind.Join, "AGVJOIN", CmdRole.Menu, "편집"),
        new(2, "필렛", GlyphKind.Fillet, "AGVFILLET", CmdRole.Menu, "편집"),
        new(2, "교차 분할", GlyphKind.Split, "AGVSPLIT", CmdRole.Menu, "편집"),
        new(2, "선→경로 변환", GlyphKind.Convert, "AGVCONVERT", CmdRole.Menu, "편집", separator: true),
        new(2, "배열 복제", GlyphKind.Array, "AGVARRAY", CmdRole.Menu, "편집"),
        new(2, "방향표 크기", GlyphKind.ArrowSize, "AGVARROW", CmdRole.Menu, "편집", separator: true),
        new(2, "방향표 전체 갱신", GlyphKind.ArrowSize, "AGVARROWALL", CmdRole.Menu, "편집"),
        new(2, "종류 변경", GlyphKind.PathType, "AGVPTYPE", CmdRole.Menu, "종류"),
        // type brush: the type goes to AGVPBRUSH as its keyword answer (O/T/S/C)
        new(2, "붓 · 단방향", GlyphKind.Brush, "AGVPBRUSH O", CmdRole.Menu, "종류", separator: true),
        new(2, "붓 · 양방향", GlyphKind.Brush, "AGVPBRUSH T", CmdRole.Menu, "종류"),
        new(2, "붓 · 지선", GlyphKind.Brush, "AGVPBRUSH S", CmdRole.Menu, "종류"),
        new(2, "붓 · 크랩", GlyphKind.Brush, "AGVPBRUSH C", CmdRole.Menu, "종류"),

        new(3, "CP 배치", GlyphKind.Cp, "AGVCP", CmdRole.Primary) { Run = () => CpSettings.Current.Place(CpSettings.Current.Type) },
        // standby → load → unload → rtnload → rtnunload → finish in one go; takes the GROUP, leaves the type cells' state alone
        new(3, "순서 배치", GlyphKind.CpRoute, "AGVCPROUTE", CmdRole.Secondary),
        new(3, "선택 CP 편집", GlyphKind.CpEdit, "AGVCPEDIT", CmdRole.Menu, "편집"),
        new(3, "번호 다시 매기기", GlyphKind.Renumber, "AGVCPRENUM", CmdRole.Menu, "편집"),
        new(3, "경로 따라 이동", GlyphKind.CpMove, "AGVCPMOVE", CmdRole.Menu, "편집"),
        new(3, "상세 모드", GlyphKind.Detail, "", CmdRole.Menu, "편집", separator: true)
        {
            Run = () => { CpSettings.Current.DetailedMode = !CpSettings.Current.DetailedMode; return true; },
            Checked = () => CpSettings.Current.DetailedMode,
        },

        new(4, "교통제어 자동 생성", GlyphKind.Traffic, "AGVTRAFFIC", CmdRole.Primary),
        new(4, "block 자동 생성", GlyphKind.Block, "AGVBLOCKAUTO", CmdRole.Secondary),
        // two corners -> a tagged block (next B### name, CAP 1) at once, repeated until Enter
        new(4, "block 그리기", GlyphKind.BlockDraw, "AGVBLOCKDRAW", CmdRole.Secondary),
        new(4, "교통 CP 생성", GlyphKind.TrafficCp, "AGVCPAUTO", CmdRole.Secondary),
        new(4, "block 채번", GlyphKind.BlockNum, "AGVBLOCKNUM", CmdRole.Secondary),

        new(5, "검증", GlyphKind.Check, "AGVCHECK", CmdRole.Primary),

        new(6, "엑셀 양식", GlyphKind.Excel, "AGVEXCEL", CmdRole.Primary),
        new(6, "공급 설정", GlyphKind.Input, "AGVINPUT", CmdRole.Secondary),
        new(6, "엑셀·도면 비교", GlyphKind.ExcelDiff, "AGVEXCELDIFF", CmdRole.Secondary),

        new(7, "서버로 보내기", GlyphKind.Send, "AGVSEND", CmdRole.Primary),
        new(7, "작업 화면", GlyphKind.Job, "AGVJOBOPEN", CmdRole.Secondary),
        // "모델 생성" also does what "내보내기" did (AGVEXPORT is still a command): <Model>.arc, and <Model>.dir when this PC has AutoMod
        new(7, "모델 생성", GlyphKind.Model, "AGVMODEL", CmdRole.Secondary),
        new(7, "빌드·실행", GlyphKind.Run, "AGVRUN", CmdRole.Secondary),
        new(7, "결과 올리기", GlyphKind.ResultUp, "AGVRESULTUP", CmdRole.Secondary),
        new(7, "원인 표시", GlyphKind.Cause, "AGVCAUSE", CmdRole.Menu, "원인"),
        new(7, "작업 고르기", GlyphKind.CauseJob, "AGVCAUSEJOB", CmdRole.Menu, "원인"),
        new(7, "원인 지우기", GlyphKind.Erase, "AGVCAUSECLEAR", CmdRole.Menu, "원인"),

        new(Step3D, "3D 배치", GlyphKind.Cube, "AGV3D", CmdRole.Primary) { Run = () => Line3dSettings.Place(Line3dSettings.Kind) },
        // the kind is handed over through Pending (the command runs after the click returns); a blocked send must not leave it behind
        Line3d("벽", Line3dSettings.Wall), Line3d("펜스", Line3dSettings.Fence), Line3d("컨베이어", Line3dSettings.Conv), Line3d("컨베이어 그림", Line3dSettings.ConvPicture),
        new(Step3D, "컨베이어 이름", GlyphKind.ConvName, "AGVCONV", CmdRole.Secondary),
        new(Step3D, "소비 지점", GlyphKind.ConvUse, "AGVCONVUSE", CmdRole.Secondary),

        new(StepAsh, "팔레트", GlyphKind.Palette, "AGVPALETTE", CmdRole.Primary),
        // opens the palette with that list tab unfolded
        List("문제", 0), List("찾기", 1), List("그룹", 2), List("루트", 3), List("원인", 4),
        new(StepAsh, "공지", GlyphKind.Notice, "AGVNOTICE", CmdRole.Secondary),
        new(StepAsh, "업데이트", GlyphKind.Update, "AGVUPDATE", CmdRole.Secondary),
        // GitHub new-issue page filled from plugin.log (IssueCommands)
        new(StepAsh, "이슈 보내기", GlyphKind.Issue, "AGVISSUE", CmdRole.Secondary),
    };

    private static CmdItem List(string text, int index) => new(StepAsh, text, GlyphKind.List, "", CmdRole.Menu, "목록") { Run = () => AgvPalette.OpenList(index) };

    private static CmdItem Line3d(string text, string kind) => new(Step3D, text, GlyphKind.Wall, "AGV3DLINE", CmdRole.Secondary)
    {
        Run = () => { Line3dSettings.Pending = kind; if (AgvPalette.Send("AGV3DLINE")) return true; Line3dSettings.Pending = null; return false; },
    };

    /// <summary>Glyph for a menu button: its first item's.</summary>
    public static GlyphKind MenuGlyph(int step, string menu) => All.First(c => c.Step == step && c.Menu == menu).Glyph;
}
