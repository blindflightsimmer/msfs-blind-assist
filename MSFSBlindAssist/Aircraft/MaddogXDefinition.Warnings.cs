using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.SimConnect.Maddog;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// What the Maddog X's lights and panels say that a blind pilot would miss: the flight mode annunciator (every change spoken, every
/// change whole in fma.log), the red and amber lamps as they light, the overhead annunciator's messages in words, and the CDU's
/// EXEC and MSG lights. One timer polls them all; the first look after a load is a silent baseline.
/// </summary>
public sealed partial class MaddogXDefinition
{
    internal const string MessagesKey = "MDX_EOAP_MESSAGES";

    /// <summary>Lamps spoken when they light: map or own key, variable, words.</summary>
    internal static readonly (string Var, string Words)[] SpokenLamps =
    {
        ("CM1_masterwarn_adv1", "Master warning"), ("CM1_mastercaut_adv1", "Master caution"), ("CM1_gpws_adv1", "Pull up"),
        ("CM1_belowgs_adv1", "Below glideslope"), ("CM1_stickpush_adv1", "Stick pusher"), ("CM1_wndshr_adv1", "Windshear"),
        ("CM1_cadc_adv1", "Altimeter or air data warning"),
        ("fire_agent1_light1", "Left engine fire"), ("fire_agent2_light1", "Right engine fire"), ("eoap_b_adv7", "APU fire"), ("ovhd_cargo_fire_adv1", "Cargo fire"),
        ("eoap_c_adv6", "Cabin altitude"), ("gear_door_adv1", "Gear door open"), ("CM2_braketemp_adv1", "Brake overheat"),
        ("CM1_autobrake_adv1", "Autobrake disarmed"), ("trp_nomode_adv1", "No thrust rating"), ("art_fired_adv1", "Automatic reserve thrust"),
        ("eedp_l_reverse_adv1", "Left reverser"), ("eedp_r_reverse_adv1", "Right reverser"),
        ("CM1_FMS_msg_adv1", "FMS message"), ("CM1_FMS_exec_adv1", "FMS change waiting for EXEC"),
    };

    private static string LampKey(string var) => "MDX_LAMP_" + var;
    private static readonly Dictionary<string, string> LampWordsByKey =
        SpokenLamps.ToDictionary(l => LampKey(l.Var), l => l.Words).Concat(MaddogFma.Lamps.ToDictionary(l => LampKey(l.Key), l => l.Value)).ToDictionary(k => k.Key, k => k.Value);

    private static readonly TimeSpan LampRepeat = TimeSpan.FromSeconds(10);
    private static readonly LogChannel FmaLog = Log.Channel("fma");

    private readonly Dictionary<string, bool> _lampLit = new();
    private readonly Dictionary<string, DateTime> _lampSeen = new();
    private readonly MaddogMemory _memory = new();
    private System.Windows.Forms.Timer? _watch;
    private ScreenReaderAnnouncer? _announcer;
    private SimConnectManager? _sim;
    private int[]? _fma, _fmaPending;
    private volatile bool _readingMessages;
    private IReadOnlyList<MaddogMessage>? _messages;
    private HashSet<int>? _activeMessages;
    private int _ticks;

    private void AddWarningVariables(Dictionary<string, SimVarDefinition> vars)
    {
        foreach (var (key, words) in LampWordsByKey)
            vars[key] = Watched(key["MDX_LAMP_".Length..], words, new(LampWords));
        // the message list: a Ctrl+M row for the call-outs, and the panel's line (its text is ours)
        vars[MessagesKey] = new SimVarDefinition
        {
            Name = "MSFSBA_MDX_EOAP", DisplayName = "Overhead annunciator messages", Type = SimVarType.LVar,
            UpdateFrequency = UpdateFrequency.Continuous, IsAnnounced = true, ExcludeFromBatch = true,
        };
    }

    private static bool Muted(string key) => Settings.SettingsManager.Current.MaddogDisabledMonitorVariablesSet.Contains(key);

