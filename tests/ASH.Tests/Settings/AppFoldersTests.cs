using System;
using System.IO;
using ASH.Core.Settings;
using Xunit;

namespace ASH.Tests.Settings;

/// <summary>LSH name move: %APPDATA%\ASH is copied to %APPDATA%\LSH once (ash.* files renamed); readers fall back to the old file until then.</summary>
public sealed class AppFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ash-af-" + Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact] public void Old_folder_is_copied_once_with_new_file_names_and_kept()
    {
        var old = Directory.CreateDirectory(Path.Combine(_root, "ASH")).FullName;
        File.WriteAllText(Path.Combine(old, "ash.user.tsv"), "ServerUrl\thttp://s:5080\nSaveCheck\t0\n");
        File.WriteAllText(Path.Combine(old, "plugin.log"), "x");
        Directory.CreateDirectory(Path.Combine(old, "sessions"));
        File.WriteAllText(Path.Combine(old, "sessions", "12.tsv"), "y");

        Assert.True(AppFolders.Migrate(_root));
        var lsh = Path.Combine(_root, "LSH");
        Assert.True(File.Exists(Path.Combine(lsh, "lsh.user.tsv")));
        Assert.True(File.Exists(Path.Combine(lsh, "plugin.log")));
        Assert.True(File.Exists(Path.Combine(lsh, "sessions", "12.tsv")));
        Assert.True(File.Exists(Path.Combine(old, "ash.user.tsv"))); // left for an older version
        Assert.Equal(new[] { lsh }, Directory.GetDirectories(_root, "LSH*")); // no scratch folder left

        var u = UserSettings.Load(UserSettings.PathIn(_root));
        Assert.Equal("http://s:5080", u.ServerUrl);
        Assert.False(u.SaveCheck);
        Assert.False(AppFolders.Migrate(_root)); // once
    }

    [Fact] public void Reader_falls_back_to_the_old_file_before_the_copy()
    {
        var old = Directory.CreateDirectory(Path.Combine(_root, "ASH")).FullName;
        File.WriteAllText(Path.Combine(old, "ash.user.tsv"), "ServerUrl\thttp://old:5080\n");
        Assert.Equal("http://old:5080", UserSettings.Load(UserSettings.PathIn(_root)).ServerUrl);
        Assert.Equal(Path.Combine(_root, "ASH", "ash.user.tsv"), AppFolders.Legacy(UserSettings.PathIn(_root)));
    }

    [Fact] public void Nothing_to_move_is_not_an_error() => Assert.False(AppFolders.Migrate(_root));
}
