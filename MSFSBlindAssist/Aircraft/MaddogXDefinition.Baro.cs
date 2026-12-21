using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// Altimeters, speed bugs and decision height. The captain's and first officer's altimeters are coupled to the captain's
/// knob; the standby altimeter has its own. A notch is 0.005 inHg when the knob is turned slowly and up to 0.035 when it is
/// turned fast (measured live). KOHLSMAN SETTING HG:1 follows the captain's; :2 and :3 are dead at 29.92 (measured), so those
/// two are read from the digits in their own windows.
/// </summary>
public sealed partial class MaddogXDefinition
{
    internal const double Standard = 29.92;

    internal static string DescribeBaro(double hg) =>
        $"{F2(hg)} inches ({hg * 33.8639:0} hectopascals){(Math.Abs(hg - Standard) < 0.005 ? ", standard" : "")}";

    internal static string HgStrip(string key, int digit) => $"{key}_HG{digit}";

    private static void AddAltimeterWindows(Dictionary<string, SimVarDefinition> vars)
    {
        foreach (var (key, window) in new[] { (Baro2Key, "CM2_alt"), (Baro3Key, "stbyalt") })
            for (int i = 1; i <= 4; i++) vars[HgStrip(key, i)] = Silent($"{window}_hg_strip{i}", $"{key} digit {i}");
    }

    /// <summary>The digits of an altimeter's window, last one first; null until all four are read (30 is 3 0, never 0 0).</summary>
    internal static double? ComposeHg(IReadOnlyList<double?> digits) =>
        digits.Any(d => d is null) ? null : digits[3] * 10 + digits[2] + digits[1] / 10 + digits[0] / 100 is double hg and > 20 ? Math.Round(hg, 2) : null;

    /// <summary>The first officer's or standby window from what is already cached.</summary>
    internal static double? WindowHg(SimConnectManager sim, string key) =>
        ComposeHg(Enumerable.Range(1, 4).Select(i => sim.GetCachedVariableValue(HgStrip(key, i))).ToList());

    /// <summary>Any altimeter, read fresh.</summary>
    internal static async Task<double?> ReadHgAsync(SimConnectManager sim, string key) => key == BaroKey ? await sim.ReadFreshAsync(key, 1500)
        : ComposeHg(await Task.WhenAll(Enumerable.Range(1, 4).Select(i => sim.ReadFreshAsync(HgStrip(key, i), 2500))));

    private const double SlowNotch = 0.005, FastNotch = 0.04, SlowBelow = 0.12;

    /// <summary>Turns one altimeter knob until its setting reads the target: quick notches while it is far, short of it, then
    /// slow ones, which never race. Read back after every burst.</summary>
    private async Task<double?> TurnBaroAsync(SimConnectManager sim, string key, string knob, double target)
    {
        double near = key == BaroKey ? 0.003 : 0.006;   // a window shows hundredths
        double? now = await ReadHgAsync(sim, key);
        bool flip = false;
        int still = 0;
        for (int round = 0; round < 14 && now is double v && Math.Abs(target - v) > near; round++)
        {
            double far = Math.Abs(target - v);
            string notch = MaddogRpn.Click(knob, (target > v) ^ flip ? MaddogRpn.WheelUp : MaddogRpn.WheelDown);
            bool fast = far > SlowBelow;
            int n = fast ? Math.Clamp((int)(far / FastNotch), 2, 40) : Math.Clamp((int)Math.Round(far / SlowNotch), 1, 24);
            if (fast) { if (!await SendAsync(sim, Repeat(notch, n).ToArray())) break; }
            else
                for (int i = 0; i < n; i++)
                {
                    if (!await SendAsync(sim, notch)) return null;
                    await Task.Delay(130);
                }
            await Task.Delay(350);
            double? after = await ReadHgAsync(sim, key);
            if (after is double a)
            {
                if (Math.Abs(a - v) < 0.002) { if (++still > 2) return a; }
                else { still = 0; if (a > v != target > v && Math.Abs(a - target) > far) flip = !flip; }
            }
            now = after;
        }
        return now;
    }

