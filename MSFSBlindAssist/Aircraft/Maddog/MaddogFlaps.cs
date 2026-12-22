using System.Globalization;

namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>
/// The flap lever and the flap takeoff selector (dial-a-flap). Read from the module and proved on the aircraft 2026-12-22 (MD-83, SP1).
///
/// A dialled angle is a SEVENTH stop on the lever, put in by its size: below 11 it is stop 2, below 15 stop 3, else stop 4, and
/// every fixed detent from there on moves up by one. The lever command takes stops, so a fixed detent's number depends on the dial.
/// The lever's animation is its angle (<see cref="LeverAt"/>), which says where it stands whatever the dial.
///
/// A "detent" here is 0 up, 1 slats only, 2 to 5 for 11, 15, 28 and 40, and <see cref="Dial"/> for the dialled one.
/// </summary>
internal static class MaddogFlaps
{
    internal const string LeverKey = "MDX_FLAP";
    internal const int Dial = 6;

    /// <summary>The lever list's key for the dialled detent: above every lever reading, so it sorts last and arrowing between the fixed detents never picks it.</summary>
    internal const double DialItem = 1000;

    private static readonly double[] Fixed = { 0, 0, 11, 15, 28, 40 };

    /// <summary>The selector: 0 stowed, 1 to 13 and 15 to 24 degrees (the manual forbids what lies between 13 and 15).</summary>
    internal static readonly Dictionary<double, string> DialChoices = Enumerable.Range(0, 25).Where(d => d != 14)
        .ToDictionary(d => (double)d, d => d == 0 ? "Stowed" : d == 1 ? "1 degree" : string.Create(CultureInfo.InvariantCulture, $"{d} degrees"));

    /// <summary>The dialled angle the drum shows, 0 when stowed. The module holds -5 to 24 and the drum adds 30 to anything negative.</summary>
    internal static double Dialled(double drum) => drum > 24.5 ? 0 : Math.Max(0, drum);

    /// <summary>The selector event's parameter: hundredths of a degree above 500; 0 stows it.</summary>
    internal static uint DialParameter(int degrees) => degrees <= 0 ? 0 : (uint)(degrees * 100 + 500);

    /// <summary>The lever stop of a detent while the selector shows this angle (0 stowed); null for the dialled detent of a stowed selector.</summary>
    internal static int? Stop(int detent, double dial)
    {
        if (dial <= 0) return detent == Dial ? null : detent;
        int own = dial < 11 ? 2 : dial < 15 ? 3 : 4;
        return detent == Dial ? own : detent < own ? detent : detent + 1;
    }

    /// <summary>What the lever's animation reads in a detent.</summary>
    internal static double LeverAt(int detent, double dial) => detent switch
    {
        0 => 0, 1 => 44, Dial => OfAngle(dial), _ => OfAngle(Fixed[detent]),
    };
    private const double PerDegree = 1.39320, AtZero = 44.207;
    private static double OfAngle(double degrees) => AtZero + PerDegree * degrees;

    /// <summary>The detent the lever stands in.</summary>
    internal static int DetentOf(double lever)
    {
        if (lever < 22) return 0;
        if (lever < 44.5) return 1;
        for (int d = 2; d < Fixed.Length; d++) if (Math.Abs(lever - LeverAt(d, 0)) < 0.4) return d;
        return Dial;
    }

    /// <summary>The angle of a lever standing in the dialled detent, else null (also when 11 or 15 was dialled: that is the fixed detent's angle).</summary>
    internal static double? DialledAt(double lever) => DetentOf(lever) == Dial ? (lever - AtZero) / PerDegree : null;

    internal static string Words(double lever) => DialledAt(lever) is double a
        ? string.Create(CultureInfo.InvariantCulture, $"Flaps {a:0.#}, takeoff detent") : MaddogXDefinition.FlapDetents[DetentOf(lever)];

    /// <summary>The First Officer's flap position: the simulator's own index, which follows the surfaces, but a dialled lever counts
    /// as 11 up to that angle and as 15 above it. What the index reads there is not known, and flaps 5 must never pass for up.</summary>
    internal static double Position(double index, double lever) => !double.IsNaN(lever) && DialledAt(lever) is double a ? a <= 11 ? 2 : 3 : index;
}
