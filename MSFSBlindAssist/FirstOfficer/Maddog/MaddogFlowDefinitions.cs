using System;
using System.Collections.Generic;
using System.Linq;
using MSFSBlindAssist.FirstOfficer.Models;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

using Flow = Models.FlowDefinition<MaddogStateEvaluator>;
using Step = Models.FlowStep<MaddogStateEvaluator>;
using E = MaddogStateEvaluator;
using X = MaddogActionExecutor;

/// <summary>
/// Leonardo Maddog X First Officer flows, from Leonardo's normal procedures (MD-80 FCOM volume 2, chapter 2). The First
/// Officer moves every switch the aircraft lets it move and reads each back; the FMS, ATC, briefings, the landing
/// autobrake (FO-14), releasing the parking brake and everything without a read-back that matters are Captain items. The
/// gear is only ever read (FO-13). Engines, fuel and battery are cut only behind their guards (FO-25).
///
/// Every write completes its own state line (same id) and, through <c>also</c>, the line of Leonardo's Normal Checklist
/// that reads the same condition. The checklists are built from these flows (<see cref="MaddogChecklistDefinitions"/>).
/// </summary>
public static class MaddogFlowDefinitions
{
    public static List<Flow> Build() => new()
    {
        BuildPowerUp(), BuildCockpitPrep(), BuildBeforeStart(), BuildEngineStart(), BuildAfterStart(), BuildTaxi(), BuildBeforeTakeoff(), BuildLineup(),
        BuildAfterTakeoff(), BuildClimb(), BuildCruise(), BuildDescent(), BuildApproach(), BuildLanding(), BuildGoAround(),
        BuildAfterLanding(), BuildParking(), BuildSecure(),
    };

    private static Flow Make(string id, string name, string description, bool checklist, params Step[] steps) => new()
    {
        Id = id, Name = name, Description = description,
        RelatedChecklistGroupIds = checklist ? new[] { id, id + "_CL" } : new[] { id },
        Steps = steps.ToList(),
    };

    // ---- 1. Cockpit safety and electrical power ----

    private static Flow BuildPowerUp() => Make("POWER_UP", "Electrical Power Up",
        "Cold and dark: safety checks, battery, fire tests, then external power, or the APU when there is none.", false,
        EnginesStoppedGuard("PU_ENGINES_STOPPED"),
        OnGroundGuard("PU_ON_GROUND"),
        Check("PU_FUEL_LEVERS", "Fuel levers: check off", E.FuelLeversOff),
        Check("PU_GEAR", "Landing gear lever: check down", E.Gear),
        Set("PU_BATTERY", "Battery: ON and locked", E.Battery, 2),
        Set("PU_WIPERS", "Windshield wipers: OFF", E.Wipers, 1),
        Group("PU_HYD", "Auxiliary and transfer hydraulics: OFF", E.HydStandbyOff, 1, E.HydAux, E.HydTransfer),
        Do("PU_SPEEDBRAKE", "Speedbrake lever: retracted", X.SpeedbrakeKey, 0, E.SpeedbrakeIn),
        Do("PU_SPOILERS", "Ground spoilers: disarmed", X.SpoilersKey, 0, E.SpoilerStowed),
        Captain("PU_FLAPS", "Flap lever: check it agrees with the flap position"),
        LeaveAlone(Set("PU_PARKBRAKE", "Parking brake: SET", E.ParkingBrakeKnob, 1, E.ParkBrake), Moving, MovingText),
        Group("PU_LOOPS", "Engine and APU fire loops: BOTH", E.LoopsBoth, 1, E.FireLoops),
        Test("PU_LOOP_A", "Fire loop A test", "LOOP_A"),
        Test("PU_LOOP_B", "Fire loop B test", "LOOP_B"),
        LeaveAlone(Do("PU_EXT_POWER", "External power: ON", X.ExtPowerKey, 1, E.ExtOnBuses),
            s => !s.IsOn(E.ExtAvailLamp), "No external power available, the APU is used."),
        Branch(Set("PU_START_PUMP", "DC start pump: ON", E.StartPump, 0), PoweredByExternal),
        Branch(Do("PU_APU", "APU: start", X.ApuStartKey, 1, E.ApuAvailable), PoweredByExternal),
        Branch(Set("PU_APU_GEN", "APU generator: NORMAL", E.ApuGen, 1), PoweredByExternal),
        Branch(LeaveAlone(ReadBack(Group("PU_APU_BUS", "APU power: ON, both buses", E.ApuBusesSelected, 1, E.ApuBusL, E.ApuBusR), E.ApuOnBuses),
            NoApu, NoApuText), PoweredByExternal),
        Set("PU_RIGHT_AFT", "Right aft fuel pump: ON", E.PumpRAft, 1),
        Set("PU_START_PUMP_OFF", "DC start pump: OFF", E.StartPump, 1),
        Check("PU_BUSES", "Both AC buses: check powered", E.AcPowered),
        LeaveAlone(Set("PU_APU_AIR", "APU air: ON", E.ApuAir, 1), NoApu, NoApuText),
        Group("PU_PNEU", "Pneumatic crossfeeds: OPEN", E.PneuOpen, 100, E.PneuL, E.PneuR),
        Group("PU_SUPPLY", "Air conditioning supply: AUTO", E.SupplyAuto, 2, E.SupplyL, E.SupplyR),
        Test("PU_EMER_LIGHTS", "Emergency lights: test, then arm", X.EmergencyLightsTest),
        Set("PU_POSITION", "Position lights: ON", E.Strobe, 1),
        Test("PU_ANNUNCIATORS", "Annunciator lights test", "ANNUNCIATORS"),
        Do("PU_SIDE_TRIMS", "Rudder and aileron trim: ZERO", X.SideTrimsKey, 1, E.SideTrimsZero),
        Captain("PU_PRESS_LEVER", "Cabin pressure lever: check AUTO"),
        Captain("PU_OUTSIDE", "Outside check: complete, or as required"));

    // ---- 2. Cockpit preparation ----

