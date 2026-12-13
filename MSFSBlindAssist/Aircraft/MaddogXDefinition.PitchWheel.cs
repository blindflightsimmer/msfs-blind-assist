using System.Globalization;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>The pitch control wheel (ANU and AND). It works the value of the pitch mode that is flying: a vertical speed, the speed the
/// autopilot's pitch holds in IAS or MACH (nose up is slower), or the attitude in turbulence mode. In every other mode it is left alone.</summary>
public sealed partial class MaddogXDefinition
{
    internal const string WheelUpKey = "MDX_WHEEL_UP", WheelDownKey = "MDX_WHEEL_DN", WheelSpeedKey = "MDX_WHEEL_SPD";

    /// <summary>What one notch works in a pitch mode: the window, the command, and whether nose up raises the value. Null where the wheel does nothing.</summary>
    internal static (string Window, int Inc, int Dec, bool UpRaises)? Wheel(int pitchMode) => pitchMode switch
    {
        1 => (VsWindow, 70122, 70128, true),
        4 or 5 => (PitchSpeed, 70123, 70129, false),
        6 => (PitchAngle, 70122, 70128, true),
        _ => null,
    };

    internal static string WheelWords(int pitchMode, double v) => pitchMode switch
    {
        1 => $"Vertical speed {v:0}",
        4 => $"Pitch speed {v:0} knots",
        5 => $"Pitch Mach {F2(PitchMach(v))}",
        _ => $"Pitch {v.ToString("0.#", CultureInfo.InvariantCulture)} degrees",
    };

    private static double PitchMach(double v) => v > 10 ? v / 1000 : v;

    private static int PitchMode(SimConnectManager sim) => (int)(sim.GetCachedVariableValue(FmaPitch) ?? 0);

    internal void TurnPitchWheel(SimConnectManager sim, ScreenReaderAnnouncer announcer, bool noseUp)
    {
        if (!CanCalc(sim, announcer, "Pitch wheel")) return;
        int mode = PitchMode(sim);
        if (Wheel(mode) is not { } w)
        {
            announcer.AnnounceImmediate($"The pitch wheel does nothing in {Pitch(sim)}. Choose VERT SPD or IAS MACH first.");
            return;
        }
        _ = Go();
        async Task Go()
        {
            double? before = await sim.ReadFreshAsync(w.Window, 1200);
            if (!await SendAsync(sim, MaddogRpn.Set(noseUp == w.UpRaises ? w.Inc : w.Dec, 0))) return;
            await Task.Delay(300);
            double? now = await sim.ReadFreshAsync(w.Window, 1200);
            announcer.AnnounceImmediate(now is not double v ? "The pitch wheel did not report back."
                : v == before ? $"The pitch wheel did not move. {WheelWords(mode, v)}" : WheelWords(mode, v));
        }
    }

    /// <summary>Walks a window by single default steps: the first one shows how far and which way a step goes, the rest follow from it.</summary>
    internal static async Task<double?> StepByNotchAsync(Func<Task<double?>> read, Func<bool, int, Task<bool>> turn, double target, double tolerance)
    {
        double? now = await read();
        double step = 0;
        bool flip = false;
        for (int round = 0, stuck = 0; round < 8 && stuck < 2 && now is double v && Math.Abs(target - v) > tolerance; round++)
        {
            double away = Math.Abs(target - v);
            int n = step > 0 ? Math.Clamp((int)Math.Round(away / step), 0, 60) : 1;
            if (n == 0) break;                      // no step lands closer
            if (!await turn((target > v) ^ flip, n)) break;
            now = await read();
            if (now is not double got) break;
            double moved = Math.Abs(got - v);
            if (moved < 1e-6) { stuck++; continue; }
            stuck = 0;
            if (Math.Abs(got - target) > away && Math.Sign(got - v) != Math.Sign(target - v)) flip = !flip;
            step = moved / n;
        }
        return now;
    }

    internal void ShowPitchSpeedDialog(SimConnectManager sim, ScreenReaderAnnouncer announcer, Form? parent)
    {
        if (parent == null) return;
        var toggles = new List<ToggleButtonDef>
        {
            WheelButton(sim, announcer, true), WheelButton(sim, announcer, false),
            Button(sim, announcer, "&IAS MACH", "MDX_IASMACH", () => Pitch(sim)), Button(sim, announcer, "VERT &SPD", "MDX_VERTSPD", () => Pitch(sim)),
        };
        Show(new ValueInputForm("Pitch Wheel Speed", "pitch speed",
            "Knots: 100-340, or Mach: 0.40-0.84. The nose holds this speed, not the autothrottle. IAS MACH mode is engaged first, which leaves altitude hold", announcer,
            t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && (v is >= 100 and <= 340 or >= 0.4 and <= 0.84)
                ? (true, "") : (false, "Enter knots from 100 to 340, or Mach from 0.40 to 0.84"),
            toggles,
            t =>
            {
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double want) || !CanCalc(sim, announcer, "Pitch speed")) return;
                _ = SetPitchSpeedAsync(sim, announcer, want);
            }), parent);
    }

    private async Task SetPitchSpeedAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer, double want)
    {
        int mode = want < 10 ? 5 : 4;
        // the button engages IAS or MACH by height, and a second press changes to the other
        for (int press = 0; press < 3 && (int)(await sim.ReadFreshAsync(FmaPitch, 2500) ?? 0) != mode; press++)
        {
            await SendAsync(sim, MaddogRpn.Set(69677, 1));
            await Task.Delay(700);
        }
        if ((int)(await sim.ReadFreshAsync(FmaPitch, 2500) ?? 0) != mode)
        {
            announcer.AnnounceImmediate($"{(mode == 5 ? "Mach" : "IAS")} mode did not engage. The pitch mode is {Pitch(sim)}.");
            return;
        }
        var w = Wheel(mode)!.Value;
        double? got = await StepByNotchAsync(
            async () => await sim.ReadFreshAsync(w.Window, 1200) is double v ? mode == 5 ? PitchMach(v) : v : null,
            async (up, n) =>
            {
                bool sent = await SendAsync(sim, Repeat(MaddogRpn.Set(up ? w.Inc : w.Dec, 0), n).ToArray());
                await Task.Delay(400);
                return sent;
            }, want, mode == 5 ? 0.0049 : 0.5);
        Confirm(announcer, got, want, mode == 5 ? 0.0051 : 0.5, v => WheelWords(mode, v));
    }

    private ToggleButtonDef WheelButton(SimConnectManager sim, ScreenReaderAnnouncer announcer, bool up) =>
        new(up ? "Pitch wheel nose &up" : "Pitch wheel nose &down", () => "", () => TurnPitchWheel(sim, announcer, up)) { SuppressStateAnnounce = () => true };
}
