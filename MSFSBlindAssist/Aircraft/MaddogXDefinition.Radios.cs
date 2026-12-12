using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// Radios (Ctrl+N and the Radios panel): both NAV receivers with their courses, both ADFs, both COMs and the transponder code.
/// AUTOLAND wants BOTH navigation receivers on the same ILS with the same course, so the first field sets the pair. All
/// measured live 2026-12-12: COM and transponder take the stock set events; NAV follows only the stock step events, so it is
/// stepped against the aircraft's own frequency; ADF turns by its knobs.
/// </summary>
public sealed partial class MaddogXDefinition
{
    internal const string Nav1Key = "MDX_NAV1", Nav2Key = "MDX_NAV2", Crs1Key = "MDX_CRS1", Crs2Key = "MDX_CRS2", Adf1Key = "MDX_ADF1", Adf2Key = "MDX_ADF2",
        Com1Key = "MDX_COM1", Com1StbyKey = "MDX_COM1S", Com2Key = "MDX_COM2", Com2StbyKey = "MDX_COM2S", SquawkKey = "MDX_SQUAWK";

    private static readonly string[] RadioKeys = { Nav1Key, Crs1Key, Nav2Key, Crs2Key, Adf1Key, Adf2Key, Com1Key, Com1StbyKey, Com2Key, Com2StbyKey, SquawkKey };

    private void AddRadioVariables(Dictionary<string, SimVarDefinition> vars)
    {
        vars[Nav1Key] = Fresh("md_ipc_nav1_freq_mhz", "NAV 1 frequency"); vars[Crs1Key] = Fresh("md_ipc_nav1_course", "NAV 1 course");
        vars[Nav2Key] = Fresh("md_ipc_nav2_freq_mhz", "NAV 2 frequency"); vars[Crs2Key] = Fresh("md_ipc_nav2_course", "NAV 2 course");
        vars[Adf1Key] = Fresh("md_ipc_adf1_active_freq_khz", "ADF 1 frequency"); vars[Adf2Key] = Fresh("md_ipc_adf2_active_freq_khz", "ADF 2 frequency");
        vars[Com1Key] = Fresh("md_ipc_com1_active_freq_mhz", "COM 1 active"); vars[Com1StbyKey] = Fresh("md_ipc_com1_stby_freq_mhz", "COM 1 standby");
        vars[Com2Key] = Fresh("md_ipc_com2_active_freq_mhz", "COM 2 active"); vars[Com2StbyKey] = Fresh("md_ipc_com2_stby_freq_mhz", "COM 2 standby");
        vars[SquawkKey] = Fresh("TRANSPONDER CODE:1", "Transponder code", SimVarType.SimVar);
    }

    internal static string? DescribeRadio(string key, double v) => key switch
    {
        Nav1Key or Nav2Key => $"{v.ToString("0.00", CultureInfo.InvariantCulture)} megahertz",
        Com1Key or Com1StbyKey or Com2Key or Com2StbyKey => $"{v.ToString("0.000", CultureInfo.InvariantCulture)} megahertz",
        Crs1Key or Crs2Key => $"{v:000}",
        Adf1Key or Adf2Key => $"{v.ToString("0.0", CultureInfo.InvariantCulture)} kilohertz",
        SquawkKey => $"{v:0000}",
        _ => null,
    };

    /// <summary>Steps a navigation receiver: whole megahertz, then 50 kilohertz.</summary>
    internal async Task<double?> SetNavAsync(SimConnectManager sim, int nav, double mhz)
    {
        string key = nav == 1 ? Nav1Key : Nav2Key;
        double? now = await sim.ReadFreshAsync(key, 1500);
        for (int round = 0; round < 6 && now is double v && Math.Abs(v - mhz) > 0.004; round++)
        {
            int whole = (int)Math.Floor(mhz + 0.001) - (int)Math.Floor(v + 0.001);
            var steps = whole != 0 ? Repeat(MaddogRpn.KeyEvent($"NAV{nav}_RADIO_WHOLE_{(whole > 0 ? "INC" : "DEC")}"), Math.Abs(whole))
                : Repeat(MaddogRpn.KeyEvent($"NAV{nav}_RADIO_FRACT_{(mhz > v ? "INC" : "DEC")}"), Math.Max(1, (int)Math.Round(Math.Abs(mhz - v) / 0.05)));
            if (!await SendAsync(sim, steps.ToArray())) break;
            await Task.Delay(400);
            now = await sim.ReadFreshAsync(key, 1500);
        }
        return now;
    }

