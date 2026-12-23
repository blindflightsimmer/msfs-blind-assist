using System;
using System.Collections.Generic;
using System.Linq;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.FirstOfficer;
using MSFSBlindAssist.FirstOfficer.Maddog;
using MSFSBlindAssist.FirstOfficer.Models;
using MSFSBlindAssist.Forms.FirstOfficer;
using MSFSBlindAssist.SimConnect;
using Xunit;
using E = MSFSBlindAssist.FirstOfficer.Maddog.MaddogStateEvaluator;
using X = MSFSBlindAssist.FirstOfficer.Maddog.MaddogActionExecutor;

namespace MSFSBlindAssist.Tests.FirstOfficer;

/// <summary>
/// The Leonardo Maddog X First Officer: every key it reads or writes exists on the aircraft and is polled, the engine start
/// law and its aborts, the flap and slat speed rules, what is never written, and the structure rules every profile keeps.
/// </summary>
public class MaddogFoTests
{
    private static readonly MaddogXDefinition Def = new();
    private static readonly IReadOnlyDictionary<string, SimVarDefinition> Registered = Def.GetVariables();
    private static List<FlowDefinition<E>> Flows() => MaddogFlowDefinitions.Build();
    private static List<ChecklistGroup<X, E>> Groups() => MaddogChecklistDefinitions.Build();
    private static FlowDefinition<E> Flow(string id) => Flows().Single(f => f.Id == id);
    private static FlowStep<E> Step(string id) => Flows().SelectMany(f => f.Steps).Single(s => s.Id == id);

    private static E Eval(params (string Key, double Value)[] values)
    {
        var s = new E();
        s.SetSimConnect(SeededSimConnectCache.ConnectedWith(values));
        return s;
    }

    private static IEnumerable<(string Key, int? Target)> Writes(FlowStep<E> s) => s.ActionType switch
    {
        FlowStepActionType.SetSwitchMultiple => s.MultiActions.Select(a => (a.EventName, a.TargetValue)),
        FlowStepActionType.SetSwitch => new[] { (s.EventName!, s.TargetValue) },
        _ => Array.Empty<(string, int?)>(),
    };
    private static IEnumerable<(string Key, int? Target)> AllWrites() => Flows().SelectMany(f => f.Steps).SelectMany(Writes);

    // ---------------- shape ----------------

    [Fact]
    public void Flows_cover_the_whole_flight_and_the_groups_follow_their_order()
    {
        Assert.Equal(new[]
        {
            "POWER_UP", "COCKPIT_PREP", "BEFORE_START", "ENGINE_START", "AFTER_START", "TAXI", "BEFORE_TAKEOFF", "LINEUP", "AFTER_TAKEOFF", "CLIMB", "CRUISE",
            "DESCENT", "APPROACH", "LANDING", "GO_AROUND", "AFTER_LANDING", "PARKING", "SECURE",
        }, Flows().Select(f => f.Id));
        Assert.Equal(MaddogChecklistDefinitions.GroupOrder, Groups().Select(g => g.Id));
        Assert.Equal(12, Groups().Count(g => g.Id.EndsWith("_CL")));
    }

    [Fact]
    public void The_window_table_opens_this_profile() => Assert.Equal("Maddog X First Officer", FirstOfficerWindows.NameFor(Def));

    // ---------------- registration and polling ----------------

    [Fact]
    public void Every_polled_key_is_an_on_request_variable_of_the_aircraft()
    {
        foreach (var key in E.PollFields)
        {
            Assert.True(Registered.TryGetValue(key, out var def), $"{key} is not registered");
            Assert.Equal(UpdateFrequency.OnRequest, def!.UpdateFrequency);
        }
    }

    /// <summary>A window of 1 1.1 1 is no altimeter setting.</summary>
    private static readonly string[] AltimeterTens = { MaddogXDefinition.HgStrip(MaddogXDefinition.Baro2Key, 4), MaddogXDefinition.HgStrip(MaddogXDefinition.Baro3Key, 4) };

