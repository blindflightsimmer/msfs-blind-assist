using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.FirstOfficer.Generic;
using D = MSFSBlindAssist.Aircraft.MaddogXDefinition;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

/// <summary>
/// Reads Leonardo Maddog X state from the SimConnect cache for the First Officer. Raw fields are keys the definition
/// registers; the panel rows are OnRequest, so the window polls them through <see cref="OnRequestPollFields"/>. Every
/// field is NaN until delivered and every composed <c>FO_*</c> field is NaN while an input it needs is unread, so an
/// unread guard fails.
///
/// Measured live on the MD-82 (2026-12-12): the pneumatic gauge reads psi / 10 and is fed by the APU about 80 s
/// after its start; the pneumatic crossfeed levers read 100 OPEN and 0 closed; the APU fire control switch reads 1 in
/// NORM (the APU runs with it there); APU speed is the second needle.
/// </summary>
public sealed class MaddogStateEvaluator : LVarStateEvaluator
{
    public static string K(string var) => "MDX_" + var;

    public const double RunningN2 = 48.0, StoppedN2 = 8.0, ApuStoppedRpm = 5.0;
    public const double MinStartPsi = 36.0;
    // the pumps at HIGH read 2550 to 2600 at ground idle (measured), 3000 with the engines up
    public const double HydLowPsi = 2400, HydHighPsi = 3300;

    // ---- switches ----
    public static readonly string Battery = K("ovhd_batt_switch1"), GenL = K("ovhd_L_gen_switch1"), GenR = K("ovhd_R_gen_switch1"),
        ApuGen = K("ovhd_apu_gen_switch1"), ApuBusL = K("ovhd_L_apu_switch1"), ApuBusR = K("ovhd_R_apu_switch1"),
        ExtL = K("ovhd_L_ext_switch1"), ExtR = K("ovhd_R_ext_switch1"), AcTie = K("ovhd_ac_busxtie_switch1"), DcTie = K("ovhd_dc_busxtie_switch1"),
        Galley = K("ovhd_galley_switch1"), EmergPower = K("ovhd_emerg_pwr_switch1"), GndApu = K("ovhd_gnd_apu_switch1"), GndExt = K("ovhd_gnd_ext_switch1"),
        Interphone = K("ovhd_interphone_switch1");
    public static readonly string ApuMaster = K("ovhd_apu_master_switch1"), ApuAir = K("ovhd_apu_air_switch1"), ApuProfile = K("ovhd_apu_prof_switch1"),
        ApuFireControl = K("ovhd_apu_fire_cont_switch1");
    public static readonly string PumpLAft = K("ovhd_L_aft_pump_switch1"), PumpLFwd = K("ovhd_L_fwd_pump_switch1"), PumpRAft = K("ovhd_R_aft_pump_switch1"),
        PumpRFwd = K("ovhd_R_fwd_pump_switch1"), PumpCAft = K("ovhd_ctr_aft_pump_switch1"), PumpCFwd = K("ovhd_ctr_fwd_pump_switch1"),
        StartPump = K("ovhd_start_pump_switch1"), Ignition = K("ovhd_ign_switch1"), FuelCross = K("ped_fuel_xfeed_lever1");
    /// <summary>The ignition knob goes SYS A (0), OFF (1), SYS B, BOTH, OVRD: off is not its first position.</summary>
    public const int IgnitionOff = 1;
    public static readonly string[] MainPumps = { PumpLAft, PumpLFwd, PumpRAft, PumpRFwd };
    public static readonly string[] CenterPumps = { PumpCAft, PumpCFwd };
    /// <summary>The MD-83's auxiliary tank pumps.</summary>
    public static readonly string[] AuxPumps =
        { K("ovhd_aux_fwd_A_pump_switch1"), K("ovhd_aux_fwd_B_pump_switch1"), K("ovhd_aux_aft_A_pump_switch1"), K("ovhd_aux_aft_B_pump_switch1") };
    public static string Guard(int engine) => K(engine == 1 ? "ovhd_L_eng_guard_switch1" : "ovhd_R_eng_guard_switch1");
    public static string Starter(int engine) => K(engine == 1 ? "ovhd_L_eng_start_switch1" : "ovhd_R_eng_start_switch1");
    public static string FuelLever(int engine) => K("ped_fuelcut_lever" + engine);
    public static readonly string PitotHeat = K("ovhd_meter_sel_switch1"), AirfoilL = K("ovhd_L_airfoil_switch1"), AirfoilR = K("ovhd_R_airfoil_switch1"),
        AntiFog = K("ovhd_wind_anti_fog_switch1"), WindshieldHeat = K("ovhd_wind_anti_ice_switch1"), EngIceL = K("ovhd_L_eng_antiice_switch1"),
        EngIceR = K("ovhd_R_eng_antiice_switch1"), IceFod = K("ovhd_ice_fod_switch1"), Wipers = K("ovhd_wiper_switch1");
    public static readonly string SupplyL = K("ovhd_L_airsupply_switch1"), SupplyR = K("ovhd_R_airsupply_switch1"), AirShutoff = K("ovhd_aircond_shut_switch1"),
        RamAir = K("ovhd_ram_air_switch1"), RadioRack = K("ovhd_radio_rack_switch1"), PressController = K("ovhd_press_cabin_stby_switch1"),
        PneuL = K("ped_pneu_lever1"), PneuR = K("ped_pneu_lever2");
    public static readonly string SeatBelts = K("ovhd_seat_belt_switch1"), NoSmoking = K("ovhd_no_smoke_switch1"), EmerLights = K("ovhd_emer_light_switch1");
    public static readonly string YawDamper = K("ovhd_yaw_damp_switch1"), MachTrim = K("ovhd_mach_trim_comp_switch1"), AntiSkid = K("ovhd_antiskid_switch1"),
        GroundProx = K("ovhd_ground_prox_switch1"), EngSync = K("ovhd_eng_sync_knob1"), DoorLock = K("ovhd_door_knob1"), CargoSelector = K("ovhd_cargo_mask_knob1");
    public static readonly string[] TransferSelectors =
        { K("ovhd_cadc_knob1"), K("ovhd_fd_cmd_knob1"), K("ovhd_fms_knob1"), K("ovhd_efis_knob1"), K("ovhd_radio_nav_knob1"), K("ovhd_ahrs_knob1") };
    public static readonly string[] StaticAir = { K("CM1_staticair_switch1"), K("CM2_staticair_switch1") };
    public static readonly string[] FireLoops = { K("ovhd_L_eng_loop_switch1"), K("ovhd_R_eng_loop_switch1"), K("ovhd_apu_loop_switch1") };
    public static readonly string HydEngL = K("CM2_hyd_switch1"), HydEngR = K("CM2_hyd_switch2"), HydTransfer = K("CM2_hyd_switch3"), HydAux = K("CM2_hyd_switch4"),
        RudderPower = K("ped_hydpower_lever1");
    public static readonly string LandingL = K("CM1_winglightl_switch1"), LandingR = K("CM1_winglightr_switch1"), Nose = K("CM1_noselight_switch1"),
        FloodL = K("CM2_floodlightl_switch1"), FloodR = K("CM2_floodlightr_switch1"), WingNacelle = K("CM2_wingnacl_switch1"),
        AntiCollision = K("CM2_anticollision_switch1"), Strobe = K("CM2_strobe_switch1"), Logo = K("ovhd_logo_light_switch1");
    public static readonly string AutobrakeKnob = K("ped_autobrake_knob1"), AutobrakeArm = K("ped_autobrake_switch1");
    public static readonly string ArtSwitch = K("art_switch1"), Transponder = K("radio_tcas_knob1");
    public static readonly string ParkingBrakeKnob = K("vc_parking_brake_knob");

