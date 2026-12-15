namespace ASH.Plugin.Ui;

/// <summary>One row of the check table in the palette: only problems are listed.</summary>
public sealed class FindingRow
{
    public FindingRow(string kind, string target, string message, double x, double y, bool hasLocation, bool warning = false, bool note = false, string? handle = null)
    {
        Kind = kind; Target = target; Message = message; X = x; Y = y; HasLocation = hasLocation; Warning = warning; Note = note; Handle = handle;
    }

    public string Kind { get; }
    public string Target { get; }
    public string Message { get; }
    public double X { get; }
    public double Y { get; }
    public bool HasLocation { get; }
    /// <summary>A check finding that does not block a model.</summary>
    public bool Warning { get; }
    /// <summary>A finding of the static cause analysis: listed as 참고 and not counted, since the counts after a command or a save cannot run it (it reads input.xlsx).</summary>
    public bool Note { get; }
    /// <summary>Drawing handle of the object the finding names, selected when the row is picked; null when there is none.</summary>
    public string? Handle { get; }
}

/// <summary>Where the palette's tables send the drawing: a point to pan to and, when there is one, the object to select.</summary>
internal static class Navigator
{
    public sealed class Target
    {
        public Target(double x, double y, string? handle, bool zoom, bool at) { X = x; Y = y; Handle = handle; Zoom = zoom; At = at; }
        public double X { get; }
        public double Y { get; }
        public string? Handle { get; }
        /// <summary>Zoom in on the spot (the problem list) rather than only pan to it (the finder).</summary>
        public bool Zoom { get; }
        /// <summary>X, Y is a real spot; false = go to the middle of the object instead.</summary>
        public bool At { get; }
    }

    /// <summary>Read by AGVGOTO. The palette cannot touch the drawing itself (only a command may), so it leaves the target here and runs the command.</summary>
    internal static Target? Pending;

    public static void Go(double x, double y, string? handle, bool zoom = false, bool at = true)
    {
        Pending = new Target(x, y, handle, zoom, at);
        AgvPalette.Send("AGVGOTO");
    }
}
