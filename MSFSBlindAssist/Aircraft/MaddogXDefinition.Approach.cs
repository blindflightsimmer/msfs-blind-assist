using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>"Localizer alive" and "Glideslope alive" off the captain's ILS receiver: the aircraft's own crew calls for them have
/// no sound in the Immersive Audio pack, and the needles leaving their stops can otherwise only be seen. Also the airframe's
/// figures for visual guidance and the flare tones.</summary>
public sealed partial class MaddogXDefinition
{
    internal const string AliveKey = "MDX_ILS_ALIVE", CdiKey = "MDX_CDI1", GsiKey = "MDX_GSI1", HasLocKey = "MDX_HASLOC1", HasGsKey = "MDX_HASGS1";

    /// <summary>One needle: pinned at its stop first, then moving. Spoken once; armed again by the ground or by losing the station.</summary>
    internal sealed class NeedleAlive(double stop)
    {
        private bool _pinned, _spoken;

        public bool Process(double deflection, bool received, bool onGround)
        {
            if (!received || onGround) { _pinned = _spoken = false; return false; }
            double d = Math.Abs(deflection);
            if (d >= stop * 0.97) { _pinned = true; return false; }
            if (!_pinned || _spoken || d > stop * 0.88) return false;
            return _spoken = true;
        }
    }

    private readonly NeedleAlive _locAlive = new(127), _gsAlive = new(119);

    private static void AddApproachVariables(Dictionary<string, SimVarDefinition> vars)
    {
        const SimVarType S = SimVarType.SimVar;
        foreach (var (key, name) in new[] { (CdiKey, "NAV CDI:1"), (GsiKey, "NAV GSI:1"), (HasLocKey, "NAV HAS LOCALIZER:1"), (HasGsKey, "NAV HAS GLIDE SLOPE:1") })
        {
            vars[key] = Silent(name, name, S, key is HasLocKey or HasGsKey ? "bool" : "number");
        }
        // the Ctrl+M row for both calls
        vars[AliveKey] = new SimVarDefinition
        {
            Name = "MSFSBA_MDX_ILSALIVE", DisplayName = "Localizer and glideslope alive call-outs", Type = SimVarType.LVar,
            UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true,
        };
    }

    private bool ProcessNeedles(string key, double value, ScreenReaderAnnouncer announcer)
    {
        if (key is HasLocKey or HasGsKey or AliveKey) return true;
        if (key is not (CdiKey or GsiKey)) return false;
        bool loc = key == CdiKey;
        bool received = _sim?.GetCachedVariableValue(loc ? HasLocKey : HasGsKey) is > 0.5;
        if ((loc ? _locAlive : _gsAlive).Process(value, received, _onGround) && !announcer.Suppressed && !Muted(AliveKey))
            announcer.Announce(loc ? "Localizer alive" : "Glideslope alive");
        return true;
    }

    /// <summary>MD-80: the simulator's height reference stands 9.3 feet above the ground on the wheels (measured) and about 11 in
    /// the flare; the manual starts a gentle flare at about 20 feet. The glidepath figure is the usual 50 feet over the
    /// threshold plus that reference. Not yet checked against an autoland. The flare attitude is a first estimate, about 2 degrees
    /// above the approach: an MD-83 on 28/40 flaps flew the approach at 4.2 to 4.9 degrees (KMCO, 2026-12-21), so the earlier
    /// target of 5 asked for no flare and it touched down at 464 fpm on the tone.</summary>
    public override VisualGuidanceProfile GetVisualGuidanceProfile() => new()
    {
        TypicalApproachAoaDeg = 5.5,
        ReferenceVrefKnots = 135,
        GlideslopeAltitudeBiasFt = 58,
        FlareAltitudeBiasFt = 11,
        FlareTriggerWheelHeightFt = 25,
        FlareTargetPitchDeg = 7,
    };
}
