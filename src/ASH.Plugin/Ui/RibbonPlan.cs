using System;
using System.Collections.Generic;
using System.Linq;
using ASH.Core.Layout;
using ASH.Core.Traffic;

namespace ASH.Plugin.Ui;

public enum RibbonSlot { Large, Small, Menu, Split }

/// <summary>One choice of a split button: its name, what a click does, and whether it is the one now chosen.</summary>
public sealed class RibbonChoice(string text, Func<bool> run, Func<bool> isCurrent)
{
    public string Text { get; } = text;
    public Func<bool> Run { get; } = run;
    public Func<bool> IsCurrent { get; } = isCurrent;
}

/// <summary>One ribbon item: a button (<see cref="Command"/>), a menu (<see cref="Items"/>, separators from <see cref="CmdItem.Separator"/>)
/// or a split button (<see cref="Command"/> = its body, <see cref="Choices"/> = its list).</summary>
public sealed class RibbonEntry(RibbonSlot slot, string text, GlyphKind glyph, CmdItem? command, IReadOnlyList<CmdItem> items, IReadOnlyList<RibbonChoice> choices)
{
    public RibbonSlot Slot { get; } = slot;
    public string Text { get; } = text;
    public GlyphKind Glyph { get; } = glyph;
    public CmdItem? Command { get; } = command;
    public IReadOnlyList<CmdItem> Items { get; } = items;
    public IReadOnlyList<RibbonChoice> Choices { get; } = choices;
}

public sealed class RibbonPanelPlan(string title, IReadOnlyList<RibbonEntry> entries, int tab = 0)
{
    public string Title { get; } = title;
    /// <summary>The ribbon tab it goes on: <see cref="RibbonPlan.LayoutTab"/> or <see cref="RibbonPlan.RunTab"/>.</summary>
    public int Tab { get; } = tab;
    /// <summary>First = the large button; the rest go in columns of three small items, in palette order.</summary>
    public IReadOnlyList<RibbonEntry> Entries { get; } = entries;
}

/// <summary>The LSH ribbon tabs as data, from <see cref="CommandTable"/> (design 2026-11-13 §6, regrouped 2026-12-15 option A). No ZWCAD type: AgvRibbon turns it into ribbon items,
/// PaletteHost --ribbon prints it and checks it against the palette. Two tabs like the palette's groups: "LSH 레이아웃" (준비, 경로, CP, 교통제어, 3D) and
/// "LSH 검증·실행" (검증, 입력, 실행); the LSH panel ends both.</summary>
public static class RibbonPlan
{
    public const int LayoutTab = 0, RunTab = 1;
    public static readonly string[] TabTitles = { "LSH 레이아웃", "LSH 검증·실행" };

    /// <summary>Panel order: the layout tab's steps, then the run tab's; StepAsh (the LSH panel) is added at the end of each tab.</summary>
    private static readonly (int Step, int Tab)[] Order =
    {
        (1, LayoutTab), (2, LayoutTab), (3, LayoutTab), (4, LayoutTab), (CommandTable.Step3D, LayoutTab), (CommandTable.StepAsh, LayoutTab),
        (5, RunTab), (6, RunTab), (7, RunTab), (CommandTable.StepAsh, RunTab),
    };

    public static List<RibbonPanelPlan> Build()
    {
        var res = new List<RibbonPanelPlan>();
        foreach (var (step, tab) in Order)
        {
            var items = CommandTable.All.Where(c => c.Step == step).ToList();
            var primary = items.First(c => c.Role == CmdRole.Primary);
            var entries = new List<RibbonEntry> { Large(primary) };
            foreach (var c in items.Where(c => c.Role != CmdRole.Primary))
            {
                if (c.Role == CmdRole.Secondary) entries.Add(new RibbonEntry(RibbonSlot.Small, c.Text, c.Glyph, c, new CmdItem[0], new RibbonChoice[0]));
                else if (!entries.Any(e => e.Slot == RibbonSlot.Menu && e.Text == c.Menu))
                    // a check item (상세 모드) stays in the palette: the ribbon menu cannot be relied on to show its state
                    entries.Add(new RibbonEntry(RibbonSlot.Menu, c.Menu, CommandTable.MenuGlyph(step, c.Menu), null,
                        items.Where(m => m.Role == CmdRole.Menu && m.Menu == c.Menu && m.Checked == null).ToList(), new RibbonChoice[0]));
            }
            res.Add(new RibbonPanelPlan(step == CommandTable.StepAsh ? "LSH" : CommandTable.StepNames[step - 1], entries, tab));
        }
        return res;
    }

    // CP 배치 and 3D 배치: the body places the current type/kind, the list picks another and places it
    private static RibbonEntry Large(CmdItem c)
    {
        var s = CpSettings.Current;
        var choices = c.Cmd == "AGVCP" ? CpTypes.PaletteOrder.Select(t => new RibbonChoice(CpTypes.Korean(t), () => s.Place(t), () => s.Type == t)).ToList()
            : c.Cmd == "AGV3D" ? AssetKinds.Blocks.Select(k => new RibbonChoice(ASH.Core.Cel.AssetShapes.Label(k), () => Line3dSettings.Place(k), () => Line3dSettings.Kind == k)).ToList()
            : new List<RibbonChoice>();
        return new RibbonEntry(choices.Count > 0 ? RibbonSlot.Split : RibbonSlot.Large, c.Text, c.Glyph, c, new CmdItem[0], choices);
    }

    /// <summary>The plan as text, one panel per block: "큰"/"분할" first, then "작은" and "메뉴" (items; "|" = separator line).</summary>
    public static string Describe(IEnumerable<RibbonPanelPlan> plan)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in plan)
        {
            sb.AppendLine("[" + TabTitles[p.Tab] + " / " + p.Title + "]");
            foreach (var e in p.Entries)
            {
                var kind = e.Slot switch { RibbonSlot.Large => "큰", RibbonSlot.Split => "분할", RibbonSlot.Menu => "메뉴", _ => "작은" };
                var tail = e.Slot == RibbonSlot.Menu ? ": " + string.Join(", ", e.Items.Select(i => (i.Separator ? "| " : "") + i.Text))
                    : e.Slot == RibbonSlot.Split ? ": " + string.Join(", ", e.Choices.Select(x => x.Text)) : "";
                sb.AppendLine($"  {kind} {e.Text}{(e.Command != null && e.Command.Cmd.Length > 0 ? " (" + e.Command.Cmd + ")" : "")}{tail}");
            }
        }
        return sb.ToString();
    }
}
