using System;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

/// <summary>One look at the starting engine. Fuel flow in pounds an hour, EGT in celsius, oil in psi.</summary>
public readonly record struct MaddogStartSample(double N1, double N2, double Egt, double FuelFlow, double OilPsi, double Starter);

public enum MaddogStartAct { Wait, FuelOn, StarterOff, Done, Abort }

/// <summary>
/// The JT8D ground start from Leonardo's normal procedures, chapter 2 (pages 30-32), as a law fed one sample at a
/// time: fuel on at maximum motoring and never below 20 percent N2, starter off at 40 percent, and the manual's own
/// abort cases. It decides; <see cref="MaddogActionExecutor"/> moves the switches.
/// </summary>
public sealed class MaddogStartLaw
{
    public const double FuelOnN2 = 20, StarterOffN2 = 40, IdleN2 = 50;
    /// <summary>The book's limits are 475 and 480, but the simulator's temperature, the only one that can be read, runs hotter. On
    /// Service Pack 1 (MD-83, 2026-12-21) a normal start from an engine at 27 degrees peaked at 622 and idled at 595; build 283
    /// (2026-12-12) gave 567 and 538. These are the limits for an engine at <see cref="CoolEngineEgt"/> or below.</summary>
    public const double CoolStartEgtLimit = 680, CoolIdleEgtLimit = 650;
    /// <summary>A warmer engine starts hotter: from 41.5 degrees both engines peaked near 661 and idled at 632, 2.7 more for
    /// each degree above 27. The allowance stops at 60, so leftover heat cannot lift the limits out of reach.</summary>
    public const double CoolEngineEgt = 27, WarmestEngineEgt = 60, RisePerDegree = 2.7;
    public const double MaxResidualEgt = 100, LightOffRise = 30;
    /// <summary>500 kilograms an hour.</summary>
    public const double MaxStartFlowPph = 1102;
    public const double NoRotationSec = 15, NoInstrumentSec = 8, MotoringLimitSec = 90, PlateauSec = 5, MaxMotoringWaitSec = 20, GraceAt20Sec = 8, LightOffSec = 20, StabiliseSec = 120;

    private enum Phase { Motoring, LightingUp, Accelerating, SpinningUp }

    private Phase _phase = Phase.Motoring;
    private double? _begun, _at20, _fuelAt, _unreadSince;
    private double _plateauN2 = double.NaN, _plateauAt, _baseEgt;
    private bool _starterSeen;
    private int _hot, _rich, _starterGone;

    private double WarmEngineRise => RisePerDegree * (Math.Clamp(_baseEgt, CoolEngineEgt, WarmestEngineEgt) - CoolEngineEgt);

    /// <summary>The limits for this start, from the engine's temperature just before the fuel came on.</summary>
    public double StartEgtLimit => CoolStartEgtLimit + WarmEngineRise;
    public double IdleEgtLimit => CoolIdleEgtLimit + WarmEngineRise;

    /// <summary>Fuel is on and the starter is still needed: the start must be finished or aborted, never left.</summary>
    public bool FuelIsOn => _fuelAt != null;

    /// <summary>The next action and the words for it (null: nothing to say).</summary>
    public (MaddogStartAct Act, string? Say) Next(MaddogStartSample s, double now)
    {
        _begun ??= now;
        if (double.IsNaN(s.N2) || double.IsNaN(s.Egt))
        {
            _unreadSince ??= now;
            return now - _unreadSince >= NoInstrumentSec ? Abort("the engine instruments are not readable") : Wait;
        }
        _unreadSince = null;
        if (double.IsNaN(_plateauN2) || Math.Abs(s.N2 - _plateauN2) > 0.5) { _plateauN2 = s.N2; _plateauAt = now; }
        bool steady = now - _plateauAt >= PlateauSec;
        if (s.Starter > 0.5) _starterSeen = true;

        if (_phase == Phase.Motoring) return Motor(s, now, steady);

        // EGT at the start limit, two looks running.
        _hot = s.Egt >= StartEgtLimit ? _hot + 1 : 0;
        if (_hot >= 2) return Abort($"hot start, EGT {s.Egt:0}");
        double sinceFuel = now - _fuelAt!.Value;

        if (_phase is Phase.LightingUp or Phase.Accelerating && s.N2 < StarterOffN2)
        {
            _starterGone = _starterSeen && s.Starter < 0.5 ? _starterGone + 1 : 0;
            if (_starterGone >= 2) return Abort("the start switch let go early");
        }

        switch (_phase)
        {
            case Phase.LightingUp:
                _rich = s.FuelFlow >= MaxStartFlowPph ? _rich + 1 : 0;
                if (_rich >= 2) return Abort($"fuel flow too high, {s.FuelFlow / 2.20462:0} kilograms an hour");
                if (s.Egt >= _baseEgt + LightOffRise) { _phase = Phase.Accelerating; return (MaddogStartAct.Wait, "EGT rising"); }
                return sinceFuel >= LightOffSec ? Abort("no EGT rise within 20 seconds") : Wait;

            case Phase.Accelerating:
                if (s.N2 >= StarterOffN2) { _phase = Phase.SpinningUp; return (MaddogStartAct.StarterOff, "40 percent, starter off"); }
                break;

            case Phase.SpinningUp:
                if (s.N2 >= IdleN2 && steady) return (MaddogStartAct.Done, null);
                break;
        }
        return sinceFuel >= StabiliseSec ? Abort($"not stable within two minutes, N2 {s.N2:0} percent") : Wait;
    }

    private (MaddogStartAct, string?) Motor(MaddogStartSample s, double now, bool steady)
    {
        double since = now - _begun!.Value;
        if (s.N2 < 5) return since >= NoRotationSec ? Abort("no N2 rotation") : Wait;
        if (s.N2 < FuelOnN2)
        {
            _at20 = null;
            return since >= MotoringLimitSec ? Abort($"N2 reached only {s.N2:0} percent") : Wait;
        }
        _at20 ??= now;
        double at20 = now - _at20.Value;
        bool n1 = s.N1 > 0.5, oil = s.OilPsi > 1;
        if (!n1 || !oil) return at20 >= GraceAt20Sec ? Abort(!n1 ? "no N1 rotation" : "no oil pressure") : Wait;
        // Residual heat: motoring cools the engine.
        if (s.Egt >= MaxResidualEgt) return since >= MotoringLimitSec ? Abort($"EGT still {s.Egt:0} after motoring") : Wait;
        if (!steady && at20 < MaxMotoringWaitSec) return Wait;
        _phase = Phase.LightingUp;
        _fuelAt = now;
        _baseEgt = s.Egt;
        return (MaddogStartAct.FuelOn, $"Maximum motoring, N2 {s.N2:0} percent, fuel on");
    }

    private static readonly (MaddogStartAct, string?) Wait = (MaddogStartAct.Wait, null);
    private static (MaddogStartAct, string?) Abort(string why) => (MaddogStartAct.Abort, why);
}
