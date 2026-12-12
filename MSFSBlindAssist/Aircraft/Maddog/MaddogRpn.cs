using System.Globalization;

namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>
/// The Maddog X's two ways in, as calculator strings (measured live 2026-12-12, v2.1.283):
/// a SET COMMAND, <c>16777216 &lt;param&gt; * &lt;id&gt; + (&gt;L:maddogEventIDParam)</c> — Leonardo's own external-control channel,
/// ids from its List of Commands, the parameter one byte and only 0-127 of it usable — and a CLICK on a cockpit hot
/// spot, <c>&lt;mouse flag&gt; &lt;event&gt; + (&gt;L:&lt;group&gt;_event)</c>, which is exactly what the cockpit model sends. The module
/// consumes both, so two writes must be at least <see cref="GapMs"/> apart.
/// </summary>
internal static class MaddogRpn
{
    public const int GapMs = 130, KnobGapMs = 90;

    /// <summary>The pause after a write. At 90 ms one press in 24 was lost, at 110 none (measured on the CDU keys); a knob's
    /// notches stay at the 90 ms its turning speed was measured at, and every knob is read back.</summary>
    public static int GapAfter(string rpn) =>
        rpn.StartsWith(WheelUp + " ", StringComparison.Ordinal) || rpn.StartsWith(WheelDown + " ", StringComparison.Ordinal)
        || rpn.Contains("(>K:", StringComparison.Ordinal) ? KnobGapMs : GapMs;

    /// <summary>The largest parameter the set channel carries: above it the product leaves the signed 32-bit range.</summary>
    public const int MaxParam = 127;

    public const string LeftPress = "536870912", RightPress = "2147483648.0", LeftRelease = "131072", RightRelease = "524288",
        WheelUp = "16384", WheelDown = "8192";

    public static string Set(int id, int param)
    {
        if (param is < 0 or > MaxParam) throw new ArgumentOutOfRangeException(nameof(param), param, "the set channel carries 0-127");
        return string.Create(CultureInfo.InvariantCulture, $"16777216 {param} * {id} + (>L:maddogEventIDParam,number)");
    }

    public static string Click(string group, int ev, string flag) =>
        string.Create(CultureInfo.InvariantCulture, $"{flag} {ev} + (>L:{group}_event,number)");

    /// <summary>A map row's click: "group:event" with a mouse flag, or "k:EVENT" as a plain simulator event.</summary>
    public static string Click(string spot, string flag)
    {
        int colon = spot.IndexOf(':');
        string group = spot[..colon], ev = spot[(colon + 1)..];
        return group == "k" ? $"(>K:{ev})" : Click(group, int.Parse(ev, CultureInfo.InvariantCulture), flag);
    }

    public static string KeyEvent(string ev, double? value = null) =>
        value is double v ? $"{v.ToString("0.####", CultureInfo.InvariantCulture)} (>K:{ev})" : $"(>K:{ev})";
}