    private void StartWatch()
    {
        StopWatch();
        _watch = new System.Windows.Forms.Timer { Interval = 500 };
        _watch.Tick += (_, _) =>
        {
            try { PollFma(); PollRating(); PollAdvisories(); ReportLightsTest(); if (++_ticks % 3 == 0) PollMessages(); }
            catch (Exception ex) { Log.Warn("maddog", "watch: " + ex.Message); }
        };
        _watch.Start();
    }

    private void StopWatch()
    {
        _watch?.Dispose();
        _watch = null;
    }

    // The annunciator lights test lights everything at once: one line instead of "Pull up", "APU fire" and fourteen more.
    internal const int LightsTestCommand = 69863;
    private DateTime _lightsTestUntil;
    private int _testLit;
    private volatile bool _lightsTestDone;

    private void ReportLightsTest()
    {
        if (!_lightsTestDone) return;
        _lightsTestDone = false;
        _announcer?.Announce(_testLit > 0 ? $"Lights test: {_testLit} warning lights lit" : "Lights test: no warning light lit");
    }

    private void NoteLightsTest(string rpn)
    {
        if (rpn == MaddogRpn.Set(LightsTestCommand, 1)) { _testLit = 0; _lightsTestUntil = DateTime.UtcNow.AddSeconds(12); }
        else if (rpn == MaddogRpn.Set(LightsTestCommand, 0))
        {
            _lightsTestUntil = DateTime.UtcNow.AddSeconds(2.5);
            _lightsTestDone = true;   // spoken by the watch timer: a write may be finishing off the UI thread
        }
    }

    private void ResetWarnings()
    {
        _lampLit.Clear(); _lampSeen.Clear();
        _fma = _fmaPending = _fmaAnnounced = null;
        _fmaHeld = false;
        _fmaSaid.Clear();
        _activeMessages = null;
    }

    /// <summary>True when the update was a warning lamp (spoken here as it lights, never as it goes out).</summary>
    private bool ProcessLamp(string key, double value, ScreenReaderAnnouncer announcer)
    {
        if (!LampWordsByKey.TryGetValue(key, out var words)) return false;
        bool lit = value > 0.5;
        bool known = _lampLit.TryGetValue(key, out bool was);
        _lampLit[key] = lit;
        var now = DateTime.UtcNow;
        bool flashing = _lampSeen.TryGetValue(key, out var last) && now - last < LampRepeat;
        if (lit || was) _lampSeen[key] = now;
        // a flashing lamp (the disconnect light until it is pressed) is one call: it speaks again only after 10 s dark
        if (!known || !lit || was || flashing) return true;
        if (now < _lightsTestUntil) { _testLit++; return true; }
        FmaLog.Info($"maddog lamp: {words}");
        if (!announcer.Suppressed && !Muted(key)) announcer.Announce(words);
        return true;
    }

    // ---------------- flight mode annunciator ----------------

    private static readonly (string Key, IReadOnlyDictionary<int, string> Words, string Window)[] FmaWindows =
    {
        (FmaThrust, MaddogFma.Thrust, "throttle"), (FmaArmRoll, MaddogFma.ArmedRoll, "armed"), (FmaArmPitch, MaddogFma.ArmedPitch, "armed altitude"),
        (FmaRoll, MaddogFma.Roll, "roll"), (FmaPitch, MaddogFma.Pitch, "pitch"),
    };

