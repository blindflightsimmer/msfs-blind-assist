using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// The Maddog X's flight guidance control panel: every button by Leonardo's set command, every window set exactly and read
/// back on <c>md_ipc_*</c> (measured live 2026-12-12).
/// <para>Windows: speed and heading commands take up to 125 / 127, their increments take the amount (n knots, n degrees);
/// altitude clears to 0 and steps 1000 ft, or 100 ft with parameter 100; vertical speed clears to 0 and steps 100 ft/min.</para>
/// <para>The MD-80's own rule that a blind pilot cannot see: TURNING THE ALTITUDE KNOB DISARMS ALT. The selected altitude is
/// captured only once it is armed again (pulling the knob, command 69664), so the altitude dialog arms after setting and
/// every altitude read-out says armed or not armed.</para>
/// </summary>
public sealed partial class MaddogXDefinition
{
    private sealed record FgcpButton(string Key, string Label, int Set, int Param = 1);

    private const string Ap = "MDX_AP", At = "MDX_AT", ApDisc = "MDX_AP_DISC", AtDisc = "MDX_AT_DISC";

    /// <summary>The panel's push buttons and knob pulls, in cockpit order.</summary>
    private static readonly FgcpButton[] FgcpButtons =
    {
        new("MDX_SPDSEL", "SPD SEL, autothrottle holds the selected speed", 69669),
        new("MDX_MACHSEL", "MACH SEL, autothrottle holds the selected Mach", 69745),
        new("MDX_EPRLIM", "EPR LIM, autothrottle holds the rated thrust", 69671),
        new("MDX_FMSOVRD", "FMS OVRD, speed window overrides the FMS speed", 69668),
        new("MDX_HDGSEL", "Heading select (heading knob pull)", 69659),
        new("MDX_HDGHOLD", "Heading hold (heading knob push)", 69658),
        new("MDX_NAV", "NAV, follow the FMS route", 69672),
        new("MDX_VORLOC", "VOR LOC", 69673),
        new("MDX_ILS", "ILS", 69674),
        new("MDX_AUTOLAND", "AUTOLAND", 69675),
        new("MDX_VERTSPD", "VERT SPD, hold a vertical speed", 69676),
        new("MDX_IASMACH", "IAS MACH, autopilot pitch holds the speed", 69677),
        new("MDX_VNAV", "VNAV, follow the FMS profile", 69678),
        new("MDX_ALTHOLD", "ALT HOLD, hold the present altitude", 69679),
        new("MDX_TURB", "TURB, turbulence mode", 69680),
        new("MDX_ALTARM", "Arm the selected altitude (altitude knob pull)", 69664),
        new("MDX_TOGA", "TO/GA palm switch", 69778),
        new(ApDisc, "Autopilot disconnect (press again to silence the horn)", 70098),
        new(AtDisc, "Autothrottle disconnect", 70107),
    };

    internal const string ApOn = "MDX_AP_ON", AtOn = "MDX_AT_ON", Fd1 = "MDX_FD1", Fd2 = "MDX_FD2", FdOn = "MDX_FD_ON", DfgsSwitch = "MDX_DFGS", BankKnob = "MDX_BANK",
        SpdWindow = "MDX_WIN_SPD", MachWindow = "MDX_WIN_MACH", ShowsMach = "MDX_WIN_ISMACH", HdgWindow = "MDX_WIN_HDG", AltWindow = "MDX_WIN_ALT",
        VsWindow = "MDX_WIN_VS", PitchSpeed = "MDX_WIN_PITCHSPD", PitchAngle = "MDX_WIN_PITCH",
        FmaThrust = "MDX_FMA_AT", FmaRoll = "MDX_FMA_ROLL", FmaPitch = "MDX_FMA_PITCH", FmaArmRoll = "MDX_FMA_ARM_ROLL", FmaArmPitch = "MDX_FMA_ARM_PITCH",
        FmaRow = "MDX_FMA";

    private static readonly string[] BankLimits = { "10 degrees", "15 degrees", "20 degrees", "25 degrees", "30 degrees" };

    internal static IEnumerable<string> AutopilotControlKeys =>
        new[] { Ap, At, Fd1, Fd2 }.Concat(FgcpButtons.Select(b => b.Key)).Concat(new[] { WheelUpKey, WheelDownKey, WheelSpeedKey, BankKnob, DfgsSwitch });