    private static Flow BuildCockpitPrep() => Make("COCKPIT_PREP", "Cockpit Preparation",
        "Overhead, instrument panel and pedestal from top to bottom, with every system test.", true,
        OnGroundGuard("CP_ON_GROUND"),
        Check("CP_POWER", "Both AC buses: check powered", E.AcPowered),
        Captain("CP_AHRS", "AHRS: check aligned"),
        Captain("CP_FMS", "FMS: position, route, performance and GPS, check"),
        Captain("CP_OXYGEN", "Crew oxygen: check pressure and masks"),
        // Overhead, electrical and fuel.
        Group("CP_TIES", "AC crosstie auto, DC crosstie open", E.TiesNormal, 0, E.AcTie, E.DcTie),
        Group("CP_GROUND_SERVICE", "Ground service bus: OFF", E.GroundServiceOff, 0, E.GndApu, E.GndExt),
        Set("CP_INTERPHONE", "Maintenance interphone: OFF", E.Interphone, 0),
        Set("CP_GALLEY", "Galley power: ON", E.Galley, 1),
        Test("CP_EMER_POWER", "Emergency power: test, then off", X.EmergencyPowerTest),
        Set("CP_IGNITION", "Engine ignition: OFF", E.Ignition, E.IgnitionOff),
        Set("CP_CROSSFEED", "Fuel crossfeed: CLOSED", E.FuelCross, 0),
        // Flight controls, warnings and tests.
        Set("CP_YAW", "Yaw damper: ON", E.YawDamper, 1),
        Set("CP_MACH_TRIM", "Mach trim compensator: NORMAL", E.MachTrim, 0),
        Group("CP_SELECTORS", "Transfer selectors and static air: NORMAL", E.SelectorsNormal, E.TransferSelectors.Select(k => (k, 1)).Concat(E.StaticAir.Select(k => (k, 0)))),
        Test("CP_STALL_1", "Stall warning system 1 test", "STALL_1"),
        Test("CP_STALL_2", "Stall warning system 2 test", "STALL_2"),
        Check("CP_STALL", "Stall warning: both systems tested", E.StallTested, "CPC_STALL"),
        Press("CP_VMO_1", "Maximum speed warning 1 test, listen for the clacker", "B_VMO_TEST1"),
        Press("CP_VMO_2", "Maximum speed warning 2 test, listen for the clacker", "B_VMO_TEST2"),
        Set("CP_GROUND_PROX", "Ground proximity warning: NORMAL", E.GroundProx, 1),
        Test("CP_WINDSHEAR", "Windshear test", "WINDSHEAR"),
        Test("CP_ANTISKID", "Anti-skid: test, then arm", X.AntiSkidTest),
        Press("CP_CVR", "Cockpit voice recorder test", "B_CVR_TEST"),
        Press("CP_FDR", "Flight recorder test", "B_FDR_TEST"),
        Set("CP_CARGO_SELECTOR", "Cargo fire selector: OFF", E.CargoSelector, 0),
        Test("CP_CARGO", "Cargo fire test", "CARGO"),
        Check("CP_FIRE_HANDLES", "Engine fire handles: check in", E.FireHandlesIn),
        Check("CP_FIRE", "Fire protection: loops A and B and cargo tested", E.FireTested, "CPC_FIRE"),
        // Ice protection.
        Test("CP_PITOT", "Pitot and static heaters: test, then off", X.PitotTest),
        Group("CP_ICE", "Airfoil and engine anti-ice: OFF", E.IceProtectionOff, 0, E.AirfoilL, E.AirfoilR, E.EngIceL, E.EngIceR),
        Set("CP_WINDSHIELD", "Windshield anti-ice: ON", E.WindshieldHeat, 1, null, "CPC_WINDSHIELD"),
        Set("CP_ANTI_FOG", "Windshield anti-fog: ON", E.AntiFog, 1),
        Test("CP_ICE_FOD", "Ice FOD alert test", X.IceFodTest),
        // Air conditioning and pressurisation.
        Set("CP_SHUTOFF", "Air conditioning shutoff: AUTO", E.AirShutoff, 0, null, "CPC_SHUTOFF"),
        Set("CP_RAM_AIR", "Ram air: OFF", E.RamAir, 0),
        Set("CP_RADIO_RACK", "Radio rack cooling: FAN", E.RadioRack, 1),
        Set("CP_PRESS", "Cabin pressure controller: PRIMARY", E.PressController, 1),
        Test("CP_FLOW", "Cabin flow light test", "FLOW"),
        Captain("CP_LANDING_ALT", "Cabin pressure: set the landing altitude, barometric setting and rate limit"),
        // Signs and lights.
        Set("CP_EMER_LIGHTS", "Emergency lights: ARMED", E.EmerLights, 1, null, "CPC_EMER_LIGHTS"),
        Group("CP_SIGNS", "Seat belt and no smoking signs: ON", E.SignsOn, 2, E.SeatBelts, E.NoSmoking, "CPC_SIGNS"),
        Captain("CP_LIGHTS", "Panel and logo lights: as required"),
        Set("CP_SYNC", "Engine synchronizer: OFF", E.EngSync, 1, null, "CPC_SYNC"),
        // Instrument panel.
        Press("CP_EFIS_1", "Captain EFIS test", "B_CM1_EFIS_TEST"),
        Press("CP_EFIS_2", "First officer EFIS test", "B_CM2_EFIS_TEST"),
        Press("CP_TRP", "Thrust rating panel test", "B_TRP_TEST"),
        Test("CP_GEAR_LIGHTS", "Gear lights test", "GEAR_LIGHTS"),
        Test("CP_BRAKE_TEMP", "Brake temperature test", "BRAKE_TEMP"),
        Press("CP_FUEL_USED", "Fuel used: reset", "B_FUEL_USED_RST"),
        Set("CP_ART", "Automatic reserve thrust: AUTO", X.ArtKey, 0, E.ArtSwitch),
        Do("CP_ALTIMETERS", "Altimeters: set QNH, all three", X.BaroLocalKey, 1, E.BaroLocal, "CPC_ALTIMETERS"),
        Do("CP_FDS", "Flight directors: ON, both", X.FlightDirectorsKey, 1, E.BothFds),
        Captain("CP_FGS", "Flight guidance panel: initial heading and altitude, set"),
        Captain("CP_FUEL", "Fuel quantity: check against the flight plan"),
        // Pedestal.
        Check("CP_FUEL_LEVERS", "Fuel levers: check off", E.FuelLeversOff, "CPC_FUEL_LEVERS"),
        Check("CP_THRUST", "Thrust levers: check idle", E.ThrustIdle),
        Set("CP_RUDDER_POWER", "Rudder hydraulic control: POWER", E.RudderPower, 0),
        Set("CP_TCAS", "Transponder: STANDBY", E.Transponder, 9),
        Captain("CP_RADIOS", "Radios, navigation aids and transponder code: set"),
        Captain("CP_STAB_STOP", "Stabilizer trim stop switches: check normal, then check the trim"),
        Captain("CP_RADAR", "Weather radar: test, or leave off"),
        Captain("CP_BRIEFING", "Departure briefing: perform"));

    // ---- 3. Before start ----

