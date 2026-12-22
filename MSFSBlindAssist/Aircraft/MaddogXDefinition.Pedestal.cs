using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// The Maddog X's levers and wheels that have no single set command: gear, ground spoilers, speedbrake, stabilizer trim and the
/// takeoff condition computer. Each is moved, read back, and reported only when it did not get there (a typed value is
/// always confirmed).
/// </summary>
public sealed partial class MaddogXDefinition
{
    private static readonly (string Lamp, string Name)[] Ratings =
    {
        ("MDX_trp_to_adv1", "Takeoff"), ("MDX_trp_toflx_adv1", "Takeoff flex"), ("MDX_trp_cl_adv1", "Climb"), ("MDX_trp_cr_adv1", "Cruise"),
        ("MDX_trp_mct_adv1", "Maximum continuous"), ("MDX_trp_ga_adv1", "Go around"), ("MDX_trp_eprsel_adv1", "EPR select"),
    };

    /// <summary>The thrust rating lit on the rating panel. VNAV will not engage while it is a takeoff or go-around rating.</summary>
    internal string RatingName(SimConnectManager sim)
    {
        foreach (var (lamp, name) in Ratings)
        {
            if (On(sim, lamp)) return name;
            sim.RequestVariable(lamp, forceUpdate: true);
        }
        return "None";
    }

    /// <summary><see cref="RatingName"/> from fresh reads, so the first press of a key is right before anything is cached.</summary>
    internal async Task<string> RatingNameAsync(SimConnectManager sim)
    {
        var lit = await Task.WhenAll(Ratings.Select(r => sim.ReadFreshAsync(r.Lamp, 1500)));
        int i = Array.FindIndex(lit, v => v > 0.5);
        return i < 0 ? "None" : Ratings[i].Name;
    }