    private static readonly string[] AutopilotDisplayKeys = { ApOn, AtOn, SpdWindow, MachWindow, HdgWindow, AltWindow, VsWindow, PitchSpeed };
    internal static readonly string[] FlightModeDisplayKeys = { FmaRow, FmaThrust, FmaArmRoll, FmaArmPitch, FmaRoll, FmaPitch };

    private void AddAutopilotVariables(Dictionary<string, SimVarDefinition> vars)
    {
        foreach (var b in FgcpButtons) vars[b.Key] = PushRow(b.Key, b.Label);
        vars[WheelUpKey] = PushRow(WheelUpKey, "Pitch wheel nose up (climb more, or slower)");
        vars[WheelDownKey] = PushRow(WheelDownKey, "Pitch wheel nose down (climb less, or faster)");
        vars[WheelSpeedKey] = PushRow(WheelSpeedKey, "Pitch wheel speed window, IAS or Mach");
        SimVarDefinition Switch(string name, string label) { var d = Fresh(name, label); d.ValueDescriptions = new(LampWords); return d; }
        vars[Ap] = Switch("fgcp_autopilot_switch1", "Autopilot");
        vars[At] = Switch("fgcp_autothrottle_switch1", "Autothrottle");
        vars[Fd1] = Switch("CM1_fd_switch1", "Captain flight director");
        vars[Fd2] = Switch("CM2_fd_switch1", "First officer flight director");
        vars[BankKnob] = Fresh("fgcp_bank_knob1", "Bank limit");
        vars[BankKnob].ValueDescriptions = BankLimits.Select((l, i) => (l, i)).ToDictionary(x => (double)x.i, x => x.l);
        vars[DfgsSwitch] = Fresh("dfgs_switch1", "Digital flight guidance computer");
        vars[DfgsSwitch].ValueDescriptions = new Dictionary<double, string> { [0] = "Computer 1", [1] = "Computer 2" };

        vars[ApOn] = Watched("md_ipc_ap_on", "Autopilot status", new() { [0] = "Off", [1] = "Engaged" });
        vars[AtOn] = Watched("md_ipc_at_on", "Autothrottle status", new() { [0] = "Off", [1] = "On" });
        vars[SpdWindow] = Fresh("md_ipc_at_spd", "Autothrottle speed");
        vars[MachWindow] = Fresh("md_ipc_at_mach", "Autothrottle Mach");
        vars[ShowsMach] = Fresh("md_ipc_at_display_mach", "Speed window shows Mach");
        vars[HdgWindow] = Fresh("md_ipc_ap_hdg", "Selected heading");
        vars[AltWindow] = Fresh("md_ipc_ap_alt", "Selected altitude");
        vars[VsWindow] = Fresh("md_ipc_ap_vs", "Vertical speed window");
        vars[PitchSpeed] = Fresh("md_ipc_ap_ias_mach", "Autopilot pitch speed");
        vars[PitchAngle] = Fresh("md_ipc_ap_pitch", "Autopilot pitch window");
        vars[FmaThrust] = Silent("md_ipc_fma_at_mode", "Throttle mode");
        vars[FmaArmRoll] = Silent("md_ipc_fma_arm_roll_mode", "Armed roll mode");
        vars[FmaArmPitch] = Silent("md_ipc_fma_arm_pitch_mode", "Armed pitch mode");
        vars[FmaRoll] = Silent("md_ipc_fma_roll_mode", "Roll mode");
        vars[FmaPitch] = Silent("md_ipc_fma_pitch_mode", "Pitch mode");
        // the Ctrl+M row for the whole flight mode annunciator, and its line in the Flight Modes panel
        vars[FmaRow] = new SimVarDefinition { Name = "MSFSBA_MDX_FMA", DisplayName = "Flight mode annunciator", Type = SimVarType.LVar, UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true };
    }