    private static Flow BuildBeforeStart() => Make("BEFORE_START", "Before Start",
        "Loads and takeoff computer, pumps, APU, air and ignition ready for the start.", true,
        OnGroundGuard("BS_ON_GROUND"),
        Captain("BS_LOADSHEET", "Load sheet: check, and enter the weights in the FMS"),
        Captain("BS_COMPUTER", "Takeoff condition computer: set center of gravity and flaps"),
        NoValue(Provider("BS_FLAP_SELECTOR", "Flap takeoff selector: set from SimBrief", X.FlapSelectorKey, E.FlapSelectorMatches, s => s.TakeoffFlapDetent() == null ? s.TakeoffFlapDegrees() : null)),
        LeaveAlone(Do("BS_TRIM", "Stabilizer trim: set from the takeoff computer", X.TrimKey, 1, E.TrimSet),
            s => !s.IsOn(E.TrimComputerReady), "The takeoff computer shows no trim. Set it first, then set the trim."),
        Captain("BS_EFB", "EFB: flight mode, doors closed, ground equipment removed"),
        LeaveAlone(Set("BS_PARKBRAKE", "Parking brake: SET", E.ParkingBrakeKnob, 1, E.ParkBrake, "BSC_PARKBRAKE"), Moving, MovingText),
        Group("BS_PUMPS", "Left and right tank fuel pumps: ON", E.MainPumpsOn, 1, E.MainPumps),
        LeaveAlone(Group("BS_CENTER", "Center tank fuel pumps: ON", E.CenterPumpsOn, 2, E.CenterPumps), CenterEmpty, "Center tank pumps stay off: no usable fuel in the center tank."),
        NotFitted(Captain("BS_AUX", "MD-83 auxiliary tank pumps: as required"), s => !s.IsMd83),
        Check("BS_PUMPS_CHECK", "Fuel pumps: check", E.StartPumpsSet, "BSC_PUMPS"),
        Set("BS_APU_FIRE", "APU fire control: NORMAL", E.ApuFireControl, 1),
        Do("BS_APU", "APU: start", X.ApuStartKey, 1, E.ApuAvailable),
        Set("BS_APU_PROFILE", "APU profile: NORMAL", E.ApuProfile, 0, null, "BSC_APU_NORMAL"),
        LeaveAlone(ReadBack(Group("BS_APU_BUS", "APU power: ON, both buses", E.ApuBusesSelected, 1, E.ApuBusL, E.ApuBusR), E.ApuOnBuses), NoApu, NoApuText),
        LeaveAlone(Do("BS_EXT_OFF", "External power: OFF", X.ExtPowerKey, 0, E.ExtSwitchesOff), s => !s.IsOn(E.ApuOnBuses), "External power left on: the APU is not on the buses."),
        Group("BS_SUPPLY", "Air conditioning supply: OFF", E.SupplyOff, 0, E.SupplyL, E.SupplyR, "BSC_SUPPLY"),
        LeaveAlone(Set("BS_APU_AIR", "APU air: ON", E.ApuAir, 1), NoApu, NoApuText),
        Group("BS_PNEU", "Pneumatic crossfeeds: OPEN", E.PneuOpen, 100, E.PneuL, E.PneuR, "BSC_PNEU"),
        Set("BS_IGNITION", "Engine ignition: system B", E.Ignition, 2, null, "BSC_IGNITION"),
        Set("BS_ANTI_COLLISION", "Anti-collision light: ON", E.AntiCollision, 1, null, "BSC_ANTI_COLLISION"),
        Check("BS_THRUST", "Thrust levers: check idle", E.ThrustIdle, "BSC_THRUST"),
        WaitFor("BS_PRESSURE", "Pneumatic pressure: enough for the start", E.StartPressureOk, 100, "BSC_PRESSURE"),
        Captain("BS_CLEARANCE", "Pushback and start clearance: obtain"));

    // ---- 4. Engine start: right, then left ----

    private static Flow BuildEngineStart() => Make("ENGINE_START", "Engine Start",
        "Starts the right engine, then the left. Each start is watched and aborted on a fault. The flow stops if one fails.", false,
        OnGroundGuard("ES_ON_GROUND"),
        Captain("ES_CLEAR", "Area behind the engines: confirm clear"),
        Stop(WaitForField("ES_PRESSURE", "Pneumatic pressure: enough for the start", E.StartPressureOk, v => v > 0.5, 60)),
        Stop(Do("ES_RIGHT", "Right engine: start", X.EngineStartKey(2), 1, E.Eng2AtIdle)),
        WaitForField("ES_PRESSURE_2", "Pneumatic pressure: recovered", E.StartPressureOk, v => v > 0.5, 60),
        Stop(Do("ES_LEFT", "Left engine: start", X.EngineStartKey(1), 1, E.Eng1AtIdle)),
        Check("ES_OIL", "Engine oil pressure lights: check out", E.OilLampsOut),
        Captain("ES_GROUND_CREW", "Ground crew: clear to disconnect, wait for the hand signal"));

    // ---- 5. After start ----

    private static Flow BuildAfterStart() => Make("AFTER_START", "After Start",
        "Generators, ignition off, pitot heat, air conditioning, hydraulics and the spoilers.", true,
        Stop(Plain(Check("AS_ENGINES", "Both engines: check running", E.EnginesRunning))),
        Group("AS_GENERATORS", "Engine generators: ON", E.GensOn, 2, E.GenL, E.GenR),
        WaitFor("AS_LOAD", "Engine generators: check carrying the load", E.GensLoaded, 15),
        LeaveAlone(Group("AS_BUS_SWITCHES", "APU and external power switches: OFF", E.BusSwitchesOff, 0, E.ApuBusL, E.ApuBusR, E.ExtL, E.ExtR),
            s => !s.IsOn(E.GensLoaded), "APU power left on: the engine generators are not read carrying the load."),
        Set("AS_GALLEY", "Galley power: ON", E.Galley, 1),
        Set("AS_IGNITION", "Engine ignition: OFF", E.Ignition, E.IgnitionOff, null, "ASC_IGNITION"),
        Set("AS_PITOT", "Pitot and static heaters: CAPTAIN", E.PitotHeat, 9, null, "ASC_PITOT"),
        Captain("AS_ANTI_ICE", "Airfoil and engine anti-ice: as required"),
        Group("AS_SUPPLY", "Air conditioning supply: AUTO", E.SupplyAuto, 2, E.SupplyL, E.SupplyR, "ASC_SUPPLY"),
        Set("AS_APU_AIR", "APU air: OFF", E.ApuAir, 0),
        Group("AS_PNEU", "Pneumatic crossfeeds: CLOSED", E.PneuClosed, 0, E.PneuL, E.PneuR),
        Captain("AS_APU", "APU: off, or leave it running"),
        Group("AS_HYD_HIGH", "Engine hydraulics: HIGH", E.HydEnginesHigh, 2, E.HydEngL, E.HydEngR),
        Group("AS_HYD_STANDBY", "Auxiliary and transfer hydraulics: ON", E.HydStandbyOn, 0, E.HydAux, E.HydTransfer),
        WaitFor("AS_HYD", "Hydraulic system: check pressures", E.HydSet, 15, "ASC_HYD"),
        Set("AS_DOOR", "Flight deck door: DENY", E.DoorLock, 2),
        Do("AS_SPOILERS", "Ground spoilers: ARMED", X.SpoilersKey, 1, E.SpoilersArmed),
        Captain("AS_DOOR_LIGHT", "Door cue light: check off"));

    // ---- 6. Taxi ----

