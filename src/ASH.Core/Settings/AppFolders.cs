using System;
using System.IO;

namespace ASH.Core.Settings;

/// <summary>
/// Per-user and per-PC data folders: %APPDATA%\LSH and %ProgramData%\LSH. Before v0.40 they were ...\ASH with ash.* file names.
/// <see cref="Migrate"/> copies an old folder once (the old one stays, so going back to an older version still finds its settings);
/// <see cref="Legacy"/> lets a reader fall back to the old file until then.
/// </summary>
public static class AppFolders
{
    public const string Name = "LSH", OldName = "ASH";

    /// <summary>&lt;appData&gt;\LSH</summary>
    public static string UserDir(string appData) => Path.Combine(appData, Name);
    public static string DefaultUserDir => UserDir(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
    /// <summary>%ProgramData%\LSH</summary>
    public static string MachineDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name);

    /// <summary>"ash.user.tsv" -> "lsh.user.tsv"; other names unchanged.</summary>
    public static string NewFileName(string name) =>
        name.StartsWith("ash.", StringComparison.OrdinalIgnoreCase) ? "lsh." + name.Substring(4) : name;

    /// <summary>The pre-v0.40 path of a file in an LSH folder (…\LSH\lsh.user.tsv -> …\ASH\ash.user.tsv), or null when the path is not in one.</summary>
    public static string? Legacy(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir == null || !string.Equals(Path.GetFileName(dir), Name, StringComparison.OrdinalIgnoreCase)) return null;
        var name = Path.GetFileName(path);
        if (name.StartsWith("lsh.", StringComparison.OrdinalIgnoreCase)) name = "ash." + name.Substring(4);
        return Path.Combine(Path.GetDirectoryName(dir) ?? "", OldName, name);
    }

    /// <summary>
    /// &lt;root&gt;\ASH -> &lt;root&gt;\LSH once: only when LSH does not exist yet; ash.* files get lsh.* names. Copied into a scratch folder first and
    /// moved into place, so a half copy is never taken for a finished one. Never throws (a failure leaves the old folder in use through <see cref="Legacy"/>).
    /// </summary>
    public static bool Migrate(string root)
    {
        string from = Path.Combine(root, OldName), to = Path.Combine(root, Name);
        string tmp = to + ".migrating-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        try
        {
            if (Directory.Exists(to) || !Directory.Exists(from)) return false;
            Copy(from, tmp);
            Directory.Move(tmp, to);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { }
            return false;
        }
    }

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
            File.Copy(f, Path.Combine(to, NewFileName(Path.GetFileName(f))), false);
        foreach (var d in Directory.GetDirectories(from))
            Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
