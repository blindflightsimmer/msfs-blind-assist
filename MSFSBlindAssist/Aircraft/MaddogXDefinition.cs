using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// Leonardo's Fly the Maddog X 20th (MSFS 2024 Community package <c>lsh-maddogx-aircraft</c>): the MD-82, MD-83 and MD-88.
/// docs/maddog.md.
///
/// MECHANISM MAP (measured live 2026-12-12 on the MD-82, v2.1.283):
///  * The whole aircraft is one WASM per variant. Switch positions, lamps and gauges are plain L:vars; a control is OPERATED by
///    Leonardo's set commands or a cockpit click (<see cref="MaddogRpn"/>), both consumed by the module, so every write goes
///    through one paced queue (<see cref="SendAsync"/>) and is judged by the variable it should move.
///  * Autopilot windows, flight modes, radios, fuel and weight are exported as <c>md_ipc_*</c>.
///  * The CDUs are published as text client data (<see cref="MaddogCduText"/>); keys are <c>CM1_FMS_event</c> clicks.
///  * The overhead annunciator's messages and the tablet are not exported: both are READ from the module's memory and the
///    tablet is pressed through its canvas (MaddogXDefinition.Warnings.cs, .Efb.cs).
/// The variant is <c>L:vc_md_variant</c> (0 MD-82, 1 MD-83, 2 MD-88); all three share every name used here.
/// </summary>
public sealed partial class MaddogXDefinition : BaseAircraftDefinition
{
    public override string AircraftName => "Leonardo Maddog X MD-80";
    internal const string Code = "LSH_MADDOG";
    public override string AircraftCode => Code;

    private readonly MaddogControlMap _map;
    private readonly Dictionary<string, MaddogControlMap.Control> _controlsByKey = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private int _seq;

    public MaddogXDefinition() : this(MaddogControlMap.Embedded) { }
    internal MaddogXDefinition(MaddogControlMap map) => _map = map;

    internal const string VariantKey = "MDX_VARIANT", UnitKey = "MDX_UNIT_LBS";

    internal static string VariantName(double? v) => v is double d ? Math.Round(d) switch { 0 => "MD-82", 1 => "MD-83", 2 => "MD-88", _ => "MD-80" } : "MD-80";

    // ---------------- writing ----------------

    /// <summary>One calculator string, made unique so MobiFlight never drops a repeat.</summary>
    private void Write(SimConnectManager sim, string rpn) => sim.ExecuteCalculatorCode($"{Interlocked.Increment(ref _seq)} 0 * {rpn}");