    private static Flow BuildTaxi() => Make("TAXI", "Taxi",
        "Flaps for takeoff, lights, speed bugs, thrust rating, trims and the takeoff autobrake.", true,
        OnGroundGuard("TX_ON_GROUND"),
        Set("TX_APU_AIR", "APU air: OFF", E.ApuAir, 0, null, "TXC_APU_AIR"),
        NoValue(Provider("TX_FLAPS", "Flaps: set for takeoff", X.FlapsKey, E.TakeoffFlaps, s => s.TakeoffFlapDetent()), "TXC_FLAPS"),
        Branch(Captain("TX_FLAPS_CAPT", "Flaps and slats: set for takeoff"), s => s.IsOn(E.TakeoffFlaps)),
        Group("TX_LIGHTS", "Landing lights retracted, nose lights dim", E.TaxiLights, new[] { (E.LandingL, 0), (E.LandingR, 0), (E.Nose, 1) }),
        Captain("TX_BRAKE", "Taxi clearance, then release the parking brake. Check the brakes as you roll"),
        Captain("TX_CONTROLS", "Flight controls: check full and free"),
        Captain("TX_INSTRUMENTS", "Flight instruments: check in a turn"),
        NoValue(Provider("TX_BUGS", "Speed bugs: set from the FMS takeoff speeds", X.BugsKey, E.BugsSet, s => s.TakeoffSpeedsKnown()), "TXC_BUGS"),
        Branch(Captain("TX_BUGS_CAPT", "Takeoff speeds and speed bugs: set"), s => s.IsOn(E.BugsSet)),
        Skip(Do("TX_RATING", "Thrust rating: TAKEOFF", X.RatingKey, E.RateTakeoff, E.TakeoffRating, "TXC_RATING"), s => s.IsOn(E.TakeoffRating)),
        Captain("TX_FLEX", "Flex takeoff: select takeoff flex and the temperature now, or stay with full thrust"),
        Value(Do("TX_ART", "Automatic reserve thrust: set for the rating", X.ArtKey, 0, E.ArtSet), s => s.IsOn(E.RatingLamp(E.RateFlex)) ? 1 : 0),
        Do("TX_SPEED", "Speed window: 250 knots", X.SpeedWindowKey, 250, E.Window250),
        Do("TX_BANK", "Bank limit: 15 degrees", X.BankKey, 1, E.Bank15),
        Do("TX_SIDE_TRIMS", "Rudder and aileron trim: ZERO", X.SideTrimsKey, 1, E.SideTrimsZero),
        LeaveAlone(Do("TX_TRIM", "Stabilizer trim: set from the takeoff computer", X.TrimKey, 1, E.TrimSet),
            s => !s.IsOn(E.TrimComputerReady), "The takeoff computer shows no trim. Set it first, then set the trim."),
        Check("TX_TRIMS", "All three trims: check set", E.TrimsSet, "TXC_TRIMS"),
        NotFitted(Set("TX_AUTOBRAKE", "Autobrake selector: TAKEOFF", E.AutobrakeKnob, 0), s => s.NoAutobrake),
        NotFitted(Do("TX_AUTOBRAKE_ARM", "Autobrake: ARMED", X.AutobrakeArmKey, 1, E.RtoArmed), s => s.NoAutobrake),
        Do("TX_SPOILERS", "Ground spoilers: ARMED", X.SpoilersKey, 1, E.SpoilersArmed),
        Check("TX_STOP", "Autobrake and spoilers: check armed for takeoff", E.TakeoffStopSet, "TXC_STOP"),
        Captain("TX_BRIEFING", "Takeoff briefing: perform"),
        Captain("TX_CABIN", "Cabin report: obtain"));

    // ---- 7. Before takeoff ----

    private static Flow BuildBeforeTakeoff() => Make("BEFORE_TAKEOFF", "Before Takeoff",
        "Near the runway: transponder, terrain, ignition, brakes, fuel balance and the overhead annunciators.", true,
        OnGroundGuard("BT_ON_GROUND"),
        Set("BT_TCAS", "Transponder: TA RA", E.Transponder, 18),
        Check("BT_FUEL", "Fuel balance: check", E.FuelBalanced, "BTC_FUEL"),
        CheckOff("BT_BRAKES", "Brake temperature light: check out", E.BrakeHotLamp, "BTC_BRAKES"),
        Do("BT_TERRAIN", "Terrain display: ON", X.TerrainKey, 1, E.TerrainLamp),
        Captain("BT_RADAR", "Weather radar: as required"),
        Set("BT_IGNITION", "Engine ignition: BOTH", E.Ignition, 3, null, "BTC_IGNITION"),
        Press("BT_EOAP", "Overhead annunciator messages: read", X.ReadEoapKey),
        Captain("BT_MESSAGES", "Messages: confirm none that stop the takeoff"),
        Captain("BT_RUNWAY", "Runway and entry point: confirm"),
        Captain("BT_DATA", "Takeoff data: confirm for this runway"));

    // ---- 8. Line up ----

    private static Flow BuildLineup() => Make("LINEUP", "Line Up", "Cleared onto the runway: lights, strobes and the final configuration check.", false,
        OnGroundGuard("LU_ON_GROUND"),
        Group("LU_LIGHTS", "Landing lights extended and on, nose lights bright", E.LandingLightsOn, 2, E.LandingL, E.LandingR, E.Nose),
        Set("LU_STROBE", "Strobe lights: ON", E.Strobe, 2),
        Check("LU_FLAPS", "Flaps: check set for takeoff", E.TakeoffFlaps),
        Check("LU_SPOILERS", "Ground spoilers: check armed", E.SpoilersArmed),
        Check("LU_TRIM", "Stabilizer trim: check it matches the takeoff computer", E.TrimSet),
        Check("LU_RATING", "Thrust rating: check takeoff or flex", E.TakeoffRating),
        // Left in Altitude hold, the autopilot stops the climb as soon as it is engaged (2026-12-21). TO/GA stays the pilot's press.
        Branch(Captain("LU_MODE_CAPT", "Takeoff mode: press TO/GA in the autopilot window"), s => s.IsOn(E.TakeoffMode)),
        WaitFor("LU_MODE", "Takeoff mode: check the pitch mode says Takeoff", E.TakeoffMode, 30),
        Captain("LU_HEADING", "Runway heading and flight directors: check"),
        Captain("LU_AUTOTHROTTLE", "Parking brake released. Advance the thrust levers, then autothrottle on"));

    // ---- 9. After takeoff ----

    private static Flow BuildAfterTakeoff() => Make("AFTER_TAKEOFF", "After Takeoff",
        "At acceleration: climb thrust, flaps then slats each at their own speed, then the clean-up.", true,
        Stop(WaitForField("AT_AIRBORNE", "Airborne", E.OnGround, v => v < 0.5, 5)),
        Do("AT_RATING", "Thrust rating: CLIMB", X.RatingKey, E.RateClimb, E.RatingLamp(E.RateClimb)),
        Group("AT_LIGHTS", "Landing lights: retracted, nose lights off", E.LandingLightsOff, 0, E.LandingL, E.LandingR, E.Nose),
        Branch(WaitForField("AT_FLAP_SPEED", "Waiting for flap retraction speed", E.FlapRetractSpeed, v => v > 0.5, 300), s => s.GetValue(E.Flaps) < 1.5),
        Skip(ReadBack(Do("AT_FLAPS", "Flaps: UP, slats stay out", X.FlapsKey, 1, E.Flaps), E.Flaps, v => v < 1.5), s => s.GetValue(E.Flaps) < 1.5),
        Branch(WaitForField("AT_SLAT_SPEED", "Waiting for slat retraction speed", E.SlatRetractSpeed, v => v > 0.5, 300), s => s.IsOn(E.FlapsUp)),
        Do("AT_SLATS", "Slats: RETRACTED", X.FlapsKey, 0, E.FlapsUp, "ATC_FLAPS"),
        Do("AT_FLAP_SELECTOR", "Flap takeoff selector: STOWED", X.FlapSelectorKey, 0, E.FlapSelectorStowed),
        Set("AT_ART", "Automatic reserve thrust: AUTO", X.ArtKey, 0, E.ArtSwitch),
        LeaveAlone(Set("AT_IGNITION", "Engine ignition: OFF", E.Ignition, E.IgnitionOff), AntiIceOn, "Ignition left as it is: engine anti-ice is on."),
        Group("AT_HYD_LOW", "Engine hydraulics: LOW", E.HydEnginesLow, 1, E.HydEngL, E.HydEngR),
        Group("AT_HYD_STANDBY", "Auxiliary and transfer hydraulics: OFF", E.HydStandbyOff, 1, E.HydAux, E.HydTransfer),
        Do("AT_SPOILERS", "Ground spoilers: disarmed, speedbrake lever retracted", X.SpoilersKey, 0, E.SpoilerStowed, "ATC_SPEEDBRAKE"),
        NotFitted(Set("AT_AUTOBRAKE_OFF", "Autobrake selector: OFF", E.AutobrakeKnob, 1), s => s.NoAutobrake),
        Check("AT_AUTOBRAKE", "Autobrake: check off", E.AutobrakeOff, "ATC_AUTOBRAKE"),
        CheckOff("AT_BRAKES", "Brake temperature light: check out", E.BrakeHotLamp, "ATC_BRAKES"),
        Captain("AT_CENTER_PUMPS", "Center tank fuel pumps: as required"),
        Captain("AT_ALTIMETERS", "Altimeters: standard at transition altitude"),
        WaitFor("AT_GEAR", "Landing gear: UP, lights out", E.GearUpOut, 20, "ATC_GEAR"));

