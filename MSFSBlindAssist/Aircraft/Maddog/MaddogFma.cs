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

    /// <summary>
    /// One autopilot button's OWN state, from the annunciator's mode numbers: the MD-80's buttons have no lights, so the window used to
    /// show the whole axis's mode on every button ("AUTOLAND: Heading hold"), which read as if each button had that state. Now each says
    /// whether ITS mode is engaged or armed: "Active", "Active, Localizer track", "Armed", or "Off" / "Not armed". A localizer is the
    /// ILS button's while the glideslope is captured or armed by it, otherwise VOR LOC's. Null for a button that is not a mode button.
    /// </summary>
    public static string? ButtonState(string button, int roll, int armRoll, int pitch, int thrust)
    {
        bool loc = roll is 6 or 7, glide = pitch is 8 or 9;
        string Active(int r) => Roll.TryGetValue(r, out var w) ? "Active, " + w : "Active";
        string ActiveP(int p) => Pitch.TryGetValue(p, out var w) ? "Active, " + w : "Active";
        string ActiveT(int t) => Thrust.TryGetValue(t, out var w) ? "Active, " + w : "Active";
        return button switch
        {
            "AUTOLAND" => roll is 11 or 12 or 13 ? Active(roll) : armRoll == 1 ? (loc ? "Armed, " + Roll[roll] : "Armed") : "Not armed",
            "ILS" => armRoll == 2 ? (loc ? "Armed, " + Roll[roll] : "Armed") : loc && glide && armRoll != 1 ? Active(roll) : "Not armed",
            "VOR LOC" => armRoll is 3 or 4 ? "Armed" : roll is 3 or 4 or 5 || (loc && !glide && armRoll is not (1 or 2)) ? Active(roll) : "Off",
            "NAV" => armRoll == 13 ? "Armed" : roll is 14 or 15 or 16 ? Active(roll) : "Off",
            "Heading select" => roll == 2 ? "Active" : "Off",
            "Heading hold" => roll == 1 ? "Active" : "Off",
            "VNAV" => pitch is >= 16 and <= 22 ? ActiveP(pitch) : "Off",
            "Altitude hold" => pitch == 3 ? "Active" : pitch == 2 ? "Capturing" : "Off",
            "Vertical speed" => pitch == 1 ? "Active" : "Off",
            "IAS MACH" => pitch is 4 or 5 ? ActiveP(pitch) : "Off",
            "Turbulence" => pitch == 6 ? "Active" : "Off",
            "TO/GA" => pitch is 7 or 10 ? ActiveP(pitch) : "Off",
            "SPD SEL" => thrust is 6 or 11 or 26 ? ActiveT(thrust) : "Off",
            "MACH SEL" => thrust is 5 or 12 ? ActiveT(thrust) : "Off",
            "EPR LIM" => thrust is (>= 14 and <= 19) or 28 ? ActiveT(thrust) : "Off",
            "FMS OVRD" => thrust is 24 or 25 ? ActiveT(thrust) : "Off",
            _ => null,
        };
    }

    /// <summary>The whole annunciator in one line, for the window's first row: "Steering heading hold, Land armed. Pitch altitude hold. Thrust speed."</summary>
    public static string Summary(int thrust, int roll, int armRoll, int pitch, int armPitch)
    {
        static string Or(string s, string blank) => s.Length > 0 ? s : blank;
        string r = Or(Word(Roll, roll), "no mode"), a = Word(ArmedRoll, armRoll);
        string p = Or(Word(Pitch, pitch), "no mode"), ap = Word(ArmedPitch, armPitch);
        return $"Steering {r}{(a.Length > 0 ? $", {a} armed" : "")}. Pitch {p}{(ap.Length > 0 ? $", {ap} armed" : "")}. Thrust {Or(Word(Thrust, thrust), "no mode")}.";
    }

    /// <summary>The words for a mode number; "" when the window is blank, "mode N" for a number the tables lack.</summary>
    public static string Word(IReadOnlyDictionary<int, string> table, double? value)
    {
        if (value is not double v || Math.Round(v) == 0) return "";
        int i = (int)Math.Round(v);
        return table.TryGetValue(i, out var w) ? w : $"mode {i}";
    }
}
