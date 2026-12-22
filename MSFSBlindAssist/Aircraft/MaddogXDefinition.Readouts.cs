using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.Hotkeys;
using MSFSBlindAssist.Services;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// The Maddog X's read-outs, call-outs and hotkeys. The stock engine, fuel, weight, gear, flap and altimeter variables all
/// follow the aircraft (checked live 2026-12-12); SPOILERS ARMED does not, so the spoiler lever's own animation is read
/// (100 = armed).
/// </summary>
public sealed partial class MaddogXDefinition
{
    /// <summary>The DC-9-80 flap lever. The slats move on their own after the first detent.</summary>
    internal static readonly string[] FlapDetents =
        { "Flaps up, slats retracted", "Flaps 0, slats extended", "Flaps 11", "Flaps 15", "Flaps 28", "Flaps 40" };

    internal const string FlapsKey = "MDX_FLAPS", FlapAngleKey = "MDX_FLAP_ANGLE", SlatKey = "MDX_SLATS", GearKey = "MDX_GEAR_POS",
        SpoilerKey = "MDX_SPOILERS", SpeedbrakeKey = "MDX_SPDBRK_POS", ParkKey = "MDX_PARKBRK", StallKey = "MDX_STALL",
        FuelKey = "MDX_FUEL", FuelLeftKey = "MDX_FUEL_L", FuelCenterKey = "MDX_FUEL_C", FuelRightKey = "MDX_FUEL_R", WeightKey = "MDX_WEIGHT",
        DistanceKey = "MDX_DIST", TrimKey = "MDX_TRIM", TrimToKey = "MDX_TRIM_TO", CgToKey = "MDX_CG_TO", FlapToKey = "MDX_FLAP_TO",
        FlapSelectorKey = "MDX_FLAP_SEL", RudderTrimKey = "MDX_TRIM_RUD", AileronTrimKey = "MDX_TRIM_AIL",
        TakeoffIasKey = "MDX_TO_IAS", TakeoffV1Key = "MDX_TO_V1", TakeoffVrKey = "MDX_TO_VR", TakeoffV2Key = "MDX_TO_V2",
        BaroKey = "MDX_BARO1", Baro2Key = "MDX_BARO2", Baro3Key = "MDX_BARO3";

    internal static readonly string[] BugKeys = { "MDX_BUG1", "MDX_BUG2", "MDX_BUG3", "MDX_BUG4" };

    /// <summary>Panel read-out rows that are not map rows.</summary>
    private static readonly (string Panel, string[] Keys)[] ReadoutRows =
    {
        (EnginePanel, new[]
        {
            "MDX_EPR1", "MDX_EPR2", "MDX_N1_1", "MDX_N1_2", "MDX_N2_1", "MDX_N2_2", "MDX_EGT1", "MDX_EGT2", "MDX_FF1", "MDX_FF2",
            "MDX_OILP1", "MDX_OILP2", "MDX_OILT1", "MDX_OILT2",
        }),
        (FuelPanel, new[] { FuelKey, FuelLeftKey, FuelCenterKey, FuelRightKey, WeightKey }),
        (AltimeterPanel, new[] { BaroKey, Baro2Key, Baro3Key, BugKeys[0], BugKeys[1], BugKeys[2], BugKeys[3] }),
        (FlapPanel, new[] { FlapsKey, FlapAngleKey, SlatKey, SpeedbrakeKey, SpoilerKey }),
        (TrimPanel, new[] { TrimKey, RudderTrimKey, AileronTrimKey }),
        (ComputerPanel, new[] { CgToKey, FlapToKey, TrimToKey, TrimKey, FlapSelectorKey }),
        (RadiosPanel, RadioKeys),
        ("Hydraulics", new[] { "MDX_HYDP1", "MDX_HYDP2" }),
        ("Pressurization", new[] { "MDX_CABALT" }),
    };