    // ---- gauges and lamps ----
    public static readonly string ApuAvailLamp = K("ovhd_apu_bus_adv1"), ExtAvailLamp = K("ovhd_ext_bus_adv1"), ApuBusLampL = K("ovhd_L_apu_bus_adv1"),
        ApuBusLampR = K("ovhd_R_apu_bus_adv1"), ExtBusLampL = K("ovhd_L_ext_bus_adv1"), ExtBusLampR = K("ovhd_R_ext_bus_adv1"),
        EmergPowerLamp = K("ovhd_emerg_pwr_adv1"),
        ApuStarterLamp = K("eoap_b_adv3"), PneuGauge = K("ovhd_pneu_press_needle1"),
        HeaterCurrent = K("ovhd_heater_cur_needle1"), FlowLamp = K("ovhd_press_cabin_flow_adv1"), EmerLightsLamp = K("ovhd_emer_light_adv1"),
        TerrainLamp = K("CM1_egpws_on_adv1");
    public static readonly string[] FireHandles = { K("fire_agent1_lever1"), K("fire_agent2_lever1") };
    public static readonly string[] OilLowLamps = { K("esdp_oil35_adv1"), K("esdp_oil35_adv2") };
    public static readonly string[] GearLamps = { K("gear_left_adv1"), K("gear_center_adv1"), K("gear_right_adv1") };
    public static readonly string[] LoopALamps = { K("ovhd_L_eng_loopA_adv1"), K("ovhd_R_eng_loopA_adv1"), K("ovhd_apu_loopA_adv1") };
    public static readonly string[] LoopBLamps = { K("ovhd_L_eng_loopB_adv1"), K("ovhd_R_eng_loopB_adv1"), K("ovhd_apu_loopB_adv1") };
    public static readonly string[] CargoLamps =
        { K("ovhd_cargo_fwd_det_A_adv1"), K("ovhd_cargo_fwd_det_B_adv1"), K("ovhd_cargo_aft_det_A_adv1"), K("ovhd_cargo_aft_det_B_adv1") };

    /// <summary>The thrust rating buttons' own parameters.</summary>
    public const int RateTakeoff = 1, RateFlex = 2, RateClimb = 3, RateCruise = 4, RateMaxContinuous = 5, RateGoAround = 6;
    public static string RatingLamp(int rating) => K(rating switch
    {
        RateTakeoff => "trp_to_adv1", RateFlex => "trp_toflx_adv1", RateClimb => "trp_cl_adv1", RateCruise => "trp_cr_adv1",
        RateMaxContinuous => "trp_mct_adv1", _ => "trp_ga_adv1",
    });