    private bool HandleAutopilotSet(string key, double value, SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        (string var, int on, string label)? sw = key switch
        {
            Fd1 => (Fd1, 69651, "Captain flight director"),
            Fd2 => (Fd2, 69652, "First officer flight director"),
            _ => null,
        };
        if (sw is { } s)
        {
            if (CanCalc(sim, announcer, s.label)) _ = SwitchAsync(sim, announcer, s.label, s.var, value, MaddogRpn.Set(s.on, value > 0.5 ? 1 : 0));
            return true;
        }
        switch (key)
        {
            case Ap: SetAutopilot(sim, announcer, value > 0.5); return true;
            case At: SetAutothrottle(sim, announcer, value > 0.5); return true;
            case WheelUpKey: TurnPitchWheel(sim, announcer, true); return true;
            case WheelDownKey: TurnPitchWheel(sim, announcer, false); return true;
            case WheelSpeedKey: ShowPitchSpeedDialog(sim, announcer, Form.ActiveForm); return true;
            case BankKnob:
            case DfgsSwitch:
                if (CanCalc(sim, announcer, "Selector")) _ = LatestAsync(key, dropped => PickAsync(sim, announcer, key == BankKnob ? BankControl : DfgsControl, value, dropped),
                    () => sim.RequestVariable(key, forceUpdate: true));
                return true;
        }
        if (FgcpButtons.FirstOrDefault(b => b.Key == key) is not { } f) return false;
        PressFgcp(sim, announcer, f.Key);
        return true;
    }

    private static readonly MaddogControlMap.Control BankControl = new()
    {
        Key = BankKnob, Label = "Bank limit", Kind = "select", Click = "fgcp:12", Turn = "wheel",
        Positions = BankLimits.Select((l, i) => new MaddogControlMap.Position { Value = i, Label = l }).ToList(),
    };

    private static readonly MaddogControlMap.Control DfgsControl = new()
    {
        Key = DfgsSwitch, Label = "Flight guidance computer selector", Kind = "select", Click = "fgcp:22",
        Positions = new() { new() { Value = 0, Label = "Computer 1" }, new() { Value = 1, Label = "Computer 2" } },
    };

