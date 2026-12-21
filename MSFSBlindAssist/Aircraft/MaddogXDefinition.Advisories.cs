using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// What caught a pilot out on the first full Maddog flight (Daniel, 2026-12-21), said in the background: the thrust rating as it
/// changes, a landing autobrake chosen but never armed, the autopilot still flying the rollout at taxi speed, and why SPD SEL,
/// MACH SEL or VNAV did not take while a takeoff or go-around rating is lit. Each is a state the aircraft shows only by a light.
/// </summary>
public sealed partial class MaddogXDefinition
{
    internal const string RatingRow = "MDX_RATING", AdvisoryRow = "MDX_ADVISORIES";
    private const string AbkKnob = "MDX_W_ABK_KNOB", AbkArm = "MDX_W_ABK_ARM", HasAbk = "MDX_W_HAS_ABK";
    private static string RatingWatchKey(string lamp) => "MDX_W_" + lamp["MDX_".Length..];

    // lazy: Ratings is a static field of another part of this class, and the order partial classes initialise in is not defined
    private static readonly Lazy<HashSet<string>> _advisoryKeys =
        new(() => new[] { RatingRow, AdvisoryRow, AbkKnob, AbkArm, HasAbk }.Concat(Ratings.Select(r => RatingWatchKey(r.Lamp))).ToHashSet());
    private static HashSet<string> AdvisoryKeys => _advisoryKeys.Value;

    private static readonly string[] AutobrakeSettings = { "Takeoff", "Off", "Minimum", "Medium", "Maximum" };

    private string? _ratingSpoken, _ratingPending;
    private bool _abkWarned, _rolloutWarned;

    private void AddAdvisoryVariables(Dictionary<string, SimVarDefinition> vars)
    {
        foreach (var (lamp, name) in Ratings) vars[RatingWatchKey(lamp)] = Silent(lamp["MDX_".Length..], name + " rating light");
        vars[AbkKnob] = Silent("ped_autobrake_knob1", "Autobrake selector");
        vars[AbkArm] = Silent("ped_autobrake_switch1", "Autobrake arm switch");
        vars[HasAbk] = Silent("md_has_autobrake", "Autobrake fitted");
        // the Ctrl+M rows; their text is ours
        vars[RatingRow] = new SimVarDefinition
        {
            Name = "MSFSBA_MDX_RATING", DisplayName = "Thrust rating changes", Type = SimVarType.LVar,
            UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true,
        };
        vars[AdvisoryRow] = new SimVarDefinition
        {
            Name = "MSFSBA_MDX_ADVISORIES", DisplayName = "Autobrake not armed and autopilot rollout reminders", Type = SimVarType.LVar,
            UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true,
        };
    }

    private void ResetAdvisories()
    {
        _ratingSpoken = _ratingPending = null;
        _abkWarned = _rolloutWarned = false;
    }

    /// <summary>The one rating lit; null when none or several are (the panel test lights them all).</summary>
    internal static string? LitRating(Func<string, double?> read)
    {
        string? lit = null;
        foreach (var (lamp, name) in Ratings)
        {
            if (read(RatingWatchKey(lamp)) is not double v) return null;
            if (v <= 0.5) continue;
            if (lit != null) return null;
            lit = name;
        }
        return lit ?? "";
    }

    /// <summary>A rating change is spoken once two looks agree; the first look after a load is a silent baseline.</summary>
    private void PollRating()
    {
        if (_sim is not { } sim || LitRating(sim.GetCachedVariableValue) is not { } now) return;
        if (now == _ratingSpoken) { _ratingPending = null; return; }
        if (_ratingPending != now) { _ratingPending = now; return; }
        string? was = _ratingSpoken;
        _ratingSpoken = now;
        _ratingPending = null;
        FmaLog.Info($"maddog thrust rating: {(now.Length > 0 ? now : "none")}");
        if (was == null || now.Length == 0 || _announcer is not { Suppressed: false } a || Muted(RatingRow)) return;
        a.Announce($"{now} thrust rating");
    }

    private void PollAdvisories()
    {
        if (_sim is not { } sim) return;
        double? Read(string key) => sim.GetCachedVariableValue(key);
        if (_onGround) _abkWarned = false;
        else if (AutobrakeNotArmed(Read(GearKey), Read(HasAbk), Read(AbkKnob), Read(AbkArm)) is { } setting)
        {
            if (!_abkWarned) Advise($"Autobrake {setting} is not armed. Arm it with the autobrake arm switch on the pedestal.");
            _abkWarned = true;
        }
        else if (Read(AbkArm) is > 0.5) _abkWarned = false;

        if (!_onGround) _rolloutWarned = false;
        else if (!_rolloutWarned && AutopilotStillInRollout(Read(ApOn), Read(FmaRoll), Read(TakeoffIasKey)))
        {
            _rolloutWarned = true;
            Advise("The autopilot is still flying the rollout. Disconnect it to steer.");
        }
    }

    /// <summary>The setting chosen when the landing autobrake has a setting but is not armed, with the gear down; else null.</summary>
    internal static string? AutobrakeNotArmed(double? gearDown, double? fitted, double? knob, double? arm)
    {
        if (gearDown is not > 0.5 || fitted is not > 0.5 || arm is not double a || a > 0.5 || knob is not double k) return null;
        int i = (int)Math.Round(k);
        return i is >= 2 and <= 4 ? AutobrakeSettings[i] : null;
    }

    /// <summary>Roll mode 13 is Rollout: after an autoland the autopilot keeps it, and the steering with it, until disconnected.</summary>
    internal static bool AutopilotStillInRollout(double? apOn, double? roll, double? ias) =>
        apOn is > 0.5 && roll is double r && Math.Round(r) == 13 && ias is double s && s < 30;

    private void Advise(string words)
    {
        Log.Info("maddog", "advisory: " + words);
        if (_announcer is { Suppressed: false } a && !Muted(AdvisoryRow)) a.AnnounceImmediate(words);
    }

    /// <summary>
    /// SPD SEL, MACH SEL and VNAV do nothing while a takeoff or go-around rating is lit, and say nothing either. When the
    /// window they drive has not changed 1.5 s after the press and such a rating is lit, the reason is spoken (an error).
    /// </summary>
    private async Task ExplainRefusalAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, string key, string label)
    {
        try { await ExplainCoreAsync(sim, announcer, key, label); }
        catch (Exception ex) { Log.Debug("maddog", $"{label} check: {ex.Message}"); }
    }

    private async Task ExplainCoreAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, string key, string label)
    {
        string window = key == "MDX_VNAV" ? FmaPitch : FmaThrust;
        double? before = sim.GetCachedVariableValue(window);
        await Task.Delay(1500);
        sim.RequestVariable(window, forceUpdate: true);
        await Task.Delay(400);
        if (sim.GetCachedVariableValue(window) != before) return;
        string rating = await RatingNameAsync(sim);
        if (rating is not ("Takeoff" or "Takeoff flex" or "Go around")) return;
        Log.Info("maddog", $"{label} refused, rating {rating}");
        announcer.AnnounceImmediate($"{label} did not engage: the thrust rating is {rating}. Select the Climb rating first.");
    }
}