    internal async Task<double?> SetCourseAsync(SimConnectManager sim, int nav, int course)
    {
        await SendAsync(sim, MaddogRpn.KeyEvent($"VOR{nav}_SET", course % 360));
        await Task.Delay(500);
        return await sim.ReadFreshAsync(nav == 1 ? Crs1Key : Crs2Key, 1500);
    }

    /// <summary>"110.3/271": a frequency with its course; either may stand alone.</summary>
    internal static (double? Mhz, int? Course)? ParseNav(string text)
    {
        double? mhz = null;
        int? course = null;
        foreach (var part in text.Split(new[] { '/', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v)) return null;
            if (part.Contains('.') || mhz == null && course == null && v is >= 108 and < 118 && text.Contains('/')) { if (v is < 108 or >= 118) return null; mhz = Math.Round(v * 20) / 20; }
            else { if (v is < 0 or > 360) return null; course = (int)v % 360; }
        }
        return mhz == null && course == null ? null : (mhz, course);
    }

    internal async Task SetNavPairAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, int[] navs, double? mhz, int? course)
    {
        var said = new List<string>();
        foreach (int n in navs)
        {
            var parts = new List<string>();
            if (mhz is double f)
            {
                double? got = await SetNavAsync(sim, n, f);
                parts.Add(got is double g ? Math.Abs(g - f) < 0.004 ? F2(g) : $"frequency shows {F2(g)}, not {F2(f)}" : "no frequency read-back");
            }
            if (course is int c)
            {
                double? got = await SetCourseAsync(sim, n, c);
                parts.Add(got is double g ? (int)Math.Round(g) % 360 == c ? $"course {g:000}" : $"course shows {g:000}, not {c:000}" : "no course read-back");
            }
            said.Add($"NAV {n} {string.Join(", ", parts)}");
        }
        announcer?.AnnounceImmediate(string.Join(". ", said));
    }

    private async Task SetAdfAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, int adf, double khz)
    {
        string key = adf == 1 ? Adf1Key : Adf2Key;
        int spot = adf == 1 ? 24 : 29;
        double? now = await sim.ReadFreshAsync(key, 1500);
        bool flip = false;
        for (int round = 0; round < 12 && now is double v && Math.Abs(v - khz) > 0.06; round++)
        {
            double d = Math.Abs(khz - v);
            var (offset, size) = d >= 9.99 ? (0, 10.0) : d >= 0.99 ? (1, 1.0) : (2, 0.1);
            bool up = (khz > v) ^ flip;
            if (!await SendAsync(sim, Repeat(MaddogRpn.Click($"radio:{spot + offset}", up ? MaddogRpn.WheelUp : MaddogRpn.WheelDown), (int)(d / size + 0.01)).ToArray())) break;
            await Task.Delay(350);
            double? after = await sim.ReadFreshAsync(key, 1500);
            if (after is double a && Math.Abs(a - khz) > d + 0.01) flip = !flip;
            now = after;
        }
        announcer.AnnounceImmediate(now is double g ? $"ADF {adf} {DescribeRadio(key, g)}" : $"ADF {adf} did not report back.");
    }

    private async Task SetComAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, int com, double mhz)
    {
        await SendAsync(sim, MaddogRpn.KeyEvent(com == 1 ? "COM_STBY_RADIO_SET_HZ" : "COM2_STBY_RADIO_SET_HZ", (long)Math.Round(mhz * 1000) * 1000));
        await Task.Delay(700);
        await Speak(sim, announcer, com == 1 ? Com1StbyKey : Com2StbyKey, v => $"COM {com} standby {v.ToString("0.000", CultureInfo.InvariantCulture)}");
    }

    private async Task SwapComAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, int com)
    {
        await SendAsync(sim, MaddogRpn.KeyEvent($"COM{com}_RADIO_SWAP"));
        await Task.Delay(700);
        await Speak(sim, announcer, com == 1 ? Com1Key : Com2Key, v => $"COM {com} active {v.ToString("0.000", CultureInfo.InvariantCulture)}");
    }

    internal async Task SetSquawkAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, string code)
    {
        await SendAsync(sim, MaddogRpn.KeyEvent("XPNDR_SET", Convert.ToInt32(code, 16)));
        await Task.Delay(900);
        if (announcer != null) await Speak(sim, announcer, SquawkKey, v => $"Squawk {v:0000}");
    }

    internal void ShowRadiosWindow(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        string Shown(params string[] keys) => string.Join(", course ", keys.Select(k => sim.GetCachedVariableValue(k) is double v ? DescribeRadio(k, v)!.Split(' ')[0] : "unknown"));
        MaddogFieldsWindow.Field Nav(string label, int[] navs, Func<string> current) => new(label, current, text =>
        {
            if (ParseNav(text) is not { } p) { announcer.AnnounceImmediate("Enter a frequency from 108.00 to 117.95, a course, or both, for example 110.30/271."); return; }
            if (CanCalc(sim, announcer, "Navigation radio")) _ = SetNavPairAsync(sim, announcer, navs, p.Mhz, p.Course);
        });
        MaddogFieldsWindow.Field Freq(string label, double lo, double hi, string key, Action<double> apply) => new(label, () => Shown(key), text =>
        {
            if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) || v < lo || v > hi)
            { announcer.AnnounceImmediate($"Enter {lo.ToString(CultureInfo.InvariantCulture)} to {hi.ToString(CultureInfo.InvariantCulture)}."); return; }
            if (CanCalc(sim, announcer, "Radio")) apply(v);
        });
        MaddogFieldsWindow.Field Com(int com) => new($"COM {com} standby, or S to swap", () => $"standby {Shown(com == 1 ? Com1StbyKey : Com2StbyKey)}, active {Shown(com == 1 ? Com1Key : Com2Key)}", text =>
        {
            if (!CanCalc(sim, announcer, "Radio")) return;
            if (text.Equals("s", StringComparison.OrdinalIgnoreCase)) { _ = SwapComAsync(sim, announcer, com); return; }
            if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) && v is >= 118 and < 137) _ = SetComAsync(sim, announcer, com, v);
            else announcer.AnnounceImmediate("Enter 118.000 to 136.990, or S to swap.");
        });
        ShowFieldWindow(sim, ref _radiosWindow, "Radios", new[]
        {
            Nav("&ILS on both receivers, frequency and course, for autoland", new[] { 1, 2 }, () => $"NAV 1 {Shown(Nav1Key, Crs1Key)}, NAV 2 {Shown(Nav2Key, Crs2Key)}"),
            Nav("NAV &1 frequency and course", new[] { 1 }, () => Shown(Nav1Key, Crs1Key)),
            Nav("NAV &2 frequency and course", new[] { 2 }, () => Shown(Nav2Key, Crs2Key)),
            Freq("&ADF 1", 190, 1799, Adf1Key, v => _ = SetAdfAsync(sim, announcer, 1, v)),
            Freq("ADF 2", 190, 1799, Adf2Key, v => _ = SetAdfAsync(sim, announcer, 2, v)),
            Com(1), Com(2),
            new MaddogFieldsWindow.Field("&Transponder code", () => Shown(SquawkKey), text =>
            {
                if (text.Length != 4 || text.Any(c => c is < '0' or > '7')) { announcer.AnnounceImmediate("Enter four digits from 0 to 7."); return; }
                if (CanCalc(sim, announcer, "Transponder")) _ = SetSquawkAsync(sim, announcer, text);
            }),
        }, "&Read radios", () => announcer.AnnounceImmediate($"NAV 1 {Shown(Nav1Key, Crs1Key)}. NAV 2 {Shown(Nav2Key, Crs2Key)}. ADF 1 {Shown(Adf1Key)}, ADF 2 {Shown(Adf2Key)}. COM 1 {Shown(Com1Key)}, standby {Shown(Com1StbyKey)}. COM 2 {Shown(Com2Key)}, standby {Shown(Com2StbyKey)}. Squawk {Shown(SquawkKey)}"),
            RadioKeys);
    }
}
