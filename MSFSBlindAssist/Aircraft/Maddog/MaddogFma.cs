namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>
/// The Maddog X's flight mode annunciator: the module exports the mode NUMBERS (<c>md_ipc_fma_*</c>), and its drawing code
/// picks the words. The tables were read out of that code (v2.1.283 MD-82 module, 2026-12-12). Pure.
/// </summary>
internal static class MaddogFma
{
    public static readonly IReadOnlyDictionary<int, string> Thrust = new Dictionary<int, string>
    {
        [1] = "A T S off", [2] = "Clamp", [3] = "Retard", [4] = "Alpha speed", [5] = "Mach", [6] = "Speed", [7] = "Flap limit", [8] = "Slat limit",
        [9] = "V M O limit", [10] = "M M O limit", [11] = "Speed A T L", [12] = "Mach A T L", [13] = "Low limit", [14] = "E P R takeoff", [15] = "E P R flex",
        [16] = "E P R go around", [17] = "E P R M C T", [18] = "E P R climb", [19] = "E P R cruise", [20] = "F M S E P R", [21] = "F M S idle",
        [22] = "F M S speed", [23] = "Clamp F M S", [24] = "Override speed", [25] = "Override limit", [26] = "Clamp speed", [27] = "Wind shear", [28] = "E P R select",
        [29] = "Performance climb", [30] = "Performance cruise", [31] = "Performance descent", [98] = "Autoland test",
    };

    public static readonly IReadOnlyDictionary<int, string> Roll = new Dictionary<int, string>
    {
        [1] = "Heading hold", [2] = "Heading select", [3] = "VOR capture", [4] = "VOR track", [5] = "VOR course", [6] = "Localizer capture",
        [7] = "Localizer track", [8] = "Takeoff", [9] = "Wings level", [10] = "Go around", [11] = "Autoland", [12] = "Align", [13] = "Rollout",
        [14] = "Nav", [15] = "Nav capture", [16] = "Nav track", [98] = "Flight test",
    };

    public static readonly IReadOnlyDictionary<int, string> Pitch = new Dictionary<int, string>
    {
        [1] = "Vertical speed", [2] = "Altitude capture", [3] = "Altitude hold", [4] = "IAS", [5] = "Mach", [6] = "Turbulence", [7] = "Takeoff",
        [8] = "Glideslope capture", [9] = "Glideslope track", [10] = "Go around", [11] = "Autoland", [12] = "Flare", [13] = "No flare", [14] = "Rollout",
        [15] = "Speed low", [16] = "VNAV climb", [17] = "VNAV capture", [18] = "VNAV descent", [19] = "VNAV level", [20] = "Performance climb",
        [21] = "Performance descent", [22] = "Performance cruise", [23] = "Wind shear", [98] = "Test",
    };

    public static readonly IReadOnlyDictionary<int, string> ArmedRoll = new Dictionary<int, string>
    {
        [1] = "Land", [2] = "ILS", [3] = "VOR or localizer", [4] = "VOR or localizer", [10] = "Go around", [11] = "Go around flight director", [12] = "Go around manual",
        [13] = "Nav", [14] = "Wind shear auto", [15] = "Wind shear flight director", [98] = "Preflight",
    };

    public static readonly IReadOnlyDictionary<int, string> ArmedPitch = new Dictionary<int, string> { [5] = "Altitude", [6] = "Altitude" };

    /// <summary>The warning lamps beside the annunciator: CM1_fma_adv01..12.</summary>
    public static readonly IReadOnlyDictionary<string, string> Lamps = new Dictionary<string, string>
    {
        ["CM1_fma_adv01"] = "Autopilot disconnect", ["CM1_fma_adv02"] = "Throttle", ["CM1_fma_adv04"] = "ILS fail", ["CM1_fma_adv05"] = "Horizon fail",
        ["CM1_fma_adv06"] = "Heading fail", ["CM1_fma_adv07"] = "No autoland", ["CM1_fma_adv08"] = "Autopilot trim", ["CM1_fma_adv09"] = "Monitor",
    };

    /// <summary>The words for a mode number; "" when the window is blank, "mode N" for a number the tables lack.</summary>
    public static string Word(IReadOnlyDictionary<int, string> table, double? value)
    {
        if (value is not double v || Math.Round(v) == 0) return "";
        int i = (int)Math.Round(v);
        return table.TryGetValue(i, out var w) ? w : $"mode {i}";
    }
}
