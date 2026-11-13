using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZwSoft.Windows;

namespace ASH.Plugin.Ui;

/// <summary>"ASH" ribbon tab built from <see cref="RibbonPlan"/> (the palette's steps, design 2026-11-13 §6). Idempotent: safe to call on every ComponentManager.ItemInitialized.</summary>
public static class AgvRibbon
{
    public const string TabId = "ASH_TAB";

    // the split buttons' choices, to tick the current type/kind when the palette or the ribbon changes it
    private static readonly List<(RibbonButton Button, RibbonChoice Choice)> _choices = new List<(RibbonButton, RibbonChoice)>();
    private static bool _listening;

    /// <summary>Adds the tab unless the ribbon is missing (not created yet) or already has it.</summary>
    public static void EnsureBuilt()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null || Find(ribbon) != null) return;
        _choices.Clear();
        var tab = new RibbonTab { Title = "ASH", Id = TabId };
        foreach (var p in RibbonPlan.Build()) tab.Panels.Add(Panel(p));
        ribbon.Tabs.Add(tab);
        if (!_listening)
        {
            _listening = true;
            CpSettings.Current.TypeChanged += Tick;
            Line3dSettings.KindChanged += Tick;
        }
        Tick();
    }

    public static void Remove()
    {
        var ribbon = ComponentManager.Ribbon;
        var tab = ribbon == null ? null : Find(ribbon);
        if (tab != null) ribbon!.Tabs.Remove(tab);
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

    private static RibbonTab? Find(RibbonControl ribbon)
    {
        foreach (var t in ribbon.Tabs) if (t.Id == TabId) return t;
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

    private static RibbonButton Button(string text, GlyphKind glyph, CmdItem c, bool large) => new RibbonButton
    {
        Text = text, ShowText = true, ShowImage = true, ToolTip = c.Tip,
        Size = large ? RibbonItemSize.Large : RibbonItemSize.Standard,
        Orientation = large ? Orientation.Vertical : Orientation.Horizontal,
        Image = Icon(glyph, 16), LargeImage = Icon(glyph, 32),
        CommandParameter = c, CommandHandler = RibbonCmd.Instance,
    };

    private static RibbonMenuButton Menu(RibbonEntry e)
    {
        var m = new RibbonMenuButton
        {
            Text = e.Text, ShowText = true, ShowImage = true, ToolTip = e.Text, Size = RibbonItemSize.Standard, Orientation = Orientation.Horizontal,
            Image = Icon(e.Glyph, 16), LargeImage = Icon(e.Glyph, 32),
        };
        foreach (var c in e.Items)
        {
            if (c.Separator && m.Items.Count > 0) m.Items.Add(new RibbonSeparator());
            m.Items.Add(new RibbonMenuItem
            {
                Text = c.Text, ShowText = true, ShowImage = true, ToolTip = c.Tip, Image = Icon(c.Glyph, 16),
                CommandParameter = c, CommandHandler = RibbonCmd.Instance,
            });
        }
        return m;
    }

    // body = the command with the current type/kind (palette value); each list item places its own type/kind and becomes the current one
    private static RibbonSplitButton Split(RibbonEntry e)
    {
        var s = new RibbonSplitButton
        {
            Text = e.Text, ShowText = true, ShowImage = true, ToolTip = e.Command!.Tip, Size = RibbonItemSize.Large, Orientation = Orientation.Vertical,
            Image = Icon(e.Glyph, 16), LargeImage = Icon(e.Glyph, 32), IsSplit = true, IsSynchronizedWithCurrentItem = false,
            CommandParameter = e.Command, CommandHandler = RibbonCmd.Instance,
        };
        foreach (var c in e.Choices)
        {
            var b = new RibbonButton
            {
                Text = c.Text, ShowText = true, ShowImage = true, ToolTip = $"{c.Text} · {e.Text} ({e.Command.Cmd})", Image = Icon(e.Glyph, 16),
                IsCheckable = true, CommandParameter = c, CommandHandler = RibbonCmd.Instance,
            };
            _choices.Add((b, c));
            s.Items.Add(b);
        }
        return s;
    }

    // Copies the ARGB pixels directly: GetHbitmap + CreateBitmapSourceFromHBitmap drops the alpha channel (black icon background).
    private static ImageSource Icon(GlyphKind kind, int px)
    {
        using var bmp = Glyphs.Draw(kind, px, Theme.Icon);
        var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, px, px), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var src = BitmapSource.Create(px, px, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * px, data.Stride);
            src.Freeze();
            return src;
        }
        finally { bmp.UnlockBits(data); }
    }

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
