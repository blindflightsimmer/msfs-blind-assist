using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MSFSBlindAssist.FirstOfficer.Models;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

using Item = Models.ChecklistItem<MaddogActionExecutor, MaddogStateEvaluator>;
using Group = Models.ChecklistGroup<MaddogActionExecutor, MaddogStateEvaluator>;
using Step = Models.FlowStep<MaddogStateEvaluator>;
using E = MaddogStateEvaluator;

/// <summary>
/// Leonardo Maddog X checklists. The state groups are built from the flows, so a line has its step's label, its write on
/// a tick, its read-back and its leave-alone rule. The read-back groups are Leonardo's Normal Checklist in its own words,
/// action-free (FO-3), ticking themselves where the aircraft can be read.
/// </summary>
public static class MaddogChecklistDefinitions
{
    internal static readonly string[] GroupOrder =
    {
        "POWER_UP", "COCKPIT_PREP", "COCKPIT_PREP_CL", "BEFORE_START", "BEFORE_START_CL", "ENGINE_START", "AFTER_START", "AFTER_START_CL", "TAXI", "TAXI_CL",
        "BEFORE_TAKEOFF", "BEFORE_TAKEOFF_CL", "LINEUP", "AFTER_TAKEOFF", "AFTER_TAKEOFF_CL", "CLIMB", "CRUISE", "DESCENT", "DESCENT_CL", "APPROACH", "APPROACH_CL",
        "LANDING", "LANDING_CL", "GO_AROUND", "AFTER_LANDING", "AFTER_LANDING_CL", "PARKING", "PARKING_CL", "SECURE", "SECURE_CL",
    };

    public static List<Group> Build()
    {
        var all = MaddogFlowDefinitions.Build().Select(StateGroup).Concat(Readbacks()).ToDictionary(g => g.Id);
        return GroupOrder.Select(id => all[id]).ToList();
    }

    // ---- state groups ----

    private static Group StateGroup(FlowDefinition<E> flow) => new()
    {
        Id = flow.Id, Name = flow.Name,
        Items = flow.Steps.Select(step => step.ActionType == FlowStepActionType.CaptainReminder
                ? Note(step.Id, flow.Id, step.Label, ReminderLive(step.Id))
                : step.CompletesChecklistItemId != null ? LineFor(step, flow.Id) : null)
            .OfType<Item>().ToList(),
    };

    private static Item LineFor(Step step, string group)
    {
        bool readOnly = step.ActionType == FlowStepActionType.WaitForCondition;
        string? field = readOnly ? step.ConditionFieldName : step.VerifyFieldName;
        Func<MaddogActionExecutor, E, Task>? write = readOnly ? null : async (e, s) => await e.RunStepAsync(step, s);
        Item item = field != null
            ? Auto(step.Id, group, step.Label, field, (readOnly ? step.Condition : step.VerifyCondition)!, write, LineLive(step.Id))
            : new Item { Id = step.Id, GroupId = group, Label = step.Label, Type = ChecklistItemType.Actionable, ManualCompletionAllowed = true, CheckAction = write };
        if (write != null)
            (item.LeaveAloneWhen, item.LeaveAloneText) = (step.LeaveAloneWhen, step.LeaveAloneText ?? $"Skipping: {step.Label}");
        return item;
    }

    private static Func<E, string?>? ReminderLive(string id) => id switch
    {
        "PU_FLAPS" or "TX_FLAPS_CAPT" or "LD_FLAPS_40" => s => s.FlapsText(),
        "CP_FUEL" or "CR_FUEL_PLAN" or "PK_LOG" => s => s.FuelText(),
        "BS_COMPUTER" => s => s.ComputerText(),
        "AS_ANTI_ICE" or "DE_ANTI_ICE" => s => s.AntiIceText(),
        "TX_BUGS_CAPT" or "DE_BUGS" or "AP_BUGS" => s => s.BugsText(),
        "TX_FLEX" => s => s.RatingText(),
        "AT_ALTIMETERS" or "CL_ALTIMETERS" => s => s.BaroText(),
        "DE_AUTOBRAKE" or "LD_AUTOBRAKE" => s => s.AutobrakeText(),
        "CP_FGS" or "LD_MISSED" or "GA_ALTITUDE" => s => s.WindowsText(),
        "AS_APU" => s => s.ApuText(),
        "LD_GEAR_CAPT" or "GA_GEAR_CAPT" => s => s.GearText(),
        "PK_CHOCKS" => s => s.ParkBrakeText(),
        _ => null,
    };

