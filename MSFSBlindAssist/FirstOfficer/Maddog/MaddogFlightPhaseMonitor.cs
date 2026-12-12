using System;
using System.Threading.Tasks;
using MSFSBlindAssist.Accessibility;
using E = MSFSBlindAssist.FirstOfficer.Maddog.MaddogStateEvaluator;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

/// <summary>
/// The Maddog's altitude crossings: landing lights at 10,000 ft (FO-19), the altimeters at SimBrief's transition altitude and
/// level (FO-23), the automatic seat belt sign and the go-around offer. Every write is spoken as done only when it read back.
/// </summary>
public sealed class MaddogFlightPhaseMonitor : IFoPhaseMonitor
{
    private const int LightsFt = 10_000, HysteresisFt = 300;

    private readonly MaddogActionExecutor _executor;
    private readonly E _state;
    private readonly ScreenReaderAnnouncer _announcer;
    private readonly SeatbeltAutomation _seatbelt;
    private readonly TransitionCrossingDetector _transition = new();
    private readonly MaddogGoAroundDetector _goAround = new();
    private bool? _above10k;
    private bool _noTransitionSaid;

    internal const string GoAroundOffer = "Go-around. The Go-around flow is ready in the First Officer window.";

    public MaddogFlightPhaseMonitor(MaddogActionExecutor executor, E state, ScreenReaderAnnouncer announcer)
    {
        (_executor, _state, _announcer) = (executor, state, announcer);
        _seatbelt = new SeatbeltAutomation(on => { _ = _executor.SetSeatBeltSign(on); }, announcer.Announce);
    }

    public bool AutoLights10kEnabled { get; set; } = true;
    public bool AutoAltimetersEnabled { get; set; } = true;
    public FoSeatbeltMode AutoSeatbeltMode { get => _seatbelt.Mode; set => _seatbelt.Mode = value; }
    public void SetPlannedCruiseAltitude(int? cruiseFt) => _seatbelt.PlannedCruiseFt = cruiseFt;
    public void SetThresholds(int transAltFt, int transLevelFt) => _transition.SetThresholds(transAltFt, transLevelFt);

    public void Reset()
    {
        _above10k = null;
        _noTransitionSaid = false;
        _transition.Reset();
        _goAround.Reset();
        _seatbelt.Reset();
    }

    public void Update(double altitudeFt, double verticalSpeedFpm, bool onGround)
    {
        if (!_executor.IsAvailable) return;
        bool climbing = verticalSpeedFpm > 150, descending = verticalSpeedFpm < -150;
        Check10k(altitudeFt, climbing, descending);
        _seatbelt.Update(altitudeFt, verticalSpeedFpm, onGround);
        if (_goAround.Update(onGround, altitudeFt, verticalSpeedFpm, _state.IsOn(E.Gear), _state.IsOn(E.LandingFlaps))) _announcer.Announce(GoAroundOffer);
        if (_transition.HasThresholds) CheckTransition(altitudeFt, climbing, descending);
        else CheckNoTransition(altitudeFt, climbing);
    }

    private void Check10k(double alt, bool climbing, bool descending)
    {
        bool above = alt > LightsFt + HysteresisFt, below = alt < LightsFt - HysteresisFt;
        if (AutoLights10kEnabled)
        {
            if (!descending && above && _above10k == false) _ = LightsAsync(false);
            else if (!climbing && below && _above10k == true) _ = LightsAsync(true);
        }
        // Tracked with the setting off too, so switching it on in flight fires no old crossing.
        if (above) _above10k = true;
        else if (below) _above10k = false;
    }

    internal static string LightsCallFor(bool on, bool done) => (on, done) switch
    {
        (false, true) => "Above ten thousand. Landing lights off.",
        (true, true) => "Below ten thousand. Landing lights on.",
        (false, false) => "Above ten thousand. The landing lights could not be switched off. Set them off.",
        (true, false) => "Below ten thousand. The landing lights could not be switched on. Set them on.",
    };

    internal static string BaroCallFor(bool standard, bool done) => (standard, done) switch
    {
        (true, true) => "Transition altitude. Altimeters set to standard.",
        (false, true) => "Transition level. Altimeters set to the local pressure. Check it against the ATIS.",
        (true, false) => "Transition altitude. The altimeters did not read standard. Set standard on all three.",
        (false, false) => "Transition level. The altimeters did not read the local pressure. Set QNH on all three.",
    };

    private Task LightsAsync(bool on) => SayAsync(() => _executor.SetLandingLights(on), done => LightsCallFor(on, done));
    private Task BaroAsync(bool standard) => SayAsync(() => _executor.SetBaro(standard), done => BaroCallFor(standard, done));

    private async Task SayAsync(Func<Task<bool>> write, Func<bool, string> words)
    {
        bool done = false;
        try { done = await write(); }
        catch (Exception ex) { Utils.Logging.Log.Warn("fo_maddog", $"phase write failed: {ex.Message}"); }
        _announcer.Announce(words(done));
    }

    private void CheckNoTransition(double alt, bool climbing)
    {
        if (!_noTransitionSaid && climbing && alt > 18_000 + HysteresisFt)
        {
            _noTransitionSaid = true;
            _announcer.Announce(TransitionAltimeters.NoTransitionLoadedReminder(AutoAltimetersEnabled));
        }
        else if (_noTransitionSaid && alt < 17_000) _noTransitionSaid = false;
    }

    private void CheckTransition(double alt, bool climbing, bool descending)
    {
        var crossing = _transition.Update(alt, climbing, descending);
        if (TransitionAltimeters.ReminderInstead(crossing, AutoAltimetersEnabled) is { } reminder) _announcer.Announce(reminder);
        else if (crossing == TransitionCrossingDetector.Crossing.ClimbToStd) _ = BaroAsync(true);
        else if (crossing == TransitionCrossingDetector.Crossing.DescendToQnh) _ = BaroAsync(false);
    }
}

/// <summary>A go-around: the gear and landing flaps were out below 10,000 ft, then the aircraft climbs firmly for three
/// samples. Offered once, again only after another descent.</summary>
internal sealed class MaddogGoAroundDetector
{
    private bool _approach;
    private int _climbing;

    public void Reset() => (_approach, _climbing) = (false, 0);

    public bool Update(bool onGround, double altitudeFt, double verticalSpeedFpm, bool gearDown, bool landingFlaps)
    {
        if (onGround) { Reset(); return false; }
        if (altitudeFt < 10_000 && gearDown && landingFlaps && verticalSpeedFpm < -300) _approach = true;
        _climbing = verticalSpeedFpm > 600 ? _climbing + 1 : 0;
        if (!_approach || _climbing < 3) return false;
        Reset();
        return true;
    }
}