    // ---- the definition's own rows ----
    public const string OnGround = "SIM_ON_GROUND", GroundSpeed = "GROUND_VELOCITY", Altitude = "INDICATED_ALTITUDE";
    /// <summary>The flap position the flows judge: 0 up, 1 slats only, 2 to 5 for 11, 15, 28 and 40 (<see cref="MaddogFlaps.Position"/>).</summary>
    public const string Flaps = D.FlapsKey, FlapLever = MaddogFlaps.LeverKey;
    public const string Ias = D.TakeoffIasKey, Gear = D.GearKey, ParkBrake = D.ParkKey, SpoilerLever = D.SpoilerKey,
        Speedbrake = D.SpeedbrakeKey, Variant = D.VariantKey, WeightKg = D.WeightKey;
    public const string BrakeHotLamp = "MDX_LAMP_CM2_braketemp_adv1", StickPushLamp = "MDX_LAMP_CM1_stickpush_adv1", CabinAltLamp = "MDX_LAMP_eoap_c_adv6",
        MasterWarnLamp = "MDX_LAMP_CM1_masterwarn_adv1";
    public static string N1(int e) => $"MDX_N1_{e}";
    public static string N2(int e) => $"MDX_N2_{e}";
    public static string Egt(int e) => $"MDX_EGT{e}";
    public static string FuelFlow(int e) => $"MDX_FF{e}";
    public static string OilPressure(int e) => $"MDX_OILP{e}";
    public static string HydPressure(int e) => $"MDX_HYDP{e}";

    // ---- MaddogXDefinition.FirstOfficer.cs ----
    public const string ApuRpm = "MDX_FO_APU_RPM", LoadL = "MDX_FO_LOAD_L", LoadR = "MDX_FO_LOAD_R", Throttle1 = "MDX_FO_THR1", Throttle2 = "MDX_FO_THR2",
        WindshearTestLamp = "MDX_FO_WSHR_TEST", HasAutobrake = "MDX_FO_HAS_AUTOBRAKE", SeaLevelHg = "MDX_FO_SEA_HG";

    // ---- composed fields ----
    public const string EnginesOff = "FO_ENGINES_OFF", EnginesRunning = "FO_ENGINES_RUNNING",
        Eng1AtIdle = "FO_ENG1_AT_IDLE", Eng2AtIdle = "FO_ENG2_AT_IDLE";
    public const string ApuAvailable = "FO_APU_AVAILABLE", ApuStopped = "FO_APU_STOPPED", ApuOnBuses = "FO_APU_ON_BUSES", ExtOnBuses = "FO_EXT_ON_BUSES",
        ApuBusesSelected = "FO_APU_BUSES_SELECTED", BusSwitchesOff = "FO_BUS_SWITCHES_OFF", ShutdownPower = "FO_SHUTDOWN_POWER", AcPowered = "FO_AC_POWERED",
        GensOn = "FO_GENS_ON", GensLoaded = "FO_GENS_LOADED", GroundServiceOff = "FO_GROUND_SERVICE_OFF", TiesNormal = "FO_TIES_NORMAL";
    public const string MainPumpsOn = "FO_MAIN_PUMPS_ON", CenterPumpsOn = "FO_CENTER_PUMPS_ON", CenterPumpsOff = "FO_CENTER_PUMPS_OFF",
        PumpsOffButRightAft = "FO_PUMPS_OFF_BUT_RIGHT_AFT", AllPumpsOff = "FO_ALL_PUMPS_OFF", AuxPumpsOff = "FO_AUX_PUMPS_OFF",
        FuelLeversOff = "FO_FUEL_LEVERS_OFF", FuelBalanced = "FO_FUEL_BALANCED";
    public const string StartPressure = "FO_START_PRESSURE", StartPressureOk = "FO_START_PRESSURE_OK",
        PneuOpen = "FO_PNEU_OPEN", PneuClosed = "FO_PNEU_CLOSED", SupplyOff = "FO_SUPPLY_OFF", SupplyAuto = "FO_SUPPLY_AUTO";
    public const string IceProtectionOff = "FO_ICE_PROTECTION_OFF", LoopsBoth = "FO_LOOPS_BOTH", SelectorsNormal = "FO_SELECTORS_NORMAL",
        FireHandlesIn = "FO_FIRE_HANDLES_IN", SignsOn = "FO_SIGNS_ON";
    public const string HydEnginesHigh = "FO_HYD_ENGINES_HIGH", HydEnginesLow = "FO_HYD_ENGINES_LOW", HydStandbyOn = "FO_HYD_STANDBY_ON",
        HydStandbyOff = "FO_HYD_STANDBY_OFF", HydPressureOk = "FO_HYD_PRESSURE_OK", HydSet = "FO_HYD_SET";
    public const string LandingLightsOn = "FO_LANDING_LIGHTS_ON", LandingLightsOff = "FO_LANDING_LIGHTS_OFF", TaxiLights = "FO_TAXI_LIGHTS", ExtLightsOff = "FO_EXT_LIGHTS_OFF";
    public const string SpoilersArmed = "FO_SPOILERS_ARMED", SpeedbrakeIn = "FO_SPEEDBRAKE_IN", SpoilerStowed = "FO_SPOILER_STOWED";
    public const string TrimSet = "FO_TRIM_SET", TrimComputerReady = "FO_TRIM_COMPUTER_READY", SideTrimsZero = "FO_SIDE_TRIMS_ZERO",
        FlapSelectorStowed = "FO_FLAP_SELECTOR_STOWED", FlapSelectorMatches = "FO_FLAP_SELECTOR_MATCHES", TakeoffFlaps = "FO_TAKEOFF_FLAPS",
        LandingFlaps = "FO_LANDING_FLAPS", SlatsOut = "FO_SLATS_OUT", FlapsUp = "FO_FLAPS_UP";
    public const string TakeoffRating = "FO_TAKEOFF_RATING", ArtSet = "FO_ART_SET", RtoArmed = "FO_RTO_ARMED", AutobrakeOff = "FO_AUTOBRAKE_OFF",
        ThrustIdle = "FO_THRUST_IDLE", TakeoffMode = "FO_TAKEOFF_MODE";
    public const string BaroLocal = "FO_BARO_LOCAL", BugsSet = "FO_BUGS_SET", BothFds = "FO_BOTH_FDS", FdsOff = "FO_FDS_OFF";
    public const string FlapRetractSpeed = "FO_FLAP_RETRACT_SPEED_REACHED", SlatRetractSpeed = "FO_SLAT_RETRACT_SPEED_REACHED",
        SlatExtendSpeed = "FO_SLAT_EXTEND_SPEED", Flap15Speed = "FO_FLAP15_SPEED", Flap28Speed = "FO_FLAP28_SPEED";
    public const string GearDownGreen = "FO_GEAR_DOWN_GREEN", GearUpOut = "FO_GEAR_UP_OUT", OilLampsOut = "FO_OIL_LAMPS_OUT";

