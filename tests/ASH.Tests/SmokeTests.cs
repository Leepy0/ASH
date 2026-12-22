using ASH.Core.Geometry;

namespace ASH.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreAssemblyLoads() => Assert.NotNull(typeof(Point2).Assembly);
}

public class WarmupTests
{
    [Fact]
    public void Warmup_Runs_Clean_And_Leaves_No_File()
    {
        var dir = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lsh-warm-" + System.Guid.NewGuid().ToString("N"))).FullName;
        var said = new System.Collections.Generic.List<string>();
        ASH.Core.Warmup.Run(dir, said.Add);
        Xunit.Assert.Single(said); // only the time: no step failed
        Xunit.Assert.Empty(System.IO.Directory.GetFiles(dir));
        System.IO.Directory.Delete(dir);
    }
}