    [Fact]
    public void Everything_the_profile_reads_is_registered_and_kept_fresh()
    {
        var read = new SortedSet<string>(StringComparer.Ordinal);
        // Every input present, so no composed field stops early.
        var s = Eval(Registered.Keys.Select(k => (k, AltimeterTens.Contains(k) ? 3.0 : 1.0)).ToArray());
        s.Speeds = () => (130, 135, 140);
        s.SetTakeoffFlaps(13);
        foreach (var id in X.TestIds) s.SetTest(id, true);
        s.Reading = f => read.Add(f);
        foreach (var field in typeof(E).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!)) s.GetValue(field);
        foreach (var step in Flows().SelectMany(f => f.Steps))
        {
            foreach (var f in new[] { step.VerifyFieldName, step.ConditionFieldName }.OfType<string>()) s.GetValue(f);
            foreach (var when in new[] { step.SkipCondition, step.SilentlySkipWhen, step.LeaveAloneWhen, step.NotFittedWhen }) when?.Invoke(s);
            step.TargetValueProvider?.Invoke(s);
        }
        foreach (var item in Groups().SelectMany(g => g.Items)) item.LiveValue?.Invoke(s);
        _ = (s.FlapRetractKts(), s.SlatRetractKts(), s.RequiredStartPsi());