    internal async Task SetBaroAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, double hg, bool standbyToo)
    {
        double? main = await TurnBaroAsync(sim, BaroKey, "CM1_alt:0", hg);
        // coupled to the captain's knob unless the option is off
        if (await ReadHgAsync(sim, Baro2Key) is double fo && Math.Abs(fo - hg) > 0.015) await TurnBaroAsync(sim, Baro2Key, "CM2_alt:0", hg);
        double? standby = standbyToo ? await TurnBaroAsync(sim, Baro3Key, "stbyalt:0", hg) : null;
        string words = main is not double m ? "The altimeters did not report back"
            : Math.Abs(m - hg) < 0.006 ? $"Altimeters {DescribeBaro(m)}" : $"The altimeters show {DescribeBaro(m)}, not {DescribeBaro(hg)}";
        if (standbyToo && standby is double s && Math.Abs(s - hg) >= 0.011) words += $". Standby shows {DescribeBaro(s)}";
        announcer?.AnnounceImmediate(words);
    }

    /// <summary>The simulator's own altimeter command, which this aircraft follows on all three altimeters.</summary>
    internal void SetLocalPressure(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        if (!CanCalc(sim, announcer, "Altimeters")) return;
        _ = Go();
        async Task Go()
        {
            if (await LocalPressureAsync(sim) is not double hg) { announcer.AnnounceImmediate("The altimeters did not report back"); return; }
            announcer.AnnounceImmediate(await SettleWindowsAsync(sim, hg) ? $"Altimeters {DescribeBaro(hg)}"
                : $"Captain's altimeter {DescribeBaro(hg)}. Check the first officer's and standby altimeters.");
        }
    }

    /// <summary>The simulator's altimeter command; the captain's setting once it has stopped moving, null when unread.</summary>
    internal async Task<double?> LocalPressureAsync(SimConnectManager sim)
    {
        if (!await SendAsync(sim, MaddogRpn.KeyEvent("BAROMETRIC"))) return null;
        double? last = null;
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(i == 0 ? 900 : 400);
            double? v = await sim.ReadFreshAsync(BaroKey, 1500);
            if (v is double a && last is double b && Math.Abs(a - b) < 0.002) return a;
            last = v;
        }
        return last;
    }

    /// <summary>
    /// After the altimeter command: the first officer's and standby windows are read until their digits stop rolling, and a
    /// window still off is turned to <paramref name="hg"/> on its own knob. Read straight after the command, a window can be
    /// caught mid-roll, which failed the First Officer's local-altimeter step once in Daniel's flight (2026-12-21).
    /// </summary>
    internal async Task<bool> SettleWindowsAsync(SimConnectManager sim, double hg)
    {
        bool ok = true;
        foreach (var (key, knob) in new[] { (Baro2Key, "CM2_alt:0"), (Baro3Key, "stbyalt:0") })
        {
            double? v = null;
            for (int i = 0; i < 6; i++)
            {
                v = await ReadHgAsync(sim, key);
                if (v is double d && Math.Abs(d - hg) < 0.015) break;
                await Task.Delay(500);
            }
            if (v is double w && Math.Abs(w - hg) < 0.015) continue;
            ok &= await TurnBaroAsync(sim, key, knob, hg) is double t && Math.Abs(t - hg) < 0.015;
        }
        return ok;
    }

    internal static double? ParseBaro(string text) =>
        !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? null
        : v is >= 28 and <= 31.5 ? Math.Round(v, 2) : v is >= 2800 and <= 3150 ? v / 100 : v is >= 948 and <= 1066 ? Math.Round(v / 33.8639, 2) : null;

    internal void ShowBaroDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form parent)
    {
        string Now() => sim.GetCachedVariableValue(BaroKey) is double v ? F2(v) : "";
        sim.RequestVariable(BaroKey, forceUpdate: true);
        var toggles = new List<ToggleButtonDef>
        {
            new("&Standard, 29.92", Now, () => { if (CanCalc(sim, announcer, "Altimeters")) _ = SetBaroAsync(sim, announcer, Standard, standbyToo: false); }),
            new("&Local pressure (all three)", Now, () => SetLocalPressure(sim, announcer)),
        };
        Show(new ValueInputForm("Altimeter Setting", "altimeter", "hPa (948-1066) or inches (28.00-31.50). Sets all three altimeters", announcer,
            t => ParseBaro(t) is null ? (false, "Enter hectopascals from 948 to 1066, or inches from 28.00 to 31.50") : (true, ""),
            toggles,
            t => { if (ParseBaro(t) is double hg && CanCalc(sim, announcer, "Altimeters")) _ = SetBaroAsync(sim, announcer, hg, standbyToo: true); }), parent);
    }

    private async Task ReadAltimetersAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        double? cap = await ReadHgAsync(sim, BaroKey), fo = WindowHg(sim, Baro2Key), by = WindowHg(sim, Baro3Key);
        if (cap is not double c) { announcer.AnnounceImmediate("Not available"); return; }
        string words = $"Altimeter {DescribeBaro(c)}";
        if (fo is double f && Math.Abs(f - c) > 0.011) words += $", first officer {F2(f)}";
        if (by is double b && Math.Abs(b - c) > 0.011) words += $", standby {F2(b)}";
        announcer.AnnounceImmediate(words);
    }

    // ---------------- speed bugs, take-off speeds, decision height ----------------

    /// <summary>One bug: its own knob notch moves it 2 knots, so an odd speed lands on the even one beside it.</summary>
    internal async Task<double?> SetBugAsync(SimConnectManager sim, int bug, double knots)
    {
        double? now = await sim.ReadFreshAsync(BugKeys[bug], 1500);
        bool flip = false;
        double step = 2;
        for (int round = 0; round < 8 && now is double v && Math.Abs(knots - v) > 1.1; round++)
        {
            int n = Math.Clamp((int)Math.Round(Math.Abs(knots - v) / step), 1, 60);
            bool up = (knots > v) ^ flip;   // the wheel turns DOWN for a higher speed (measured)
            if (!await SendAsync(sim, Repeat(MaddogRpn.Click($"CM1_ASI:{bug + 1}", up ? MaddogRpn.WheelDown : MaddogRpn.WheelUp), n).ToArray())) break;
            await Task.Delay(350);
            double? after = await sim.ReadFreshAsync(BugKeys[bug], 1500);
            if (after is double a && Math.Abs(a - v) > 0.2) { if (a > v != knots > v) flip = !flip; else step = Math.Max(0.5, Math.Abs(a - v) / n); }
            else if (round > 1) return after;
            now = after;
        }
        return now;
    }

    /// <summary>The set command carries 127 feet at most; the knob adds a foot a notch above that (measured: 127 then 3 notches
    /// read DH130).</summary>
    internal Task<bool> SetDecisionHeightAsync(SimConnectManager sim, int feet)
    {
        var list = new List<string> { MaddogRpn.Set(69748, Math.Min(feet, 127)), MaddogRpn.Set(69749, Math.Min(feet, 127)) };
        for (int i = 127; i < feet; i++) { list.Add(MaddogRpn.Click("CM1_efisctrl:0", MaddogRpn.WheelUp)); list.Add(MaddogRpn.Click("CM2_efisctrl:0", MaddogRpn.WheelUp)); }
        return SendAsync(sim, list.ToArray());
    }

    private int _decisionHeight = -1;

    internal void ShowSpeedsWindow(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        MaddogFieldsWindow.Field Number(string label, double lo, double hi, Func<string> current, Func<double, Task> apply) => new(label, current, text =>
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v < lo || v > hi) { announcer.AnnounceImmediate($"Enter {lo:0} to {hi:0}."); return; }
            if (CanCalc(sim, announcer, label.Replace("&", ""))) _ = apply(Math.Round(v));
        });
        string[] uses = { "V1, or the reference speed for landing", "V2, or the approach flap speed", "flap retraction, or flaps 0 slats extended", "slat retraction, or clean" };
        var fields = new List<MaddogFieldsWindow.Field>();
        for (int i = 0; i < 4; i++)
        {
            int bug = i;
            fields.Add(Number($"Speed bug &{bug + 1}, {uses[bug]}", 60, 340, () => sim.GetCachedVariableValue(BugKeys[bug]) is double v && v >= 30 ? $"{v:0}" : "not set",
                async v => announcer.AnnounceImmediate(await SetBugAsync(sim, bug, v) is double got ? $"Speed bug {bug + 1}, {got:0}" : "The bug did not report back.")));
        }
        Func<double, Task> Speed(int which) => v =>
        {
            var s = _speeds;
            SetTakeoffSpeeds(which == 0 ? v : s.V1, which == 1 ? v : s.Vr, which == 2 ? v : s.V2);
            announcer.AnnounceImmediate($"{new[] { "V1", "VR", "V2" }[which]} {v:0} for the takeoff call-outs");
            return Task.CompletedTask;
        };
        string S(double v) => v > 0 ? $"{v:0}" : "not set";
        fields.Add(Number("&V1 call-out", 60, 220, () => S(_speeds.V1), Speed(0)));
        fields.Add(Number("V&R call-out", 60, 220, () => S(_speeds.Vr), Speed(1)));
        fields.Add(Number("V2 &call-out", 60, 220, () => S(_speeds.V2), Speed(2)));
        fields.Add(Number("&Decision height, feet", 0, 500, () => _decisionHeight < 0 ? "" : $"{_decisionHeight}", async v =>
        {
            if (await SetDecisionHeightAsync(sim, (int)v)) { _decisionHeight = (int)v; announcer.AnnounceImmediate($"Decision height {v:0} feet, both sides"); }
        }));
        ShowFieldWindow(sim, ref _speedsWindow, "Speeds and Decision Height", fields, "&Read speeds", () =>
            announcer.AnnounceImmediate("Bugs " + string.Join(", ", BugKeys.Select(k => sim.GetCachedVariableValue(k) is double v && v >= 30 ? $"{v:0}" : "not set"))
                + $". V1 {S(_speeds.V1)}, VR {S(_speeds.Vr)}, V2 {S(_speeds.V2)}"), BugKeys);
    }

    // ---------------- the shared typed-field windows ----------------

    private MaddogFieldsWindow? _speedsWindow, _radiosWindow, _computerWindow;

    /// <summary>The shared typed-field window with its own title and button. <paramref name="keys"/> are read fresh when it
    /// opens and every two seconds while it is up, because its fields name the value now set.</summary>
    private void ShowFieldWindow(SimConnectManager sim, ref MaddogFieldsWindow? slot, string title, IEnumerable<MaddogFieldsWindow.Field> fields, string button, Action onButton, IEnumerable<string> keys)
    {
        if (slot is not { IsDisposed: false })
        {
            var all = keys.ToArray();
            void Read() { foreach (var k in all) sim.RequestVariable(k, forceUpdate: true); }
            var w = new MaddogFieldsWindow("Maddog", fields, onButton, Read, title, button);
            var timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += (_, _) => { if (w.Visible) Read(); };
            timer.Start();
            w.Disposed += (_, _) => timer.Dispose();
            slot = w;
        }
        slot.ShowForm();
    }

    private void CloseFieldWindows()
    {
        foreach (var w in new[] { _speedsWindow, _radiosWindow, _computerWindow }) w?.Dispose();
        _speedsWindow = _radiosWindow = _computerWindow = null;
    }
}
