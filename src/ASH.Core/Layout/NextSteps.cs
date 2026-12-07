using System;
using System.Collections.Generic;
using System.Linq;

namespace ASH.Core.Layout;

/// <summary>One thing left to do. <see cref="Command"/> is what a click sends ("" = nothing to send).</summary>
public sealed record NextStep(string Text, string Command = "");

/// <summary>What the plugin knows besides the drawing. Saved = the drawing has a folder; the files live in that folder. HasTemplate = the ASH layers are in the drawing (AGVINIT).
/// CheckErrors/CheckWarnings = the last count of the check (errors block a model). ExtraGroups = group names the drawing does not carry (the groups of ash.settings.tsv while there is no input.xlsx), null when unknown.
/// Sent = ash.job.txt has a job; ChangedSinceRun = the drawing or input.xlsx was written after the last send or model.</summary>
public sealed record NextStepFacts(bool Saved, bool HasSettings, bool HasInput, bool ModelBuilt, int CheckErrors = 0, IReadOnlyCollection<string>? ExtraGroups = null,
    bool HasTemplate = false, int CheckWarnings = 0, bool Sent = false, bool ChangedSinceRun = false);

public enum StepState { Todo, Done, Problem }

/// <summary>One work step of the palette (1 준비 .. 7 실행): its mark, a one-line summary and what is left (first item = the "남은 일" line).</summary>
public sealed record StepStatus(int Step, StepState State, string Summary, IReadOnlyList<NextStep> Left);

/// <summary>The seven work steps and their state (design 2026-11-13 §3). Pure, so the palette needs no ZWCAD to be tested.</summary>
public static class NextSteps
{
    public static List<StepStatus> Steps(Layout l, NextStepFacts f)
    {
        var res = new List<StepStatus>();

        var left = new List<NextStep>();
        if (!f.Saved) left.Add(new NextStep("도면 저장", "QSAVE"));
        else if (!f.HasTemplate) left.Add(new NextStep("양식 초기화", "AGVINIT"));
        // the template is there, only the settings file is missing: the settings window writes it, no re-init (and its confirmation) needed
        else if (!f.HasSettings) left.Add(new NextStep("설정 없음", "AGVSETTINGS"));
        res.Add(new StepStatus(1, left.Count == 0 ? StepState.Done : StepState.Todo, f.Saved ? (left.Count == 0 ? "양식 있음" : "양식 없음") : "새 도면", left));

        left = new List<NextStep>();
        if (l.Paths.Count == 0) left.Add(new NextStep("경로 없음", "AGVPATH"));
        res.Add(new StepStatus(2, left.Count == 0 ? StepState.Done : StepState.Todo, $"경로 {l.Paths.Count}", left));

        left = new List<NextStep>();
        bool cpDone = l.Cps.Count > 0;
        // a group exists where a CP carries it or the settings name it; CPs without a group (traffic) belong to none
        var groups = l.Cps.Select(c => c.Group).Concat(f.ExtraGroups ?? Array.Empty<string>()).Where(g => g.Length > 0)
            .Distinct(StringComparer.Ordinal).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ThenBy(g => g, StringComparer.Ordinal).ToList();
        if (l.Cps.Count == 0) left.Add(new NextStep("CP 없음", "AGVCP"));
        else if (groups.Count == 0) left.Add(new NextStep("그룹 없음")); // only CPs without a group (traffic): nothing to load or unload yet
        foreach (var g in groups)
        {
            bool In(Func<LayoutCp, bool> match) => l.Cps.Any(c => c.Group == g && match(c));
            // a cycle group uses no standby CP, so a missing one is only said, it does not keep the step open
            if (!In(c => c.Type == "standby" || c.Type == "buffer")) left.Add(new NextStep($"{g} · 대기 CP 없음"));
            if (!In(c => c.Type == "load")) { left.Add(new NextStep($"{g} · 로딩 없음")); cpDone = false; }
            if (!In(c => c.Type == "unload")) { left.Add(new NextStep($"{g} · 언로딩 없음")); cpDone = false; }
        }
        res.Add(new StepStatus(3, cpDone && groups.Count > 0 ? StepState.Done : StepState.Todo, $"CP {l.Cps.Count} · 그룹 {groups.Count}", left));

        left = new List<NextStep>();
        // a block is only needed where paths meet or split
        if (l.Paths.Count > 0 && l.Blocks.Count == 0 && PathGraph.Build(l).Junctions.Any()) left.Add(new NextStep("block 없음", "AGVTRAFFIC"));
        res.Add(new StepStatus(4, l.Paths.Count > 0 && left.Count == 0 ? StepState.Done : StepState.Todo,
            $"block {l.Blocks.Count} · 교통 CP {l.Cps.Count(c => c.Type == "traffic")}", left));

        left = new List<NextStep>();
        if (f.CheckErrors > 0) left.Add(new NextStep($"오류 {f.CheckErrors}건", "AGVCHECK"));
        res.Add(new StepStatus(5, f.CheckErrors > 0 ? StepState.Problem : StepState.Done,
            f.CheckErrors + f.CheckWarnings == 0 ? "문제 없음" : $"오류 {f.CheckErrors} · 경고 {f.CheckWarnings}", left));

        left = new List<NextStep>();
        bool input = f.Saved && f.HasInput;
        if (!input) left.Add(new NextStep("입력 파일 없음", "AGVEXCEL"));
        res.Add(new StepStatus(6, input ? StepState.Done : StepState.Todo, input ? "입력 파일 있음" : "입력 파일 없음", left));

        left = new List<NextStep>();
        bool ran = f.Saved && (f.Sent || f.ModelBuilt);
        if (!ran) left.Add(new NextStep("미전송", "AGVSEND"));
        else if (f.ChangedSinceRun) left.Add(new NextStep("변경 후 미전송", "AGVSEND"));
        res.Add(new StepStatus(7, left.Count == 0 ? StepState.Done : StepState.Todo, left.Count > 0 ? left[0].Text : f.Sent ? "전송됨" : "모델 있음", left));
        return res;
    }

    /// <summary>Grace after a send or a model: AGVMODEL marks input.xlsx right after writing the model, so a write that soon is not a change.</summary>
    public static readonly TimeSpan RunGrace = TimeSpan.FromMinutes(2);

    /// <summary><see cref="NextStepFacts.ChangedSinceRun"/>: the drawing or input.xlsx was written more than <see cref="RunGrace"/> after the later of the send and the model.
    /// False when there was neither. Times in one clock (UTC).</summary>
    // shortcut: an edit within RunGrace of a send or model is not seen; a stored model time would make it exact
    public static bool ChangedSince(DateTime? sentAt, DateTime? builtAt, DateTime? drawingAt, DateTime? inputAt)
    {
        var ran = new[] { sentAt, builtAt }.Max();
        var edited = new[] { drawingAt, inputAt }.Max();
        return ran != null && edited > ran + RunGrace;
    }
}
