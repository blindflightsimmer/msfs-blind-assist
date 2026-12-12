using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>What the Maddog X's First Officer and the universal automation need from the definition beyond the panels.</summary>
public sealed partial class MaddogXDefinition
{
    /// <summary>Reads the First Officer uses that no panel shows: key, variable, type, units. Registered on request.</summary>
    private static readonly (string Key, string Name, SimVarType Type, string Units)[] FirstOfficerReads =
    {
        ("MDX_FO_APU_RPM", "ovhd_apu_needle2", SimVarType.LVar, "number"),      // percent; needle1 is only the units dial
        ("MDX_FO_LOAD_L", "ovhd_acload_needle1", SimVarType.LVar, "number"),
        ("MDX_FO_LOAD_R", "ovhd_acload_needle3", SimVarType.LVar, "number"),
        ("MDX_FO_THR1", "ped_throttle1_lever1", SimVarType.LVar, "number"),
        ("MDX_FO_THR2", "ped_throttle2_lever1", SimVarType.LVar, "number"),
        ("MDX_FO_WSHR_TEST", "CM1_wndshr_adv2", SimVarType.LVar, "number"),
        ("MDX_FO_HAS_AUTOBRAKE", "md_has_autobrake", SimVarType.LVar, "number"),
        ("MDX_FO_SEA_HG", "SEA LEVEL PRESSURE", SimVarType.SimVar, "inHg"),
    };

    /// <summary>The bank limit selector, for the First Officer.</summary>
    internal static MaddogControlMap.Control BankLimitControl => BankControl;

    private void AddFirstOfficerVariables(Dictionary<string, SimVarDefinition> vars)
    {
        foreach (var (key, name, type, units) in FirstOfficerReads) vars.TryAdd(key, Fresh(name, name, type, units));
    }

    // ---------------- universal automation (auto-autopilot) ----------------

    public override bool? IsAutopilotEngaged(SimConnectManager simConnect) =>
        simConnect.GetCachedVariableValue(ApOn) is double v ? v > 0.5 : null;

    public override void EngageAutopilot(SimConnectManager simConnect)
    {
        if (simConnect.CalcWriteCanLand) _ = SendAsync(simConnect, MaddogRpn.Set(69666, 1));
    }

    public override bool AutopilotEngageWaitsForState => true;
    public override int AutopilotEngageRetryIntervalMs => ToggleAutopilotEngageRetryIntervalMs;
    public override int MinimumAutopilotEngageAltitudeAgl => 500;
    public override string? TakeoffCalloutFeedKey => TakeoffIasKey;
}
