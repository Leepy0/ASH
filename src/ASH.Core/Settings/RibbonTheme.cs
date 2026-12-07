namespace ASH.Core.Settings;

/// <summary>Ribbon icon colour from the ZWCAD COLORTHEME value (0 = dark, 1 = light; AutoCAD convention, not confirmed on ZWCAD).</summary>
public static class RibbonTheme
{
    public const string DarkIcon = "#D1D5DB";
    public const string LightIcon = "#4B5563";

    /// <summary>Light only for a value that reads as 1; null, unreadable or any other value = dark (the dark ribbon is the common case).</summary>
    public static string IconHex(object? colorTheme)
    {
        try { return colorTheme != null && System.Convert.ToInt32(colorTheme) == 1 ? LightIcon : DarkIcon; }
        catch (System.Exception) { return DarkIcon; }
    }
}
