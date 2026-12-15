using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ZwSoft.Windows;
using ZwApp = ZwSoft.ZwCAD.ApplicationServices.Application;

namespace ASH.Plugin.Ui;

/// <summary>The two LSH ribbon tabs built from <see cref="RibbonPlan"/> (the palette's groups, design 2026-12-15 option A). Idempotent: safe to call on every ComponentManager.ItemInitialized.</summary>
public static class AgvRibbon
{
    /// <summary>The layout tab keeps the old single tab's id; the run tab is new.</summary>
    public const string TabId = "ASH_TAB";
    public const string RunTabId = "ASH_TAB_RUN";
    private static readonly string[] TabIds = { TabId, RunTabId };

    // the split buttons' choices, to tick the current type/kind when the palette or the ribbon changes it
    private static readonly List<(RibbonButton Button, RibbonChoice Choice)> _choices = new List<(RibbonButton, RibbonChoice)>();
    private static bool _listening;
    // one entry per button image, to redraw them when the ribbon theme changes
    private static readonly List<Action> _paint = new List<Action>();
    private static System.Drawing.Color _iconColor = Theme.RibbonIcon(null);

    /// <summary>Adds the tab unless the ribbon is missing (not created yet) or already has it.</summary>
    public static void EnsureBuilt()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null || Find(ribbon) != null) return;
        _choices.Clear();
        _paint.Clear();
        _iconColor = Theme.RibbonIcon(ReadColorTheme());
        var plan = RibbonPlan.Build();
        for (int t = 0; t < TabIds.Length; t++)
        {
            var tab = new RibbonTab { Title = RibbonPlan.TabTitles[t], Id = TabIds[t] };
            foreach (var p in plan.Where(p => p.Tab == t)) tab.Panels.Add(Panel(p));
            ribbon.Tabs.Add(tab);
        }
        if (!_listening)
        {
            _listening = true;
            CpSettings.Current.TypeChanged += Tick;
            Line3dSettings.KindChanged += Tick;
        }
        Tick();
    }

    private static object? ReadColorTheme()
    {
        try { return ZwApp.GetSystemVariable("COLORTHEME"); }
        catch (Exception) { return null; } // no such variable: treated as dark
    }

    /// <summary>COLORTHEME changed: redraws every button image in the new colour.</summary>
    public static void OnThemeChanged()
    {
        try
        {
            var c = Theme.RibbonIcon(ReadColorTheme());
            if (c == _iconColor) return;
            _iconColor = c;
            foreach (var p in _paint) p();
        }
        catch (Exception ex) { PluginLog.Write("ribbon theme", ex); }
    }

    public static void Remove()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null) return;
        foreach (var id in TabIds)
        {
            var tab = Find(ribbon, id);
            if (tab != null) ribbon.Tabs.Remove(tab);
        }
    }

    /// <summary>Builds if needed and brings the tab to front. False when there is no ribbon yet.</summary>
    public static bool Activate()
    {
        EnsureBuilt();
        var ribbon = ComponentManager.Ribbon;
        var tab = ribbon == null ? null : Find(ribbon);
        if (tab == null) return false;
        tab.IsActive = true;
        return true;
    }

    private static RibbonTab? Find(RibbonControl ribbon, string id = TabId)
    {
        foreach (var t in ribbon.Tabs) if (t.Id == id) return t;
        return null;
    }

    private static void Tick()
    {
        foreach (var (b, c) in _choices)
            try { b.IsChecked = c.IsCurrent(); }
            catch (Exception ex) { PluginLog.Write("ribbon tick", ex); }
    }

    // first entry = large (or split) vertical button, the rest = standard items in columns of 3
    private static RibbonPanel Panel(RibbonPanelPlan p)
    {
        var src = new RibbonPanelSource { Title = p.Title };
        var first = p.Entries[0];
        src.Items.Add(first.Slot == RibbonSlot.Split ? Split(first) : Button(first.Text, first.Glyph, first.Command!, true));
        var rest = p.Entries.Skip(1).ToList();
        for (int i = 0; i < rest.Count; i += 3)
        {
            var column = new RibbonRowPanel();
            for (int k = i; k < Math.Min(i + 3, rest.Count); k++)
            {
                if (k > i) column.Items.Add(new RibbonRowBreak());
                var e = rest[k];
                column.Items.Add(e.Slot == RibbonSlot.Menu ? Menu(e) : Button(e.Text, e.Glyph, e.Command!, false));
            }
            src.Items.Add(column);
        }
        return new RibbonPanel { Source = src };
    }

    private static RibbonButton Button(string text, GlyphKind glyph, CmdItem c, bool large)
    {
        var b = new RibbonButton
        {
            Text = text, ShowText = true, ShowImage = true, ToolTip = c.Tip,
            Size = large ? RibbonItemSize.Large : RibbonItemSize.Standard,
            Orientation = large ? Orientation.Vertical : Orientation.Horizontal,
            CommandParameter = c, CommandHandler = RibbonCmd.Instance,
        };
        Paint(() => { b.Image = Icon(glyph, 16); b.LargeImage = Icon(glyph, 32); });
        return b;
    }

    private static void Paint(Action a) { a(); _paint.Add(a); }

    private static RibbonMenuButton Menu(RibbonEntry e)
    {
        var m = new RibbonMenuButton
        {
            Text = e.Text, ShowText = true, ShowImage = true, ToolTip = e.Text, Size = RibbonItemSize.Standard, Orientation = Orientation.Horizontal,
        };
        Paint(() => { m.Image = Icon(e.Glyph, 16); m.LargeImage = Icon(e.Glyph, 32); });
        foreach (var c in e.Items)
        {
            if (c.Separator && m.Items.Count > 0) m.Items.Add(new RibbonSeparator());
            var mi = new RibbonMenuItem
            {
                Text = c.Text, ShowText = true, ShowImage = true, ToolTip = c.Tip,
                CommandParameter = c, CommandHandler = RibbonCmd.Instance,
            };
            Paint(() => mi.Image = Icon(c.Glyph, 16));
            m.Items.Add(mi);
        }
        return m;
    }

    // body = the command with the current type/kind (palette value); each list item places its own type/kind and becomes the current one
    private static RibbonSplitButton Split(RibbonEntry e)
    {
        var s = new RibbonSplitButton
        {
            Text = e.Text, ShowText = true, ShowImage = true, ToolTip = e.Command!.Tip, Size = RibbonItemSize.Large, Orientation = Orientation.Vertical,
            IsSplit = true, IsSynchronizedWithCurrentItem = false,
            CommandParameter = e.Command, CommandHandler = RibbonCmd.Instance,
        };
        Paint(() => { s.Image = Icon(e.Glyph, 16); s.LargeImage = Icon(e.Glyph, 32); });
        foreach (var c in e.Choices)
        {
            var b = new RibbonButton
            {
                Text = c.Text, ShowText = true, ShowImage = true, ToolTip = $"{c.Text} · {e.Text} ({e.Command.Cmd})",
                IsCheckable = true, CommandParameter = c, CommandHandler = RibbonCmd.Instance,
            };
            Paint(() => b.Image = Icon(e.Glyph, 16));
            _choices.Add((b, c));
            s.Items.Add(b);
        }
        return s;
    }

    // ribbon colour follows COLORTHEME (Theme.RibbonIcon); drawn at the screen's pixels per 96-dpi pixel, so the ribbon shows it unscaled (sharp) at 125-150 %
    private static ImageSource Icon(GlyphKind kind, int px) => Glyphs.Source(kind, px, _iconColor, Theme.K);

    private sealed class RibbonCmd : ICommand
    {
        public static readonly RibbonCmd Instance = new RibbonCmd();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        // The ribbon passes the clicked button (RibbonCommandItem) to Execute, not its CommandParameter; a plain string is accepted too.
        public void Execute(object? parameter)
        {
            var item = parameter as RibbonCommandItem;
            var p = item?.CommandParameter ?? parameter;
            PluginLog.Write("ribbon click: " + (item?.Text ?? "") + " · " + (p switch
            {
                CmdItem c => c.Cmd.Length > 0 ? c.Cmd : c.Text,
                RibbonChoice x => "choice " + x.Text,
                string s => s,
                _ => "(no command, parameter " + (parameter?.GetType().FullName ?? "null") + ")",
            }));
            try
            {
                switch (p)
                {
                    case CmdItem c: c.Execute(); break; // CMDNAMES guard lives in AgvPalette.Send
                    case RibbonChoice x: x.Run(); break;
                    case string s when s.Length > 0: AgvPalette.Send(s); break;
                }
            }
            catch (Exception ex) { PluginLog.Write("ribbon click failed", ex); } // never let it reach the WPF click handler
            Tick(); // a checkable list item ticks itself on a click, also when the send was refused
        }
    }
}