    public const string AutobrakeDisarmed = "FO_AUTOBRAKE_DISARMED", TakeoffStopSet = "FO_TAKEOFF_STOP_SET", StartPumpsSet = "FO_START_PUMPS_SET",
        ExtSwitchesOff = "FO_EXT_SWITCHES_OFF", StallTested = "FO_STALL_TESTED", FireTested = "FO_FIRE_TESTED", TrimsSet = "FO_TRIMS_SET",
        Window250 = "FO_WINDOW_250", Bank15 = "FO_BANK_15", HydCruiseOk = "FO_HYD_CRUISE_OK", Flaps15 = "FO_FLAPS_15", TerrainOff = "FO_TERRAIN_OFF";
    public const string CenterFuel = D.FuelCenterKey;

    private const string TestPrefix = "FO_T_";
    /// <summary>A test's own result: 1 passed, 0 failed, NaN not done since the aircraft last flew.</summary>
    public static string Test(string id) => TestPrefix + id;

    /// <summary>Lamps, gauges and what a running flow waits on: polled every second.</summary>
    private static readonly string[] Fast = new[]
        {
            ApuAvailLamp, ExtAvailLamp, ApuBusLampL, ApuBusLampR, ExtBusLampL, ExtBusLampR, ApuStarterLamp, ApuRpm, PneuGauge, LoadL, LoadR,
            FlapLever, FuelLever(1), FuelLever(2), Starter(1), Starter(2), Ignition, ApuMaster, ApuAir, PumpRAft,
            D.FuelCenterKey, D.FuelLeftKey, D.FuelRightKey, D.TrimKey, D.TrimToKey, D.BaroKey, D.Baro2Key, D.Baro3Key, SeaLevelHg, WeightKg, TerrainLamp,
            AutobrakeKnob, AutobrakeArm, HasAutobrake, Throttle1, Throttle2, RatingLamp(RateTakeoff), RatingLamp(RateFlex), RatingLamp(RateClimb),
            RatingLamp(RateCruise), RatingLamp(RateMaxContinuous), RatingLamp(RateGoAround),
        }
        .Concat(GearLamps).Concat(OilLowLamps).Concat(FireHandles)
        .Concat(new[] { 1, 2 }.SelectMany(e => new[] { N1(e), N2(e), Egt(e), FuelFlow(e), OilPressure(e), HydPressure(e) }))
        .ToArray();

    /// <summary>Switch positions: a write reads its own back, so these are refreshed in two halves, one a second.</summary>
    private static readonly string[] Slow = new[]
        {
            Battery, GenL, GenR, ApuGen, ApuBusL, ApuBusR, ExtL, ExtR, AcTie, DcTie, Galley, EmergPower, GndApu, GndExt, Interphone, ApuProfile, ApuFireControl,
            StartPump, FuelCross, PitotHeat, AirfoilL, AirfoilR, AntiFog, WindshieldHeat, EngIceL, EngIceR, IceFod, Wipers, SupplyL, SupplyR, AirShutoff, RamAir,
            RadioRack, PressController, PneuL, PneuR, SeatBelts, NoSmoking, EmerLights, YawDamper, MachTrim, AntiSkid, GroundProx, EngSync, DoorLock, CargoSelector,
            HydEngL, HydEngR, HydTransfer, HydAux, RudderPower, LandingL, LandingR, Nose, FloodL, FloodR, WingNacelle, AntiCollision, Strobe, Logo, ArtSwitch, Transponder,
            PumpLAft, PumpLFwd, PumpRFwd, PumpCAft, PumpCFwd, D.RudderTrimKey, D.AileronTrimKey, D.FlapSelectorKey, D.CgToKey, D.FlapToKey,
            D.BankKnob, D.SpdWindow, D.HdgWindow, D.AltWindow, "MDX_CABALT", D.Fd1, D.Fd2,
        }
        .Concat(TransferSelectors).Concat(StaticAir).Concat(FireLoops).Concat(AuxPumps).Concat(D.BugKeys).ToArray();

    /// <summary>Everything the evaluator polls.</summary>
    public static readonly string[] PollFields = Fast.Concat(Slow).Distinct().ToArray();

    private static readonly string[][] PollTurns =
    {
        Fast.Concat(Slow.Where((_, i) => i % 2 == 0)).Distinct().ToArray(),
        Fast.Concat(Slow.Where((_, i) => i % 2 == 1)).Distinct().ToArray(),
    };
    private int _turn;

    /// <summary>One call a second from the window: the fast set and the next half of the switches.</summary>
    public override IReadOnlyList<string> OnRequestPollFields
    {
        get
        {
            if (GetValue(OnGround) is < 0.5) _tests.Clear();   // in flight: the next turnaround tests again
            return PollTurns[_turn = (_turn + 1) % PollTurns.Length];
        }
    }