        var polled = E.PollFields.ToHashSet();
        foreach (var field in read.Where(f => !f.StartsWith("FO_")))
        {
            Assert.True(Registered.TryGetValue(field, out var def), $"{field} is not registered");
            if (field == E.WindshearTestLamp) continue;   // read fresh by its own test only
            Assert.True(def!.UpdateFrequency != UpdateFrequency.OnRequest || polled.Contains(field), $"{field} is read but never polled");
        }
        // A composed name that no rule answers would read NaN for ever.
        foreach (var step in Flows().SelectMany(f => f.Steps))
            foreach (var f in new[] { step.VerifyFieldName, step.ConditionFieldName }.OfType<string>().Where(f => f.StartsWith("FO_") && !f.StartsWith("FO_T_")))
                Assert.False(double.IsNaN(s.GetValue(f)), f);
    }

    [Fact]
    public void Two_turns_of_polling_cover_everything()
    {
        var s = Eval();
        Assert.Equal(E.PollFields.ToHashSet(), s.OnRequestPollFields.Concat(s.OnRequestPollFields).ToHashSet());
    }

    [Fact]
    public void The_aircraft_stays_inside_the_data_definition_budget() =>
        Assert.True(Registered.Values.Count(d => d.UpdateFrequency == UpdateFrequency.OnRequest) < 900);

    // ---------------- writes ----------------

    [Fact]
    public void Every_write_is_a_reachable_position_a_button_or_an_executor_operation()
    {
        foreach (var (key, target) in AllWrites())
        {
            if (X.PseudoKeys.Contains(key)) continue;
            var control = Def.Control(key);
            Assert.True(control is { IsStatus: false }, $"{key} is not a control");
            if (!control!.IsButton) Assert.Contains(control.Positions!, p => Math.Abs(p.Value - target!.Value) < 0.5);
        }
        Assert.All(AllWrites().Where(w => w.Key.StartsWith("FO_")), w => Assert.Contains(w.Key, X.PseudoKeys));
    }

    [Fact]
    public void Every_test_button_and_lamp_exists()
    {
        foreach (var test in X.LampTests)
        {
            Assert.True(Def.Control(test.Button) is { IsButton: true }, test.Button);
            Assert.True(test.WaitMs > test.HoldMs);
            Assert.All(test.Lamps, l => Assert.True(Registered.ContainsKey(l), l));
        }
        foreach (var key in new[] { E.ApuMaster, E.Guard(1), E.Guard(2), E.Starter(1), E.Starter(2), E.FuelLever(1), E.FuelLever(2), E.K("art_guard1"), E.K("FLAP"), E.K("B_EGPWS_ON1"), E.EmergPowerLamp, E.HeaterCurrent })
            Assert.True(Def.Control(key) != null && Registered.ContainsKey(key) | Def.Control(key)!.IsButton, key);
    }

    [Fact]
    public void Nothing_in_the_profile_releases_the_parking_brake_or_moves_the_gear()
    {
        Assert.All(AllWrites().Where(w => w.Key == E.ParkingBrakeKnob), w => Assert.Equal(1, w.Target));
        Assert.All(AllWrites(), w => Assert.True(X.Refusal(w.Key, w.Target ?? 1, 1, 0) == null, $"{w.Key}={w.Target} would be refused"));
        Assert.NotNull(X.Refusal(E.ParkingBrakeKnob, 0, 1, 0));
        Assert.NotNull(X.Refusal(E.ParkingBrakeKnob, 1, 1, 15));           // never on a rolling aircraft
        Assert.NotNull(X.Refusal(E.ParkingBrakeKnob, 1, 1, double.NaN));
        Assert.NotNull(X.Refusal(E.K("GEAR"), 0, 1, 0));
        Assert.NotNull(X.Refusal(E.K("B_FIRE_L"), 1, 1, 0));
        Assert.NotNull(X.Refusal(E.K("B_CSD_L"), 1, 1, 0));
    }

    [Fact]
    public void Fuel_levers_and_starters_move_only_through_an_engine_start_and_off_only_on_the_ground()
    {
        Assert.NotNull(X.Refusal(E.FuelLever(1), 100, 1, 0));
        Assert.NotNull(X.Refusal(E.FuelLever(1), 0, 0, 150));
        Assert.NotNull(X.Refusal(E.FuelLever(2), 0, double.NaN, 0));
        Assert.Null(X.Refusal(E.FuelLever(2), 0, 1, 0));
        Assert.NotNull(X.Refusal(E.Starter(1), 1, 1, 0));
    }

    // ---------------- engine start ----------------

    /// <summary>Every step and line that names an ignition position moves to, or passes at, the position of that name.</summary>
    [Fact]
    public void Ignition_steps_and_lines_use_the_position_they_name()
    {
        var positions = Def.Control(E.Ignition)!.Positions!;
        double Named(string label) => positions.Single(p => label.EndsWith(p.Label, StringComparison.OrdinalIgnoreCase)).Value;
        var steps = Flows().SelectMany(f => f.Steps).Where(s => s.EventName == E.Ignition).ToList();
        Assert.Equal(7, steps.Count);
        Assert.All(steps, s => Assert.Equal((int?)Named(s.Label), s.TargetValue));
        var lines = Groups().SelectMany(g => g.Items).Where(i => i.StateFieldName == E.Ignition && i.StateCondition != null).ToList();
        Assert.True(lines.Count >= 5, $"{lines.Count} lines");
        Assert.All(lines, i => Assert.Equal(new[] { Named(i.Label) }, positions.Select(p => p.Value).Where(i.StateCondition!)));
        Assert.Equal("system A", Eval((E.Ignition, 0)).IgnitionText());
        Assert.Equal("ignition off", Eval((E.Ignition, 1)).IgnitionText());
    }

    private static readonly MaddogStartSample Motoring = new(5, 22, 30, 0, 5, 1);

    /// <summary>Feeds the law up to fuel on; returns the time it asked for it.</summary>
    private static (MaddogStartLaw Law, double At) ToFuel(double engineEgt = 30)
    {
        var law = new MaddogStartLaw();
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(0, 0, 25, 0, 0, 1), 0).Act);
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(1, 12, 25, 0, 2, 1), 8).Act);
        for (double t = 14; t < 40; t += 0.5)
        {
            var act = law.Next(Motoring with { Egt = engineEgt }, t).Act;
            if (act == MaddogStartAct.FuelOn) return (law, t);
            Assert.Equal(MaddogStartAct.Wait, act);
        }
        throw new Xunit.Sdk.XunitException("fuel never came on");
    }

    private static (MaddogStartAct Act, string? Say) Run(MaddogStartLaw law, double from, double seconds, Func<double, MaddogStartSample> sample)
    {
        for (double t = 0.5; t <= seconds; t += 0.5)
        {
            var r = law.Next(sample(t), from + t);
            if (r.Act != MaddogStartAct.Wait) return r;
        }
        return (MaddogStartAct.Wait, null);
    }

    [Fact]
    public void A_normal_start_puts_fuel_on_at_maximum_motoring_and_drops_the_starter_at_40()
    {
        var (law, at) = ToFuel();
        Assert.InRange(at, 14 + MaddogStartLaw.PlateauSec, 14 + MaddogStartLaw.PlateauSec + 1);   // five seconds without acceleration
        Assert.True(law.FuelIsOn);
        Assert.Equal(MaddogStartAct.Wait, Run(law, at, 8, t => new(8, 24 + t, 60 + 30 * t, 800, 15, 1)).Act);
        Assert.Equal(MaddogStartAct.StarterOff, law.Next(new(15, 40.5, 350, 800, 30, 1), at + 9).Act);
        // Letting the starter go is now right, and idle must hold still before it is done.
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(18, 45, 380, 800, 35, 0), at + 10).Act);
        var done = Run(law, at + 11, 20, _ => new(22, 53, 400, 900, 45, 0));
        Assert.Equal(MaddogStartAct.Done, done.Act);
    }

    [Fact]
    public void Faults_before_the_fuel_abort_with_the_fuel_never_on()
    {
        Assert.Contains("no N2", Run(new(), 0, 30, _ => new(0, 0, 20, 0, 0, 1)).Say);
        Assert.Contains("only 15 percent", Run(new(), 0, 120, _ => new(1, 15, 20, 0, 3, 1)).Say);
        Assert.Contains("no N1", Run(new(), 0, 60, _ => new(0, 22, 20, 0, 5, 1)).Say);
        Assert.Contains("oil pressure", Run(new(), 0, 60, _ => new(4, 22, 20, 0, 0, 1)).Say);
        Assert.Contains("EGT still 180", Run(new(), 0, 120, _ => new(4, 22, 180, 0, 5, 1)).Say);
        Assert.Contains("not readable", Run(new(), 0, 30, _ => new(double.NaN, double.NaN, double.NaN, 0, 0, 1)).Say);
    }

    [Fact]
    public void Faults_after_the_fuel_abort()
    {
        Func<double, MaddogStartSample>[] faults =
        {
            t => new(8, 24, 30, 800, 10, 1),                     // no light-off
            t => new(8, 24, 35, 1300, 10, 1),                    // fuel flow too high
            t => new(8, 30, 60 + 60 * t, 800, 10, 1),            // hot
            t => new(8, 30, 60 + 10 * t, 800, 10, t < 5 ? 1 : 0),   // the starter lets go before 40 percent
            t => new(8, 34, 300, 800, 10, 1),                    // hung
        };
        string[] words = { "no EGT rise", "fuel flow", "hot start", "let go early", "not stable" };
        for (int i = 0; i < faults.Length; i++)
        {
            var (law, at) = ToFuel();
            var r = Run(law, at, 130, faults[i]);
            Assert.Equal(MaddogStartAct.Abort, r.Act);
            Assert.Contains(words[i], r.Say);
        }
    }

    [Fact]
    public void The_measured_normal_start_is_not_a_hot_start()
    {
        var (law, at) = ToFuel();
        (double N2, double Egt)[] real = { (26, 26), (31, 119), (35, 233), (39, 350), (41, 388), (47, 539), (50, 566), (52, 567), (55, 558), (57, 541), (57, 538), (57, 538), (57, 538), (57, 538), (57, 538), (57, 538) };
        var last = MaddogStartAct.Wait;
        for (int i = 0; i < real.Length && last != MaddogStartAct.Done; i++)
            for (int k = 0; k < 3 && last != MaddogStartAct.Done; k++)
            {
                last = law.Next(new(10, real[i].N2, real[i].Egt, 847, 40, real[i].N2 < 41 ? 1 : 0), at + 1.5 * i + 0.5 * k).Act;
                Assert.NotEqual(MaddogStartAct.Abort, last);
            }
        Assert.Equal(MaddogStartAct.Done, last);
    }

    /// <summary>MD-83, Service Pack 1, 2026-12-21: a start from a cool engine and one from a warm engine, both run to idle.</summary>
    [Theory]
    [InlineData(27.1, new[] { 86.0, 183, 283, 392, 498, 596, 622, 610, 599, 596, 595, 595, 595 })]
    [InlineData(41.5, new[] { 66.0, 148, 255, 365, 467, 579, 661, 657, 641, 634, 633, 632, 632 })]
    public void A_normal_start_on_service_pack_1_is_not_a_hot_start(double engineEgt, double[] egt)
    {
        double[] n2 = { 29.4, 33.5, 37.4, 41.5, 45.6, 50, 53.6, 57.3, 58, 58.1, 58.1, 58.1, 58.1 };
        var (law, at) = ToFuel(engineEgt);
        var last = MaddogStartAct.Wait;
        for (int i = 0; i < egt.Length && last != MaddogStartAct.Done; i++)
            for (int k = 0; k < 4 && last != MaddogStartAct.Done; k++)
            {
                last = law.Next(new(10, n2[i], egt[i], 746, 40, n2[i] < 41 ? 1 : 0), at + 4 * (i + 1) + k).Act;
                Assert.NotEqual(MaddogStartAct.Abort, last);
            }
        Assert.Equal(MaddogStartAct.Done, last);
        Assert.True(egt[^1] < law.IdleEgtLimit);
    }

    [Theory]
    [InlineData(-10, 680, 650)]
    [InlineData(27, 680, 650)]
    [InlineData(41.5, 719.15, 689.15)]
    [InlineData(95, 769.1, 739.1)]   // leftover heat lifts the limits only so far
    public void The_start_limits_rise_with_the_engines_own_temperature(double engineEgt, double start, double idle)
    {
        var (law, at) = ToFuel(engineEgt);
        Assert.Equal(start, law.StartEgtLimit, 3);
        Assert.Equal(idle, law.IdleEgtLimit, 3);
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(8, 30, start + 1, 746, 10, 1), at + 1).Act);
        Assert.Contains("hot start", law.Next(new(8, 30, start + 1, 746, 10, 1), at + 2).Say);
    }

    [Fact]
    public void One_bad_sample_is_not_a_hot_start()
    {
        var (law, at) = ToFuel();
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(8, 26, 900, 800, 10, 1), at + 1).Act);
        Assert.Equal(MaddogStartAct.Wait, law.Next(new(8, 27, 200, 800, 10, 1), at + 1.5).Act);
    }

    [Fact]
    public void The_right_engine_starts_first_and_a_failed_start_stops_the_flow()
    {
        var starts = Flow("ENGINE_START").Steps.Where(s => s.EventName != null).ToList();
        Assert.Equal(new[] { X.EngineStartKey(2), X.EngineStartKey(1) }, starts.Select(s => s.EventName));
        Assert.All(starts, s => Assert.Equal(FlowStepFailurePolicy.Stop, s.FailurePolicy));
    }

    // ---------------- flaps ----------------

    [Fact]
    public void Retraction_speeds_come_from_the_takeoff_card_and_a_higher_bug_wins()
    {
        Assert.Equal(130, E.FlapCard(38000));
        Assert.Equal(168, E.FlapCard(67000));
        Assert.Equal(201, E.SlatCard(70000));                    // above the card: its heaviest row
        Assert.InRange(E.SlatCard(55000), 179, 183);             // the card says 181
        Assert.True(double.IsNaN(E.FlapCard(double.NaN)));
        Assert.Equal(135, Eval((E.WeightKg, 38000)).FlapRetractKts());
        Assert.Equal(150, Eval((E.WeightKg, 38000), (MaddogXDefinition.BugKeys[2], 150)).FlapRetractKts());
        Assert.Equal(135, Eval((E.WeightKg, 38000), (MaddogXDefinition.BugKeys[2], 100)).FlapRetractKts());   // a low bug never lowers it
    }

    [Fact]
    public void Flaps_are_refused_above_a_limit_and_below_a_retraction_speed()
    {
        Assert.Null(X.FlapRefusal(0, 1, 250, 150, 180));
        Assert.Contains("too fast", X.FlapRefusal(0, 1, 290, 150, 180));
        Assert.Contains("too fast", X.FlapRefusal(3, 4, 240, 150, 180));
        Assert.Contains("too fast", X.FlapRefusal(4, 5, 200, 150, 180));
        Assert.Contains("too slow", X.FlapRefusal(3, 1, 140, 150, 180));
        Assert.Contains("180 needed", X.FlapRefusal(3, 0, 160, 150, 180));
        Assert.Null(X.FlapRefusal(1, 0, 185, 150, 180));
        Assert.Null(X.FlapRefusal(4, 3, 130, 150, 180));          // 28 to 15 in a go-around
        Assert.NotNull(X.FlapRefusal(1, 0, double.NaN, 150, 180));
        Assert.NotNull(X.FlapRefusal(1, 0, 250, 150, double.NaN));
    }

    // Leonardo's Operating limitations, Volume 2 chapter 1: slats mid 280; flaps 11 280, 15 240, 28 200, 40 195
    [Theory]
    [InlineData(1, 280)] [InlineData(2, 280)] [InlineData(3, 240)] [InlineData(4, 200)] [InlineData(5, 195)]
    public void Flaps_go_out_five_knots_below_the_books_limit(int detent, double limit)
    {
        Assert.Equal(limit - 5, E.MaxExtendKts(detent));
        Assert.Null(X.FlapRefusal(detent - 1, detent, limit - 5, 150, 180));
        Assert.Contains("too fast", X.FlapRefusal(detent - 1, detent, limit, 150, 180));
    }

    [Fact]
    public void The_landing_flow_waits_for_each_flap_steps_own_speed()
    {
        var steps = Flow("LANDING").Steps.ToList();
        int At(string id) => steps.FindIndex(s => s.Id == id);
        foreach (var (wait, flaps, detent) in new[] { ("LD_SLAT_SPEED", "LD_SLATS", 1), ("LD_FLAP15_SPEED", "LD_FLAPS_15", 3), ("LD_FLAP_SPEED", "LD_FLAPS_28", 4) })
        {
            Assert.InRange(At(wait), 0, At(flaps) - 1);
            Assert.Contains($"{E.MaxExtendKts(detent):0} knots", steps[At(wait)].Label);
            string field = steps[At(wait)].ConditionFieldName!;
            Assert.Equal(1, Eval((E.Ias, E.MaxExtendKts(detent))).GetValue(field));
            Assert.Equal(0, Eval((E.Ias, E.MaxExtendKts(detent) + 1)).GetValue(field));
        }
        Assert.True(At("LD_SLATS") < At("LD_FLAP15_SPEED"));   // the slats do not wait for the flap speed
    }

    [Fact]
    public void Flaps_and_slats_come_in_separately_and_takeoff_flaps_come_from_simbrief()
    {
        var ids = Flow("AFTER_TAKEOFF").Steps.Select(s => s.Id).ToList();
        Assert.True(ids.IndexOf("AT_FLAP_SPEED") < ids.IndexOf("AT_FLAPS") && ids.IndexOf("AT_FLAPS") < ids.IndexOf("AT_SLAT_SPEED") && ids.IndexOf("AT_SLAT_SPEED") < ids.IndexOf("AT_SLATS"));
        var s = Eval();
        Assert.Null(Step("TX_FLAPS").TargetValueProvider!(s));    // unknown: the Captain line speaks instead
        s.SetTakeoffFlaps(11);
        Assert.Equal(2, Step("TX_FLAPS").TargetValueProvider!(s));
        s.SetTakeoffFlaps(13);
        Assert.Null(Step("TX_FLAPS").TargetValueProvider!(s));
        Assert.Equal(13, Step("BS_FLAP_SELECTOR").TargetValueProvider!(s));
    }

    // ---------------- evaluator ----------------

    [Fact]
    public void Composed_fields_are_unread_until_read()
    {
        foreach (var f in new[] { E.EnginesOff, E.GearDownGreen, E.GearUpOut, E.ShutdownPower, E.StartPressureOk, E.TrimSet, E.BaroLocal, E.SpoilerStowed })
            Assert.True(double.IsNaN(Eval().GetValue(f)), f);
        Assert.Equal(0, Eval((E.N2(1), 55)).GetValue(E.EnginesOff));          // one running engine is enough
        Assert.Equal(1, Eval((E.N2(1), 0), (E.N2(2), 0)).GetValue(E.EnginesOff));
    }

    [Fact]
    public void Start_pressure_is_ten_times_the_gauge_and_falls_with_altitude()
    {
        Assert.Equal(1, Eval((E.PneuGauge, 4.3), (E.Altitude, 80)).GetValue(E.StartPressureOk));
        Assert.Equal(0, Eval((E.PneuGauge, 3.3), (E.Altitude, 0)).GetValue(E.StartPressureOk));
        Assert.Equal(1, Eval((E.PneuGauge, 3.3), (E.Altitude, 5000)).GetValue(E.StartPressureOk));
    }

    [Fact]
    public void Gear_down_needs_three_greens()
    {
        (string, double)[] Gear(double lever, double lamp, double last) => new[] { (E.Gear, lever), (E.GearLamps[0], lamp), (E.GearLamps[1], lamp), (E.GearLamps[2], last) };
        Assert.Equal(1, Eval(Gear(1, 2, 2)).GetValue(E.GearDownGreen));
        Assert.Equal(0, Eval(Gear(1, 2, 1)).GetValue(E.GearDownGreen));
        Assert.Equal(0, Eval(Gear(1, 2, 3)).GetValue(E.GearDownGreen));
        Assert.Equal(1, Eval(Gear(0, 0, 0)).GetValue(E.GearUpOut));
    }

    [Fact]
    public void Test_results_last_until_the_next_flight()
    {
        var s = Eval((E.OnGround, 1));
        s.SetTest("LOOP_A", true);
        _ = s.OnRequestPollFields;
        Assert.Equal(1, s.GetValue(E.Test("LOOP_A")));
        s.SetSimConnect(SeededSimConnectCache.ConnectedWith((E.OnGround, 0)));
        _ = s.OnRequestPollFields;
        Assert.True(double.IsNaN(s.GetValue(E.Test("LOOP_A"))));
    }

    // ---------------- variants and options ----------------

    [Fact]
    public void What_a_variant_does_not_have_is_passed_over()
    {
        Assert.True(Step("BS_AUX").NotFittedWhen!(Eval((E.Variant, 0))));
        Assert.True(Step("BS_AUX").NotFittedWhen!(Eval((E.Variant, 2))));
        Assert.False(Step("BS_AUX").NotFittedWhen!(Eval((E.Variant, 1))));
        Assert.True(Step("TX_AUTOBRAKE").NotFittedWhen!(Eval((E.HasAutobrake, 0))));
        Assert.False(Step("TX_AUTOBRAKE").NotFittedWhen!(Eval((E.HasAutobrake, 1))));
        Assert.Equal(1, Eval((E.HasAutobrake, 0)).GetValue(E.AutobrakeOff));
    }

    // ---------------- guards ----------------

    [Fact]
    public void Engines_are_cut_only_parked_with_other_power_ready()
    {
        var cut = Step("PK_FUEL_LEFT");
        (string, double)[] parked = { (E.OnGround, 1), (E.ParkBrake, 1), (E.ApuAvailLamp, 2), (E.ApuBusL, 1), (E.ApuBusR, 1) };
        Assert.False(cut.LeaveAloneWhen!(Eval(parked)));
        for (int i = 0; i < parked.Length; i++)
        {
            var without = parked.ToArray();
            without[i].Item2 = 0;
            Assert.True(cut.LeaveAloneWhen!(Eval(without)), $"cut without {parked[i].Item1}");
        }
        Assert.True(cut.LeaveAloneWhen!(Eval()));
    }

    [Fact]
    public void The_battery_goes_off_last()
    {
        var last = Flow("SECURE").Steps.Last();
        Assert.Equal((E.Battery, (int?)0), (last.EventName!, last.TargetValue));
        Assert.Equal("SC_APU_STOP", last.RequiresStepId);
    }

    [Fact]
    public void The_gear_line_is_a_read_only_last_step()   // FO-13
    {
        foreach (var (flow, line) in new[] { ("AFTER_TAKEOFF", "AT_GEAR"), ("LANDING", "LD_GEAR"), ("GO_AROUND", "GA_GEAR") })
        {
            var last = Flow(flow).Steps.Last();
            Assert.Equal((line, FlowStepActionType.WaitForCondition, 20, FlowStepFailurePolicy.Skip), (last.Id, last.ActionType, last.TimeoutSeconds, last.FailurePolicy));
        }
    }

    [Fact]
    public void Line_up_asks_for_takeoff_mode_only_while_it_is_missing()
    {
        E Pitch(double mode) => Eval((MaddogXDefinition.FmaPitch, mode));
        var ask = Step("LU_MODE_CAPT");
        var check = Step("LU_MODE");
        Assert.Equal((FlowStepActionType.CaptainReminder, FlowStepActionType.WaitForCondition), (ask.ActionType, check.ActionType));   // never pressed for the pilot
        Assert.True(ask.SilentlySkipWhen!(Pitch(7)));
        Assert.True(check.Condition!(Pitch(7).GetValue(check.ConditionFieldName!)));
        Assert.False(ask.SilentlySkipWhen!(Pitch(3)));   // Altitude hold
        Assert.False(check.Condition!(Pitch(3).GetValue(check.ConditionFieldName!)));
        Assert.False(ask.SilentlySkipWhen!(Eval()));     // unread
        Assert.False(check.Condition!(Eval().GetValue(check.ConditionFieldName!)));
    }

    [Fact]
    public void The_landing_autobrake_is_the_captains()   // FO-14
    {
        foreach (var id in new[] { "DESCENT", "APPROACH", "LANDING" })
            Assert.DoesNotContain(Flow(id).Steps.SelectMany(Writes), w => w.Key == E.AutobrakeKnob || w.Key == X.AutobrakeArmKey);
        Assert.Contains("Pedestal section, Autobrake panel", Step("DE_AUTOBRAKE").Label);
        Assert.Contains("Autobrake", Def.GetPanelStructure()["Pedestal"]);
    }

    // ---------------- structure ----------------

    [Fact]
    public void Readback_groups_are_action_free() =>   // FO-3
        Assert.All(Groups().Where(g => g.Id.EndsWith("_CL")).SelectMany(g => g.Items), i => Assert.Null(i.CheckAction));

    [Fact]
    public void Ids_are_unique_and_every_link_resolves()
    {
        var items = Groups().SelectMany(g => g.Items).Select(i => i.Id).ToList();
        Assert.Equal(items.Count, items.Distinct().Count());
        var groups = Groups().Select(g => g.Id).ToHashSet();
        foreach (var flow in Flows())
        {
            Assert.All(flow.RelatedChecklistGroupIds, g => Assert.Contains(g, groups));
            Assert.All(flow.Steps.SelectMany(s => s.LinkedChecklistItemIds), i => Assert.Contains(i, items));
            var steps = flow.Steps.Select(s => s.Id).ToList();
            Assert.Equal(steps.Count, steps.Distinct().Count());
            for (int i = 0; i < steps.Count; i++)
                if (flow.Steps[i].RequiresStepId is { } needed) Assert.Contains(needed, steps.Take(i));
        }
    }

    [Fact]
    public void Every_readable_line_has_a_step_that_delivers_it()   // FO-6, FO-7
    {
        var groups = Groups();
        var ids = groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var undelivered = FlowChecklistLinkAudit.UndeliveredLines(FlowChecklistLinkAudit.FlowsWithItems(Flows(), groups, f => f.CompletionGroupIds(ids.Contains)));
        Assert.True(undelivered.Count == 0, "No step behind: " + string.Join(", ", undelivered));
        foreach (var step in Flows().SelectMany(f => f.Steps).Where(s => FlowChecklistLinkAudit.IsWrite(s))) Assert.Equal(step.Id, step.CompletesChecklistItemId);
    }

    /// <summary>A read-back line a step completes must be true whenever that step's own read-back is.</summary>
    [Fact]
    public void A_readback_line_reads_what_its_step_reads()
    {
        var lines = Groups().SelectMany(g => g.Items).ToDictionary(i => i.Id);
        foreach (var step in Flows().SelectMany(f => f.Steps))
            foreach (var line in step.AlsoCompletesChecklistItemIds.Select(id => lines[id]))
                Assert.Equal(step.ActionType == FlowStepActionType.WaitForCondition ? step.ConditionFieldName : step.VerifyFieldName, line.StateFieldName);
    }

    [Fact]
    public void Every_group_is_departure_or_arrival() =>   // FO-22
        Assert.All(Groups(), g => Assert.True(FoDepartureGroups.Departure.Contains(g.Id) ^ FoDepartureGroups.Arrival.Contains(g.Id), g.Id));

    [Fact]
    public void A_go_around_is_offered_once_after_an_approach()
    {
        var d = new MaddogGoAroundDetector();
        bool Climb(int samples) => Enumerable.Range(0, samples).Any(_ => d.Update(false, 1500, 1500, true, true));
        Assert.False(Climb(5));                                  // a takeoff is not a go-around
        d.Update(false, 800, -700, true, true);
        Assert.True(Climb(3));
        Assert.False(Climb(5));
        d.Update(false, 800, -700, true, true);
        d.Update(true, 0, 0, true, true);                        // landed
        Assert.False(Climb(5));
    }
}