    /// <summary>Buttons this definition works itself: panel, key, label.</summary>
    internal static readonly (string Panel, string Key, string Label)[] OwnButtons =
    {
        (AltimeterPanel, "MDX_QNH", "Set all altimeters to the local pressure"),
        (AltimeterPanel, "MDX_STD", "Set the captain and first officer altimeters to standard"),
        (AltimeterPanel, "MDX_BARODLG", "Altimeter setting window"),
        (AltimeterPanel, "MDX_BUGDLG", "Speed bugs, takeoff speeds and decision height window"),
        (RadiosPanel, "MDX_RADIODLG", "Radios window"),
        (ComputerPanel, "MDX_COMPDLG", "Takeoff computer window"),
        (ComputerPanel, "MDX_TRIMSET", "Set the stabilizer trim the computer shows"),
    };

    private void AddReadoutVariables(Dictionary<string, SimVarDefinition> vars)
    {
        const SimVarType S = SimVarType.SimVar;
        AddApproachVariables(vars);
        foreach (var (_, key, label) in OwnButtons) vars[key] = PushRow(key, label);
        vars[FlapsKey] = Watched("FLAPS HANDLE INDEX", "Flap lever",
            Enumerable.Range(0, FlapDetents.Length).ToDictionary(i => (double)i, i => FlapDetents[i]), S);
        vars[GearKey] = Watched("GEAR HANDLE POSITION", "Landing gear lever", new() { [0] = "Up", [1] = "Down" }, S, "bool");
        vars[ParkKey] = Watched("BRAKE PARKING POSITION", "Parking brake", new() { [0] = "Released", [1] = "Set" }, S, "bool");
        vars[SpoilerKey] = Watched("ped_brake_lever2", "Ground spoilers armed", new());
        vars[SpeedbrakeKey] = Watched("ped_brake_lever1", "Speedbrake and spoilers", new());
        vars[StallKey] = Watched("STALL WARNING", "Stall warning", new() { [0] = "Off", [1] = "Stall" }, S, "bool");
        vars[FlapAngleKey] = Fresh("TRAILING EDGE FLAPS LEFT ANGLE", "Flap angle", S, "degrees");
        vars[SlatKey] = Fresh("l_slat_MD", "Slats");
        var dial = Fresh("ped_flap_to_readout1", "Dial-a-flap, takeoff flap selector");
        dial.ValueDescriptions = new Dictionary<double, string>(MaddogFlaps.DialChoices);
        dial.ValueToDescriptionKey = drum => Math.Round(MaddogFlaps.Dialled(drum));
        vars[FlapSelectorKey] = dial;
        vars[FuelKey] = Fresh("FUEL TOTAL QUANTITY WEIGHT", "Total fuel", S, "kilograms");
        vars[FuelLeftKey] = Fresh("md_ipc_fuelleft", "Left tank");
        vars[FuelCenterKey] = Fresh("md_ipc_fuelcenter", "Center tank");
        vars[FuelRightKey] = Fresh("md_ipc_fuelright", "Right tank");
        vars[WeightKey] = Fresh("TOTAL WEIGHT", "Gross weight", S, "kilograms");
        vars[DistanceKey] = Fresh("md_distance_to_dest", "Distance to destination");
        vars[TrimKey] = Fresh("md_ipc_trim", "Stabilizer trim");
        vars[TrimToKey] = Fresh("ped_trim_strip1", "Takeoff computer trim");
        vars[CgToKey] = Fresh("ped_cg_strip1", "Takeoff computer center of gravity");
        vars[FlapToKey] = Fresh("ped_flap_strip1", "Takeoff computer flap");
        vars[RudderTrimKey] = Fresh("ped_rudder_trim_indicator1", "Rudder trim indicator");
        vars[AileronTrimKey] = Fresh("ped_aileron_trim_indicator1", "Aileron trim indicator");
        vars[BaroKey] = Fresh("KOHLSMAN SETTING HG:1", "Captain altimeter", S, "inHg");
        vars[Baro2Key] = Fresh("CM2_alt_hg_strip4", "First officer altimeter");   // the row's text is composed from all four digits
        vars[Baro3Key] = Fresh("stbyalt_hg_strip4", "Standby altimeter");
        AddAltimeterWindows(vars);
        for (int i = 0; i < 4; i++) vars[BugKeys[i]] = Fresh($"CM1_ASI_needle{4 + i}", $"Speed bug {i + 1}");
        for (int e = 1; e <= 2; e++)
        {
            string w = e == 1 ? "Left engine" : "Right engine";
            vars[$"MDX_EPR{e}"] = Fresh($"TURB ENG PRESSURE RATIO:{e}", $"{w} EPR", S, "ratio");
            vars[$"MDX_N1_{e}"] = Fresh($"TURB ENG N1:{e}", $"{w} N1", S, "percent");
            vars[$"MDX_N2_{e}"] = Fresh($"TURB ENG N2:{e}", $"{w} N2", S, "percent");
            vars[$"MDX_EGT{e}"] = Fresh($"ENG EXHAUST GAS TEMPERATURE:{e}", $"{w} EGT", S, "celsius");
            vars[$"MDX_FF{e}"] = Fresh($"TURB ENG FUEL FLOW PPH:{e}", $"{w} fuel flow", S, "pounds per hour");
            vars[$"MDX_OILP{e}"] = Fresh($"ENG OIL PRESSURE:{e}", $"{w} oil pressure", S, "psi");
            vars[$"MDX_OILT{e}"] = Fresh($"ENG OIL TEMPERATURE:{e}", $"{w} oil temperature", S, "celsius");
            vars[$"MDX_HYDP{e}"] = Fresh($"HYDRAULIC PRESSURE:{e}", $"{(e == 1 ? "Left" : "Right")} hydraulic pressure", S, "psi");
        }
        vars["MDX_CABALT"] = Fresh("PRESSURIZATION CABIN ALTITUDE", "Cabin altitude", S, "feet");
        vars[TakeoffIasKey] = new SimVarDefinition
        {
            Name = "AIRSPEED INDICATED", DisplayName = "Take-off call-out airspeed", Type = S, Units = "knots",
            UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true, HighFrequency = true, ExcludeFromMonitorManager = true,
        };
        foreach (var (key, name) in new[] { (TakeoffV1Key, "V1 call-out"), (TakeoffVrKey, "Rotate call-out"), (TakeoffV2Key, "V2 call-out") })
            vars[key] = new SimVarDefinition
            {
                Name = "MSFSBA_" + key, DisplayName = name, Type = SimVarType.LVar, UpdateFrequency = UpdateFrequency.Continuous,
                IsAnnounced = true, ExcludeFromBatch = true,
            };
    }