    // ---- what the executor and the definition hand over ----

    private readonly ConcurrentDictionary<string, bool> _tests = new(StringComparer.Ordinal);
    internal void SetTest(string id, bool passed) => _tests[id] = passed;
    /// <summary>V1, VR and V2 the aircraft's FMS shows, 0 when none.</summary>
    internal Func<(double V1, double Vr, double V2)> Speeds { get; set; } = () => default;
    /// <summary>Every field read, for the test that nothing read is left unpolled.</summary>
    internal Action<string>? Reading { get; set; }

    // ---- engines ----

    /// <summary>The larger of the two N2 readings, so a dead one can only make an engine read more running.</summary>
    public double EngineN2(int n)
    {
        double own = GetValue(N2(n)), pushed = n == 1 ? Eng1N2 : Eng2N2;
        return double.IsNaN(own) ? pushed : double.IsNaN(pushed) ? own : Math.Max(own, pushed);
    }

    private static double Judge(double v, Func<double, bool> test) => double.IsNaN(v) ? double.NaN : test(v) ? 1.0 : 0.0;
    private double Idle(int n) => Judge(EngineN2(n), v => v >= RunningN2);
    private double Stopped(int n) => Judge(EngineN2(n), v => v < StoppedN2);

    // ---- compose helpers ----

    private double Is(string key, Func<double, bool> test) => Judge(GetValue(key), test);
    private double At(string key, double position) => Is(key, v => Math.Abs(v - position) < 0.5);
    private double AllAt(IEnumerable<string> keys, double position) => And(keys.Select(k => At(k, position)).ToArray());
    private double AllWhere(IEnumerable<string> keys, Func<double, bool> test) => And(keys.Select(k => Is(k, test)).ToArray());
    private double CenterOff() => AllWhere(CenterPumps, v => v < 1.5);

    /// <summary>0 when any input is false, NaN when one is unread, else 1.</summary>
    private static double And(params double[] values)
    {
        bool unknown = false;
        foreach (double v in values)
        {
            if (double.IsNaN(v)) { unknown = true; continue; }
            if (v < 0.5) return 0.0;
        }
        return unknown ? double.NaN : 1.0;
    }

    // ---- speeds (Leonardo's takeoff data cards, flap 15: 38 to 67 tonnes) ----

    private const double CardMinKg = 38000, CardMaxKg = 67000;
    /// <summary>Flap retraction speed off the takeoff card for a weight: 130 knots at 38 tonnes to 168 at 67.</summary>
    public static double FlapCard(double kg) => Card(kg, 130, 168);
    /// <summary>Slat retraction speed off the card: 152 knots at 38 tonnes to 201 at 67.</summary>
    public static double SlatCard(double kg) => Card(kg, 152, 201);
    private static double Card(double kg, double lo, double hi) =>
        double.IsNaN(kg) || kg <= 0 ? double.NaN : lo + (Math.Clamp(kg, CardMinKg, CardMaxKg) - CardMinKg) / (CardMaxKg - CardMinKg) * (hi - lo);

    private const double RetractMarginKts = 5;
    /// <summary>Speed the flaps may come up at: the card with a margin, or the pilot's third bug when it is higher.</summary>
    public double FlapRetractKts() => Higher(FlapCard(GetValue(WeightKg)) + RetractMarginKts, GetValue(D.BugKeys[2]));
    /// <summary>Speed the slats may come in at: the card with a margin, or the pilot's fourth bug when it is higher.</summary>
    public double SlatRetractKts() => Higher(SlatCard(GetValue(WeightKg)) + RetractMarginKts, GetValue(D.BugKeys[3]));
    private static double Higher(double card, double bug) => double.IsNaN(card) ? double.NaN : !double.IsNaN(bug) && bug > card && bug < 240 ? bug : card;

    /// <summary>Highest speed for a flap lever detent, 5 knots under Leonardo's limit (Volume 2, Operating limitations: mid slats and
    /// flaps 11 280, 15 240, 28 200, 40 195). The PDF's table reads one row out of step in some text layouts.</summary>
    public static double MaxExtendKts(int detent) => detent switch { 1 or 2 => 275, 3 => 235, 4 => 195, 5 => 190, _ => double.MaxValue };

    private double Reached(double need) => double.IsNaN(need) ? double.NaN : Is(Ias, v => v >= need);

    protected override bool TryGetSyntheticValue(string field, out double value)
    {
        Reading?.Invoke(field);
        if (field.StartsWith(TestPrefix, StringComparison.Ordinal))
        {
            value = _tests.TryGetValue(field[TestPrefix.Length..], out bool passed) ? passed ? 1 : 0 : double.NaN;
            return true;
        }
        if (field == D.Baro2Key || field == D.Baro3Key)   // the window's own digits: the stock variables behind them are dead
        {
            value = Sc is { } sc && D.WindowHg(sc, field) is double hg ? hg : double.NaN;
            return true;
        }
        if (field == Flaps)
        {
            value = MaddogFlaps.Position(Sc?.GetCachedVariableValue(Flaps) ?? double.NaN, GetValue(FlapLever));
            return true;
        }
        double? v = field.StartsWith("FO_", StringComparison.Ordinal) ? Compose(field) : null;
        value = v ?? double.NaN;
        return v != null;
    }