    private void PollFma()
    {
        if (_sim is not { } sim) return;
        var now = new int[FmaWindows.Length];
        for (int i = 0; i < now.Length; i++)
        {
            if (sim.GetCachedVariableValue(FmaWindows[i].Key) is not double v) return;
            now[i] = (int)Math.Round(v);
        }
        if (_fma is { } spoken && spoken.SequenceEqual(now)) { _fmaPending = null; SpeakSettledFma(); return; }
        // two agreeing looks: the windows change one after another
        if (_fmaPending == null || !_fmaPending.SequenceEqual(now)) { _fmaPending = now; return; }
        var was = _fma;
        _fma = now;
        _fmaPending = null;
        _fmaChangedAt = DateTime.UtcNow;
        FmaLog.Info("maddog " + string.Join(" | ", FmaWindows.Select((w, i) => $"{w.Window}={MaddogFma.Word(w.Words, now[i])} ({now[i]})")));
        if (was == null || _announcer is not { } a || a.Suppressed || Muted(FmaRow)) { _fmaAnnounced = now; _fmaHeld = false; return; }
        var parts = FmaChange(_fmaAnnounced ?? was, now);
        if (parts.Count == 0) { _fmaAnnounced = now; return; }
        string words = string.Join(", ", parts);
        var t = DateTime.UtcNow;
        _fmaSaid.RemoveAll(x => t - x.At > FmaRepeatWindow);
        // a mode swapping back and forth (Speed low and Vertical speed every second, Daniel 2026-12-21): each is said twice at
        // most, then nothing until the windows have been still for 5 s, when what they settled on is said once
        if (_fmaSaid.Count(x => x.Words == words) >= 2) { _fmaHeld = true; FmaLog.Info("maddog held (repeating): " + words); return; }
        _fmaSaid.Add((t, words));
        _fmaAnnounced = now;
        _fmaHeld = false;
        a.Announce(words);
    }

    private static readonly TimeSpan FmaRepeatWindow = TimeSpan.FromSeconds(15), FmaSettle = TimeSpan.FromSeconds(5);
    private readonly List<(DateTime At, string Words)> _fmaSaid = new();
    private int[]? _fmaAnnounced;
    private bool _fmaHeld;
    private DateTime _fmaChangedAt;

    private void SpeakSettledFma()
    {
        if (!_fmaHeld || DateTime.UtcNow - _fmaChangedAt < FmaSettle || _fma is not { } now || _fmaAnnounced is not { } said) return;
        _fmaHeld = false;
        _fmaSaid.Clear();
        _fmaAnnounced = now;
        var parts = FmaChange(said, now);
        if (parts.Count == 0 || _announcer is not { Suppressed: false } a || Muted(FmaRow)) return;
        FmaLog.Info("maddog settled: " + string.Join(", ", parts));
        a.Announce(string.Join(", ", parts));
    }

    /// <summary>What changed, in the order a pilot reads it: thrust, roll, pitch, then what is armed. A window going blank is
    /// silent except for an altitude that is no longer armed.</summary>
    internal static List<string> FmaChange(int[] was, int[] now)
    {
        var parts = new List<string>();
        foreach (int i in new[] { 0, 3, 4, 1, 2 })
        {
            if (was[i] == now[i]) continue;
            string word = MaddogFma.Word(FmaWindows[i].Words, now[i]);
            if (i == 2)
            {
                bool armed = now[i] is 5 or 6, wasArmed = was[i] is 5 or 6;
                if (armed && !wasArmed) parts.Add("Altitude armed");
                // capturing an altitude clears the armed window by itself; any other clearing means it will not be captured
                else if (wasArmed && !armed && now[4] is not (2 or 3)) parts.Add("Altitude not armed");
                continue;
            }
            if (word.Length == 0) continue;
            parts.Add(i == 1 ? word + " armed" : word);
        }
        return parts;
    }

    internal string ComposeFma(SimConnectManager sim)
    {
        var parts = new List<string>();
        string W(int i) => MaddogFma.Word(FmaWindows[i].Words, sim.GetCachedVariableValue(FmaWindows[i].Key));
        parts.Add(On(sim, ApOn) ? "Autopilot on" : "Autopilot off");
        parts.Add(On(sim, AtOn) ? "autothrottle on" : "autothrottle off");
        if (W(0) is { Length: > 0 } t) parts.Add("thrust " + t);
        if (W(3) is { Length: > 0 } r) parts.Add("roll " + r);
        if (W(4) is { Length: > 0 } p) parts.Add("pitch " + p);
        if (W(1) is { Length: > 0 } ar) parts.Add(ar + " armed");
        if (W(2) is { Length: > 0 } ap) parts.Add(ap + " armed");
        foreach (var (var, word) in MaddogFma.Lamps) if (On(sim, LampKey(var))) parts.Add(word + " light");
        return string.Join(", ", parts);
    }

