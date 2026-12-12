namespace MSFSBlindAssist.Services.NanoVg;

/// <summary>A NanoVG fill colour, four floats from 0 to 1.</summary>
public readonly record struct NvgRgba(float R, float G, float B, float A)
{
    private static readonly (string Name, float R, float G, float B)[] Named =
    {
        ("green", 0, 1, 0), ("amber", 1, 0.6f, 0), ("cyan", 0, 1, 1), ("magenta", 1, 0, 1),
        ("white", 1, 1, 1), ("red", 1, 0, 0), ("yellow", 1, 1, 0), ("grey", 0.5f, 0.5f, 0.5f), ("black", 0, 0, 0),
    };

    /// <summary>The nearest named colour by RGB distance ("?" for no colour).</summary>
    public static string NameOf(NvgRgba? c) => c is not { } v ? "?"
        : Named.MinBy(n => (v.R - n.R) * (v.R - n.R) + (v.G - n.G) * (v.G - n.G) + (v.B - n.B) * (v.B - n.B)).Name;
}