    private double? Compose(string field) => field switch
    {
        "FO_ENG1_N2" => EngineN2(1),
        "FO_ENG2_N2" => EngineN2(2),
        EnginesOff => And(Stopped(1), Stopped(2)),
        EnginesRunning => And(Idle(1), Idle(2)),
        Eng1AtIdle => Idle(1),
        Eng2AtIdle => Idle(2),
        ApuAvailable => Is(ApuAvailLamp, v => v > 0.5),
        ApuStopped => And(Is(ApuRpm, v => v < ApuStoppedRpm), At(ApuMaster, 0)),
        ApuOnBuses => AllWhere(new[] { ApuBusLampL, ApuBusLampR }, v => v > 0.5),
        ExtOnBuses => AllWhere(new[] { ExtBusLampL, ExtBusLampR }, v => v > 0.5),
        ApuBusesSelected => AllAt(new[] { ApuBusL, ApuBusR }, 1),
        BusSwitchesOff => AllAt(new[] { ApuBusL, ApuBusR, ExtL, ExtR }, 0),
        ShutdownPower => AnyLit(And(GetValue(ApuAvailable), GetValue(ApuBusesSelected)), And(Is(ExtAvailLamp, v => v > 0.5), AllAt(new[] { ExtL, ExtR }, 1))),
        AcPowered => AnyLit(GetValue(ApuOnBuses), GetValue(ExtOnBuses)),
        GensOn => AllAt(new[] { GenL, GenR }, 2),
        GensLoaded => AllWhere(new[] { LoadL, LoadR }, v => v > 0.2),
        GroundServiceOff => AllAt(new[] { GndApu, GndExt }, 0),
        TiesNormal => AllAt(new[] { AcTie, DcTie }, 0),
        MainPumpsOn => AllAt(MainPumps, 1),
        CenterPumpsOn => AllAt(CenterPumps, 2),
        // a center pump is off at 0 on the MD-82 and at 1 on the MD-83 and MD-88 (MaddogXDefinition.VariantTarget)
        CenterPumpsOff => CenterOff(),
        PumpsOffButRightAft => And(AllAt(new[] { PumpLAft, PumpLFwd, PumpRFwd }, 0), CenterOff()),
        AllPumpsOff => And(AllAt(MainPumps, 0), CenterOff(), At(StartPump, 1)),
        AuxPumpsOff => AllAt(AuxPumps, 0),
        FuelLeversOff => AllWhere(new[] { FuelLever(1), FuelLever(2) }, v => v < 5),
        FuelBalanced => Both(GetValue(D.FuelLeftKey), GetValue(D.FuelRightKey), (l, r) => Math.Abs(l - r) <= 450),
        StartPressure => GetValue(PneuGauge) * 10,
        StartPressureOk => Is(StartPressure, v => v >= RequiredStartPsi()),
        PneuOpen => AllWhere(new[] { PneuL, PneuR }, v => v > 95),
        PneuClosed => AllWhere(new[] { PneuL, PneuR }, v => v < 5),
        SupplyOff => AllAt(new[] { SupplyL, SupplyR }, 0),
        SupplyAuto => AllAt(new[] { SupplyL, SupplyR }, 2),
        IceProtectionOff => AllAt(new[] { AirfoilL, AirfoilR, EngIceL, EngIceR }, 0),
        LoopsBoth => AllAt(FireLoops, 1),
        SelectorsNormal => And(AllAt(TransferSelectors, 1), AllAt(StaticAir, 0)),
        FireHandlesIn => AllWhere(FireHandles, v => v < 5),
        SignsOn => AllAt(new[] { SeatBelts, NoSmoking }, 2),
        HydEnginesHigh => AllAt(new[] { HydEngL, HydEngR }, 2),
        HydEnginesLow => AllAt(new[] { HydEngL, HydEngR }, 1),
        HydStandbyOn => AllAt(new[] { HydAux, HydTransfer }, 0),
        HydStandbyOff => AllAt(new[] { HydAux, HydTransfer }, 1),
        HydPressureOk => AllWhere(new[] { HydPressure(1), HydPressure(2) }, v => v is >= HydLowPsi and <= HydHighPsi),
        HydSet => And(GetValue(HydEnginesHigh), GetValue(HydStandbyOn), GetValue(HydPressureOk)),
        LandingLightsOn => And(AllAt(new[] { LandingL, LandingR }, 2), At(Nose, 2)),
        LandingLightsOff => And(AllAt(new[] { LandingL, LandingR }, 0), At(Nose, 0)),
        TaxiLights => And(AllAt(new[] { LandingL, LandingR }, 0), At(Nose, 1)),
        ExtLightsOff => AllAt(new[] { LandingL, LandingR, Nose, FloodL, FloodR, WingNacelle, AntiCollision, Strobe, Logo }, 0),
        SpoilersArmed => Is(SpoilerLever, v => v > 90),
        SpeedbrakeIn => Is(Speedbrake, v => v < 5),
        SpoilerStowed => And(Is(SpoilerLever, v => v <= 90), Is(Speedbrake, v => v < 5)),
        TrimSet => And(GetValue(TrimComputerReady), Both(GetValue(D.TrimKey), GetValue(D.TrimToKey), (a, b) => Math.Abs(a - b) <= 0.2)),
        TrimComputerReady => Is(D.TrimToKey, v => v > 0.05),
        SideTrimsZero => AllWhere(new[] { D.RudderTrimKey, D.AileronTrimKey }, v => Math.Abs(v) < 0.5),
        FlapSelectorStowed => Is(D.FlapSelectorKey, v => MaddogFlaps.Dialled(v) <= 0),
        FlapSelectorMatches => GetTakeoffFlaps() < 1 ? double.NaN : Is(D.FlapSelectorKey, v => Math.Abs(MaddogFlaps.Dialled(v) - GetTakeoffFlaps()) < 0.5),
        TakeoffFlaps => Is(Flaps, v => v is > 1.5 and < 3.5),
        LandingFlaps => Is(Flaps, v => v > 3.5),
        SlatsOut => Is(Flaps, v => v > 0.5),
        FlapsUp => At(Flaps, 0),
        TakeoffRating => AnyLit(GetValue(RatingLamp(RateTakeoff)), GetValue(RatingLamp(RateFlex))),
        TakeoffMode => At(D.FmaPitch, 7),   // Takeoff, in MaddogFma.Pitch
        ArtSet => Both(GetValue(ArtSwitch), GetValue(RatingLamp(RateFlex)), (art, flex) => art > 0.5 == flex > 0.5),
        RtoArmed => And(At(AutobrakeKnob, 0), At(AutobrakeArm, 1)),
        AutobrakeOff => NoAutobrake ? 1 : And(At(AutobrakeKnob, 1), At(AutobrakeArm, 0)),
        AutobrakeDisarmed => At(AutobrakeArm, 0),
        TakeoffStopSet => And(GetValue(SpoilersArmed), NoAutobrake ? 1 : GetValue(RtoArmed)),
        StartPumpsSet => And(GetValue(MainPumpsOn), CenterPumpsRight()),
        ExtSwitchesOff => AllAt(new[] { ExtL, ExtR }, 0),
        StallTested => And(GetValue(Test("STALL_1")), GetValue(Test("STALL_2"))),
        FireTested => And(GetValue(Test("LOOP_A")), GetValue(Test("LOOP_B")), GetValue(Test("CARGO"))),
        TrimsSet => And(GetValue(SideTrimsZero), GetValue(TrimSet)),
        Window250 => At(D.SpdWindow, 250),
        Bank15 => At(D.BankKnob, 1),
        HydCruiseOk => AllWhere(new[] { HydPressure(1), HydPressure(2) }, v => v is >= 1200 and <= HydHighPsi),
        Flaps15 => At(Flaps, 3),
        TerrainOff => Is(TerrainLamp, v => v < 0.5),
        ThrustIdle => AllWhere(new[] { Throttle1, Throttle2 }, v => Math.Abs(v) < 3),
        BaroLocal => And(BaroNear(D.BaroKey), BaroNear(D.Baro2Key), BaroNear(D.Baro3Key)),
        BugsSet => Bugs(),
        BothFds => AllAt(new[] { D.Fd1, D.Fd2 }, 1),
        FdsOff => AllAt(new[] { D.Fd1, D.Fd2 }, 0),
        FlapRetractSpeed => Reached(FlapRetractKts()),
        SlatRetractSpeed => Reached(SlatRetractKts()),
        SlatExtendSpeed => Is(Ias, v => v <= MaxExtendKts(1)),
        Flap15Speed => Is(Ias, v => v <= MaxExtendKts(3)),
        Flap28Speed => Is(Ias, v => v <= MaxExtendKts(4)),
        GearDownGreen => And(At(Gear, 1), AllWhere(GearLamps, v => Math.Round(v) == 2)),
        GearUpOut => And(At(Gear, 0), AllWhere(GearLamps, v => v < 0.5)),
        OilLampsOut => AllWhere(OilLowLamps, v => v < 0.5),
        _ => null,
    };

