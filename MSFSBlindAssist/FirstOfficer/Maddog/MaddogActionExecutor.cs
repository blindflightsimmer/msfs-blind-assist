using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.FirstOfficer.Models;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.Utils.Logging;
using E = MSFSBlindAssist.FirstOfficer.Maddog.MaddogStateEvaluator;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

/// <summary>
/// Drives the Leonardo Maddog X for the First Officer.
///
/// A map key (<c>MDX_</c> + variable) goes through the definition's own <c>MoveAsync</c>, which reads the switch back and
/// is true only when it stands where it was sent; a map button is pressed (held where the cockpit holds it). What needs
/// more than one switch is an <c>FO_</c> key: the tests, the APU start, the engine starts, the flap lever with its speed
/// limits, the thrust ratings, the altimeters. Nothing reports a success it did not read; a reason worth hearing is spoken.
///
/// Never written, whatever asks: the fire handles and agents, the CSD disconnects, the alternate gear lever, the gear, the
/// recorder erase; the parking brake is only ever SET, and a fuel lever goes OFF only on the ground (<see cref="Refusal"/>).
///
/// One gate serializes everything. A held press, a start switch left on and the emergency power or lights test are put
/// back when a flow is stopped or the window closes.
/// </summary>
public sealed class MaddogActionExecutor : IFoActionExecutor
{
    private const string Channel = "fo_maddog";

    // ---- FO_ keys ----
    public const string ApuStartKey = "FO_APU_START", EngineStartPrefix = "FO_ENGINE_START_", ExtPowerKey = "FO_EXT_POWER";
    public const string FlapsKey = "FO_FLAPS", SpoilersKey = "FO_SPOILERS", SpeedbrakeKey = "FO_SPEEDBRAKE", RatingKey = "FO_RATING", ArtKey = "FO_ART";
    public const string BaroStdKey = "FO_SET_STD", BaroLocalKey = "FO_SET_LOCAL", TrimKey = "FO_SET_TRIM", SideTrimsKey = "FO_ZERO_SIDE_TRIMS",
        FlapSelectorKey = "FO_SET_FLAP_SELECTOR", BugsKey = "FO_SET_BUGS", SpeedWindowKey = "FO_SPEED_WINDOW", BankKey = "FO_BANK_LIMIT",
        FlightDirectorsKey = "FO_FLIGHT_DIRECTORS", AutobrakeArmKey = "FO_AUTOBRAKE_ARM", TerrainKey = "FO_TERRAIN", ReadEoapKey = "FO_READ_EOAP";
    public const string TestPrefix = "FO_RUN_TEST_";
    public static string EngineStartKey(int engine) => EngineStartPrefix + engine;
    public static string TestKey(string id) => TestPrefix + id;

    /// <summary>A held test button and the lamps that prove it: the map button, how long at least, the lamps, what they must read.</summary>
    internal sealed record LampTest(string Id, string Button, int HoldMs, int WaitMs, string[] Lamps, Func<double, bool> Lit);
    private static bool Lit(double v) => v > 0.5;

    /// <summary>The lamps and times were measured live on the MD-82 (2026-12-12).</summary>
    internal static readonly LampTest[] LampTests =
    {
        new("LOOP_A", E.K("B_LOOP_A_TEST"), 2000, 4000, E.LoopALamps, Lit),
        new("LOOP_B", E.K("B_LOOP_B_TEST"), 2000, 4000, E.LoopBLamps, Lit),
        new("CARGO", E.K("B_CARGO_TEST"), 2000, 5000, E.CargoLamps, Lit),
        new("STALL_1", E.K("B_STALL_TEST1"), 2000, 5000, new[] { E.StickPushLamp }, Lit),
        new("STALL_2", E.K("B_STALL_TEST2"), 2000, 5000, new[] { E.StickPushLamp }, Lit),
        new("FLOW", E.K("B_FLOW_TEST"), 1000, 3000, new[] { E.FlowLamp }, Lit),
        new("GEAR_LIGHTS", E.K("B_GEAR_TEST"), 1500, 3500, E.GearLamps, v => Math.Round(v) is 1 or 3),
        new("BRAKE_TEMP", E.K("B_BRAKE_TEMP_TEST"), 1500, 4000, new[] { E.BrakeHotLamp }, Lit),
        new("ANNUNCIATORS", E.K("B_LIGHTS_TEST"), 2000, 5000, new[] { E.ApuStarterLamp, E.MasterWarnLamp }, Lit),
        new("WINDSHEAR", E.K("B_WINDSHEAR_TEST"), 1500, 12000, new[] { E.WindshearTestLamp }, Lit),
    };
    /// <summary>Tests that move a switch, look and put it back.</summary>
    public const string EmergencyLightsTest = "EMER_LIGHTS", EmergencyPowerTest = "EMER_POWER", PitotTest = "PITOT", AntiSkidTest = "ANTISKID", IceFodTest = "ICE_FOD";
    private static readonly string[] SwitchTests = { EmergencyLightsTest, EmergencyPowerTest, PitotTest, AntiSkidTest, IceFodTest };