    // ---- 10. Climb ----

    private static Flow BuildClimb() => Make("CLIMB", "Climb, Ten Thousand Feet", "Passing ten thousand feet: lights, signs, pressurization and altimeters.", false,
        Group("CL_LIGHTS", "Landing lights: retracted, nose lights off", E.LandingLightsOff, 0, E.LandingL, E.LandingR, E.Nose),
        Set("CL_SEAT_BELTS", "Seat belt signs: AUTO", E.SeatBelts, 0),
        Press("CL_EOAP", "Overhead annunciator messages: read", X.ReadEoapKey),
        CheckOff("CL_CABIN", "Cabin altitude warning: check out", E.CabinAltLamp),
        Captain("CL_PRESS", "Cabin pressure: check the cabin altitude and rate"),
        Captain("CL_ALTIMETERS", "Altimeters: standard and cross-checked above transition altitude"),
        Captain("CL_SYNC", "Engine synchronizer: as required"));

    // ---- 11. Cruise ----

    private static Flow BuildCruise() => Make("CRUISE", "Cruise", "Level at cruise: cruise thrust, fuel, hydraulics and pressurization.", false,
        Do("CR_RATING", "Thrust rating: CRUISE", X.RatingKey, E.RateCruise, E.RatingLamp(E.RateCruise)),
        LeaveAlone(Group("CR_CENTER", "Empty center tank, pumps switched off", E.CenterPumpsOff, 0, E.CenterPumps), CenterHasFuel, "Center tank pumps stay on: there is still fuel in the center tank."),
        Check("CR_FUEL", "Fuel balance: check", E.FuelBalanced),
        Check("CR_HYD", "Hydraulic pressure: check", E.HydCruiseOk),
        CheckOff("CR_CABIN", "Cabin altitude warning: check out", E.CabinAltLamp),
        Captain("CR_FUEL_PLAN", "Fuel on board: compare with the flight plan"),
        Captain("CR_WEATHER", "Destination weather and diversion airports: check"));

    // ---- 12. Descent ----

    private static Flow BuildDescent() => Make("DESCENT", "Descent", "Before top of descent: hydraulics and terrain, with the captain's landing preparation.", true,
        Captain("DE_ATIS", "Destination weather and runway: obtain"),
        Captain("DE_DATA", "Landing data: calculate on the EFB, and set the FMS approach"),
        Captain("DE_BUGS", "Landing speed bugs: set"),
        Captain("DE_MINIMUMS", "Decision height or minimum altitude: set"),
        Captain("DE_PRESS", "Cabin pressure: set the landing altitude and barometric setting"),
        NotFitted(Captain("DE_AUTOBRAKE", "Landing autobrake: select and arm in the Pedestal section, Autobrake panel, as required"), s => s.NoAutobrake),
        Do("DE_TERRAIN", "Terrain display: ON", X.TerrainKey, 1, E.TerrainLamp),
        Set("DE_SYNC", "Engine synchronizer: OFF", E.EngSync, 1),
        Group("DE_HYD_HIGH", "Engine hydraulics: HIGH", E.HydEnginesHigh, 2, E.HydEngL, E.HydEngR),
        Group("DE_HYD_STANDBY", "Auxiliary and transfer hydraulics: ON", E.HydStandbyOn, 0, E.HydAux, E.HydTransfer),
        WaitFor("DE_HYD", "Hydraulic system: check pressures", E.HydSet, 15, "DEC_HYD"),
        Captain("DE_ANTI_ICE", "Airfoil and engine anti-ice: as required"),
        Captain("DE_BRIEFING", "Approach and landing briefing: perform"));

    // ---- 13. Approach ----

    private static Flow BuildApproach() => Make("APPROACH", "Approach", "Passing the transition level: signs, fuel and altimeters.", true,
        Group("AP_SIGNS", "Seat belt and no smoking signs: ON", E.SignsOn, 2, E.SeatBelts, E.NoSmoking, "APC_SIGNS"),
        Group("AP_PUMPS", "Left and right tank fuel pumps: ON", E.MainPumpsOn, 1, E.MainPumps, "APC_FUEL"),
        LeaveAlone(Group("AP_CENTER", "Empty center tank, pumps switched off", E.CenterPumpsOff, 0, E.CenterPumps), CenterHasFuel, "Center tank pumps stay on: there is still fuel in the center tank."),
        Set("AP_CROSSFEED", "Fuel crossfeed: CLOSED", E.FuelCross, 0),
        LeaveAlone(Do("AP_ALTIMETERS", "Altimeters: set QNH, all three", X.BaroLocalKey, 1, E.BaroLocal, "APC_ALTIMETERS"),
            s => !(s.GetValue(E.Altitude) < 18000), "Altimeters left alone: not below eighteen thousand feet."),
        Captain("AP_BUGS", "Altimeters, minimums and speed bugs: cross-check"),
        Captain("AP_NAV", "Approach aids, courses and display modes: set"),
        Press("AP_EOAP", "Overhead annunciator messages: read", X.ReadEoapKey));

    // ---- 14. Landing ----