    private double BaroNear(string key) => Both(GetValue(key), GetValue(SeaLevelHg), (a, b) => Math.Abs(a - b) < 0.03);

    /// <summary>36 psi at sea level, 1 less for each thousand feet.</summary>
    public double RequiredStartPsi()
    {
        double alt = GetValue(Altitude);
        return double.IsNaN(alt) ? MinStartPsi : MinStartPsi - Math.Clamp(alt, 0, 14000) / 1000;
    }

    /// <summary>The center tank's pumps: on with fuel in the tank, either way without.</summary>
    private double CenterPumpsRight()
    {
        double fuel = GetValue(CenterFuel);
        return double.IsNaN(fuel) ? double.NaN : fuel <= CenterUsableKg ? 1 : GetValue(CenterPumpsOn);
    }

    private double Bugs()
    {
        var (v1, _, v2) = Speeds();
        if (v1 <= 0 || v2 <= 0) return double.NaN;
        return And(Is(D.BugKeys[0], v => Math.Abs(v - v1) <= 1.6), Is(D.BugKeys[1], v => Math.Abs(v - v2) <= 1.6));
    }

    // ---- what a step needs to know ----

    public bool IsMd83 => IsPosition(Variant, 1);
    public bool NoAutobrake => IsPosition(HasAutobrake, 0);
    public const double CenterUsableKg = 100;
    public bool CenterTankHasFuel => GetValue(CenterFuel) > CenterUsableKg;

    /// <summary>The flap lever detent for SimBrief's takeoff flaps: 11 and 15 have their own; null for any other setting,
    /// which needs the takeoff selector and the pilot's hand.</summary>
    public int? TakeoffFlapDetent() => GetTakeoffFlaps() switch { 11 => 2, 15 => 3, _ => null };
    /// <summary>The flap takeoff selector's degrees from SimBrief: 1 to 13 and 15 to 24 exist on it.</summary>
    public int? TakeoffFlapDegrees() => GetTakeoffFlaps() is var f and (>= 1 and <= 13 or >= 15 and <= 24) ? f : null;
    public int? TakeoffSpeedsKnown() => Speeds() is { V1: > 60, V2: > 60 } ? 1 : null;

