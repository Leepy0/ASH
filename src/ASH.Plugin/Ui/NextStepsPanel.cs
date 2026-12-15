using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ASH.Core.Analysis;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Plugin.Commands;
using CoreLayout = ASH.Core.Layout.Layout;

namespace ASH.Plugin.Ui;

/// <summary>The palette's step marks and "남은 일" line: what NextSteps.Steps makes of the drawing and its folder. Filled once ZWCAD is idle after an ASH command
/// that changed the drawing (PathCommands.QueueNextSteps calls <see cref="Update"/>), after a save (SaveCheck), after the commands that write the folder's files
/// (<see cref="Recount"/>) and when the palette opens step 5. A check (PaletteStatus.SetCheck) only replaces the counts (<see cref="Recheck"/>).</summary>
internal static class NextStepsPanel
{
    /// <summary>Set by the palette: the seven steps and the drawing's file name.</summary>
    internal static Action<IReadOnlyList<StepStatus>, string>? Show;

    private static CoreLayout? _layout;
    private static NextStepFacts? _facts;
    private static string _file = "";

    /// <summary>True once the palette listens, so the commands skip the work when nobody shows it.</summary>
    internal static bool Wanted => Show != null;

    /// <summary>Reads what the folder of <paramref name="dwgPath"/> holds, makes the steps and shows them. counts = the check's errors and warnings when the caller counted
    /// them already, else counted here with DrawingUnits.PerMeter. hasTemplate = the drawing has the ASH layers. Never throws.</summary>
    internal static void Update(string dwgPath, CoreLayout layout, bool hasTemplate, (int Errors, int Warnings)? counts = null)
    {
        if (!Wanted) return;
        try { Apply(Compute(dwgPath, layout, hasTemplate, Cad.DrawingUnits.PerMeter, counts)); }
        catch (System.Exception ex) { PluginLog.Write("남은 일", ex); }
    }

    /// <summary>What <see cref="Apply"/> shows: the check's counts and the folder's facts.</summary>
    internal sealed class Computed
    {
        public Computed(string dwgPath, CoreLayout layout, NextStepFacts facts, int errors, int warnings) { DwgPath = dwgPath; Layout = layout; Facts = facts; Errors = errors; Warnings = warnings; }
        public string DwgPath { get; }
        public CoreLayout Layout { get; }
        public NextStepFacts Facts { get; }
        public int Errors { get; }
        public int Warnings { get; }
    }

    /// <summary>The slow half of <see cref="Update"/> (the layout check, the files beside the drawing, maybe on a network share): touches neither ZWCAD
    /// nor the palette, so it runs off the main thread (PathCommands' idle refresh, SaveCheck).</summary>
    internal static Computed Compute(string dwgPath, CoreLayout layout, bool hasTemplate, double perMeter, (int Errors, int Warnings)? counts = null)
    {
        var (e, w) = counts ?? CheckCommands.Count(layout, perMeter);
        return new Computed(dwgPath, layout, Facts(dwgPath, layout, hasTemplate, e, w), e, w);
    }

    /// <summary>Main thread: shows what <see cref="Compute"/> made.</summary>
    internal static void Apply(Computed c)
    {
        if (!Wanted) return;
        try
        {
            _layout = c.Layout;
            _facts = c.Facts;
            _file = Path.GetFileName(c.DwgPath);
            Publish();
            PaletteStatus.Check?.Invoke(c.Errors, c.Warnings);
        }
        catch (System.Exception ex) { PluginLog.Write("남은 일", ex); }
    }

    /// <summary>AGVCHECK counted: the step marks take its numbers without reading the folder again.</summary>
    internal static void Recheck(int errors, int warnings)
    {
        if (_facts == null) return;
        _facts = _facts with { CheckErrors = errors, CheckWarnings = warnings };
        Publish();
    }

    /// <summary>Another drawing became active, or none is open: the palette drops what it showed of the last one until the next count.</summary>
    internal static void Forget()
    {
        _layout = null;
        _facts = null;
        _file = "";
        Show?.Invoke(new StepStatus[0], "");
        PaletteStatus.Clear();
    }

    /// <summary>Another read of the drawing once ZWCAD is idle (opening step 5, a command that wrote a file beside the drawing).</summary>
    internal static void Recount()
    {
        if (Wanted) PathCommands.RecountNextSteps();
    }

    private static void Publish()
    {
        if (_layout != null && _facts != null) Show?.Invoke(NextSteps.Steps(_layout, _facts), _file);
    }

    private static NextStepFacts Facts(string dwgPath, CoreLayout layout, bool hasTemplate, int errors, int warnings)
    {
        if (!Path.IsPathRooted(dwgPath)) return new NextStepFacts(false, false, false, false, errors, HasTemplate: hasTemplate, CheckWarnings: warnings); // "Drawing1.dwg": not saved yet
        var dir = Path.GetDirectoryName(dwgPath) ?? "";
        var sf = ASH.Core.Settings.ProjectFiles.Pick(dir, ExportCommands.SettingsFileName);
        var xlsx = Path.Combine(dir, ModelCommands.ExcelFileName);
        bool hasSettings = File.Exists(sf), hasInput = File.Exists(xlsx), built = false, sent = false, changed = false;
        IReadOnlyCollection<string>? extra = null;
        try
        {
            var s = hasSettings ? SettingsFile.Load(sf) : new ProjectSettings();
            var arc = new DirectoryInfo(Path.Combine(dir, s.ModelName + ".arc"));
            built = arc.Exists;
            // with an input.xlsx its groups win and the workbook is not read here (slow, maybe encrypted): the CPs' groups have to do
            if (hasSettings && !hasInput) extra = SettingsFile.ParseGroups(s.Groups).Select(g => g.Group).ToList();
            sent = SendChoice.JobSent(dir); // a job only picked (작업 고르기) on a drawing never sent is not a send
            // a job file from before the send time was written: its own write time
            DateTime? sentAt = sent ? SendChoice.LoadJobSentAt(dir)?.ToUniversalTime() ?? File.GetLastWriteTimeUtc(ASH.Core.Settings.ProjectFiles.Pick(dir, SendChoice.JobFileName)) : null;
            DateTime? builtAt = built ? arc.EnumerateFiles().Select(f => (DateTime?)f.LastWriteTimeUtc).DefaultIfEmpty(arc.LastWriteTimeUtc).Max() : null;
            changed = NextSteps.ChangedSince(sentAt, builtAt, File.Exists(dwgPath) ? File.GetLastWriteTimeUtc(dwgPath) : null, hasInput ? File.GetLastWriteTimeUtc(xlsx) : null);
        }
        catch (System.Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { }
        return new NextStepFacts(true, hasSettings, hasInput, built, errors, extra, hasTemplate, warnings, sent, changed);
    }
}
