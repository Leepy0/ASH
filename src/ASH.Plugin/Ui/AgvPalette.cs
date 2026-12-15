using System;
using System.Drawing;
using ZwSoft.ZwCAD.Runtime;
using ZwSoft.ZwCAD.Windows;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(ASH.Plugin.Ui.AgvPalette))]

namespace ASH.Plugin.Ui;

public sealed class AgvPalette
{
    private static PaletteSet? _set;
    private static AgvPaletteControl? _control;

    /// <summary>The ribbon's list menu: shows the palette with list tab <paramref name="index"/> (0 문제 .. 4 원인) unfolded.</summary>
    internal static bool OpenList(int index)
    {
        new AgvPalette().Show();
        _control?.ShowList(index);
        return _control != null;
    }

    [CommandMethod("AGVPALETTE")]
    public void Show()
    {
        try
        {
            if (_set == null)
            {
                // assigned only after Add succeeded: a failed build is retried by the next call instead of leaving an empty palette
                var set = new PaletteSet("LSH", new Guid("6f1a6c2e-5b7d-4e7a-9c3b-a5b000000001")) { MinimumSize = new Size(260, 400) };
                var control = new AgvPaletteControl();
                set.Add("LSH", control);
                _set = set;
                _control = control;
                PluginLog.Write("palette created");
                NextStepsPanel.Recount(); // the step marks of the open drawing, without waiting for an ASH command
                // Dock only takes effect once the set is visible; done once per session so a user-moved palette stays put
                set.Visible = true;
                set.Dock = DockSides.Left;
            }
            _set.Visible = true;
        }
        catch (System.Exception ex)
        {
            PluginLog.Write("AGVPALETTE failed", ex);
            Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nLSH 팔레트를 열지 못했습니다: " + ex.Message + "\n로그: " + PluginLog.Path);
        }
    }

    /// <summary>Manual recovery: rebuilds the ASH ribbon tab if it is missing and brings it to front.</summary>
    [CommandMethod("AGVRIBBON")]
    public void Ribbon()
    {
        if (!AgvRibbon.Activate())
            Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n리본이 아직 없습니다. 리본 화면(작업공간)으로 바꾼 뒤 다시 실행하세요.");
    }

    /// <summary>Sends "cmd " to the active document unless a command is running; false when nothing was sent.
    /// Either way keyboard focus goes back to the drawing.</summary>
    internal static bool Send(string cmd)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) { PluginLog.Write("send " + cmd + ": no active drawing"); return false; }
        try
        {
            // a command waiting for input would take the command name as its answer
            var running = Application.GetSystemVariable("CMDNAMES") as string;
            if (!string.IsNullOrEmpty(running)) { PluginLog.Write("send " + cmd + ": blocked by running command " + running); doc.Editor.WriteMessage("\n실행 중인 명령을 먼저 끝내세요."); PaletteStatus.Busy?.Invoke(); return false; }
            doc.SendStringToExecute(cmd + " ", true, false, true);
            PaletteStatus.Started(cmd); // the click shows at once; ZWCAD starts the command when it gets to the queued string
            PluginLog.Write("sent " + cmd);
            return true;
        }
        catch (System.Exception ex) { PluginLog.Write("send " + cmd + " failed", ex); doc.Editor.WriteMessage("\nLSH: " + ex.Message); return false; } // never let it reach the WinForms/WPF click handler
        finally
        {
            // the clicked palette button keeps focus otherwise, so the next Enter clicks it again (and hits the guard above) instead of answering the command
            try { ZwSoft.ZwCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ex) { PluginLog.Write("focus to drawing failed", ex); }
        }
    }
}
