namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>Which of the two FMS control display units.</summary>
public enum MaddogCduUnit
{
    Captain = 1,
    FirstOfficer = 2,
}

/// <summary>One decoded CDU screen: 14 rows of exactly 24 characters, blanks kept, and the raw area it came from (lights and
/// character attributes, <see cref="MaddogCduText"/>).</summary>
public sealed class MaddogCduScreen
{
    public MaddogCduUnit Unit { get; init; }
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();
    internal byte[] Raw { get; init; } = Array.Empty<byte>();

    public string Title => Lines.Count > 0 ? Lines[0].Trim() : string.Empty;

    /// <summary>Every cell empty: an unpowered unit, or the FMS between two pages.</summary>
    public bool IsBlank => Lines.All(string.IsNullOrWhiteSpace);

    public bool SameContent(MaddogCduScreen other) => Unit == other.Unit && Raw.AsSpan().SequenceEqual(other.Raw);
}

/// <summary>The FMS blanks its screen for a moment between pages: the window keeps the old page until a blank has lasted
/// <see cref="SettleMs"/>. Pure.</summary>
public sealed class MaddogCduBlankHold
{
    public const int SettleMs = 1000;
    private DateTime? _blankSince;

    public bool ShouldShow(MaddogCduScreen screen, DateTime now)
    {
        if (!screen.IsBlank) { _blankSince = null; return true; }
        _blankSince ??= now;
        return (now - _blankSince.Value).TotalMilliseconds >= SettleMs;
    }

    public TimeSpan BlankFor(DateTime now) => _blankSince is { } s ? now - s : TimeSpan.Zero;

    public void Reset() => _blankSince = null;
}