    private bool HandleOwnButton(string key, SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        switch (key)
        {
            case "MDX_QNH": SetLocalPressure(sim, announcer); return true;
            case "MDX_STD": if (CanCalc(sim, announcer, "Altimeters")) _ = SetBaroAsync(sim, announcer, 29.92, standbyToo: false); return true;
            case "MDX_BARODLG": if (Form.ActiveForm is { } owner) ShowBaroDialog(sim, announcer, owner); return true;
            case "MDX_BUGDLG": ShowSpeedsWindow(sim, announcer); return true;
            case "MDX_RADIODLG": ShowRadiosWindow(sim, announcer); return true;
            case "MDX_COMPDLG": ShowComputerWindow(sim, announcer); return true;
            case "MDX_TRIMSET": _ = TrimToComputerAsync(sim, announcer); return true;
        }
        return false;
    }

    // ---------------- monitoring ----------------

    private readonly TakeoffVSpeedCallouts _takeoffCallouts = new();
    private bool _onGround = true;
    private bool? _spoilersArmed, _spoilersOut;
    private DateTime _lastSpeedScan = DateTime.MinValue;
    private (double V1, double Vr, double V2) _speeds;

    public override void StartDisplayMonitoring(SimConnectManager simConnect)
    {
        _sim = simConnect;
        StartWatch();
        base.StartDisplayMonitoring(simConnect);
    }

    public override void StopDisplayMonitoring(SimConnectManager simConnect)
    {
        StopWatch();
        base.StopDisplayMonitoring(simConnect);
    }

    public override void OnSwitchedAway()
    {
        StopWatch();
        _memory.Dispose();
        CloseFieldWindows();
        base.OnSwitchedAway();
    }

    public override void ResetAnnouncementBaselines()
    {
        _takeoffCallouts.Reset();
        base.ResetAnnouncementBaselines();
    }

