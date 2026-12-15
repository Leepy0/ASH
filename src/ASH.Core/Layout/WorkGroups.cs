using System;
using System.Collections.Generic;
using System.Linq;

namespace ASH.Core.Layout;

/// <summary>The palette's three work groups (design 2026-12-15, option A): 준비 = step 1, 레이아웃 = steps 2, 3, 4 and 3D (8), 검증·실행 = steps 5, 6, 7.
/// Path, CP and traffic work go back and forth, so they share one screen. Pure, so it is tested without ZWCAD.</summary>
public static class WorkGroups
{
    public const int Prep = 0, Layout = 1, Run = 2;

    /// <summary>Group names by group index.</summary>
    public static readonly string[] Names = { "준비", "레이아웃", "검증·실행" };

    /// <summary>The steps of each group in screen order (8 = 3D).</summary>
    public static readonly int[][] Steps = { new[] { 1 }, new[] { 2, 3, 4, 8 }, new[] { 5, 6, 7 } };

    /// <summary>The group step <paramref name="step"/> (1..7, 8 = 3D) belongs to; anything else goes to 준비.</summary>
    public static int Of(int step)
    {
        for (int g = 0; g < Steps.Length; g++) if (Array.IndexOf(Steps[g], step) >= 0) return g;
        return Prep;
    }

    /// <summary>The first thing left in group <paramref name="group"/> (its steps in screen order, each step's first left first), with its step; null when nothing is left.
    /// One with a command comes before one without, so the blue button runs something whenever it can.</summary>
    public static (int Step, NextStep Item)? FirstLeft(IReadOnlyList<StepStatus> steps, int group)
    {
        if (group < 0 || group >= Steps.Length) return null;
        var left = Steps[group].SelectMany(n => steps.Where(s => s.Step == n).SelectMany(s => s.Left.Select(x => (Step: n, Item: x)))).ToList();
        if (left.Count == 0) return null;
        var withCommand = left.Where(x => x.Item.Command.Length > 0).ToList();
        return withCommand.Count > 0 ? withCommand[0] : left[0];
    }

    /// <summary>How many things are left in group <paramref name="group"/>.</summary>
    public static int LeftCount(IReadOnlyList<StepStatus> steps, int group) =>
        group < 0 || group >= Steps.Length ? 0 : steps.Where(s => Array.IndexOf(Steps[group], s.Step) >= 0).Sum(s => s.Left.Count);
}