    private static Flow BuildLanding() => Make("LANDING", "Landing",
        "Slats, flaps and lights on final, each flap step only below its limit speed. Flaps 28 wait for the gear.", true,
        Stop(WaitForField("LD_AIRBORNE", "Airborne", E.OnGround, v => v < 0.5, 5)),
        Do("LD_BANK", "Bank limit: 15 degrees", X.BankKey, 1, E.Bank15),
        Branch(WaitForField("LD_SLAT_SPEED", "Waiting for 275 knots or less", E.SlatExtendSpeed, v => v > 0.5, 300), s => s.IsOn(E.SlatsOut)),
        Skip(Do("LD_SLATS", "Slats: EXTENDED", X.FlapsKey, 1, E.SlatsOut), s => s.IsOn(E.SlatsOut)),
        Branch(WaitForField("LD_FLAP15_SPEED", "Waiting for 235 knots or less", E.Flap15Speed, v => v > 0.5, 300), s => s.GetValue(E.Flaps) > 2.5),
        Skip(ReadBack(Do("LD_FLAPS_15","Flaps: 15", X.FlapsKey, 3, E.Flaps), E.Flaps, v => v > 2.5), s => s.GetValue(E.Flaps) > 2.5),
        Do("LD_RATING", "Thrust rating: GO AROUND", X.RatingKey, E.RateGoAround, E.RatingLamp(E.RateGoAround)),
        Group("LD_LIGHTS", "Landing lights extended and on, nose lights bright", E.LandingLightsOn, 2, E.LandingL, E.LandingR, E.Nose),
        Set("LD_IGNITION", "Engine ignition: BOTH", E.Ignition, 3, null, "LDC_IGNITION"),
        Captain("LD_GEAR_CAPT", "Landing gear: lower it now"),
        WaitForField("LD_GEAR_WAIT", "Waiting for the landing gear", E.GearDownGreen, v => v > 0.5, 180),
        LeaveAlone(Do("LD_SPOILERS", "Ground spoilers: ARMED", X.SpoilersKey, 1, E.SpoilersArmed, "LDC_SPEEDBRAKE"),
            s => !s.IsOn(E.GearDownGreen) || !s.IsOn(E.SpeedbrakeIn), "Spoilers not armed: the gear must be down with three greens and the speedbrake lever in."),
        Branch(WaitForField("LD_FLAP_SPEED", "Waiting for 195 knots or less", E.Flap28Speed, v => v > 0.5, 180), s => s.IsOn(E.LandingFlaps)),
        LeaveAlone(Skip(Do("LD_FLAPS_28", "Flaps: 28", X.FlapsKey, 4, E.LandingFlaps, "LDC_FLAPS"), s => s.IsOn(E.LandingFlaps)),
            s => !s.IsOn(E.GearDownGreen), "Flaps 28 not selected: the gear is not down with three greens."),
        Captain("LD_FLAPS_40", "Flaps 40: select them now if planned, below 195 knots"),
        NotFitted(Captain("LD_AUTOBRAKE", "Landing autobrake: confirm the selector setting, and that the arm switch beside it is ARMED, Pedestal section, Autobrake panel"), s => s.NoAutobrake),
        Captain("LD_MISSED", "Missed approach altitude: set"),
        Press("LD_EOAP", "Overhead annunciator messages: read", X.ReadEoapKey),
        WaitFor("LD_GEAR", "Landing gear: DOWN, three green", E.GearDownGreen, 20, "LDC_GEAR"));

    // ---- 15. Go-around ----

    private static Flow BuildGoAround() => Make("GO_AROUND", "Go Around", "After going around: flaps 15, then flaps and slats in on speed, climb thrust and the clean-up.", false,
        Stop(WaitForField("GA_AIRBORNE", "Airborne", E.OnGround, v => v < 0.5, 5)),
        Do("GA_RATING", "Thrust rating: GO AROUND", X.RatingKey, E.RateGoAround, E.RatingLamp(E.RateGoAround)),
        Skip(ReadBack(Do("GA_FLAPS_15", "Flaps: 15", X.FlapsKey, 3, E.Flaps), E.Flaps, v => v < 3.5), s => s.GetValue(E.Flaps) < 3.5),
        Captain("GA_GEAR_CAPT", "Positive climb: landing gear up"),
        Do("GA_SPOILERS", "Ground spoilers: disarmed", X.SpoilersKey, 0, E.SpoilerStowed),
        Captain("GA_ALTITUDE", "Missed approach altitude, heading and navigation: check"),
        Branch(WaitForField("GA_FLAP_SPEED", "Waiting for flap retraction speed", E.FlapRetractSpeed, v => v > 0.5, 300), s => s.GetValue(E.Flaps) < 1.5),
        Skip(ReadBack(Do("GA_FLAPS", "Flaps: UP, slats stay out", X.FlapsKey, 1, E.Flaps), E.Flaps, v => v < 1.5), s => s.GetValue(E.Flaps) < 1.5),
        Captain("GA_SLATS", "Slats: keep them for another approach, or retract them at slat speed"),
        Do("GA_CLIMB", "Thrust rating: CLIMB", X.RatingKey, E.RateClimb, E.RatingLamp(E.RateClimb)),
        WaitFor("GA_GEAR", "Landing gear: UP, lights out", E.GearUpOut, 20));

    // ---- 16. After landing ----

    private static Flow BuildAfterLanding() => Make("AFTER_LANDING", "After Landing", "Clear of the runway: spoilers, flaps, lights, heaters off and the APU started.", true,
        OnGroundGuard("AL_ON_GROUND"),
        Do("AL_SPEEDBRAKE", "Speedbrake lever: retracted", X.SpeedbrakeKey, 0, E.SpeedbrakeIn),
        Do("AL_SPOILERS", "Ground spoilers: disarmed", X.SpoilersKey, 0, E.SpoilerStowed, "ALC_SPEEDBRAKE"),
        NotFitted(Do("AL_AUTOBRAKE_ARM", "Autobrake: disarmed", X.AutobrakeArmKey, 0, E.AutobrakeDisarmed), s => s.NoAutobrake),
        NotFitted(Set("AL_AUTOBRAKE_KNOB", "Autobrake selector: OFF", E.AutobrakeKnob, 1), s => s.NoAutobrake),
        Check("AL_AUTOBRAKE", "Autobrake: check off", E.AutobrakeOff, "ALC_AUTOBRAKE"),
        Do("AL_FLAPS", "Flaps: 15", X.FlapsKey, 3, E.Flaps15, "ALC_FLAPS"),
        Group("AL_LIGHTS", "Landing lights retracted, nose lights dim", E.TaxiLights, new[] { (E.LandingL, 0), (E.LandingR, 0), (E.Nose, 1) }),
        Set("AL_STROBE", "Strobe lights: OFF, position lights on", E.Strobe, 1),
        Set("AL_IGNITION", "Engine ignition: OFF", E.Ignition, E.IgnitionOff, null, "ALC_IGNITION"),
        Set("AL_PITOT", "Pitot and static heaters: OFF", E.PitotHeat, 0, null, "ALC_PITOT"),
        Group("AL_ICE", "Airfoil and engine anti-ice: OFF", E.IceProtectionOff, 0, E.AirfoilL, E.AirfoilR, E.EngIceL, E.EngIceR, "ALC_ICE"),
        Set("AL_ANTI_FOG", "Windshield anti-fog: OFF", E.AntiFog, 0),
        Do("AL_TERRAIN", "Terrain display: OFF", X.TerrainKey, 0, E.TerrainOff),
        Set("AL_TCAS", "Transponder: TA", E.Transponder, 15),
        Do("AL_APU", "APU: start", X.ApuStartKey, 1, E.ApuAvailable),
        Captain("AL_RADAR", "Weather radar: off"),
        Captain("AL_BRAKES", "Brake temperatures: check"));

    // ---- 17. Parking ----