    /// <summary>The gear lever: the simulator's own gear events, which the aircraft follows, then the cockpit lever.</summary>
    internal async Task<bool> GearAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, bool up)
    {
        double want = up ? 1 : 0;
        for (int i = 0; i < 2; i++)
        {
            if (!await SendAsync(sim, i == 0 ? MaddogRpn.KeyEvent(up ? "GEAR_UP" : "GEAR_DOWN") : MaddogRpn.Click("gear:0", MaddogRpn.LeftPress))) break;
            await Task.Delay(1200);
            if (await sim.ReadFreshAsync("MDX_GEAR", 1500) is double v && v > 0.5 == want > 0.5) return true;
        }
        announcer?.AnnounceImmediate(_onGround && up ? "The gear lever did not move. It is locked while the aircraft is on the ground." : "The gear lever did not move.");
        sim.RequestVariable("MDX_GEAR", forceUpdate: true);
        return false;
    }

    internal async Task<bool> SpoilersAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, bool arm)
    {
        const string lever = "MDX_SPOILER_ARM";
        for (int i = 0; i < 3; i++)
        {
            if (await sim.ReadFreshAsync(lever, 1500) is not double v) break;
            if (v > 90 == arm) return true;
            if (i == 2 || !await SendAsync(sim, i == 0 ? MaddogRpn.KeyEvent("SPOILERS_ARM_TOGGLE") : MaddogRpn.Click("pedestal:1", MaddogRpn.RightPress))) break;
            await Task.Delay(900);
        }
        announcer?.AnnounceImmediate($"The ground spoilers did not {(arm ? "arm" : "disarm")}.");
        sim.RequestVariable(lever, forceUpdate: true);
        return false;
    }

    internal async Task SpeedbrakeAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer, double percent)
    {
        // the axis runs -16383 (retracted) to 16383 (full)
        int axis = (int)Math.Round(Math.Clamp(percent, 0, 100) / 100 * 32766) - 16383;
        await SendAsync(sim, MaddogRpn.KeyEvent("AXIS_SPOILER_SET", axis));
        await Task.Delay(1300);
        if (await sim.ReadFreshAsync("MDX_SPDBRK", 1500) is double v && Math.Abs(v - percent) > 8)
            announcer?.AnnounceImmediate($"The speedbrake lever shows {v:0} percent.");
    }

    // ---------------- stabilizer trim ----------------

    internal async Task<double?> TrimToAsync(SimConnectManager sim, double units)
    {
        double? now = await sim.ReadFreshAsync(TrimKey, 1500);
        double step = 0.02;
        for (int round = 0; round < 25 && now is double v && Math.Abs(units - v) > 0.06; round++)
        {
            int n = Math.Clamp((int)(Math.Abs(units - v) / step), 1, 40);
            if (!await SendAsync(sim, Repeat(MaddogRpn.KeyEvent(units > v ? "ELEV_TRIM_UP" : "ELEV_TRIM_DN"), n).ToArray())) break;
            await Task.Delay(400);
            double? after = await sim.ReadFreshAsync(TrimKey, 1500);
            if (after is double a && Math.Abs(a - v) > 0.005) step = Math.Clamp(Math.Abs(a - v) / n, 0.005, 0.5);
            else if (round > 1) return after;
            now = after;
        }
        return now;
    }

    internal async Task<bool> TrimToComputerAsync(SimConnectManager sim, ScreenReaderAnnouncer? announcer)
    {
        if (announcer != null && !CanCalc(sim, announcer, "Trim")) return false;
        double? want = await sim.ReadFreshAsync(TrimToKey, 1500);
        if (want is not double w || w <= 0.05)
        {
            announcer?.AnnounceImmediate("The takeoff computer shows no trim. Set the center of gravity and flap first.");
            return false;
        }
        double? got = await TrimToAsync(sim, w);
        bool ok = got is double g && Math.Abs(g - w) <= 0.15;
        announcer?.AnnounceImmediate(got is not double d ? "The trim did not report back."
            : ok ? $"Stabilizer trim {F2(d)}, takeoff computer {F2(w)}" : $"Stabilizer trim stopped at {F2(d)}, the takeoff computer shows {F2(w)}");
        return ok;
    }

    // ---------------- takeoff condition computer ----------------

    /// <summary>Turns a takeoff computer wheel until its window shows the value, ONE notch at a time, read back after each.
    /// The wheels speed up when notches come close together: a burst sent at the knob pace (90 ms) ran the flap wheel from 24
    /// straight past 15 to 1.3 and then to 20.6 (SP1, 2026-12-21), and the first try stopped at 24. A notch is only sent once
    /// <see cref="ComputerNotchGapMs"/> has passed since the last, the pace at which a notch is the small, slow one; the walk
    /// stops on the value, or on the closest the wheel gets when the next notch would land farther away.</summary>
    internal async Task<double?> ComputerWheelAsync(SimConnectManager sim, string key, string spot, double want)
    {
        if (await sim.ReadFreshAsync(key, 1500) is not double v) return null;
        bool flip = false;
        int still = 0;
        for (int notch = 0; notch < ComputerMaxNotches && Math.Abs(want - v) > 0.1; notch++)
        {
            bool up = (want > v) ^ flip;
            if (!await SendAsync(sim, MaddogRpn.Click(spot, up ? MaddogRpn.WheelUp : MaddogRpn.WheelDown))) break;
            await Task.Delay(ComputerNotchGapMs);
            if (await sim.ReadFreshAsync(key, 1500) is not double a) break;
            if (Math.Abs(a - v) < 0.001)
            {
                if (++still >= 3) break;                    // at an end stop, or the wheel does not answer
                continue;
            }
            still = 0;
            if (a > v != want > v)
            {
                if (notch == 0 && !flip) { flip = true; v = a; continue; }   // first notch went the wrong way: this wheel turns the other way
                break;
            }
            if (want > v != want > a)                       // passed the value: keep whichever side is closer
            {
                if (Math.Abs(want - a) > Math.Abs(want - v))
                {
                    await SendAsync(sim, MaddogRpn.Click(spot, up ? MaddogRpn.WheelDown : MaddogRpn.WheelUp));
                    await Task.Delay(ComputerNotchGapMs);
                    return await sim.ReadFreshAsync(key, 1500) ?? a;
                }
                return a;
            }
            v = a;
        }
        return await sim.ReadFreshAsync(key, 1500) ?? v;
    }

    /// <summary>Time between two takeoff computer notches; slower than the altimeter knobs' slow pace (about 220 ms).</summary>
    internal const int ComputerNotchGapMs = 280;
    private const int ComputerMaxNotches = 120;

    // ---------------- flap lever and dial-a-flap (MaddogFlaps) ----------------

    /// <summary>Dials the flap takeoff selector (0 stows it) and reads it back: null when it stands there, else what to tell the pilot.
    /// Its value needs more than the 127 the calculator channel carries, so it goes out as the numbered simulator event. With the lever
    /// past slats-only a new angle would renumber the stop it stands in and move the flaps, so that is refused. UI thread.</summary>
    internal async Task<string?> DialFlapAsync(SimConnectManager sim, int degrees)
    {
        const string silent = "The flap takeoff selector did not report back.";
        if (await sim.ReadFreshAsync(FlapSelectorKey, 1500) is not double drum || await sim.ReadFreshAsync(MaddogFlaps.LeverKey, 1500) is not double lever) return silent;
        if (Math.Abs(MaddogFlaps.Dialled(drum) - degrees) < 0.05) return null;
        if (MaddogFlaps.DetentOf(lever) > 1) return "Flap takeoff selector not moved: put the flap lever at 0 or up first, or the flaps would move with it.";
        sim.SendEvent("#69997", MaddogFlaps.DialParameter(degrees));
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(300);
            if (await sim.ReadFreshAsync(FlapSelectorKey, 1500) is not double v) return silent;
            if (Math.Abs(MaddogFlaps.Dialled(v) - degrees) < 0.05) return null;
        }
        return "The flap takeoff selector did not move.";
    }

    /// <summary>A pick in a dial-a-flap list: silent when it worked.</summary>
    private void PickDial(SimConnectManager sim, ScreenReaderAnnouncer announcer, int degrees)
    {
        if (!CanCalc(sim, announcer, "Flap takeoff selector")) return;
        _ = LatestAsync(FlapSelectorKey, async dropped =>
        {
            if (await DialFlapAsync(sim, degrees) is { } problem && !dropped()) announcer.AnnounceImmediate(problem);
        }, () => sim.RequestVariable(FlapSelectorKey, forceUpdate: true));
    }

    /// <summary>The flap lever to a detent (<see cref="MaddogFlaps"/>), read back: null when it stands there, else what to tell the pilot.</summary>
    internal async Task<string?> FlapLeverAsync(SimConnectManager sim, int detent)
    {
        const string silent = "The flap lever did not report back.";
        if (await sim.ReadFreshAsync(FlapSelectorKey, 1500) is not double drum || await sim.ReadFreshAsync(MaddogFlaps.LeverKey, 1500) is not double lever) return silent;
        double dial = MaddogFlaps.Dialled(drum);
        if (MaddogFlaps.Stop(detent, dial) is not int stop) return "No takeoff flap angle is dialled. Set the flap takeoff selector first.";
        double want = MaddogFlaps.LeverAt(detent, dial);
        bool There() => Math.Abs(lever - want) < 0.4;
        if (There()) return null;
        if (!await SendAsync(sim, MaddogRpn.Set(70002, stop))) return silent;
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(300);
            if (await sim.ReadFreshAsync(MaddogFlaps.LeverKey, 1500) is not double v) return silent;
            lever = v;
            if (There()) return null;
        }
        return $"The flap lever did not move, still {MaddogFlaps.Words(lever).ToLowerInvariant()}.";
    }

    private async Task PickFlapAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, int detent, Func<bool> dropped)
    {
        if (await FlapLeverAsync(sim, detent) is { } problem && !dropped()) announcer.AnnounceImmediate(problem);
    }

    internal void ShowComputerWindow(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        MaddogFieldsWindow.Field Wheel(string label, string said, string key, string spot, double lo, double hi) => new(label,
            () => sim.GetCachedVariableValue(key) is double v ? F2(v) : "",
            text =>
            {
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double want) || want < lo || want > hi)
                { announcer.AnnounceImmediate($"Enter {lo:0} to {hi:0}."); return; }
                if (CanCalc(sim, announcer, "Takeoff computer")) _ = Go();
                async Task Go()
                {
                    double? got = await ComputerWheelAsync(sim, key, spot, want);
                    double? trim = await sim.ReadFreshAsync(TrimToKey, 1500);
                    announcer.AnnounceImmediate(got is double g ? $"{said} {F2(g)}. Takeoff trim {F2(trim ?? 0)}" : "The takeoff computer did not report back.");
                }
            });
        ShowFieldWindow(sim, ref _computerWindow, "Takeoff Computer", new[]
        {
            Wheel("&Center of gravity, percent", "Center of gravity", CgToKey, "pedestal:15", 0, 35),
            Wheel("&Flap setting", "Flap", FlapToKey, "pedestal:16", 0, 24),
            new MaddogFieldsWindow.Field("Flap takeoff se&lector, degrees, 0 for none",
                () => sim.GetCachedVariableValue(FlapSelectorKey) is double v ? $"{MaddogFlaps.Dialled(v):0}" : "",
                text =>
                {
                    if (!int.TryParse(text, out int d) || !MaddogFlaps.DialChoices.ContainsKey(d)) { announcer.AnnounceImmediate("Enter 0 to 13, or 15 to 24."); return; }
                    if (CanCalc(sim, announcer, "Flap selector")) _ = Go();
                    async Task Go() => announcer.AnnounceImmediate(await DialFlapAsync(sim, d) ?? $"Flap takeoff selector {MaddogFlaps.DialChoices[d].ToLowerInvariant()}");
                }),
        }, "&Set stabilizer trim from the computer", () => _ = TrimToComputerAsync(sim, announcer), new[] { CgToKey, FlapToKey, TrimToKey, TrimKey, FlapSelectorKey });
    }
}