    // ---------------- overhead annunciator messages ----------------

    private void PollMessages()
    {
        if (_readingMessages) return;
        _readingMessages = true;
        var ui = SynchronizationContext.Current;
        _ = Task.Run(() =>
        {
            IReadOnlyList<MaddogMessage>? list = null;
            try { list = _memory.ReadMessages(); }
            catch (Exception ex) { Log.Debug("maddog", "annunciator read: " + ex.Message); }
            void Done(object? _) { _readingMessages = false; TakeMessages(list); }
            if (ui != null) ui.Post(Done, null); else Done(null);
        });
    }

    private void TakeMessages(IReadOnlyList<MaddogMessage>? list)
    {
        _messages = list;
        if (list == null || _watch == null) return;
        var active = list.Where(m => m.Active).Select(m => m.Id).ToHashSet();
        var before = _activeMessages;
        _activeMessages = active;
        if (before == null) return;
        var fresh = list.Where(m => m.Active && !before.Contains(m.Id)).Select(m => SpeakMessage(m.Text)).ToList();
        if (fresh.Count == 0) return;
        Log.Info("maddog", "annunciator: " + string.Join("; ", fresh));
        if (_announcer is { Suppressed: false } a && !Muted(MessagesKey))
            a.Announce(fresh.Count <= 4 ? string.Join(", ", fresh) : $"{string.Join(", ", fresh.Take(3))} and {fresh.Count - 3} more overhead messages");
    }

    /// <summary>The aircraft's capitals, with its short forms said in full.</summary>
    internal static string SpeakMessage(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w switch
        {
            "L" => "left", "R" => "right", "PRESS" => "pressure", "TEMP" => "temperature", "QTY" => "quantity", "GEN" => "generator", "HYD" => "hydraulic",
            "ENG" => "engine", "PNEU" => "pneumatic", "FWD" => "forward", "CTR" => "center", "INOP" => "inoperative", "DISCH" => "discharge", "XFEED" => "crossfeed",
            "EMER" => "emergency", "PWR" => "power", "AUX" => "auxiliary", "COMPT" => "compartment", "STAB" => "stabilizer", "PROT" => "protection", "EXT" => "external",
            "ENT" => "entrance", "DR" => "door", "STBY" => "standby", "EQUIP" => "equipment", "VLV" => "valve", "SW" => "switch", "SYS" => "system", "TRANS" => "transfer",
            "XFMR" => "transformer", "BATT" => "battery", "CHGR" => "charger", "MACH" => "Mach", "PITOT/STALL" => "pitot and stall",
"&" => "and", "PRES" => "pressure", "LO" => "low", "FLT" => "flight", "CTRL" => "control", "INBD" => "inboard", "OUTBD" => "outboard", "AIRFL" => "airfoil",
            "FIL" => "filter", "DET" => "detector", "ACC" => "accumulator", "IND" => "indicator", "ABNML" => "abnormal", "OP" => "operation", "DAMP" => "damper",
            "OAP" => "overhead annunciator panel",
            "AC" or "DC" or "APU" or "GPWS" or "ART" or "CSD" or "FMS" or "RAT" or "FOD" or "AHRS-3" => w,
            _ => w.ToLowerInvariant(),
        }).ToList();
        string s = string.Join(" ", words);
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }

    internal string ComposeMessages() => _messages is not { } list ? "Not available"
        : list.Where(m => m.Active).Select(m => SpeakMessage(m.Text)).ToList() is { Count: > 0 } active ? string.Join(", ", active) : "No messages";
}