    private static Func<E, string?>? LineLive(string id) => id switch
    {
        "BS_PRESSURE" => s => s.PressureText(),
        "BS_TRIM" or "TX_TRIM" or "TX_TRIMS" or "LU_TRIM" => s => s.TrimText(),
        "AS_HYD" or "DE_HYD" or "CR_HYD" => s => s.HydText(),
        "CP_ALTIMETERS" or "AP_ALTIMETERS" => s => s.BaroText(),
        "BT_FUEL" or "CR_FUEL" => s => s.FuelText(),
        "BS_FLAP_SELECTOR" or "AT_FLAP_SELECTOR" => s => s.FlapSelectorText(),
        _ => null,
    };

    // ---- Leonardo's Normal Checklist ----

    internal static IEnumerable<Group> Readbacks()
    {
        yield return Read("COCKPIT_PREP_CL", "Cockpit Crew Checklist", g => new()
        {
            Note("CPC_FDR", g, "Flight recorder: TEST, CHECKED"),
            Note("CPC_AHRS", g, "AHRS alignment: VERIFIED"),
            Note("CPC_FMS", g, "FMS, GPS: CHECKED, CROSS-CHECKED"),
            Line("CPC_EMER_LIGHTS", g, "Emergency lights: ARMED", E.EmerLights, Near(1)),
            Line("CPC_SIGNS", g, "Cabin signs: ON, ON", E.SignsOn, On),
            Line("CPC_WINDSHIELD", g, "Windshield anti-ice switch: ON", E.WindshieldHeat, Near(1)),
            Line("CPC_SYNC", g, "Engine sync selector: OFF", E.EngSync, Near(1)),
            Line("CPC_STALL", g, "Stall warning: TESTED", E.StallTested, On),
            Line("CPC_SHUTOFF", g, "Air conditioning shutoff switch: AUTO", E.AirShutoff, Near(0)),
            Line("CPC_FIRE", g, "Fire protection system: TESTED", E.FireTested, On),
            Note("CPC_TRP", g, "Thrust rating panel: TESTED"),
            Note("CPC_FUEL", g, "Fuel quantity: CHECK KILOGRAMS", s => s.FuelText()),
            Line("CPC_ALTIMETERS", g, "Altimeters: QNH, CROSS-CHECKED", E.BaroLocal, On, s => s.BaroText()),
            Line("CPC_FUEL_LEVERS", g, "Fuel shutoff levers: OFF", E.FuelLeversOff, On),
            Note("CPC_PRESS", g, "Cabin pressure lever: AUTO"),
        });
        yield return Read("BEFORE_START_CL", "Before Start Checklist", g => new()
        {
            Line("BSC_PARKBRAKE", g, "Parking brakes: SET", E.ParkBrake, On),
            Note("BSC_EFB", g, "EFB: FLIGHT MODE"),
            Line("BSC_PRESSURE", g, "Pneumatic pressure: CHECK PSI", E.StartPressureOk, On, s => s.PressureText()),
            Line("BSC_IGNITION", g, "Engine ignition selector: SYSTEM B", E.Ignition, Near(2), s => s.IgnitionText()),
            Line("BSC_PUMPS", g, "Left, right, center fuel tank pumps: ALL ON, center only with fuel", E.StartPumpsSet, On),
            Line("BSC_ANTI_COLLISION", g, "Anti-collision lights: ON", E.AntiCollision, Near(1)),
            Line("BSC_APU_NORMAL", g, "APU normal economy switch: NORMAL", E.ApuProfile, Near(0)),
            Line("BSC_SUPPLY", g, "Air conditioning supply switches: OFF", E.SupplyOff, On),
            Line("BSC_PNEU", g, "Pneumatic crossfeed levers: OPEN", E.PneuOpen, On),
            Line("BSC_THRUST", g, "Thrust levers: IDLE", E.ThrustIdle, On),
        });
        yield return Read("AFTER_START_CL", "After Start Checklist", g => new()
        {
            Line("ASC_IGNITION", g, "Engine ignition selector: OFF", E.Ignition, Near(E.IgnitionOff)),
            Line("ASC_PITOT", g, "Pitot and static heaters: ON, CAPTAIN", E.PitotHeat, Near(9)),
            Note("ASC_ICE", g, "Airfoil and engine anti-ice switches: AS REQUIRED", s => s.AntiIceText()),
            Line("ASC_SUPPLY", g, "Air conditioning supply switches: AUTO", E.SupplyAuto, On),
            Note("ASC_DOOR_LIGHT", g, "Door cue light: CHECKED OFF"),
            Line("ASC_HYD", g, "Hydraulic system: CHECKED AND SET", E.HydSet, On, s => s.HydText()),
        });
        yield return Read("TAXI_CL", "Taxiing Checklist", g => new()
        {
            Line("TXC_APU_AIR", g, "APU air switch: OFF", E.ApuAir, Near(0)),
            Line("TXC_RATING", g, "Thrust rating and reserve thrust: AS REQUIRED", E.TakeoffRating, On, s => s.RatingText()),
            Line("TXC_BUGS", g, "V bugs: SET", E.BugsSet, On, s => s.BugsText()),
            Note("TXC_INSTRUMENTS", g, "Flight instruments, flight guidance: CHECKED", s => s.WindowsText()),
            Note("TXC_FMS", g, "FMS, GPS: CHECKED"),
            Note("TXC_CONTROLS", g, "Flight controls: TESTED"),
            Line("TXC_FLAPS", g, "Flap slat lever: SET FOR TAKEOFF, EXTENDED", E.TakeoffFlaps, On, s => s.FlapsText()),
            Line("TXC_STOP", g, "Autobrake, autospoiler: AS REQUIRED", E.TakeoffStopSet, On, s => s.AutobrakeText()),
            Line("TXC_TRIMS", g, "Aileron, rudder and stabilizer trim: ZERO, ZERO, CHECKED", E.TrimsSet, On, s => s.TrimText()),
            Note("TXC_BRIEFING", g, "Takeoff briefing: PERFORMED"),
            Note("TXC_CABIN", g, "Cabin report: OBTAINED"),
        });
        yield return Read("BEFORE_TAKEOFF_CL", "Before Takeoff Checklist", g => new()
        {
            Note("BTC_RUNWAY", g, "Takeoff runway and entry point: CONFIRMED"),
            Note("BTC_DATA", g, "Takeoff data: CONFIRMED", s => s.BugsText()),
            Line("BTC_FUEL", g, "Fuel balance: CHECKED", E.FuelBalanced, On, s => s.FuelText()),
            Line("BTC_BRAKES", g, "Brake temperatures: CHECKED", E.BrakeHotLamp, Out),
            Line("BTC_IGNITION", g, "Engine ignition selector: BOTH", E.Ignition, Near(3)),
            Note("BTC_EOAP", g, "Overhead annunciator panel: CHECKED"),
        });
        yield return Read("AFTER_TAKEOFF_CL", "After Takeoff Checklist", g => new()
        {
            Line("ATC_BRAKES", g, "Brake temperatures: CHECKED", E.BrakeHotLamp, Out),
            Line("ATC_GEAR", g, "Landing gear: UP, LIGHTS OUT", E.GearUpOut, On, s => s.GearText()),
            Line("ATC_AUTOBRAKE", g, "Autobrake: OFF", E.AutobrakeOff, On),
            Line("ATC_SPEEDBRAKE", g, "Speedbrake lever: RETRACTED", E.SpoilerStowed, On),
            Line("ATC_FLAPS", g, "Flap slat lever: UP, RETRACTED", E.FlapsUp, On, s => s.FlapsText()),
            Note("ATC_IGNITION", g, "Engine ignition selector: AS REQUIRED", s => s.IgnitionText()),
            Note("ATC_CENTER", g, "Center fuel tank pumps: AS REQUIRED", s => s.FuelText()),
            Note("ATC_ALTIMETERS", g, "Altimeters: STANDARD, all three", s => s.BaroText()),
        });
        yield return Read("DESCENT_CL", "Descent Checklist", g => new()
        {
            Note("DEC_MSA", g, "Minimum safe altitude: CHECKED"),
            Note("DEC_BRIEFING", g, "Approach and landing briefing: PERFORMED"),
            Note("DEC_FUEL", g, "Minimum diversion fuel: CROSS-CHECKED", s => s.FuelText()),
            Note("DEC_DATA", g, "Landing data: CONFIRMED"),
            Note("DEC_BUGS", g, "V bugs: SET", s => s.BugsText()),
            Note("DEC_RADIO_ALT", g, "Radio altimeter, audio marker: SET, ON"),
            Line("DEC_HYD", g, "Hydraulic system: SET AND CHECKED", E.HydSet, On, s => s.HydText()),
            Note("DEC_PRESS", g, "Pressurization: CHECKED AND SET"),
        });
        yield return Read("APPROACH_CL", "Approach Checklist", g => new()
        {
            Line("APC_SIGNS", g, "Cabin signs: ON, ON", E.SignsOn, On),
            Line("APC_FUEL", g, "Fuel system: SET", E.MainPumpsOn, On, s => s.FuelText()),
            Line("APC_ALTIMETERS", g, "Altimeters and bugs: SET, CROSS-CHECKED", E.BaroLocal, On, s => s.BaroText()),
        });
        yield return Read("LANDING_CL", "Final Checklist", g => new()
        {
            Line("LDC_GEAR", g, "Landing gear, lights: DOWN, THREE GREEN", E.GearDownGreen, On, s => s.GearText()),
            Line("LDC_FLAPS", g, "Flap slat lever: SET FOR LANDING, EXTENDED", E.LandingFlaps, On, s => s.FlapsText()),
            Line("LDC_SPEEDBRAKE", g, "Speedbrake lever: ARMED", E.SpoilersArmed, On),
            Note("LDC_AUTOBRAKE", g, "Autobrake: AS REQUIRED", s => s.AutobrakeText()),
            Line("LDC_IGNITION", g, "Engine ignition selector: BOTH", E.Ignition, Near(3)),
            Note("LDC_EOAP", g, "Overhead annunciator panel: CHECKED"),
        });
        yield return Read("AFTER_LANDING_CL", "After Landing Checklist", g => new()
        {
            Line("ALC_FLAPS", g, "Flap slat lever: 15, EXTENDED", E.Flaps15, On, s => s.FlapsText()),
            Line("ALC_AUTOBRAKE", g, "Autobrake: OFF", E.AutobrakeOff, On),
            Line("ALC_SPEEDBRAKE", g, "Speedbrake lever: RETRACTED", E.SpoilerStowed, On),
            Line("ALC_IGNITION", g, "Engine ignition selector: OFF", E.Ignition, Near(E.IgnitionOff)),
            Line("ALC_PITOT", g, "Pitot and static heaters: OFF", E.PitotHeat, Near(0)),
            Line("ALC_ICE", g, "Airfoil and engine anti-ice switches: OFF", E.IceProtectionOff, On),
            Note("ALC_RADAR", g, "Weather radar: OFF"),
        });
        yield return Read("PARKING_CL", "Parking Checklist", g => new()
        {
            Note("PKC_PUMPS", g, "Fuel tank pump switches: AS REQUIRED"),
            Line("PKC_HYD", g, "Auxiliary and transfer hydraulic pumps: OFF", E.HydStandbyOff, On),
            Line("PKC_PARKBRAKE", g, "Parking brake: SET", E.ParkBrake, On),
        });
        yield return Read("SECURE_CL", "Leaving the Airplane Checklist", g => new()
        {
            Line("SCC_EMER_LIGHTS", g, "Emergency lights: OFF", E.EmerLights, Near(0)),
            Note("SCC_EFB", g, "EFB: OFF"),
            Note("SCC_APU", g, "APU: AS REQUIRED", s => s.ApuText()),
            Note("SCC_BATTERY", g, "Battery switch: AS REQUIRED"),
        });
    }