    private async Task SwitchAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, string label, string key, double want, string rpn)
    {
        await SendAsync(sim, rpn);
        await Task.Delay(500);
        double? v = await sim.ReadFreshAsync(key, 1200);
        if (v is double d && (d > 0.5) != (want > 0.5)) announcer.AnnounceImmediate($"{label} did not change.");
    }

    internal void PressFgcp(SimConnectManager sim, ScreenReaderAnnouncer announcer, string key)
    {
        var b = FgcpButtons.First(x => x.Key == key);
        if (!CanCalc(sim, announcer, b.Label)) return;
        _ = SendAsync(sim, MaddogRpn.Set(b.Set, b.Param));
        string? name = key switch { "MDX_SPDSEL" => "SPD SEL", "MDX_MACHSEL" => "MACH SEL", "MDX_VNAV" => "VNAV", _ => null };
        if (name != null) _ = ExplainRefusalAsync(sim, announcer, key, name);
    }

    internal void SetAutopilot(SimConnectManager sim, ScreenReaderAnnouncer announcer, bool on)
    {
        if (CanCalc(sim, announcer, "Autopilot")) _ = SwitchAsync(sim, announcer, "Autopilot", ApOn, on ? 1 : 0, MaddogRpn.Set(69666, on ? 1 : 0));
    }

    internal void SetAutothrottle(SimConnectManager sim, ScreenReaderAnnouncer announcer, bool on)
    {
        if (CanCalc(sim, announcer, "Autothrottle")) _ = SwitchAsync(sim, announcer, "Autothrottle", AtOn, on ? 1 : 0, MaddogRpn.Set(69665, on ? 1 : 0));
    }

    private static bool On(SimConnectManager sim, string key) => (sim.GetCachedVariableValue(key) ?? 0) > 0.5;
    private static string OnOff(SimConnectManager sim, string key) => On(sim, key) ? "On" : "Off";

    // ---------------- exact window setting ----------------

    /// <summary>Steps a window to <paramref name="target"/>: plan the commands from where it is, send, read back, up to four
    /// rounds. Returns what the window shows, null when it did not report.</summary>
    internal async Task<double?> StepWindowAsync(SimConnectManager sim, string key, double target, Func<double, IReadOnlyList<string>> plan, double tolerance)
    {
        double? now = await sim.ReadFreshAsync(key, 1500);
        for (int round = 0; round < 4 && now is double v && Math.Abs(v - target) > tolerance; round++)
        {
            var steps = plan(v);
            if (steps.Count == 0 || !await SendAsync(sim, steps.ToArray())) break;
            await Task.Delay(450);
            now = await sim.ReadFreshAsync(key, 1500);
        }
        return now;
    }

    private static IReadOnlyList<string> Repeat(string rpn, int n) => Enumerable.Repeat(rpn, Math.Clamp(n, 0, 60)).ToArray();

    /// <summary>The set channel carries 127 at most, so a larger move is split.</summary>
    internal static IReadOnlyList<string> Deltas(int incId, int decId, double diff)
    {
        var list = new List<string>();
        int left = (int)Math.Round(Math.Abs(diff));
        while (left > 0 && list.Count < 8)
        {
            int n = Math.Min(left, 100);
            // a parameter of 0 counts as 1, so every chunk is at least 1
            list.Add(MaddogRpn.Set(diff > 0 ? incId : decId, n));
            left -= n;
        }
        return list;
    }

    internal static IReadOnlyList<string> AltitudePlan(double from, double to)
    {
        var list = new List<string>();
        // to the thousand below (or at) the target first, then the hundreds
        double f = Math.Round(from / 100) * 100;
        int thousands = (int)(Math.Floor(to / 1000) - Math.Floor(f / 1000));
        double after = f + thousands * 1000.0;
        int hundreds = (int)Math.Round((to - after) / 100);
        for (int i = 0; i < Math.Min(60, Math.Abs(thousands)); i++) list.Add(MaddogRpn.Set(thousands > 0 ? 70124 : 70130, 1));
        for (int i = 0; i < Math.Abs(hundreds); i++) list.Add(MaddogRpn.Set(hundreds > 0 ? 70124 : 70130, 100));
        return list;
    }

    internal Task<double?> SetSpeedAsync(SimConnectManager sim, double knots) =>
        StepWindowAsync(sim, SpdWindow, knots, v => Deltas(70119, 70125, knots - v), 0.5);

    internal Task<double?> SetMachAsync(SimConnectManager sim, double mach) =>
        StepWindowAsync(sim, MachWindow, mach * 1000, _ => new[] { MaddogRpn.Set(69654, (int)Math.Round(mach * 100)) }, 5);

    internal Task<double?> SetHeadingAsync(SimConnectManager sim, int heading)
    {
        heading = ((heading % 360) + 360) % 360;
        return StepWindowAsync(sim, HdgWindow, heading, v =>
        {
            double d = ((heading - v) % 360 + 540) % 360 - 180;
            return Deltas(70121, 70127, d);
        }, 0.5);
    }

    internal Task<double?> SetAltitudeAsync(SimConnectManager sim, double feet) =>
        StepWindowAsync(sim, AltWindow, feet, v => AltitudePlan(v, feet), 1);

    internal Task<double?> SetVerticalSpeedAsync(SimConnectManager sim, double fpm) =>
        StepWindowAsync(sim, VsWindow, fpm, v => Repeat(MaddogRpn.Set(fpm > v ? 70122 : 70128, 0), (int)Math.Round(Math.Abs(fpm - v) / 100)), 50);

    internal Task<bool> ArmAltitudeAsync(SimConnectManager sim) => SendAsync(sim, MaddogRpn.Set(69664, 1));

    /// <summary>Thrust in an FMS mode (FMS EPR, idle, speed, clamp, performance climb, cruise, descent) or pitch in VNAV or
    /// performance: the FMS, not the speed window, sets the target. Not in FMS OVRD (24, 25), whatever the pitch mode: the window's
    /// speed holds there, and OVRD is a toggle, so advising it again took the override back off (Daniel, 2026-12-21).</summary>
    internal static bool FmsHasSpeed(double? thrust, double? pitch) =>
        !(thrust is double o && Math.Round(o) is 24 or 25) && FmsMode(thrust, pitch);

    private static bool FmsMode(double? thrust, double? pitch) =>
        thrust is double t && Math.Round(t) is >= 20 and <= 23 or >= 29 and <= 31 || pitch is double p && Math.Round(p) is >= 16 and <= 22;

    private static void Confirm(ScreenReaderAnnouncer announcer, double? got, double want, double tolerance, Func<double, string> say, string suffix = "")
    {
        if (got is not double g) announcer.AnnounceImmediate($"{say(want)} sent, the window did not report back.");
        else if (Math.Abs(g - want) <= tolerance) announcer.AnnounceImmediate(say(g) + suffix);
        else announcer.AnnounceImmediate($"The window shows {say(g)}, not {say(want)}.");
    }

    // ---------------- dialogs ----------------

    private string Roll(SimConnectManager sim) => MaddogFma.Word(MaddogFma.Roll, sim.GetCachedVariableValue(FmaRoll)) is { Length: > 0 } w ? w : "No mode";
    private string Pitch(SimConnectManager sim) => MaddogFma.Word(MaddogFma.Pitch, sim.GetCachedVariableValue(FmaPitch)) is { Length: > 0 } w ? w : "No mode";
    private string Thrust(SimConnectManager sim) => MaddogFma.Word(MaddogFma.Thrust, sim.GetCachedVariableValue(FmaThrust)) is { Length: > 0 } w ? w : On(sim, AtOn) ? "On" : "Off";
    private static bool AltitudeArmed(SimConnectManager sim) => (sim.GetCachedVariableValue(FmaArmPitch) ?? 0) is 5 or 6;

    private ToggleButtonDef Button(SimConnectManager sim, ScreenReaderAnnouncer a, string text, string key, Func<string> state) =>
        new(text, state, () => PressFgcp(sim, a, key));

    internal void ShowSpeedDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form parent)
    {
        string T() => Thrust(sim);
        var toggles = new List<ToggleButtonDef>
        {
            Button(sim, announcer, "&SPD SEL", "MDX_SPDSEL", T), Button(sim, announcer, "&MACH SEL", "MDX_MACHSEL", T),
            Button(sim, announcer, "&EPR LIM", "MDX_EPRLIM", T), Button(sim, announcer, "&FMS OVRD", "MDX_FMSOVRD", T),
            new("Auto&throttle", () => OnOff(sim, AtOn), () => SetAutothrottle(sim, announcer, !On(sim, AtOn))),
            Button(sim, announcer, "&IAS MACH (autopilot pitch speed)", "MDX_IASMACH", () => Pitch(sim)),
        };
        Show(new ValueInputForm("Autothrottle Speed", "speed", "Knots: 100-340, or Mach: 0.40-0.84", announcer,
            t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && (v is >= 100 and <= 340 or >= 0.4 and <= 0.84)
                ? (true, "") : (false, "Enter knots from 100 to 340, or Mach from 0.40 to 0.84"),
            toggles,
            t =>
            {
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !CanCalc(sim, announcer, "Speed")) return;
                _ = Go();
                async Task Go()
                {
                    // in an FMS speed mode the FMS puts its own speed back a few seconds later (Daniel, 2026-12-21)
                    string fms = FmsHasSpeed(sim.GetCachedVariableValue(FmaThrust), sim.GetCachedVariableValue(FmaPitch))
                        ? ". The FMS controls the speed in this mode and will set its own again. Press FMS OVRD to keep yours" : "";
                    if (v < 1) Confirm(announcer, await SetMachAsync(sim, v), Math.Round(v, 2) * 1000, 5, m => $"Mach {(m / 1000).ToString("0.00", CultureInfo.InvariantCulture)}", fms);
                    else Confirm(announcer, await SetSpeedAsync(sim, Math.Round(v)), Math.Round(v), 0.5, k => $"Speed {k:0} knots", fms);
                }
            }), parent);
    }

    internal void ShowHeadingDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form parent)
    {
        string R() => Roll(sim);
        var toggles = new List<ToggleButtonDef>
        {
            Button(sim, announcer, "Heading &select (pull)", "MDX_HDGSEL", R), Button(sim, announcer, "Heading &hold (push)", "MDX_HDGHOLD", R),
            Button(sim, announcer, "&NAV", "MDX_NAV", R), Button(sim, announcer, "&VOR LOC", "MDX_VORLOC", R), Button(sim, announcer, "&ILS", "MDX_ILS", R),
            Button(sim, announcer, "AUTO&LAND", "MDX_AUTOLAND", R),
        };
        Show(new ValueInputForm("Selected Heading", "heading", "0-359 degrees", announcer,
            t => int.TryParse(t, out int v) && v is >= 0 and <= 360 ? (true, "") : (false, "Enter a heading from 0 to 359"),
            toggles,
            t =>
            {
                if (!int.TryParse(t, out int h) || !CanCalc(sim, announcer, "Heading")) return;
                _ = Go();
                async Task Go() => Confirm(announcer, await SetHeadingAsync(sim, h), h % 360, 0.5, v => $"Heading {v:000}");
            }), parent);
    }

    internal void ShowAltitudeDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form parent)
    {
        string P() => Pitch(sim);
        var toggles = new List<ToggleButtonDef>
        {
            Button(sim, announcer, "&Arm the altitude (pull)", "MDX_ALTARM", () => AltitudeArmed(sim) ? "Armed" : "Not armed"),
            Button(sim, announcer, "Altitude &hold", "MDX_ALTHOLD", P), Button(sim, announcer, "&VNAV", "MDX_VNAV", P),
            Button(sim, announcer, "VERT S&PD", "MDX_VERTSPD", P), Button(sim, announcer, "&IAS MACH", "MDX_IASMACH", P),
            new("Auto&pilot", () => OnOff(sim, ApOn), () => SetAutopilot(sim, announcer, !On(sim, ApOn))),
        };
        Show(new ValueInputForm("Selected Altitude", "altitude", "0-37000 feet, in hundreds. The altitude is armed for capture once set", announcer,
            t => int.TryParse(t, out int v) && v is >= 0 and <= 50000 ? (true, "") : (false, "Enter an altitude from 0 to 50000 feet"),
            toggles,
            t =>
            {
                if (!int.TryParse(t, out int a) || !CanCalc(sim, announcer, "Altitude")) return;
                double want = Math.Round(a / 100.0) * 100;
                _ = Go();
                async Task Go()
                {
                    double? got = await SetAltitudeAsync(sim, want);
                    await ArmAltitudeAsync(sim);      // turning the knob disarmed it
                    await Task.Delay(1300);           // the armed window is a batch read
                    Confirm(announcer, got, want, 1, v => $"Altitude {v:0}", AltitudeArmed(sim) ? ", armed" : ", not armed");
                }
            }), parent);
    }

    internal void ShowVsDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form parent)
    {
        string P() => Pitch(sim);
        var toggles = new List<ToggleButtonDef>
        {
            Button(sim, announcer, "VERT &SPD", "MDX_VERTSPD", P), Button(sim, announcer, "&IAS MACH", "MDX_IASMACH", P),
            WheelButton(sim, announcer, true), WheelButton(sim, announcer, false),
            new("Pitch &wheel speed, IAS or Mach", () => "", () => ShowPitchSpeedDialog(sim, announcer, Form.ActiveForm)) { SuppressStateAnnounce = () => true },
        };
        Show(new ValueInputForm("Vertical Speed", "vertical speed", "-6000 to 6000 feet per minute; vertical speed mode is engaged first", announcer,
            t => int.TryParse(t, out int v) && Math.Abs(v) <= 6000 ? (true, "") : (false, "Enter -6000 to 6000"),
            toggles,
            t =>
            {
                if (!int.TryParse(t, out int f) || !CanCalc(sim, announcer, "Vertical speed")) return;
                double want = Math.Round(f / 100.0) * 100;
                _ = Go();
                async Task Go()
                {
                    // the wheel sets the active pitch mode's value, so vertical speed mode has to be flying first
                    if ((int)(sim.GetCachedVariableValue(FmaPitch) ?? 0) != 1)
                    {
                        await SendAsync(sim, MaddogRpn.Set(69676, 1));
                        await Task.Delay(700);
                    }
                    Confirm(announcer, await SetVerticalSpeedAsync(sim, want), want, 50, v => $"Vertical speed {v:0}");
                }
            }), parent);
    }

    private static void Show(ValueInputForm dialog, Form parent)
    {
        dialog.ShowCancelButton = false;
        dialog.Show(parent);
    }

    /// <summary>Ctrl+P: every flight guidance button with its live state, the thrust ratings and the resets.</summary>
    private IEnumerable<MaddogAutopilotWindow.Row> AutopilotRows(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        Action Press(string key) => () => PressFgcp(sim, announcer, key);
        Action Map(string key) => () => { if (Control(key) is { } c && CanCalc(sim, announcer, c.Label)) _ = PressAsync(sim, c); };
        string T() => Thrust(sim); string R() => Roll(sim); string P() => Pitch(sim);
        int N(string key) => (int)Math.Round(sim.GetCachedVariableValue(key) ?? 0);
        // Each mode button says its OWN state (MaddogFma.ButtonState), never the axis's mode: the first row says the whole annunciator.
        Func<string> Own(string button) => () => MaddogFma.ButtonState(button, N(FmaRoll), N(FmaArmRoll), N(FmaPitch), N(FmaThrust)) ?? "";
        yield return new("Modes now", () => MaddogFma.Summary(N(FmaThrust), N(FmaRoll), N(FmaArmRoll), N(FmaPitch), N(FmaArmPitch)), () => { });
        yield return new("Autopilot", () => OnOff(sim, ApOn), () => SetAutopilot(sim, announcer, !On(sim, ApOn)));
        yield return new("Autothrottle", () => OnOff(sim, AtOn), () => SetAutothrottle(sim, announcer, !On(sim, AtOn)));
        yield return new("Captain flight director", () => OnOff(sim, Fd1), () => HandleAutopilotSet(Fd1, On(sim, Fd1) ? 0 : 1, sim, announcer));
        yield return new("First officer flight director", () => OnOff(sim, Fd2), () => HandleAutopilotSet(Fd2, On(sim, Fd2) ? 0 : 1, sim, announcer));
        yield return new("AUTOLAND", Own("AUTOLAND"), Press("MDX_AUTOLAND"));
        yield return new("ILS", Own("ILS"), Press("MDX_ILS"));
        yield return new("VOR LOC", Own("VOR LOC"), Press("MDX_VORLOC"));
        yield return new("NAV", Own("NAV"), Press("MDX_NAV"));
        yield return new("Heading select", Own("Heading select"), Press("MDX_HDGSEL"));
        yield return new("Heading hold", Own("Heading hold"), Press("MDX_HDGHOLD"));
        yield return new("VNAV", Own("VNAV"), Press("MDX_VNAV"));
        yield return new("Altitude hold", Own("Altitude hold"), Press("MDX_ALTHOLD"));
        yield return new("Arm the selected altitude", () => AltitudeArmed(sim) ? "Armed" : "Not armed", Press("MDX_ALTARM"));
        yield return new("Vertical speed", Own("Vertical speed"), Press("MDX_VERTSPD"));
        yield return new("IAS MACH", Own("IAS MACH"), Press("MDX_IASMACH"));
        yield return new("Pitch wheel nose up", P, () => TurnPitchWheel(sim, announcer, true));
        yield return new("Pitch wheel nose down", P, () => TurnPitchWheel(sim, announcer, false));
        yield return new("Pitch wheel speed", P, () => ShowPitchSpeedDialog(sim, announcer, Form.ActiveForm));
        yield return new("Turbulence", Own("Turbulence"), Press("MDX_TURB"));
        yield return new("SPD SEL", Own("SPD SEL"), Press("MDX_SPDSEL"));
        yield return new("MACH SEL", Own("MACH SEL"), Press("MDX_MACHSEL"));
        yield return new("EPR LIM", Own("EPR LIM"), Press("MDX_EPRLIM"));
        yield return new("FMS OVRD", Own("FMS OVRD"), Press("MDX_FMSOVRD"));
        foreach (var (key, name) in new[] { ("TO", "Takeoff"), ("TOFLX", "Takeoff flex"), ("CL", "Climb"), ("CR", "Cruise"), ("MCT", "Maximum continuous"), ("GA", "Go around") })
            yield return new($"{name} thrust rating", () => RatingName(sim) == name ? "Selected" : "Not selected", Map("MDX_B_TRP_" + key));
        yield return new("TO/GA", Own("TO/GA"), Press("MDX_TOGA"));
        yield return new("Autopilot disconnect", () => OnOff(sim, ApOn), Press(ApDisc));
        yield return new("Autothrottle disconnect", () => OnOff(sim, AtOn), Press(AtDisc));
        yield return new("Flight mode annunciator reset", () => "Press", Map("MDX_B_FMA_RESET"));
    }

    /// <summary>Dial-a-flap at the end of Ctrl+P, where the MD-11's window has it too; its own place is the flap panel.</summary>
    private MaddogAutopilotWindow.Choice DialChoice(SimConnectManager sim, ScreenReaderAnnouncer announcer) =>
        new("Dial-a-flap, takeoff flap selector", MaddogFlaps.DialChoices, () =>
        {
            if (PickOpen(FlapSelectorKey)) return null;
            sim.RequestVariable(FlapSelectorKey, forceUpdate: true);
            return sim.GetCachedVariableValue(FlapSelectorKey) is double drum ? Math.Round(MaddogFlaps.Dialled(drum)) : null;
        }, degrees => PickDial(sim, announcer, (int)degrees));

    /// <summary>The active mode with what is armed beside it:"Heading hold, Land armed".</summary>
    private string Armed(SimConnectManager sim, string active) =>
        MaddogFma.Word(MaddogFma.ArmedRoll, sim.GetCachedVariableValue(FmaArmRoll)) is { Length: > 0 } a ? $"{active}, {a} armed" : active;
}
