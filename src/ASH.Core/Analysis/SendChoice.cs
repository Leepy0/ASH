using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ASH.Core.Runner;

namespace ASH.Core.Analysis;

/// <summary>Which analysis and plan a drawing is sent to; kept in &lt;drawing folder&gt;\ash.send.tsv (key TAB value) so the next send starts from it.
/// An empty id with a name means "create it"; all four empty means unclassified.</summary>
public sealed record SendChoice
{
    public const string FileName = "ash.send.tsv";
    public string AnalysisId { get; init; } = "";
    public string PlanId { get; init; } = "";
    public string AnalysisName { get; init; } = "";
    public string PlanName { get; init; } = "";

    /// <summary>The job the drawing was last sent as (AGVSEND / AGVRESULTUP), one id in &lt;drawing folder&gt;\ash.job.txt, for AGVCAUSE.
    /// Second line: when it was sent (round-trip time), or <see cref="PickedOnly"/> when 작업 고르기 made the file for a drawing never sent.
    /// A null <paramref name="sentAt"/> (a job picked, not sent) keeps the second line there is. Blank lines are skipped when reading.</summary>
    public const string JobFileName = "ash.job.txt";
    public const string PickedOnly = "picked";

    public static void SaveJob(string dir, string jobId, DateTime? sentAt = null)
    {
        var path = ASH.Core.Settings.ProjectFiles.Pick(dir, JobFileName);
        var second = sentAt?.ToString("o", CultureInfo.InvariantCulture) ?? (File.Exists(path) ? JobLines(path).Skip(1).FirstOrDefault() ?? "" : PickedOnly);
        File.WriteAllText(path, jobId.Trim() + (second.Length == 0 ? "" : "\n" + second));
    }

    // the non-blank lines, trimmed (a CRLF file reads the same)
    private static List<string> JobLines(string path) =>
        File.Exists(path) ? File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : new List<string>();

    public static string? LoadJob(string dir) => JobLines(ASH.Core.Settings.ProjectFiles.Pick(dir, JobFileName)).FirstOrDefault();

    /// <summary>A job there was really sent from here: a send time, or a one-line file from before the time was written (those were all sends).</summary>
    public static bool JobSent(string dir)
    {
        var lines = JobLines(ASH.Core.Settings.ProjectFiles.Pick(dir, JobFileName));
        return lines.Count > 0 && (lines.Count == 1 || lines[1] != PickedOnly);
    }

    /// <summary>The send time on the second line; null when there is none or it does not read.</summary>
    public static DateTime? LoadJobSentAt(string dir) =>
        DateTime.TryParse(JobLines(ASH.Core.Settings.ProjectFiles.Pick(dir, JobFileName)).Skip(1).FirstOrDefault(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;

    public static SendChoice? Load(string dir)
    {
        var path = ASH.Core.Settings.ProjectFiles.Pick(dir, FileName);
        if (!File.Exists(path)) return null;
        var v = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(path))
        {
            var a = line.Split(new[] { '\t' }, 2);
            if (a.Length == 2) v[a[0]] = a[1];
        }
        string Get(string k) => v.TryGetValue(k, out var s) ? s : "";
        return new SendChoice { AnalysisId = Get(nameof(AnalysisId)), PlanId = Get(nameof(PlanId)), AnalysisName = Get(nameof(AnalysisName)), PlanName = Get(nameof(PlanName)) };
    }

    public void Save(string dir)
    {
        static string One(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        File.WriteAllLines(ASH.Core.Settings.ProjectFiles.Pick(dir, FileName), new[]
        {
            "AnalysisId\t" + One(AnalysisId), "PlanId\t" + One(PlanId), "AnalysisName\t" + One(AnalysisName), "PlanName\t" + One(PlanName),
        });
    }

    /// <summary>The last choice if the server still has it; else the analysis/plan named like the folder/drawing; else new names from them.</summary>
    public static SendChoice Default(IReadOnlyList<AnalysisSummary> list, string folderName, string drawingName, SendChoice? last)
    {
        static bool Same(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static SendChoice Of(AnalysisSummary a, PlanSummary? p, string newPlan)
            => new SendChoice { AnalysisId = a.Id, AnalysisName = a.Name, PlanId = p?.Id ?? "", PlanName = p?.Name ?? newPlan };

        if (last != null)
        {
            var a = list.FirstOrDefault(x => last.AnalysisId.Length > 0 ? x.Id == last.AnalysisId : Same(x.Name, last.AnalysisName));
            if (a != null)
            {
                var p = a.Plans.FirstOrDefault(x => last.PlanId.Length > 0 ? x.Id == last.PlanId : Same(x.Name, last.PlanName));
                if (p != null || last.PlanName.Length > 0) return Of(a, p, last.PlanName);
            }
        }
        var m = list.FirstOrDefault(x => Same(x.Name, folderName)) ?? list.FirstOrDefault(x => Same(x.Name, drawingName));
        if (m != null) return Of(m, m.Plans.FirstOrDefault(x => Same(x.Name, drawingName)) ?? m.Plans.FirstOrDefault(x => Same(x.Name, folderName)), drawingName);
        return new SendChoice { AnalysisName = folderName, PlanName = drawingName };
    }
}