    private static Group Read(string id, string name, Func<string, List<Item>> items) => new() { Id = id, Name = name, Items = items(id) };
    private static bool On(double v) => v > 0.5;
    private static bool Out(double v) => v < 0.5;
    private static Func<double, bool> Near(double position) => v => Math.Abs(v - position) < 0.5;

    // ---- builders ----

    private static Item Auto(string id, string group, string label, string field, Func<double, bool> ok, Func<MaddogActionExecutor, E, Task>? action, Func<E, string?>? live) => new()
    {
        Id = id, GroupId = group, Label = label, Type = ChecklistItemType.AutoDetectable, AutoCompleteAllowed = true, ManualCompletionAllowed = true,
        StateFieldName = field, StateCondition = ok, RevertBehavior = RevertBehavior.RevertToState,
        AdditionalStateFields = Array.Empty<string>(), AdditionalStateCondition = ok, CheckAction = action, LiveValue = live,
    };

    private static Item Line(string id, string group, string label, string field, Func<double, bool> ok, Func<E, string?>? live = null) => Auto(id, group, label, field, ok, null, live);

    private static Item Note(string id, string group, string label, Func<E, string?>? live = null) => new()
    {
        Id = id, GroupId = group, Label = label, Type = ChecklistItemType.CaptainReminder, ManualCompletionAllowed = true, ReminderText = label, LiveValue = live,
    };
}
