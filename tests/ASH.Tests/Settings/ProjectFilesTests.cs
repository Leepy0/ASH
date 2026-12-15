using System;
using System.IO;
using ASH.Core.Settings;
using Xunit;

namespace ASH.Tests.Settings;

/// <summary>ASH→LSH move, stage 1: files beside a drawing are used where they are (lsh.* first), and a new one keeps the ash.* name.</summary>
public sealed class ProjectFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ash-pf-" + Guid.NewGuid().ToString("N"))).FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact] public void New_name_swaps_only_the_prefix()
    {
        Assert.Equal("lsh.settings.tsv", ProjectFiles.NewName("ash.settings.tsv"));
        Assert.Equal("layout.tsv", ProjectFiles.NewName("layout.tsv"));
    }

    [Fact] public void Empty_folder_keeps_the_old_name_for_now() => Assert.Equal(Path.Combine(_dir, "ash.job.txt"), ProjectFiles.Pick(_dir, "ash.job.txt"));

    [Fact] public void Existing_old_file_is_used()
    {
        File.WriteAllText(Path.Combine(_dir, "ash.job.txt"), "J1");
        Assert.Equal(Path.Combine(_dir, "ash.job.txt"), ProjectFiles.Pick(_dir, "ash.job.txt"));
    }

    [Fact] public void New_file_wins_when_a_newer_pc_wrote_it()
    {
        File.WriteAllText(Path.Combine(_dir, "ash.job.txt"), "old");
        File.WriteAllText(Path.Combine(_dir, "lsh.job.txt"), "new");
        Assert.Equal(Path.Combine(_dir, "lsh.job.txt"), ProjectFiles.Pick(_dir, "ash.job.txt"));
    }
}