    /// <summary>The aircraft reads one event per frame from each variable, so writes go out one at a time,
    /// <see cref="MaddogRpn.GapAfter"/> apart, whoever sends them. False when the calculator path cannot land.</summary>
    internal async Task<bool> SendAsync(SimConnectManager sim, params string[] rpns)
    {
        await _sendGate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var rpn in rpns)
            {
                if (!sim.CalcWriteCanLand) return false;
                NoteLightsTest(rpn);
                Write(sim, rpn);
                await Task.Delay(MaddogRpn.GapAfter(rpn)).ConfigureAwait(false);
            }
            return true;
        }
        finally { _sendGate.Release(); }
    }

    /// <summary>A button. Only a hold button is let go again: the cockpit sends no release for any other, and the aircraft takes one
    /// as a second press (it switched the terrain display straight back off). A set-command test is released with parameter 0.</summary>
    internal async Task PressAsync(SimConnectManager sim, MaddogControlMap.Control c)
    {
        if (c.Turn != null) { await SendAsync(sim, MaddogRpn.Click(c.Click!, c.Turn == "up" ? MaddogRpn.WheelUp : MaddogRpn.WheelDown)); return; }
        if (c.Set is int id)
        {
            await SendAsync(sim, MaddogRpn.Set(id, c.Param ?? 1));
            if (c.Hold is int h) { await Task.Delay(h); await SendAsync(sim, MaddogRpn.Set(id, 0)); }
            return;
        }
        if (!await SendAsync(sim, MaddogRpn.Click(c.Click!, MaddogRpn.LeftPress)) || c.Hold is not int held) return;
        await Task.Delay(held);
        await SendAsync(sim, MaddogRpn.Click(c.Click!, MaddogRpn.LeftRelease));
    }

    internal bool CanCalc(SimConnectManager sim, ScreenReaderAnnouncer announcer, string what)
    {
        if (sim.CalcWriteCanLand) return true;
        announcer.AnnounceImmediate($"{what} unavailable: the MobiFlight module is not responding.");
        return false;
    }

    /// <summary>What a switch move ended as.</summary>
    internal enum MoveResult { Moved, NotMoved, Unknown }

    /// <summary>
    /// Moves a map control to a position and proves it: the set command, then the variable read back; when the command did
    /// not do it (or has none for that position) the cockpit spot is clicked towards it, read back after every click.
    /// </summary>
    internal async Task<MoveResult> MoveAsync(SimConnectManager sim, MaddogControlMap.Control c, double target, Func<bool>? dropped = null)
    {
        target = VariantTarget(c.Var, target, sim.GetCachedVariableValue(VariantKey));
        var pos = c.Positions?.FirstOrDefault(p => MaddogControlMap.Control.Near(p.Value, target));
        if (pos == null) return MoveResult.NotMoved;
        double? now = await sim.ReadFreshAsync(c.Key, 1200);
        double band = c.Kind == "level" ? (c.Positions![^1].Value > 20 ? 3 : 0.4) : 0;
        bool There() => now is double v && (band > 0 ? Math.Abs(v - target) < band : MaddogControlMap.Control.Near(target, v));
        if (There()) return MoveResult.Moved;
        if (c.Set is int id && pos.Param is int param)
        {
            if (!await SendAsync(sim, MaddogRpn.Set(id, param))) return MoveResult.Unknown;
            now = await SettleAsync(sim, c.Key, target);
            if (There()) return MoveResult.Moved;
        }
        if (c.Click is not string spot || now is null) return now is null ? MoveResult.Unknown : MoveResult.NotMoved;

        bool level = c.Kind == "level", wheel = c.Turn == "wheel" || level;
        bool flip = false;
        for (int i = 0; i < (level ? 16 : wheel ? 80 : 8) && !There(); i++)
        {
            if (dropped?.Invoke() == true) return MoveResult.Moved;
            double before = now!.Value;
            bool up = (target > before) ^ flip;
            string click = MaddogRpn.Click(spot, wheel ? (up ? MaddogRpn.WheelUp : MaddogRpn.WheelDown) : up ? MaddogRpn.LeftPress : MaddogRpn.RightPress);
            if (level)
            {
                var (quick, slow) = KnobNotches(Math.Abs(target - before), c.Positions![^1].Value);
                if (quick > 0 && !await SendAsync(sim, Enumerable.Repeat(click, quick).ToArray())) return MoveResult.Unknown;
                for (int k = 0; k < slow; k++)
                {
                    if (!await SendAsync(sim, click)) return MoveResult.Unknown;
                    await Task.Delay(SlowNotchExtraMs);
                }
                await Task.Delay(250);   // the next burst starts slow again
            }
            else
            {
                if (!await SendAsync(sim, click)) return MoveResult.Unknown;
                await Task.Delay(wheel ? 150 : 350);
            }
            now = await sim.ReadFreshAsync(c.Key, 1200);
            if (now is null) return MoveResult.Unknown;
            bool nothing = Math.Abs(now.Value - before) < 0.01;
            bool wrongWay = !nothing && Math.Abs(now.Value - target) > Math.Abs(before - target);
            if (nothing || wrongWay)
            {
                if (flip && nothing) break;     // neither direction moves it
                flip = !flip;
            }
        }
        return There() ? MoveResult.Moved : MoveResult.NotMoved;
    }

    /// <summary>Where "off" is on this variant: the MD-83's and MD-88's center pump switches rest at 1, the MD-82's at 0
    /// (the MD-88's cold and dark state reads 1, and no click takes it to 0; measured 2026-12-21, SP1).</summary>
    internal static double VariantTarget(string? var, double target, double? variant) =>
        target < 0.5 && variant is double v && Math.Round(v) >= 1 && var is not null
        && var.StartsWith("ovhd_ctr_", StringComparison.Ordinal) && var.EndsWith("_pump_switch1", StringComparison.Ordinal) ? 1 : target;

    private const int SlowNotchExtraMs = 70;

    /// <summary>The wheel notches for a knob this far away. The aircraft's knobs speed up: the first notch moves 1.5 percent,
    /// those 90 ms behind it 12 each, and notches about 160 ms apart roughly 2 (measured). Either a quick burst that stops short, or slow ones.</summary>
    internal static (int Quick, int Slow) KnobNotches(double away, double top) =>
        top <= 20 ? (Math.Max(1, (int)Math.Round(away)), 0)   // the audio panels: one step of ten a notch, at any pace
        : away >= 13.5 ? (1 + Math.Min(8, (int)((away - 1.5) / 12)), 0) : (0, Math.Clamp((int)Math.Round(away / 2), 1, 6));

    private sealed class Picks { public readonly SemaphoreSlim Gate = new(1, 1); public int Last, Open; }
    private readonly Dictionary<string, Picks> _picks = new();

    /// <summary>A pick on this control is still being carried out, so what the aircraft reports may be the position it is leaving. UI thread.</summary>
    internal bool PickOpen(string key) => _picks.TryGetValue(key, out var p) && p.Open > 0;

    /// <summary>Picks on one control run one at a time and the latest wins: arrowing through its list picks every position on the way,
    /// and several walks on one knob would turn it against each other. Until the last one ends the list keeps the pick
    /// (<see cref="PickOpen"/>); then <paramref name="refresh"/> asks for what the aircraft shows. UI thread.</summary>
    internal async Task LatestAsync(string key, Func<Func<bool>, Task> run, Action refresh)
    {
        if (!_picks.TryGetValue(key, out var p)) _picks[key] = p = new Picks();
        int mine = ++p.Last;
        p.Open++;
        bool Dropped() => p.Last != mine;
        try
        {
            await p.Gate.WaitAsync();
            try { if (!Dropped()) await run(Dropped); }
            finally { p.Gate.Release(); }
        }
        finally { if (--p.Open == 0) refresh(); }
    }

    /// <summary>Reads until the variable reaches the target or stops changing (levers are animated); up to 2.5 s.</summary>
    private static async Task<double?> SettleAsync(SimConnectManager sim, string key, double target)
    {
        double? last = null;
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(i == 0 ? 250 : 300);
            double? v = await sim.ReadFreshAsync(key, 1200);
            if (v is null) return last;
            if (MaddogControlMap.Control.Near(target, v.Value)) return v;
            if (i >= 3 && last is double l && Math.Abs(l - v.Value) < 0.05) return v;
            last = v;
        }
        return last;
    }

    /// <summary>A panel pick: silent when it worked (the screen reader read the pick), spoken when it did not.</summary>
    private async Task PickAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, MaddogControlMap.Control c, double target, Func<bool> dropped)
    {
        try
        {
            if (target > 0.5 && c.Var?.EndsWith("_eng_start_switch1", StringComparison.Ordinal) == true
                && await sim.ReadFreshAsync("MDX_ovhd_ign_switch1", 1200) is > 0.5 and < 1.5)
                announcer.AnnounceImmediate("The ignition is on system A, where the starter does not turn. Select system B.");
            var r = await MoveAsync(sim, c, target, dropped);
            if (r == MoveResult.Moved || dropped()) return;
            double? v = sim.GetCachedVariableValue(c.Key);
            string stays = v is double d && c.At(d) is { } p ? $", still {p.Label}" : "";
            announcer.AnnounceImmediate(r == MoveResult.Unknown ? $"{c.Label} did not report back." : $"{c.Label} did not move{stays}.");
            Log.Info("maddog", $"{c.Key}: wanted {target}, result {r}, value {v}");
        }
        catch (Exception ex) { Log.Warn("maddog", $"{c.Key} move failed: {ex.Message}"); }
    }

    public override FCUControlType GetAltitudeControlType() => FCUControlType.SetValue;
    public override FCUControlType GetHeadingControlType() => FCUControlType.SetValue;
    public override FCUControlType GetSpeedControlType() => FCUControlType.SetValue;
    public override FCUControlType GetVerticalSpeedControlType() => FCUControlType.SetValue;
    public override Dictionary<string, string> GetButtonStateMapping() => new();

    // ---------------- variables ----------------

    private static SimVarDefinition Probe() => new()
    {
        Name = "MSFSBA_BRIDGE_PROBE", DisplayName = "Bridge Probe", Type = SimVarType.LVar, UpdateFrequency = UpdateFrequency.OnRequest,
    };

    /// <summary>An OnRequest read of an L:var or SimVar.</summary>
    private static SimVarDefinition Fresh(string name, string display, SimVarType type = SimVarType.LVar, string units = "number") =>
        new() { Name = name, DisplayName = display, Type = type, Units = units, UpdateFrequency = UpdateFrequency.OnRequest };

    /// <summary>A monitored value: batched, spoken by the generic path through its descriptions.</summary>
    private static SimVarDefinition Watched(string name, string display, Dictionary<double, string> values, SimVarType type = SimVarType.LVar, string units = "number") =>
        new() { Name = name, DisplayName = display, Type = type, Units = units, UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ValueDescriptions = values };

    /// <summary>A monitored value this definition consumes itself; never spoken by the generic path and not in Ctrl+M.</summary>
    private static SimVarDefinition Silent(string name, string display, SimVarType type = SimVarType.LVar, string units = "number") =>
        new() { Name = name, DisplayName = display, Type = type, Units = units, UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromMonitorManager = true };

    /// <summary>A write-only button row: no data definition.</summary>
    private static SimVarDefinition PushRow(string key, string label) => new()
    {
        Name = "MSFSBA_" + key, DisplayName = label, Type = SimVarType.LVar, UpdateFrequency = UpdateFrequency.Never,
        RenderAsButton = true, SuppressRestingButtonState = true, ValueDescriptions = new Dictionary<double, string> { [0] = "Idle", [1] = "Press" },
    };

    private static readonly Dictionary<double, string> LampWords = new() { [0] = "Off", [1] = "On" };

    protected override Dictionary<string, SimVarDefinition> BuildVariables()
    {
        // The calc-path probe FIRST: individual data definitions are handed out in this order, and without the probe's
        // read-back every calculator write of this aircraft is refused.
        var vars = new Dictionary<string, SimVarDefinition> { ["MSFSBA_BRIDGE_PROBE"] = Probe() };
        _controlsByKey.Clear();
        foreach (var c in _map.Controls)
        {
            _controlsByKey[c.Key] = c;
            if (c.IsButton) { vars[c.Key] = PushRow(c.Key, c.Label); continue; }
            var d = Fresh(c.Var!, c.Label, units: c.Unit ?? "number");
            if (c.Positions is { Count: > 0 } ps)
            {
                // Two values can share a name (the center pumps rest "Off" at 0 on the MD-82 and at 1 on the MD-83 and MD-88):
                // the list shows the name once, and either value selects it.
                var named = ps.GroupBy(p => p.Label).ToDictionary(g => g.Key, g => g.First().Value);
                d.ValueDescriptions = named.ToDictionary(n => n.Value, n => n.Key);
                if (!c.IsStatus)
                {
                    var control = c;
                    d.ValueToDescriptionKey = v => control.At(v) is { } p ? named[p.Label] : v;
                }
            }
            else if (c.IsStatus && c.Unit == null)
            {
                // A lamp reads above 0 while it is lit; a lighted button adds 1 while it is held down and reads 2 or 3 when lit.
                d.ValueDescriptions = LampWords;
            }
            if (c.Special == "flap" && d.ValueDescriptions is { } detents)
            {
                var keys = detents.Keys.OrderBy(k => k).ToArray();   // up, slats, 11, 15, 28, 40
                detents[MaddogFlaps.DialItem] = "Takeoff detent, the dialled angle";
                d.ValueToDescriptionKey = v => MaddogFlaps.DetentOf(v) is var at && at < keys.Length ? keys[at] : MaddogFlaps.DialItem;
            }
            vars[c.Key] = d;
        }
        vars[VariantKey] = Silent("vc_md_variant", "Aircraft variant");
        vars[UnitKey] = Silent("vc_unit_kg_lbs", "Weight unit");
        AddAutopilotVariables(vars);
        AddReadoutVariables(vars);
        AddRadioVariables(vars);
        AddWarningVariables(vars);
        AddAdvisoryVariables(vars);
        AddFirstOfficerVariables(vars);
        foreach (var kv in GetBaseVariables())
        {
            // This aircraft calls the glideslope off the needle (Approach.cs); a second registration of the same SimVar would
            // also shift every value behind it in the batch.
            if (kv.Value.Name != "NAV HAS GLIDE SLOPE:1") vars.TryAdd(kv.Key, kv.Value);
        }
        return vars;
    }

    // ---------------- panels ----------------

    internal const string GlareshieldSection = "Glareshield", AutopilotPanel = "Autopilot", FlightModesPanel = "Flight Modes",
        MessagesPanel = "Overhead Annunciator", EnginePanel = "Engine Instruments", FuelPanel = "Fuel Quantity", PanelSection = "Main Instrument Panel",
        AltimeterPanel = "Altimeters and Speed Bugs", PedestalSection = "Pedestal", RadiosPanel = "Radios", TrimPanel = "Trim", FlapPanel = "Flaps, Slats and Spoilers",
        ComputerPanel = "Takeoff Computer";

    public override Dictionary<string, List<string>> GetPanelStructure()
    {
        var s = new Dictionary<string, List<string>>();
        void AddPanel(string section, string panel)
        {
            if (!s.TryGetValue(section, out var list)) s[section] = list = new List<string>();
            if (!list.Contains(panel)) list.Add(panel);
        }
        AddPanel(GlareshieldSection, AutopilotPanel);
        AddPanel(GlareshieldSection, FlightModesPanel);
        foreach (var sec in _map.Sections)
        {
            foreach (var p in sec.Panels) AddPanel(sec.Name, p);
            if (sec.Name == PanelSection) { AddPanel(PanelSection, FuelPanel); AddPanel(PanelSection, AltimeterPanel); }
            if (sec.Name == PedestalSection) { AddPanel(PedestalSection, ComputerPanel); AddPanel(PedestalSection, RadiosPanel); }
        }
        return s;
    }

    protected override Dictionary<string, List<string>> BuildPanelControls()
    {
        var p = new Dictionary<string, List<string>>();
        void Add(string panel, string key)
        {
            if (!p.TryGetValue(panel, out var list)) p[panel] = list = new List<string>();
            if (!list.Contains(key)) list.Add(key);
        }
        foreach (var k in AutopilotControlKeys) Add(AutopilotPanel, k);
        foreach (var name in new[] { FlightModesPanel, FuelPanel }) p[name] = new List<string>();
        foreach (var c in _map.Controls)
        {
            if (c.Special == "flap") Add(c.Panel, FlapSelectorKey);   // dialled before the lever goes to it
            if (!c.IsStatus) Add(c.Panel, c.Key);
        }
        foreach (var (panel, key, _) in OwnButtons) Add(panel, key);
        return p;
    }

    public override Dictionary<string, List<string>> GetPanelDisplayVariables()
    {
        var d = new Dictionary<string, List<string>>();
        void Add(string panel, string key)
        {
            if (!d.TryGetValue(panel, out var list)) d[panel] = list = new List<string>();
            if (!list.Contains(key)) list.Add(key);
        }
        foreach (var k in AutopilotDisplayKeys) Add(AutopilotPanel, k);
        foreach (var k in FlightModeDisplayKeys) Add(FlightModesPanel, k);
        Add(MessagesPanel, MessagesKey);
        foreach (var (panel, keys) in ReadoutRows) foreach (var k in keys) Add(panel, k);
        foreach (var c in _map.Controls) if (c.IsStatus) Add(c.Panel, c.Key);
        return d;
    }

    // ---------------- panel writes ----------------

    public override bool HandleUIVariableSet(string varKey, double value, SimVarDefinition varDef,
        SimConnectManager simConnect, ScreenReaderAnnouncer announcer)
    {
        if (HandleAutopilotSet(varKey, value, simConnect, announcer)) return true;
        if (HandleOwnButton(varKey, simConnect, announcer)) return true;
        if (varKey == FlapSelectorKey) { PickDial(simConnect, announcer, (int)value); return true; }
        if (!_controlsByKey.TryGetValue(varKey, out var c) || c.IsStatus) return false;
        if (NotFitted(varKey, simConnect.GetCachedVariableValue(VariantKey)) is { } on)
        {
            announcer.AnnounceImmediate($"{c.Label}: not fitted on the {on}.");
            simConnect.RequestVariable(varKey, forceUpdate: true);
            return true;
        }
        if (!CanCalc(simConnect, announcer, c.Label)) return true;
        if (c.IsButton) { _ = PressAsync(simConnect, c); return true; }
        _ = LatestAsync(varKey, dropped => c.Special switch
        {
            "flap" => PickFlapAsync(simConnect, announcer, value >= MaddogFlaps.DialItem ? MaddogFlaps.Dial : MaddogFlaps.DetentOf(value), dropped),
            "gear" => GearAsync(simConnect, announcer, value < 0.5),
            "spoiler" => SpoilersAsync(simConnect, announcer, value > 60),
            "speedbrake" => SpeedbrakeAsync(simConnect, announcer, value),
            _ => PickAsync(simConnect, announcer, c, value, dropped),
        }, () => simConnect.RequestVariable(varKey, forceUpdate: true));
        return true;
    }

    /// <summary>The variant's name when this control is not in it: only the MD-83 has the auxiliary tank pumps.</summary>
    internal static string? NotFitted(string key, double? variant) =>
        key.Contains("_aux_", StringComparison.Ordinal) && variant is double v && Math.Round(v) != 1 ? VariantName(v) : null;

    /// <summary>The map control with this key (the First Officer addresses controls by key).</summary>
    internal MaddogControlMap.Control? Control(string key)
    {
        GetVariables();
        return _controlsByKey.GetValueOrDefault(key);
    }
}
