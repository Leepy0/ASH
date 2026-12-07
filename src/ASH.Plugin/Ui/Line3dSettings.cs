namespace ASH.Plugin.Ui;

/// <summary>Palette 3D tab state for AGV3DLINE: widths in metres (kept per session) and the kind a button hands to the command.</summary>
public static class Line3dSettings
{
    public const string Wall = "wall", Fence = "fence", Conv = "conv", ConvPicture = "convpic";
    public static double WallM = 0.2, ConvM = 0.6;
    /// <summary>Set by a palette button right before it sends AGV3DLINE; the command takes it and clears it.</summary>
    public static string? Pending;

    public static bool TryParseM(string s, out double m) =>
        (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out m) ||
         double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out m)) && m > 0 && m < 100;

    /// <summary>The block kind AGV3D places (one of AssetKinds.Blocks), shared by the palette's kind box and the ribbon's 3D button.</summary>
    public static string Kind { get; private set; } = ASH.Core.Layout.AssetKinds.Blocks[0];
    public static event System.Action? KindChanged;

    public static void SetKind(string kind)
    {
        if (kind == Kind || System.Array.IndexOf(ASH.Core.Layout.AssetKinds.Blocks, kind) < 0) return;
        Kind = kind;
        KindChanged?.Invoke();
    }

    /// <summary>AGV3D with <paramref name="kind"/> as its keyword answer (the kind without '_'); the kind stays chosen only when the command was sent.</summary>
    public static bool Place(string kind)
    {
        if (!AgvPalette.Send("AGV3D " + kind.Replace("_", ""))) return false;
        SetKind(kind);
        return true;
    }
}
