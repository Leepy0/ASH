using ASH.Core.Settings;

namespace ASH.Tests.Settings;

public class RibbonThemeTests
{
    [Theory]
    [InlineData((short)0, RibbonTheme.DarkIcon)]
    [InlineData(0, RibbonTheme.DarkIcon)]
    [InlineData((short)1, RibbonTheme.LightIcon)]
    [InlineData(1, RibbonTheme.LightIcon)]
    [InlineData(null, RibbonTheme.DarkIcon)]
    [InlineData("abc", RibbonTheme.DarkIcon)]
    [InlineData(7, RibbonTheme.DarkIcon)]
    public void IconHex_follows_colortheme(object? v, string expected) => Assert.Equal(expected, RibbonTheme.IconHex(v));
}