    private const string EnginesKeptText = "Fuel lever left on: not on the ground, the parking brake is not set, or no APU or external power is ready.";

    private static Flow BuildParking() => Make("PARKING", "Parking",
        "At the stand: power transferred, engines shut down, then pumps, signs and lights.", true,
        OnGroundGuard("PK_ON_GROUND"),
        LeaveAlone(Set("PK_PARKBRAKE", "Parking brake: SET", E.ParkingBrakeKnob, 1, E.ParkBrake, "PKC_PARKBRAKE"), Moving, MovingText),
        Skip(Do("PK_APU", "APU: start", X.ApuStartKey, 1, E.ApuAvailable), s => s.IsOn(E.ShutdownPower) || s.IsOn(E.ApuAvailable)),
        LeaveAlone(Group("PK_APU_BUS", "APU power: ON, both buses", E.ApuBusesSelected, 1, E.ApuBusL, E.ApuBusR), NoApu, NoApuText),
        Set("PK_NOSE", "Nose lights: OFF", E.Nose, 0),
        Captain("PK_COOL", "Engines at idle for three minutes before the shutdown, if you can"),
        LeaveAlone(Set("PK_FUEL_LEFT", "Left engine fuel lever: OFF", E.FuelLever(1), 0), KeepEngines, EnginesKeptText),
        LeaveAlone(Set("PK_FUEL_RIGHT", "Right engine fuel lever: OFF", E.FuelLever(2), 0), KeepEngines, EnginesKeptText),
        WaitForField("PK_SPOOL_DOWN", "Waiting for the engines to stop", E.EnginesOff, v => v > 0.5, 120),
        AfterSpool(Set("PK_ANTI_COLLISION", "Anti-collision light: OFF", E.AntiCollision, 0), "Anti-collision light left on: the engines are not read stopped."),
        AfterSpool(Set("PK_SEAT_BELTS", "Seat belt signs: OFF", E.SeatBelts, 1), "Seat belt signs left on: the engines are not read stopped."),
        AfterSpool(Group("PK_PUMPS", "Fuel pumps: OFF, right aft stays on for the APU", E.PumpsOffButRightAft, 0, E.PumpLAft, E.PumpLFwd, E.PumpRFwd, E.PumpCAft, E.PumpCFwd), PumpsKeptText),
        AfterSpool(NotFitted(Group("PK_AUX_PUMPS", "MD-83 auxiliary tank fuel pumps: OFF", E.AuxPumpsOff, 0, E.AuxPumps), s => !s.IsMd83), PumpsKeptText),
        AfterSpool(Group("PK_HYD", "Auxiliary and transfer hydraulic pumps: OFF", E.HydStandbyOff, 1, E.HydAux, E.HydTransfer, "PKC_HYD"), HydKeptText),
        Do("PK_FLAPS", "Flaps and slats: UP", X.FlapsKey, 0, E.FlapsUp),
        Do("PK_FDS", "Flight directors: OFF, both", X.FlightDirectorsKey, 0, E.FdsOff),
        Set("PK_TCAS", "Transponder: STANDBY", E.Transponder, 9),
        Set("PK_WINDSHIELD", "Windshield anti-ice: OFF", E.WindshieldHeat, 0),
        Group("PK_PNEU", "Pneumatic crossfeeds: OPEN", E.PneuOpen, 100, E.PneuL, E.PneuR),
        LeaveAlone(Set("PK_APU_AIR", "APU air: ON", E.ApuAir, 1), NoApu, NoApuText),
        Set("PK_DOOR", "Flight deck door: UNLOCKED", E.DoorLock, 0),
        Captain("PK_CHOCKS", "Chocks in place: release the parking brake if you want the brakes to cool"),
        Captain("PK_LOG", "Fuel remaining and times: note them"));

    // ---- 18. Leaving the airplane ----

    private static Flow BuildSecure() => Make("SECURE", "Leaving the Airplane", "Everything off: emergency lights, air, power, APU and the battery last.", true,
        EnginesStoppedGuard("SC_ENGINES_STOPPED"),
        OnGroundGuard("SC_ON_GROUND"),
        LeaveAlone(Set("SC_PARKBRAKE", "Parking brake: SET", E.ParkingBrakeKnob, 1, E.ParkBrake), Moving, MovingText),
        Captain("SC_EFB", "EFB: off"),
        Set("SC_NO_SMOKING", "No smoking signs: OFF", E.NoSmoking, 1),
        Set("SC_EMER_LIGHTS", "Emergency lights: OFF", E.EmerLights, 0, null, "SCC_EMER_LIGHTS"),
        Set("SC_GALLEY", "Galley power: OFF", E.Galley, 0),
        Group("SC_LIGHTS", "Outside lights: OFF", E.ExtLightsOff, 0, E.LandingL, E.LandingR, E.Nose, E.FloodL, E.FloodR, E.WingNacelle, E.AntiCollision, E.Strobe, E.Logo),
        Group("SC_SUPPLY", "Air conditioning supply: OFF", E.SupplyOff, 0, E.SupplyL, E.SupplyR),
        Set("SC_APU_AIR", "APU air: OFF", E.ApuAir, 0),
        Captain("SC_PANEL_LIGHTS", "Panel and cockpit lights: off"),
        Group("SC_BUSES", "APU and external power switches: OFF", E.BusSwitchesOff, 0, E.ApuBusL, E.ApuBusR, E.ExtL, E.ExtR),
        Set("SC_APU_MASTER", "APU master: OFF", E.ApuMaster, 0),
        WaitForField("SC_APU_STOP", "Waiting for the APU to stop", E.ApuStopped, v => v > 0.5, 150),
        LeaveAlone(Requires(Group("SC_PUMPS", "All fuel pumps: OFF", E.AllPumpsOff, E.MainPumps.Concat(E.CenterPumps).Select(k => (k, 0)).Append((E.StartPump, 1))),
            "SC_APU_STOP", "Fuel pumps left on: the APU is not read stopped."), NotParked, PumpsKeptText),
        LeaveAlone(Requires(Set("SC_BATTERY", "Battery: OFF", E.Battery, 0), "SC_APU_STOP", "Battery left on: the APU is not read stopped."),
            NotParked, "Battery left on: not on the ground, or an engine is not read stopped."));

    // ---- conditions ----

    private const string NoApuText = "The APU shows no power available, so this stays as it is.";
    private const string PumpsKeptText = "Fuel pumps left on: not on the ground, or the engines are not read stopped.";
    private const string HydKeptText = "Hydraulic pumps left on: not on the ground, or the engines are not read stopped.";

    internal static bool NotOnGround(E s) => !s.IsPosition(E.OnGround, 1);
    internal static bool NotParked(E s) => NotOnGround(s) || !s.IsOn(E.EnginesOff);
    private const string MovingText = "Parking brake not set: the aircraft is moving, or not on the ground.";
    /// <summary>The brake is never set on a rolling aircraft; unread counts as rolling.</summary>
    private static bool Moving(E s) => NotOnGround(s) || !(s.GetValue(E.GroundSpeed) < 2);
    private static bool KeepEngines(E s) => NotOnGround(s) || !s.IsOn(E.ParkBrake) || !s.IsOn(E.ShutdownPower);
    private static bool NoApu(E s) => !s.IsOn(E.ApuAvailable);
    private static bool PoweredByExternal(E s) => s.IsOn(E.ExtOnBuses);
    private static bool CenterEmpty(E s) => !s.CenterTankHasFuel;
    private static bool CenterHasFuel(E s) => !(s.GetValue(E.CenterFuel) <= E.CenterUsableKg);
    private static bool AntiIceOn(E s) => !s.IsPosition(E.EngIceL, 0) || !s.IsPosition(E.EngIceR, 0);

