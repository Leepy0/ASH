using System;
using System.IO;

namespace ASH.Core.Settings;

/// <summary>
/// ASH→LSH name move for files kept beside a drawing (ash.settings.tsv, ash.job.txt, ash.send.tsv …).
/// lsh.* when that exists; an ash.* file alone is renamed to lsh.* on first use (kept as ash.* when the folder is read-only);
/// a folder with neither gets lsh.* (<see cref="WriteNew"/>). v0.39 already reads lsh.*, so PCs sharing a folder keep finding it.
/// </summary>
public static class ProjectFiles
{
    /// <summary>Stage 2 of the move (v0.40): new files get the new name.</summary>
    public static bool WriteNew => true;

    /// <summary>"ash.settings.tsv" -> "lsh.settings.tsv"; a name without the ash. prefix is returned as is.</summary>
    public static string NewName(string oldName) =>
        oldName.StartsWith("ash.", StringComparison.OrdinalIgnoreCase) ? "lsh." + oldName.Substring(4) : oldName;

    /// <summary>The path to use in <paramref name="dir"/> for <paramref name="oldName"/> (an ash.* name).</summary>
    public static string Pick(string dir, string oldName)
    {
        var lsh = Path.Combine(dir, NewName(oldName));
        if (File.Exists(lsh)) return lsh;
        var ash = Path.Combine(dir, oldName);
        if (!File.Exists(ash)) return WriteNew ? lsh : ash;
        if (!WriteNew) return ash;
        try { File.Move(ash, lsh); return lsh; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ash; } // read-only share, or the file is open: use it where it is
    }
}