    public static readonly IReadOnlyList<string> TestIds = LampTests.Select(t => t.Id).Concat(SwitchTests).ToArray();

    /// <summary>Every key this executor works itself.</summary>
    public static readonly IReadOnlyList<string> PseudoKeys = new[]
        {
            ApuStartKey, EngineStartKey(1), EngineStartKey(2), ExtPowerKey, FlapsKey, SpoilersKey, SpeedbrakeKey, RatingKey, ArtKey, BaroStdKey, BaroLocalKey,
            TrimKey, SideTrimsKey, FlapSelectorKey, BugsKey, SpeedWindowKey, BankKey, FlightDirectorsKey, AutobrakeArmKey, TerrainKey, ReadEoapKey,
        }.Concat(TestIds.Select(TestKey)).ToArray();

    /// <summary>Map keys no First Officer step may touch.</summary>
    private static readonly HashSet<string> Forbidden = new[]
        {
            "B_FIRE_L", "B_FIRE_R", "B_APU_AGENT1", "B_APU_AGENT2", "B_CSD_L", "B_CSD_R", "ovhd_L_csd_guard_switch1", "ovhd_R_csd_guard_switch1",
            "B_CARGO_DSCH1", "B_CARGO_DSCH2", "ovhd_cargo_dsch_guard_switch1", "ovhd_cargo_dsch_guard_switch2", "B_CVR_ERASE", "vc_alt_gear_lever", "GEAR", "B_GEAR_REL",
            "B_PRESS_LEVER", "ped_stabilizer_switch1", "ped_stabilizer_switch2",
        }.Select(E.K).ToHashSet(StringComparer.Ordinal);

