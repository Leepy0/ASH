using System;
using System.IO;

namespace ASH.Core.Settings;

/// <summary>
/// ASH→LSH name move for files kept beside a drawing (ash.settings.tsv, ash.job.txt, ash.send.tsv …).
/// A file is read and written where it already is: lsh.* when that exists, else ash.*. A folder with neither gets
/// <see cref="WriteNew"/>'s name (ash.* for now, so a PC that does not know lsh.* yet still finds it).
/// </summary>
public static class ProjectFiles
{
    /// <summary>Stage 1 of the move: new files keep the old name. Flipped once every PC reads both.</summary>
    public static bool WriteNew => false;

    /// <summary>"ash.settings.tsv" -> "lsh.settings.tsv"; a name without the ash. prefix is returned as is.</summary>
    public static string NewName(string oldName) =>
        oldName.StartsWith("ash.", StringComparison.OrdinalIgnoreCase) ? "lsh." + oldName.Substring(4) : oldName;

    /// <summary>The path to use in <paramref name="dir"/> for <paramref name="oldName"/> (an ash.* name).</summary>
    public static string Pick(string dir, string oldName)
    {
        var lsh = Path.Combine(dir, NewName(oldName));
        if (File.Exists(lsh)) return lsh;
        var ash = Path.Combine(dir, oldName);
        return File.Exists(ash) || !WriteNew ? ash : lsh;
    }
}