    // ---- step builders ----

    private static Step Completes(Step step, string[] also)
    {
        step.CompletesChecklistItemId = step.Id;
        step.AlsoCompletesChecklistItemIds = also;
        return step;
    }

    /// <summary>A switch to a position; read on itself, or on <paramref name="read"/> when that says more.</summary>
    private static Step Set(string id, string label, string key, int position, string? read = null, params string[] also)
    {
        // A composed or lamp field reads 1 when right; the switch itself reads its position.
        string field = read ?? key;
        Func<double, bool> ok = read == null || read == E.ArtSwitch ? v => Math.Abs(v - position) < 0.5 : v => v > 0.5;
        return Write(id, label, key, position, field, ok, also);
    }

    /// <summary>An executor operation, right when <paramref name="field"/> is on.</summary>
    private static Step Do(string id, string label, string key, int value, string field, params string[] also) => Write(id, label, key, value, field, v => v > 0.5, also);

    private static Step Write(string id, string label, string key, int value, string field, Func<double, bool> ok, string[] also) => Completes(new Step
    {
        Id = id, Label = label, ActionType = FlowStepActionType.SetSwitch, EventName = key, TargetValue = value,
        VerifyFieldName = field, VerifyCondition = ok, FailurePolicy = FlowStepFailurePolicy.Skip,
        SkipCondition = s => ok(s.GetValue(field)),
    }, also);

    private static Step Test(string id, string label, string test) => Do(id, label, X.TestKey(test), 1, E.Test(test));

    /// <summary>A press with nothing to read back.</summary>
    private static Step Press(string id, string label, string key) => Completes(new Step
    {
        Id = id, Label = label, ActionType = FlowStepActionType.SetSwitch, EventName = key.StartsWith("FO_", StringComparison.Ordinal) ? key : E.K(key), TargetValue = 1,
        FailurePolicy = FlowStepFailurePolicy.Skip,
    }, Array.Empty<string>());

    private static Step Provider(string id, string label, string key, string field, Func<E, int?> provider) => Value(Do(id, label, key, 0, field), provider);

    private static Step Value(Step step, Func<E, int?> provider)
    {
        step.TargetValue = null;
        step.TargetValueProvider = provider;
        return step;
    }

    /// <summary>A provider step whose value can be missing: then it passes silently and its Captain reminder speaks (FO-20).</summary>
    private static Step NoValue(Step step, params string[] also)
    {
        step.AlsoCompletesChecklistItemIds = also;
        return step;
    }

    private static Step Group(string id, string label, string field, IEnumerable<(string Key, int Value)> writes, params string[] also) => Completes(new Step
    {
        Id = id, Label = label, ActionType = FlowStepActionType.SetSwitchMultiple,
        MultiActions = writes.Select(w => (w.Key, (int?)w.Value)).ToList(),
        VerifyFieldName = field, VerifyCondition = v => v > 0.5, FailurePolicy = FlowStepFailurePolicy.Skip,
        SkipCondition = s => s.IsOn(field),
    }, also);

    /// <summary>Several switches to one position; names without the key prefix are the checklist lines it also completes.</summary>
    private static Step Group(string id, string label, string field, int position, params string[] keysAndLines) =>
        Group(id, label, field, keysAndLines.Where(IsKey).Select(k => (k, position)), keysAndLines.Where(k => !IsKey(k)).ToArray());
    private static Step Group(string id, string label, string field, int position, string[] keys, string line) =>
        Group(id, label, field, position, keys.Append(line).ToArray());
    private static bool IsKey(string s) => s.StartsWith("MDX_", StringComparison.Ordinal);

    private static Step WaitForField(string id, string label, string field, Func<double, bool> ok, int seconds) => new()
    {
        Id = id, Label = label, ActionType = FlowStepActionType.WaitForCondition, ConditionFieldName = field, Condition = ok, TimeoutSeconds = seconds,
        FailurePolicy = FlowStepFailurePolicy.Skip,
    };

    /// <summary>A read-only line that may take <paramref name="seconds"/> to come true.</summary>
    private static Step WaitFor(string id, string label, string field, int seconds, params string[] also) =>
        Skip(Completes(WaitForField(id, label, field, v => v > 0.5, seconds), also), s => s.IsOn(field));
    private static Step Check(string id, string label, string field, params string[] also) => WaitFor(id, label, field, 5, also);
    /// <summary>A light that must be out.</summary>
    private static Step CheckOff(string id, string label, string lamp, params string[] also) =>
        Skip(Completes(WaitForField(id, label, lamp, v => v < 0.5, 5), also), s => s.GetValue(lamp) < 0.5);

    private static Step Captain(string id, string label) => new() { Id = id, Label = label, ActionType = FlowStepActionType.CaptainReminder, ReminderText = label };

    // FO-25: a cold-and-dark flow stops unless both engines read stopped, one that cuts anything unless on the ground.
    private static Step EnginesStoppedGuard(string id) => Stop(WaitForField(id, "Engines stopped", E.EnginesOff, v => v > 0.5, 5));
    private static Step OnGroundGuard(string id) => Stop(WaitForField(id, "On the ground", E.OnGround, v => v > 0.5, 5));
    private static Step AfterSpool(Step step, string keptText) => LeaveAlone(Requires(step, "PK_SPOOL_DOWN", keptText), NotParked, keptText);

    // ---- decorators ----

    private static Step With(Step step, Action<Step> set) { set(step); return step; }
    private static Step Skip(Step step, Func<E, bool> when) => With(step, s => s.SkipCondition = when);
    private static Step Stop(Step step) => With(step, s => s.FailurePolicy = FlowStepFailurePolicy.Stop);
    private static Step LeaveAlone(Step step, Func<E, bool> when, string text) => With(step, s => (s.LeaveAloneWhen, s.LeaveAloneText) = (when, text));
    private static Step Requires(Step step, string stepId, string text) => With(step, s => (s.RequiresStepId, s.RequiresStepSkipText) = (stepId, text));
    private static Step NotFitted(Step step, Func<E, bool> when) => With(step, s => s.NotFittedWhen = when);
    /// <summary>A step of the branch not taken: passed silently.</summary>
    private static Step Branch(Step step, Func<E, bool> notTaken) => With(step, s => s.SilentlySkipWhen = notTaken);
    /// <summary>A guard of the flow's own: no checklist line.</summary>
    private static Step Plain(Step step) => With(step, s => { s.CompletesChecklistItemId = null; s.SkipCondition = null; });
    private static Step ReadBack(Step step, string field, Func<double, bool>? ok = null) => With(step, s =>
    {
        ok ??= v => v > 0.5;
        (s.VerifyFieldName, s.VerifyCondition, s.SkipCondition) = (field, ok, e => ok(e.GetValue(field)));
    });
}