    public override void OnSimContextReset()
    {
        _takeoffCallouts.Reset();
        ResetWarnings();
        ResetAdvisories();
        _spoilersArmed = _spoilersOut = null;
        base.OnSimContextReset();
    }

    /// <summary>Values this definition uses itself; none is spoken by the generic path.</summary>
    private static readonly HashSet<string> SilentKeys = new()
    {
        VariantKey, UnitKey, FmaThrust, FmaArmRoll, FmaArmPitch, FmaRoll, FmaPitch, FmaRow, MessagesKey, TakeoffV1Key, TakeoffVrKey, TakeoffV2Key,
        HgStrip(Baro2Key, 1), HgStrip(Baro2Key, 2), HgStrip(Baro2Key, 3), HgStrip(Baro2Key, 4),
        HgStrip(Baro3Key, 1), HgStrip(Baro3Key, 2), HgStrip(Baro3Key, 3), HgStrip(Baro3Key, 4),
    };

    public override bool ProcessSimVarUpdate(string varName, double value, ScreenReaderAnnouncer announcer)
    {
        _announcer = announcer;
        if (ProcessLamp(varName, value, announcer) || ProcessNeedles(varName, value, announcer)) return true;
        switch (varName)
        {
            case "SIM_ON_GROUND":
                _onGround = value >= 0.5;
                break;
            case TakeoffIasKey:
                ProcessAirspeed(value, announcer);
                return true;
            case SpoilerKey:
                // 25 at rest, up to 75 with the lever's travel, 100 armed (the module writes 100 when armed)
                bool armed = value > 90;
                if (_spoilersArmed is bool wasArmed && wasArmed != armed && !Muted(SpoilerKey))
                    announcer.Announce(armed ? "Ground spoilers armed" : "Ground spoilers disarmed");
                _spoilersArmed = armed;
                return true;
            case SpeedbrakeKey:
                bool isOut = value > 50;
                if (_spoilersOut is bool wasOut && wasOut != isOut && !Muted(SpeedbrakeKey))
                    announcer.Announce(!isOut ? "Spoilers retracted" : _onGround ? "Spoilers deployed" : "Speedbrake extended");
                _spoilersOut = isOut;
                return true;
        }
        // With an angle dialled the index has no name for that detent, so the lever itself is read and said.
        if (varName == FlapsKey && _sim is { } sc && sc.GetCachedVariableValue(FlapSelectorKey) is double drum && MaddogFlaps.Dialled(drum) > 0)
        {
            if (!announcer.Suppressed && !Muted(FlapsKey)) _ = SayLeverAsync(sc, announcer);
            return true;
        }
        // Mid-pick the list keeps what the pilot chose: the old position written back into it made the screen reader read no change.
        return PickOpen(varName) || SilentKeys.Contains(varName) || AdvisoryKeys.Contains(varName) || base.ProcessSimVarUpdate(varName, value, announcer);
    }

    /// <summary>The take-off call-outs. While slow on the ground the V-speeds are picked up from whichever CDU shows TAKEOFF
    /// REF (no key is pressed); speeds typed in the speeds window stand until a CDU shows others.</summary>
    private void ProcessAirspeed(double knots, ScreenReaderAnnouncer announcer)
    {
        if (_onGround && knots < TakeoffVSpeedCallouts.ArmBelowKnots && _sim is { } sim && DateTime.UtcNow - _lastSpeedScan > TimeSpan.FromSeconds(3))
        {
            _lastSpeedScan = DateTime.UtcNow;
            foreach (var screen in CduScreens(sim))
                if (ParseTakeoffSpeeds(screen.Lines) is { } v) { SetTakeoffSpeeds(v.V1, v.Vr, v.V2); break; }
        }
        var crossed = _takeoffCallouts.ProcessSample(knots, _onGround);
        if (crossed.Count > 0 && !announcer.Suppressed
            && TakeoffVSpeedCallouts.Compose(crossed, c => Muted(c switch { "V1" => TakeoffV1Key, "Rotate" => TakeoffVrKey, _ => TakeoffV2Key })) is string sentence)
            announcer.AnnounceImmediate(sentence);
    }

