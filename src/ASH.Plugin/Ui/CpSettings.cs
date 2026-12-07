using ASH.Core.Traffic;

namespace ASH.Plugin.Ui;

/// <summary>CP placement state shared by the palette and AGVCP.</summary>
public sealed class CpSettings
{
    public static CpSettings Current { get; } = new CpSettings();

    private string _type = "traffic";

    /// <summary>Setting Type also resets Prefix and Cap to the type's defaults (unlimited for every type).</summary>
    public string Type
    {
        get => _type;
        set { _type = value ?? ""; Prefix = AutoNamer.PrefixFor(_type); Cap = CpTypes.DefaultCap(_type); }
    }

    public string Group { get; set; } = "G1"; // matches the default ProjectSettings.Groups
    public string Prefix { get; set; } = "T";
    public int Cap { get; set; } = CpTypes.DefaultCap("traffic");
    public bool DetailedMode { get; set; }

    /// <summary>Raised after <see cref="Place"/> kept a new type: the palette's type cells and the ribbon's CP button show it.</summary>
    public event System.Action? TypeChanged;

    /// <summary>AGVCP with <paramref name="type"/> (palette type cell, ribbon CP list). The same type again keeps an edited prefix/CAP.
    /// A new type is set before sending (AGVCP must see it whether ZWCAD queues or runs the command at once) and put back with prefix and CAP when the send is refused.</summary>
    public bool Place(string type)
    {
        if (Type == type) return AgvPalette.Send("AGVCP");
        var (oldType, oldPrefix, oldCap) = (_type, Prefix, Cap);
        Type = type; // also resets Prefix and Cap to the type's defaults
        if (!AgvPalette.Send("AGVCP")) { _type = oldType; Prefix = oldPrefix; Cap = oldCap; return false; }
        TypeChanged?.Invoke();
        return true;
    }
}