    /// <summary>Why a plain write may not go out, or null. The parking brake is only set; a fuel lever goes off only on the ground.</summary>
    public static string? Refusal(string key, int value, double onGround, double groundSpeed)
    {
        if (Forbidden.Contains(key)) return "never moved by the First Officer";
        if (key == E.ParkingBrakeKnob && value != 1) return "the parking brake is released by the Captain";
        if (key == E.ParkingBrakeKnob && !(onGround > 0.5 && groundSpeed < 2)) return "the parking brake is set only standing still on the ground";
        if ((key == E.FuelLever(1) || key == E.FuelLever(2)) && !(value == 0 && onGround > 0.5)) return "a fuel lever is moved only by an engine start, or to off on the ground";
        if (key == E.Starter(1) || key == E.Starter(2) || key == E.Guard(1) || key == E.Guard(2)) return "the start switches are moved only by an engine start";
        return null;
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HeldPresses _held = new();
    private SimConnectManager? _sc;
    private MaddogXDefinition? _def;
    private MaddogStateEvaluator? _state;
    private ScreenReaderAnnouncer? _announcer;
    private Func<bool> _speaksProgress = () => true;

    public void SetSimConnect(SimConnectManager? sc) => _sc = sc;
    internal void SetAircraft(MaddogXDefinition def, MaddogStateEvaluator? state, ScreenReaderAnnouncer announcer) => (_def, _state, _announcer) = (def, state, announcer);

    public bool IsAvailable => _sc is { IsConnected: true } && _def != null && _announcer != null;
    public void AttachFlowProgressSpeech(Func<bool> speaksProgress) => _speaksProgress = speaksProgress;
    public void ReleaseHeldPresses() => _held.ReleaseAll();

    public async Task WaitForDispatchDrainAsync()
    {
        await _gate.WaitAsync();
        _gate.Release();
    }

    private void Progress(string words) { if (_speaksProgress()) _announcer?.Announce(words); }
    /// <summary>A result or a refusal: always spoken.</summary>
    private void Tell(string words) { Log.Info(Channel, words); _announcer?.Announce(words); }

    // ---- dispatch ----

    public Task<bool> ExecuteStepAsync(IFlowStepDispatch step) => ExecuteStepAsync(step, CancellationToken.None);

    public async Task<bool> ExecuteStepAsync(IFlowStepDispatch step, CancellationToken stop)
    {
        switch (step.ActionType)
        {
            case FlowStepActionType.SetSwitch:
                return step.EventName != null && await DispatchAsync(step.EventName, step.TargetValue ?? 1, stop);
            case FlowStepActionType.SetSwitchMultiple:
                bool ok = true;
                foreach (var (key, value) in step.MultiActions) ok &= await DispatchAsync(key, value ?? 1, stop);
                return ok;
            default:
                return false;
        }
    }

    /// <summary>A checklist tick runs its flow step's own write; nothing (false) when the step has no value to set.</summary>
    public Task<bool> RunStepAsync<TState>(FlowStep<TState> step, TState state) where TState : IFoStateEvaluator
    {
        if (step.TargetValueProvider != null)
        {
            int? target = step.TargetValueProvider(state);
            if (target == null) return Task.FromResult(false);
            step.TargetValue = target;
        }
        return ExecuteStepAsync(step);
    }

    public Task<bool> Set(string key, int value) => DispatchAsync(key, value, CancellationToken.None);

    private async Task<bool> DispatchAsync(string key, int value, CancellationToken stop)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            stop.ThrowIfCancellationRequested();
            if (_sc is not { IsConnected: true } sc || _def is not { } def || _announcer == null) return false;
            if (!sc.CalcWriteCanLand)
            {
                Log.Warn(Channel, $"refused {key}={value}: the calculator path cannot land");
                return false;
            }
            bool ok = key.StartsWith("FO_", StringComparison.Ordinal) ? await ComposedAsync(sc, def, key, value, stop) : await MapAsync(sc, def, key, value);
            Log.Debug(Channel, $"{key}={value}: {(ok ? "done" : "not done")}");
            return ok;
        }
        finally { _gate.Release(); }
    }

    private double Cached(string key) => _sc?.GetCachedVariableValue(key) ?? double.NaN;
    private static async Task<double> FreshAsync(SimConnectManager sc, string key, int timeoutMs = 1200) => await sc.ReadFreshAsync(key, timeoutMs) ?? double.NaN;

    private async Task<bool> MapAsync(SimConnectManager sc, MaddogXDefinition def, string key, int value)
    {
        if (Refusal(key, value, Cached(E.OnGround), Cached(E.GroundSpeed)) is { } why)
        {
            Log.Warn(Channel, $"refused {key}={value}: {why}");
            return false;
        }
        if (def.Control(key) is not { IsStatus: false } control) return false;
        if (control.IsButton)
        {
            if (control.Hold is null) { await def.PressAsync(sc, control); return true; }
            return await HoldAsync(sc, def, control, control.Hold.Value, null);
        }
        return await MoveAsync(sc, def, key, value);
    }

    private static async Task<bool> MoveAsync(SimConnectManager sc, MaddogXDefinition def, string key, double value) =>
        def.Control(key) is { } control && await def.MoveAsync(sc, control, value) == MaddogXDefinition.MoveResult.Moved;

    private Task<bool> ComposedAsync(SimConnectManager sc, MaddogXDefinition def, string key, int value, CancellationToken stop)
    {
        if (key.StartsWith(TestPrefix, StringComparison.Ordinal)) return TestAsync(sc, def, key[TestPrefix.Length..]);
        return key switch
        {
            ApuStartKey => StartApuAsync(sc, def, stop),
            EngineStartPrefix + "1" => StartEngineAsync(sc, def, 1, stop),
            EngineStartPrefix + "2" => StartEngineAsync(sc, def, 2, stop),
            ExtPowerKey => ExternalPowerAsync(sc, def, value == 1),
            FlapsKey => FlapsAsync(sc, def, value),
            SpoilersKey => def.SpoilersAsync(sc, null, value == 1),
            SpeedbrakeKey => SpeedbrakeInAsync(sc, def),
            RatingKey => RatingAsync(sc, def, value),
            ArtKey => ArtAsync(sc, def, value),
            BaroStdKey => BaroAsync(sc, def, standard: true),
            BaroLocalKey => BaroAsync(sc, def, standard: false),
            TrimKey => def.TrimToComputerAsync(sc, null),
            SideTrimsKey => SideTrimsAsync(sc, def),
            FlapSelectorKey => FlapSelectorAsync(sc, def, value),
            BugsKey => BugsAsync(sc, def),
            SpeedWindowKey => SpeedWindowAsync(sc, def, value),
            BankKey => BankAsync(sc, def, value),
            FlightDirectorsKey => FlightDirectorsAsync(sc, def, value),
            AutobrakeArmKey => MoveAsync(sc, def, E.AutobrakeArm, value),
            TerrainKey => TerrainAsync(sc, def, value),
            ReadEoapKey => ReadEoap(def),
            _ => Task.FromResult(false),
        };
    }

    // ---- presses, holds and tests ----

    /// <summary>A button held for its time, or longer until <paramref name="seen"/> is true; let go at once if the window closes.</summary>
    private async Task<bool> HoldAsync(SimConnectManager sc, MaddogXDefinition def, MaddogControlMap.Control c, int holdMs, Func<Task<bool>>? seen)
    {
        bool bySet = c.Set is int;
        string down = bySet ? MaddogRpn.Set(c.Set!.Value, c.Param ?? 1) : MaddogRpn.Click(c.Click!, MaddogRpn.LeftPress);
        string up = bySet ? MaddogRpn.Set(c.Set!.Value, 0) : MaddogRpn.Click(c.Click!, MaddogRpn.LeftRelease);
        if (!await def.SendAsync(sc, down)) return false;
        long hold = _held.Begin(() => { if (sc.IsConnected) _ = def.SendAsync(sc, up); });
        try
        {
            await Task.Delay(holdMs);
            return seen == null || await seen();
        }
        finally { _held.End(hold); }
    }

    private static async Task<bool> SeeAsync(SimConnectManager sc, string[] lamps, Func<double, bool> lit, int forMs)
    {
        var waiting = lamps.ToList();
        for (DateTime end = DateTime.UtcNow.AddMilliseconds(forMs); ;)
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
                if (await FreshAsync(sc, waiting[i], 1500) is var v && !double.IsNaN(v) && lit(v)) waiting.RemoveAt(i);
            if (waiting.Count == 0) return true;
            if (DateTime.UtcNow >= end) { Log.Info(Channel, "not lit: " + string.Join(", ", waiting)); return false; }
            await Task.Delay(150);
        }
    }

    private async Task<bool> TestAsync(SimConnectManager sc, MaddogXDefinition def, string id)
    {
        bool passed = LampTests.FirstOrDefault(t => t.Id == id) is { } test
            ? def.Control(test.Button) is { } button && await HoldAsync(sc, def, button, test.HoldMs, () => SeeAsync(sc, test.Lamps, test.Lit, test.WaitMs - test.HoldMs))
            : id switch
            {
                EmergencyLightsTest => await SwitchTestAsync(sc, def, E.EmerLights, 2, 1, () => SeeAsync(sc, new[] { E.EmerLightsLamp }, Lit, 4000)),
                EmergencyPowerTest => await SwitchTestAsync(sc, def, E.EmergPower, 1, 0, () => SeeAsync(sc, new[] { E.EmergPowerLamp }, Lit, 5000)),
                // The Captain's and First Officer's probe heaters: the gauge must show current at both positions.
                PitotTest => await SwitchTestAsync(sc, def, E.PitotHeat, 8, 9, () => SeeAsync(sc, new[] { E.HeaterCurrent }, v => v > 5, 3000))
                    & await SwitchTestAsync(sc, def, E.PitotHeat, 9, 0, () => SeeAsync(sc, new[] { E.HeaterCurrent }, v => v > 5, 3000)),
                AntiSkidTest => await SwitchTestAsync(sc, def, E.AntiSkid, 2, 1, () => Task.FromResult(true)),
                IceFodTest => await SwitchTestAsync(sc, def, E.IceFod, 2, 1, () => Task.FromResult(true), springLoaded: true),
                _ => false,
            };
        _state?.SetTest(id, passed);
        return passed;
    }

    /// <summary>Moves a switch to its test position, looks, and always puts it where it belongs.</summary>
    private async Task<bool> SwitchTestAsync(SimConnectManager sc, MaddogXDefinition def, string key, int test, int after, Func<Task<bool>> look, bool springLoaded = false)
    {
        if (def.Control(key) is not { Set: int id } control) return false;
        int Param(int position) => control.Positions?.FirstOrDefault(p => MaddogControlMap.Control.Near(p.Value, position))?.Param ?? position;
        long hold = _held.Begin(() => { if (sc.IsConnected) _ = def.SendAsync(sc, MaddogRpn.Set(id, Param(after))); });
        bool seen = false, back;
        try
        {
            // The Ice FOD switch does not rest in TEST, so its position says nothing while it is held.
            bool there = springLoaded ? await def.SendAsync(sc, MaddogRpn.Set(id, Param(test))) : await MoveAsync(sc, def, key, test);
            if (there) { await Task.Delay(2000); seen = await look(); }
        }
        finally
        {
            _held.TakeOver(hold);
            back = await MoveAsync(sc, def, key, after);
        }
        if (!back) Tell($"{control.Label} did not return to {control.At(after)?.Label.ToLowerInvariant()}. Check it.");
        return seen && back;
    }

    // ---- power ----

    private async Task<bool> ExternalPowerAsync(SimConnectManager sc, MaddogXDefinition def, bool on)
    {
        if (on && !(await FreshAsync(sc, E.ExtAvailLamp) > 0.5)) return false;
        bool ok = await MoveAsync(sc, def, E.ExtL, on ? 1 : 0) & await MoveAsync(sc, def, E.ExtR, on ? 1 : 0);
        return ok && (!on || await SeeAsync(sc, new[] { E.ExtBusLampL, E.ExtBusLampR }, Lit, 4000));
    }

    private const int ApuStarterSec = 45, ApuAvailSec = 150;
    /// <summary>Percent at which the start switch may go to RUN: the starter cuts out at about 35.</summary>
    private const double ApuSelfSustaining = 40;

    /// <summary>
    /// The APU start: START held until it runs by itself, RUN, then open until its power is available (65 s, measured).
    /// No rotation within 45 s shuts it down.
    /// </summary>
    private async Task<bool> StartApuAsync(SimConnectManager sc, MaddogXDefinition def, CancellationToken stop)
    {
        if (await FreshAsync(sc, E.ApuAvailLamp) > 0.5) return true;
        bool fuel = await FreshAsync(sc, E.PumpRAft) > 0.5 || await FreshAsync(sc, E.StartPump) is < 0.5;
        if (!fuel) { Tell("APU not started: the start pump or the right aft pump must be on."); return false; }
        if (!await MoveAsync(sc, def, E.ApuFireControl, 1) || !await MoveAsync(sc, def, E.ApuAir, 0)) return false;
        double rpm = await FreshAsync(sc, E.ApuRpm);
        if (!(rpm >= ApuSelfSustaining))
        {
            if (!await MoveAsync(sc, def, E.ApuMaster, 2)) return false;
            long hold = _held.Begin(() => { if (sc.IsConnected) _ = def.SendAsync(sc, MaddogRpn.Set(def.Control(E.ApuMaster)!.Set!.Value, 1)); });
            bool running = false;
            try
            {
                for (int s = 0; s < ApuStarterSec && !stop.IsCancellationRequested; s++)
                {
                    await Task.Delay(1000, CancellationToken.None);
                    rpm = await FreshAsync(sc, E.ApuRpm);
                    if (rpm >= ApuSelfSustaining) { running = true; break; }
                }
            }
            finally { _held.TakeOver(hold); }
            if (!running)
            {
                await MoveAsync(sc, def, E.ApuMaster, 0);
                stop.ThrowIfCancellationRequested();
                Tell($"APU start failed at {(double.IsNaN(rpm) ? 0 : rpm):0} percent. APU master off.");
                return false;
            }
            if (!await MoveAsync(sc, def, E.ApuMaster, 1)) return false;
            Progress("APU running, waiting for its power");
        }
        else if (await FreshAsync(sc, E.ApuMaster) < 0.5) return false;   // still running down
        for (int s = 0; s < ApuAvailSec; s++)
        {
            if (await FreshAsync(sc, E.ApuAvailLamp) > 0.5) return true;
            await Task.Delay(1000, stop);
        }
        Tell("The APU is running but shows no power available.");
        return false;
    }

    // ---- engine start ----

    private static string EngineName(int engine) => engine == 1 ? "Left engine" : "Right engine";

    /// <summary>
    /// One engine, from guard to stable idle, on <see cref="MaddogStartLaw"/>. A Stop before the fuel is on lets go of the
    /// starter and ends; after it the start is finished or aborted, because letting the starter go early is a hung start.
    /// </summary>
    private async Task<bool> StartEngineAsync(SimConnectManager sc, MaddogXDefinition def, int engine, CancellationToken stop)
    {
        string name = EngineName(engine);
        if (await FreshAsync(sc, E.N2(engine)) >= E.RunningN2) return true;
        if (!(Cached(E.OnGround) > 0.5)) return Refuse("not on the ground");
        if (!(await FreshAsync(sc, E.FuelLever(engine)) < 5)) return Refuse("its fuel lever does not read off");
        // the starter does not turn with the ignition off; Leonardo allows either system, so system A, B or both stays as it is
        if (!(await FreshAsync(sc, E.Ignition) is < 0.5 or (> 1.5 and < 3.5)) && !await MoveAsync(sc, def, E.Ignition, 2)) return Refuse("the ignition did not go to system B");
        double psi = await FreshAsync(sc, E.PneuGauge) * 10, need = _state?.RequiredStartPsi() ?? E.MinStartPsi;
        if (!(psi >= need)) return Refuse(double.IsNaN(psi) ? "the pneumatic pressure is not readable" : $"pneumatic pressure {psi:0} psi, {need:0} needed");

        string guard = E.Guard(engine), starter = E.Starter(engine), lever = E.FuelLever(engine);
        int starterSet = def.Control(starter)!.Set!.Value;
        if (!await MoveAsync(sc, def, guard, 1)) return Refuse("the start switch guard did not open");
        var law = new MaddogStartLaw();
        bool fuelSent = false, starterOff = false;
        // The window closing mid-start: an engine short of 40 percent is shut down, the starter let go.
        long hold = _held.Begin(() =>
        {
            if (!sc.IsConnected) return;
            _ = fuelSent && !starterOff ? def.SendAsync(sc, MaddogRpn.Set(def.Control(lever)!.Set!.Value, FuelParam(def, lever, 0)), MaddogRpn.Set(starterSet, 0)) : def.SendAsync(sc, MaddogRpn.Set(starterSet, 0));
        });
        try
        {
            if (!await MoveAsync(sc, def, starter, 1)) { await ReleaseStarterAsync(sc, def, engine); return Refuse("the start switch did not move"); }
            Progress($"{name} turning");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (stop.IsCancellationRequested && !law.FuelIsOn)
                {
                    await ReleaseStarterAsync(sc, def, engine);
                    stop.ThrowIfCancellationRequested();
                }
                if (!sc.IsConnected || _sc == null) return false;
                var (act, say) = law.Next(await SampleAsync(sc, engine), clock.Elapsed.TotalSeconds);
                switch (act)
                {
                    case MaddogStartAct.Wait:
                        if (say != null) Progress(say);
                        break;
                    case MaddogStartAct.FuelOn:
                        if (say != null) Progress(say);
                        fuelSent = true;
                        if (!await MoveAsync(sc, def, lever, 100)) return await AbortAsync(sc, def, engine, "the fuel lever did not move");
                        break;
                    case MaddogStartAct.StarterOff:
                        if (say != null) Progress(say);
                        starterOff = true;
                        if (!await ReleaseStarterAsync(sc, def, engine)) Tell($"{name} start switch did not go off. Switch it off.");
                        break;
                    case MaddogStartAct.Done:
                        await ReportIdleAsync(sc, engine, law.IdleEgtLimit);
                        return true;
                    default:
                        return await AbortAsync(sc, def, engine, say ?? "start fault");
                }
                await Task.Delay(400);
            }
        }
        finally { _held.TakeOver(hold); }

        bool Refuse(string why) { Tell($"{name} not started: {why}."); return false; }
    }

    private static int FuelParam(MaddogXDefinition def, string lever, int position) =>
        def.Control(lever)?.Positions?.FirstOrDefault(p => MaddogControlMap.Control.Near(p.Value, position))?.Param ?? 0;

    private static async Task<MaddogStartSample> SampleAsync(SimConnectManager sc, int engine)
    {
        var reads = await Task.WhenAll(new[] { E.N1(engine), E.N2(engine), E.Egt(engine), E.FuelFlow(engine), E.OilPressure(engine), E.Starter(engine) }.Select(k => FreshAsync(sc, k)));
        return new MaddogStartSample(reads[0], reads[1], reads[2], reads[3], reads[4], reads[5]);
    }

    private static async Task<bool> ReleaseStarterAsync(SimConnectManager sc, MaddogXDefinition def, int engine)
    {
        bool off = await MoveAsync(sc, def, E.Starter(engine), 0);
        await MoveAsync(sc, def, E.Guard(engine), 0);
        return off;
    }

    /// <summary>Fuel off first, then the starter blows the engine out while it is hot, then it is let go.</summary>
    private async Task<bool> AbortAsync(SimConnectManager sc, MaddogXDefinition def, int engine, string why)
    {
        string name = EngineName(engine);
        _announcer?.AnnounceImmediate($"{name} start aborted: {why}.");
        Log.Warn(Channel, $"{name} start aborted: {why}");
        bool fuelOff = await FreshAsync(sc, E.FuelLever(engine)) < 5 || await MoveAsync(sc, def, E.FuelLever(engine), 0);
        if (!fuelOff) _announcer?.AnnounceImmediate($"{name} fuel lever did not go off. Cut the fuel now.");
        for (int s = 0; s < 30 && await FreshAsync(sc, E.Starter(engine)) > 0.5 && await FreshAsync(sc, E.Egt(engine)) > 100; s++) await Task.Delay(1000);
        if (!await ReleaseStarterAsync(sc, def, engine)) Tell($"{name} start switch did not go off. Switch it off.");
        Tell(fuelOff ? $"{name} fuel and starter off. Let the starter cool for five minutes before another try." : $"{name} starter released. Check its fuel lever.");
        return false;
    }

    private async Task ReportIdleAsync(SimConnectManager sc, int engine, double idleEgtLimit)
    {
        var s = await SampleAsync(sc, engine);
        string words = $"{EngineName(engine)} stable, N2 {s.N2:0}, EGT {s.Egt:0}, oil pressure {s.OilPsi:0}";
        if (s.OilPsi < 35) Tell(words + ". Oil pressure is low, check it.");
        else if (s.Egt > idleEgtLimit) Tell(words + ". EGT is above the idle limit, check it.");
        else Progress(words);
    }

    // ---- configuration ----

    /// <summary>
    /// The flap lever to a detent (0 up, 1 slats only, 2 = 11, 3 = 15, 4 = 28, 5 = 40). In the air it refuses a speed above the
    /// detent's limit and a retraction below the takeoff card's speed.
    /// </summary>
    private async Task<bool> FlapsAsync(SimConnectManager sc, MaddogXDefinition def, int detent)
    {
        if (detent is < 0 or > 5) return false;
        double lever = await FreshAsync(sc, E.FlapLever, 1500), index = Cached(E.Flaps), ias = Cached(E.Ias), ground = Cached(E.OnGround);
        double now = MaddogFlaps.Position(index, lever);
        if (double.IsNaN(now) || double.IsNaN(lever) || double.IsNaN(ground)) return false;
        int from = (int)Math.Round(now);
        if (from == detent && MaddogFlaps.DialledAt(lever) == null) return true;
        if (ground < 0.5 && FlapRefusal(from, detent, ias, _state?.FlapRetractKts() ?? double.NaN, _state?.SlatRetractKts() ?? double.NaN) is { } why)
        {
            Tell($"Flap lever left at {MaddogFlaps.Words(lever).ToLowerInvariant()}: {why}.");
            return false;
        }
        if (await def.FlapLeverAsync(sc, detent) is { } problem) { Tell(problem); return false; }
        for (int i = 0; i < 48; i++)   // the detent follows the lever by up to 7 s (measured)
        {
            if (Math.Abs(Cached(E.Flaps) - detent) < 0.5) return true;
            await Task.Delay(250);
        }
        return false;
    }

    public static string? FlapRefusal(int from, int to, double ias, double flapKts, double slatKts)
    {
        if (double.IsNaN(ias)) return "the airspeed is not readable";
        if (to > from) return ias > E.MaxExtendKts(to) ? $"{ias:0} knots is too fast, {E.MaxExtendKts(to):0} or less needed" : null;
        double need = to == 0 ? slatKts : to == 1 ? flapKts : 0;
        if (double.IsNaN(need)) return "the weight is not readable";
        return ias < need - 2 ? $"{ias:0} knots is too slow, {need:0} needed" : null;
    }

    private static async Task<bool> SpeedbrakeInAsync(SimConnectManager sc, MaddogXDefinition def)
    {
        await def.SpeedbrakeAsync(sc, null, 0);
        return await FreshAsync(sc, E.Speedbrake, 1500) < 5;
    }

    private static async Task<bool> RatingAsync(SimConnectManager sc, MaddogXDefinition def, int rating)
    {
        string? button = rating switch
        {
            E.RateTakeoff => "B_TRP_TO", E.RateFlex => "B_TRP_TOFLX", E.RateClimb => "B_TRP_CL", E.RateCruise => "B_TRP_CR",
            E.RateMaxContinuous => "B_TRP_MCT", E.RateGoAround => "B_TRP_GA", _ => null,
        };
        if (button == null || def.Control(E.K(button)) is not { } control) return false;
        string lamp = E.RatingLamp(rating);
        if (await FreshAsync(sc, lamp) > 0.5) return true;
        await def.PressAsync(sc, control);
        return await SeeAsync(sc, new[] { lamp }, Lit, 3000);
    }

    /// <summary>The reserve thrust switch is under a guard: opened, moved, closed.</summary>
    private static async Task<bool> ArtAsync(SimConnectManager sc, MaddogXDefinition def, int value)
    {
        if (Math.Abs(await FreshAsync(sc, E.ArtSwitch) - value) < 0.5) return true;
        await MoveAsync(sc, def, E.K("art_guard1"), 1);
        bool ok = await MoveAsync(sc, def, E.ArtSwitch, value);
        await MoveAsync(sc, def, E.K("art_guard1"), 0);
        return ok;
    }

    private static async Task<bool> SideTrimsAsync(SimConnectManager sc, MaddogXDefinition def) =>
        await CenterAsync(sc, def, MaddogXDefinition.RudderTrimKey, "B_RUD_R", "B_RUD_L") & await CenterAsync(sc, def, MaddogXDefinition.AileronTrimKey, "B_AIL_R", "B_AIL_L");

    /// <summary>One trim wheel to zero: which button moves it which way is measured on the first press.</summary>
    private static async Task<bool> CenterAsync(SimConnectManager sc, MaddogXDefinition def, string read, string plus, string minus)
    {
        if (def.Control(E.K(plus)) is not { } up || def.Control(E.K(minus)) is not { } down) return false;
        double now = await FreshAsync(sc, read);
        bool flip = false;
        for (int i = 0; i < 60 && !double.IsNaN(now) && Math.Abs(now) >= 0.5; i++)
        {
            await def.PressAsync(sc, now < 0 ^ flip ? up : down);
            await Task.Delay(150);
            double after = await FreshAsync(sc, read);
            if (Math.Abs(after) > Math.Abs(now) + 0.01) flip = !flip;
            now = after;
        }
        return Math.Abs(now) < 0.5;
    }

    private async Task<bool> FlapSelectorAsync(SimConnectManager sc, MaddogXDefinition def, int degrees)
    {
        if (!MaddogFlaps.DialChoices.ContainsKey(degrees)) return false;
        if (await def.DialFlapAsync(sc, degrees) is not { } problem) return true;
        Tell(problem);
        return false;
    }

    // ---- flight guidance and altimeters ----

    private static async Task<bool> BaroAsync(SimConnectManager sc, MaddogXDefinition def, bool standard)
    {
        if (standard) await def.SetBaroAsync(sc, null, MaddogXDefinition.Standard, standbyToo: true);
        else
        {
            // the captain's from the simulator's command, then the other two made to agree with it
            if (await def.LocalPressureAsync(sc) is not double captain) return false;
            double sea = await FreshAsync(sc, E.SeaLevelHg);
            if (!double.IsNaN(sea) && Math.Abs(captain - sea) >= 0.03) return false;
            return await def.SettleWindowsAsync(sc, captain);
        }
        double want = MaddogXDefinition.Standard;
        foreach (var altimeter in new[] { MaddogXDefinition.BaroKey, MaddogXDefinition.Baro2Key, MaddogXDefinition.Baro3Key })
            if (await MaddogXDefinition.ReadHgAsync(sc, altimeter) is not double hg || Math.Abs(hg - want) >= 0.03) return false;
        return true;
    }

    /// <summary>V1 and V2 from the FMS on the first two bugs, the card's flap and slat retraction speeds on the others.</summary>
    private async Task<bool> BugsAsync(SimConnectManager sc, MaddogXDefinition def)
    {
        var (v1, _, v2) = def.TakeoffSpeeds;
        if (v1 <= 0 || v2 <= 0) return false;
        double kg = await FreshAsync(sc, E.WeightKg);
        double[] want = { v1, v2, E.FlapCard(kg), E.SlatCard(kg) };
        bool ok = true;
        for (int i = 0; i < want.Length; i++)
            ok &= !double.IsNaN(want[i]) && await def.SetBugAsync(sc, i, Math.Round(want[i])) is double got && Math.Abs(got - want[i]) <= 1.6;
        return ok;
    }

    private static async Task<bool> SpeedWindowAsync(SimConnectManager sc, MaddogXDefinition def, int knots) =>
        await def.SetSpeedAsync(sc, knots) is double got && Math.Abs(got - knots) < 1;

    private static async Task<bool> BankAsync(SimConnectManager sc, MaddogXDefinition def, int position) =>
        await def.MoveAsync(sc, MaddogXDefinition.BankLimitControl, position) == MaddogXDefinition.MoveResult.Moved;

    private static async Task<bool> FlightDirectorsAsync(SimConnectManager sc, MaddogXDefinition def, int value)
    {
        if (!await def.SendAsync(sc, MaddogRpn.Set(69651, value), MaddogRpn.Set(69652, value))) return false;
        await Task.Delay(500);
        return Math.Abs(await FreshAsync(sc, MaddogXDefinition.Fd1, 1500) - value) < 0.5 && Math.Abs(await FreshAsync(sc, MaddogXDefinition.Fd2, 1500) - value) < 0.5;
    }

    /// <summary>The terrain button toggles, so it is pressed only when its light reads the other way.</summary>
    private static async Task<bool> TerrainAsync(SimConnectManager sc, MaddogXDefinition def, int value)
    {
        double lamp = await FreshAsync(sc, E.TerrainLamp);
        if (double.IsNaN(lamp) || def.Control(E.K("B_EGPWS_ON1")) is not { } button) return false;
        if (lamp > 0.5 == (value == 1)) return true;
        await def.PressAsync(sc, button);
        return await SeeAsync(sc, new[] { E.TerrainLamp }, v => v > 0.5 == (value == 1), 2500);
    }

    private Task<bool> ReadEoap(MaddogXDefinition def)
    {
        Tell("Messages: " + def.ComposeMessages());
        return Task.FromResult(true);
    }

    // ---- the phase monitor's writes ----

    /// <summary>Landing lights on (extended, bright nose light) or retracted and off.</summary>
    public async Task<bool> SetLandingLights(bool on) =>
        await Set(E.LandingL, on ? 2 : 0) & await Set(E.LandingR, on ? 2 : 0) & await Set(E.Nose, on ? 2 : 0);
    public Task<bool> SetBaro(bool standard) => Set(standard ? BaroStdKey : BaroLocalKey, 1);
    /// <summary>On, or Auto (the aircraft then follows the gear and slats).</summary>
    public Task<bool> SetSeatBeltSign(bool on) => Set(E.SeatBelts, on ? 2 : 0);
}