    // ---- live words ----

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(double v, string format = "0") => v.ToString(format, Inv);

    private string? Word(string key, params string[] words)
    {
        double v = GetValue(key);
        if (double.IsNaN(v)) return null;
        int i = (int)Math.Round(v);
        return i >= 0 && i < words.Length ? words[i] : null;
    }

    public string? FlapsText() => (GetValue(FlapLever) is var lever && !double.IsNaN(lever) && MaddogFlaps.DialledAt(lever) != null
        ? MaddogFlaps.Words(lever) : Word(Flaps, D.FlapDetents))?.ToLowerInvariant();
    public string? ParkBrakeText() => Word(ParkBrake, "released", "set");
    public string? IgnitionText() => Word(Ignition, "system A", "ignition off", "system B", "both", "override");

    public string? AutobrakeText() =>
        Word(AutobrakeKnob, "takeoff", "off", "minimum", "medium", "maximum") is { } w && Word(AutobrakeArm, "disarmed", "armed") is { } a ? $"autobrake {w}, {a}" : null;

    public string? FuelText()
    {
        double l = GetValue(D.FuelLeftKey), c = GetValue(D.FuelCenterKey), r = GetValue(D.FuelRightKey);
        return double.IsNaN(l) || double.IsNaN(c) || double.IsNaN(r) ? null : $"left {N(l)}, center {N(c)}, right {N(r)}, total {N(l + c + r)} kilograms";
    }

    public string? BaroText()
    {
        double c = GetValue(D.BaroKey), f = GetValue(D.Baro2Key), s = GetValue(D.Baro3Key);
        return double.IsNaN(c) || double.IsNaN(f) || double.IsNaN(s) ? null : $"captain {D.DescribeBaro(c)}, first officer {N(f, "0.00")}, standby {N(s, "0.00")}";
    }

    public string? BugsText()
    {
        var b = D.BugKeys.Select(GetValue).ToArray();
        return b.Any(double.IsNaN) ? null : "bugs " + string.Join(", ", b.Select(v => N(v)));
    }

    public string? TrimText()
    {
        double t = GetValue(D.TrimKey), w = GetValue(D.TrimToKey);
        return double.IsNaN(t) ? null : $"stabilizer {N(t, "0.0")}" + (w > 0.05 ? $", takeoff computer {N(w, "0.0")}" : ", takeoff computer not set");
    }

    public string? ComputerText()
    {
        double cg = GetValue(D.CgToKey), f = GetValue(D.FlapToKey), t = GetValue(D.TrimToKey);
        return double.IsNaN(cg) || double.IsNaN(f) || double.IsNaN(t) ? null : $"center of gravity {N(cg, "0.0")}, flap {N(f)}, trim {N(t, "0.0")}";
    }

    public string? FlapSelectorText()
    {
        double v = GetValue(D.FlapSelectorKey);
        return double.IsNaN(v) ? null : $"flap takeoff selector {D.DialWords(v)}";
    }

    public string? PressureText()
    {
        double v = GetValue(StartPressure);
        return double.IsNaN(v) ? null : $"{N(v)} psi";
    }

    public string? HydText()
    {
        double l = GetValue(HydPressure(1)), r = GetValue(HydPressure(2));
        return double.IsNaN(l) || double.IsNaN(r) ? null : $"left {N(l)}, right {N(r)} psi";
    }

    public string? AntiIceText()
    {
        string? air = Word(AirfoilL, "off", "on"), el = Word(EngIceL, "off", "on"), er = Word(EngIceR, "off", "on");
        return air == null || el == null || er == null ? null : $"airfoil {air}, left engine {el}, right engine {er}";
    }

    private static readonly (int Rating, string Word)[] RatingWords =
    {
        (RateTakeoff, "takeoff"), (RateFlex, "takeoff flex"), (RateClimb, "climb"), (RateCruise, "cruise"), (RateMaxContinuous, "maximum continuous"), (RateGoAround, "go-around"),
    };

    public string? RatingText()
    {
        foreach (var (rating, word) in RatingWords)
            if (IsOn(RatingLamp(rating))) return "thrust rating " + word;
        return double.IsNaN(GetValue(RatingLamp(RateTakeoff))) ? null : "no thrust rating selected";
    }

    public string? ArtText() => Word(ArtSwitch, "reserve thrust auto", "reserve thrust off");

    public string? WindowsText()
    {
        double s = GetValue(D.SpdWindow), h = GetValue(D.HdgWindow), a = GetValue(D.AltWindow);
        return double.IsNaN(s) || double.IsNaN(h) || double.IsNaN(a) ? null : $"speed {N(s)}, heading {N(h)}, altitude {N(a)}";
    }

    public string? ApuText()
    {
        double rpm = GetValue(ApuRpm);
        return IsOn(ApuAvailable) ? "APU available" : double.IsNaN(rpm) ? null : $"APU at {N(rpm)} percent";
    }

    public string? GearText() =>
        GetValue(GearDownGreen) > 0.5 ? "down, three green" : GetValue(GearUpOut) > 0.5 ? "up, lights out" : Word(Gear, "lever up, a gear light is on", "lever down, not three green");

    public string? VariantText() => double.IsNaN(GetValue(Variant)) ? null : D.VariantName(GetValue(Variant));
}