    internal void SetTakeoffSpeeds(double v1, double vr, double v2)
    {
        _speeds = (v1, vr, v2);
        _takeoffCallouts.SetV1(v1);
        _takeoffCallouts.SetVR(vr);
        _takeoffCallouts.SetV2(v2);
    }

    internal (double V1, double Vr, double V2) TakeoffSpeeds => _speeds;

    /// <summary>V1, VR and V2 from TAKEOFF REF: the label at the right edge of one line, its value at the right of the next.</summary>
    internal static (double V1, double Vr, double V2)? ParseTakeoffSpeeds(IReadOnlyList<string> lines)
    {
        if (lines.Count < 7 || !lines[0].Contains("TAKEOFF", StringComparison.Ordinal)) return null;
        double? Under(string label)
        {
            for (int r = 1; r + 1 < lines.Count; r++)
                if (lines[r].TrimEnd().EndsWith(label, StringComparison.Ordinal))
                {
                    string last = lines[r + 1].TrimEnd().Split(' ')[^1].Replace("KT", "", StringComparison.Ordinal);
                    return double.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out double v) && v is >= 60 and <= 220 ? v : null;
                }
            return null;
        }
        return Under("V1") is double a && Under("VR") is double b && Under("V2") is double c ? (a, b, c) : null;
    }

    // ---------------- hotkeys ----------------

    private static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    public override bool HandleHotkeyAction(HotkeyAction action, SimConnectManager simConnect,
        ScreenReaderAnnouncer announcer, Form parentForm, HotkeyManager hotkeyManager)
    {
        switch (action)
        {
            case HotkeyAction.ReadHeading:
                _ = Speak(simConnect, announcer, HdgWindow, v => $"Heading {v:000}, {Armed(simConnect, Roll(simConnect))}");
                return true;
            case HotkeyAction.ReadSpeed:
                _ = ReadSpeedAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadAltitude:
                _ = Speak(simConnect, announcer, AltWindow, v => $"Altitude {v:0}, {(AltitudeArmed(simConnect) ? "armed" : "not armed")}, {Pitch(simConnect)}");
                return true;
            case HotkeyAction.ReadFCUVerticalSpeedFPA:
                // in IAS or MACH the autopilot's pitch holds a speed of its own, which is not the autothrottle's
                _ = (int)(simConnect.GetCachedVariableValue(FmaPitch) ?? 0) switch
                {
                    4 => Speak(simConnect, announcer, PitchSpeed, v => $"IAS hold, autopilot pitch speed {v:0}"),
                    5 => Speak(simConnect, announcer, PitchSpeed, v => $"Mach hold, autopilot pitch Mach {F2(v > 10 ? v / 1000 : v)}"),
                    _ => Speak(simConnect, announcer, VsWindow, v => $"Vertical speed {v:0}, {Pitch(simConnect)}"),
                };
                return true;
            case HotkeyAction.ReadApproachCapability:
                announcer.AnnounceImmediate(ComposeFma(simConnect));
                return true;
            case HotkeyAction.ReadFlaps:
                _ = ReadFlapsAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadGear:
                _ = ReadGearAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadFuelQuantity:
            case HotkeyAction.ReadFuelInfo:
                _ = ReadFuelAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadWaypointInfo:
                simConnect.RequestSingleValue((int)SimConnectManager.DATA_DEFINITIONS.DEF_GROSS_WEIGHT, "TOTAL WEIGHT", "pounds", "GROSS_WEIGHT");
                return true;
            case HotkeyAction.ReadGrossWeightKg:
                simConnect.RequestSingleValue((int)SimConnectManager.DATA_DEFINITIONS.DEF_GROSS_WEIGHT_KG, "TOTAL WEIGHT", "pounds", "GROSS_WEIGHT_KG");
                return true;
            case HotkeyAction.ReadAltimeter:
                _ = ReadAltimetersAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadDistanceToDest:
                _ = Speak(simConnect, announcer, DistanceKey, v => v <= 0 ? "No route is active in the FMS" : $"{v:0} miles to destination");
                return true;
            case HotkeyAction.ReadDistanceToTOD:
                _ = ReadTopOfDescentAsync(simConnect, announcer);
                return true;
            case HotkeyAction.ReadSpeedGD: ReadBug(0); return true;
            case HotkeyAction.ReadSpeedS: ReadBug(1); return true;
            case HotkeyAction.ReadSpeedF: ReadBug(2); return true;
            case HotkeyAction.ReadSpeedVLS: ReadBug(3); return true;
            case HotkeyAction.ReadSpeedVS:
                announcer.AnnounceImmediate(_speeds.V1 > 0 ? $"V1 {_speeds.V1:0}, VR {_speeds.Vr:0}, V2 {_speeds.V2:0}"
                    : "No takeoff speeds. Enter them on the FMS takeoff page or in the speeds window.");
                return true;
            case HotkeyAction.ReadDisplayUpperECAM:
                announcer.AnnounceImmediate("Overhead annunciator: " + ComposeMessages());
                return true;
            case HotkeyAction.ReadDisplayLowerECAM:
                _ = ReadEnginesAsync(simConnect, announcer);
                return true;

            case HotkeyAction.FCUSetHeading: ShowHeadingDialog(simConnect, announcer, parentForm); return true;
            case HotkeyAction.FCUSetSpeed: ShowSpeedDialog(simConnect, announcer, parentForm); return true;
            case HotkeyAction.FCUSetAltitude: ShowAltitudeDialog(simConnect, announcer, parentForm); return true;
            case HotkeyAction.FCUSetVS: ShowVsDialog(simConnect, announcer, parentForm); return true;
            case HotkeyAction.FCUSetBaro: ShowBaroDialog(simConnect, announcer, parentForm); return true;
            case HotkeyAction.SetNavRadios: ShowRadiosWindow(simConnect, announcer); return true;
            case HotkeyAction.FCUSetAutopilot:
                ShowTrackedWindow(() => new MaddogAutopilotWindow(AutopilotRows(simConnect, announcer), new[] { DialChoice(simConnect, announcer) }, "Maddog"), w => w.ShowForm());
                return true;

            case HotkeyAction.ToggleAutopilot1:
            case HotkeyAction.ToggleAutopilot2: SetAutopilot(simConnect, announcer, !On(simConnect, ApOn)); return true;
            case HotkeyAction.ToggleAutothrust: SetAutothrottle(simConnect, announcer, !On(simConnect, AtOn)); return true;
            case HotkeyAction.ToggleLocalizer: PressFgcp(simConnect, announcer, "MDX_VORLOC"); return true;
            case HotkeyAction.ToggleApproachMode: PressFgcp(simConnect, announcer, "MDX_ILS"); return true;
            case HotkeyAction.FCUHeadingPull: PressFgcp(simConnect, announcer, "MDX_HDGSEL"); return true;
            case HotkeyAction.FCUHeadingPush: PressFgcp(simConnect, announcer, "MDX_HDGHOLD"); return true;
            case HotkeyAction.FCUSpeedPull: PressFgcp(simConnect, announcer, "MDX_SPDSEL"); return true;
            case HotkeyAction.FCUSpeedPush: PressFgcp(simConnect, announcer, "MDX_IASMACH"); return true;
            case HotkeyAction.FCUAltitudePull: PressFgcp(simConnect, announcer, "MDX_ALTARM"); return true;
            case HotkeyAction.FCUAltitudePush: PressFgcp(simConnect, announcer, "MDX_ALTHOLD"); return true;
            case HotkeyAction.FCUVSPull: PressFgcp(simConnect, announcer, "MDX_VERTSPD"); return true;
            case HotkeyAction.FCUVSPush: PressFgcp(simConnect, announcer, "MDX_VNAV"); return true;

            case HotkeyAction.ShowFenixMCDU: ShowCdu(simConnect, announcer, 1); return true;
            case HotkeyAction.ShowPMDGEFB: ShowEfb(simConnect, announcer); return true;
            case HotkeyAction.MonitorManager:
                hotkeyManager.ExitOutputHotkeyMode();
                ShowTrackedWindow(() => new MaddogMonitorManagerForm(GetVariables()), m => m.ShowForm());
                return true;
        }
        return base.HandleHotkeyAction(action, simConnect, announcer, parentForm, hotkeyManager);

        void ReadBug(int i) =>
            _ = Speak(simConnect, announcer, BugKeys[i], v => v < 30 ? $"Speed bug {i + 1} not set" : $"Speed bug {i + 1}, {v:0}");
    }

    private static async Task Speak(SimConnectManager sim, ScreenReaderAnnouncer announcer, string key, Func<double, string> say)
    {
        double? v = await sim.ReadFreshAsync(key, 1500);
        announcer.AnnounceImmediate(v is double d ? say(d) : "Not available");
    }

    private async Task ReadSpeedAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        bool mach = await sim.ReadFreshAsync(ShowsMach, 1500) is > 0.5;
        string rating = await RatingNameAsync(sim);
        await Speak(sim, announcer, mach ? MachWindow : SpdWindow, v => (mach ? $"Mach {F2(v / 1000)}" : $"Speed {v:0}") + $", throttle {Thrust(sim)}{(rating == "None" ? ", no thrust rating" : $", {rating} thrust rating")}");
    }

    /// <summary>Lever, actual flap angle and slats are three different things on this aircraft.</summary>
    private async Task ReadFlapsAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        double? lever = await sim.ReadFreshAsync(MaddogFlaps.LeverKey, 1500), angle = await sim.ReadFreshAsync(FlapAngleKey, 1500),
            slats = await sim.ReadFreshAsync(SlatKey, 1500), selector = await sim.ReadFreshAsync(FlapSelectorKey, 1500);
        string dial = selector is double d && (_onGround || MaddogFlaps.Dialled(d) > 0) ? $", takeoff selector {DialWords(d)}" : "";
        announcer.AnnounceImmediate($"Lever {(lever is double l ? MaddogFlaps.Words(l) : "unknown")}. Flaps at {angle ?? 0:0} degrees, slats {SlatWords(slats)}{dial}");
    }

    private string? _leverSaid;
    /// <summary>The flap lever's place, once per place: the index can change more than once while the flaps run.</summary>
    private async Task SayLeverAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        if (await sim.ReadFreshAsync(MaddogFlaps.LeverKey, 1500) is not double lever || MaddogFlaps.Words(lever) is var words && words == _leverSaid) return;
        _leverSaid = MaddogFlaps.Words(lever);
        announcer.Announce($"Flap lever: {_leverSaid}");
    }

    internal static string DialWords(double drum) => MaddogFlaps.Dialled(drum) is > 0 and var a ? $"{a:0} degrees" : "stowed";

    /// <summary>The flap lever's words while it stands in the dialled detent, where the simulator's own index has no name for it; else null.</summary>
    private static string? DialledLever(SimConnectManager? sim) =>
        sim?.GetCachedVariableValue(MaddogFlaps.LeverKey) is double lever && MaddogFlaps.DialledAt(lever) != null ? MaddogFlaps.Words(lever) : null;

    internal static string SlatWords(double? v) =>
        v is not double s ? "unknown" : s < 5 ? "retracted" : s is > 50 and < 70 ? "mid" : s > 95 ? "extended" : "moving";

    private static async Task ReadGearAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        var lights = new List<(string Name, int Light)>();
        foreach (var (key, name) in new[] { ("MDX_gear_left_adv1", "left"), ("MDX_gear_center_adv1", "nose"), ("MDX_gear_right_adv1", "right") })
            lights.Add((name, (int)Math.Round(await sim.ReadFreshAsync(key, 1500) ?? 0)));
        string lamps = lights.All(l => l.Light == 2) ? "three greens" : lights.All(l => l.Light == 0) ? "lights out"
            : string.Join(", ", lights.Select(l => l.Name + l.Light switch { 1 => " red", 2 => " green", 3 => " red and green", _ => " out" }));
        announcer.AnnounceImmediate($"Gear lever {((sim.GetCachedVariableValue(GearKey) ?? 1) > 0.5 ? "down" : "up")}, {lamps}");
    }

    private static string Weight(double kg) => $"{kg:0} kilograms ({kg * 2.20462:0} pounds)";

    private static async Task ReadFuelAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        double? total = await sim.ReadFreshAsync(FuelKey, 1500), l = await sim.ReadFreshAsync(FuelLeftKey, 1500),
            c = await sim.ReadFreshAsync(FuelCenterKey, 1500), r = await sim.ReadFreshAsync(FuelRightKey, 1500);
        announcer.AnnounceImmediate(total is double t ? $"Fuel {Weight(t)}. Left {l ?? 0:0}, center {c ?? 0:0}, right {r ?? 0:0}" : "Not available");
    }

    private static async Task ReadEnginesAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        var parts = new List<string>();
        foreach (var (key, name, format) in new[] { ("MDX_EPR", "EPR", "0.00"), ("MDX_N1_", "N1", "0"), ("MDX_EGT", "EGT", "0"), ("MDX_N2_", "N2", "0"), ("MDX_FF", "fuel flow", "0") })
        {
            double? a = await sim.ReadFreshAsync(key + "1", 1500), b = await sim.ReadFreshAsync(key + "2", 1500);
            if (a is double x && b is double y)
                parts.Add($"{name} {x.ToString(format, CultureInfo.InvariantCulture)} and {y.ToString(format, CultureInfo.InvariantCulture)}");
        }
        announcer.AnnounceImmediate(parts.Count > 0 ? "Engines, left and right: " + string.Join(", ", parts) : "Not available");
    }

    /// <summary>The pilot's own seat shows both tubes; this aircraft has no camera on them alone.</summary>
    protected override IReadOnlyList<AiDisplayRead> DisplayReads { get; } = new[]
    {
        new AiDisplayRead(HotkeyAction.ReadDisplayPFD, GeminiService.DisplayType.PFD, "PFD", null),
        new AiDisplayRead(HotkeyAction.ReadDisplayND, GeminiService.DisplayType.ND, "ND", null),
    };

    public override bool TryGetDisplayOverride(string varKey, double value, out string displayText)
    {
        string? text = varKey switch
        {
            SpdWindow => $"{value:0} knots",
            MachWindow => $"Mach {F2(value / 1000)}",
            HdgWindow => $"{value:000}",
            AltWindow => $"{value:0} feet, {(_sim is { } s && AltitudeArmed(s) ? "armed" : "not armed")}",
            VsWindow => $"{value:0} feet per minute",
            FmaRow => _sim is { } s2 ? ComposeFma(s2) : "Not available",
            FmaThrust or FmaArmRoll or FmaArmPitch or FmaRoll or FmaPitch =>
                MaddogFma.Word(FmaWindows.First(w => w.Key == varKey).Words, value) is { Length: > 0 } word ? word : "Blank",
            MessagesKey => ComposeMessages(),
            SpoilerKey => value > 90 ? "Armed" : "Not armed",
            SpeedbrakeKey => value < 1 ? "Retracted" : $"{value:0} percent",
            SlatKey => SlatWords(value),
            FlapAngleKey => $"{value:0} degrees",
            FlapSelectorKey => MaddogFlaps.Dialled(value) > 0 ? DialWords(value) : "Stowed",
            FlapsKey => DialledLever(_sim),
            FuelKey or FuelLeftKey or FuelCenterKey or FuelRightKey or WeightKey => Weight(value),
            TrimKey or TrimToKey => $"{F2(value)} units",
            CgToKey => $"{F2(value)} percent",
            FlapToKey => F2(value),
            BaroKey => DescribeBaro(value),
            Baro2Key or Baro3Key => _sim is { } s3 && WindowHg(s3, varKey) is double hg ? DescribeBaro(hg) : "Not available",
            "MDX_EPR1" or "MDX_EPR2" => F2(value),
            "MDX_ovhd_pneu_press_needle1" => $"{value * 10:0} psi",           // both gauges are tenths of what they show (measured)
            "MDX_ovhd_apu_temp_needle1" => $"{value * 10:0} degrees",
            "MDX_ovhd_apu_needle2" => $"{value:0} percent",
            _ when DescribeRadio(varKey, value) is { } radio => radio,
            _ when BugKeys.Contains(varKey) => value < 30 ? "Not set" : $"{value:0} knots",
            _ => null,
        };
        if (text == null) return base.TryGetDisplayOverride(varKey, value, out displayText);
        displayText = text;
        return true;
    }
}
