using System.Globalization;
using System.Text.RegularExpressions;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Forms.Maddog;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Aircraft;

/// <summary>
/// The FMS window: <see cref="MaddogCduForm"/> over the aircraft's own client data, for either unit (Alt+U switches
/// between captain and first officer). Keys are cockpit clicks on the CDU. The EXEC and message lights are the last line; a restriction on the LEGS
/// pages is read as at, at or above, at or below.
/// </summary>
public sealed partial class MaddogXDefinition
{
    internal IEnumerable<MaddogCduScreen> CduScreens(SimConnectManager sim)
    {
        foreach (var u in new[] { MaddogCduUnit.Captain, MaddogCduUnit.FirstOfficer })
            if (sim.MaddogCduDataManager?.GetScreen(u) is { } s) yield return s;
    }

    /// <summary>A key press or release on a unit as a calculator string; null when the fitted FMS has no such key.</summary>
    internal static string? CduKeyRpn(MaddogCduUnit unit, bool honeywell, string key, bool press) =>
        MaddogCduText.KeyNumber(key, honeywell) is int n
            ? MaddogRpn.Click($"{(unit == MaddogCduUnit.Captain ? "CM1" : "CM2")}_FMS:{n}", press ? MaddogRpn.LeftPress : MaddogRpn.LeftRelease) : null;

    internal async Task CduKeyAsync(SimConnectManager sim, MaddogCduUnit unit, string key)
    {
        bool honeywell = MaddogCduText.IsHoneywell(sim.MaddogCduDataManager?.GetScreen(unit));
        if (CduKeyRpn(unit, honeywell, key, true) is not { } down) return;
        await SendAsync(sim, down);
        await Task.Delay(120);   // held for 250 ms in all: a release the aircraft reads first loses the press
        await SendAsync(sim, CduKeyRpn(unit, honeywell, key, false)!);
    }

    private void ShowCdu(SimConnectManager sim, ScreenReaderAnnouncer announcer, int unit)
    {
        var which = unit == 2 ? MaddogCduUnit.FirstOfficer : MaddogCduUnit.Captain;
        ShowTrackedWindow(() => new MaddogCduForm(sim, announcer), f => f.ShowForm(which));
    }

    private static readonly Regex LegRestriction = new(@"(?<!\S)(?:(?:\d{3}|\.\d{2,3})\s*/\s*)?(?:FL\d{3}|\d{3,5})[AB]?(?!\S)", RegexOptions.CultureInvariant);

    /// <summary>LEGS data rows: the speed and altitude at the right edge in words.</summary>
    internal static string ReadCduRow(MaddogCduScreen screen, int row, string text)
    {
        if (row is < 2 or > 12 || row % 2 != 0 || !screen.Lines[0].Contains("LEGS", StringComparison.Ordinal)) return text;
        string raw = screen.Lines[row];
        var m = LegRestriction.Matches(raw).LastOrDefault();
        if (m == null || m.Index < 10 || MaddogCduText.Restriction(m.Value.Replace(" ", "")) is not { } words) return text;
        // small print is the FMS's own prediction, not a restriction
        bool small = screen.Raw.Length >= MaddogCduText.DataSize
            && Enumerable.Range(m.Index, m.Length).All(c => raw[c] == ' ' || (screen.Raw[MaddogCduText.AttributesAt + row * MaddogCduText.Cols + c] & 0x80) != 0);
        return $"{Regex.Replace(raw[..m.Index].Trim(), @"\s{2,}", ", ")}, {(small ? "predicted " : "")}{words}";
    }

    internal static string CduFooter(MaddogCduScreen s)
    {
        var lights = MaddogCduText.Lights(s).ToList();
        return lights.Count == 0 ? "Lights: none" : $"Lights: {string.Join(", ", lights)}{(s.Raw.Length > 1 && s.Raw[1] != 0 ? ". The change is not active until EXEC is pressed" : "")}";
    }

    // ---------------- top of descent ----------------

    /// <summary>The distance in "T/D" or "TO T/D" lines of a PROGRESS, CRZ or DES page.</summary>
    internal static double? ParseTopOfDescent(IReadOnlyList<string> lines)
    {
        for (int r = 0; r < lines.Count; r++)
        {
            int at = lines[r].IndexOf("T/D", StringComparison.Ordinal);
            if (at < 0) continue;
            foreach (var line in new[] { lines[r][(at + 3)..], r + 1 < lines.Count ? lines[r + 1] : "" })
                if (Regex.Match(line, @"(?:\d{4}(?:\.\d)?Z?\s*/\s*)?(\d{1,4}(?:\.\d)?)\s*NM", RegexOptions.CultureInvariant) is { Success: true } m)
                    return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        return null;
    }

    /// <summary>From a CDU already showing it; otherwise the first officer's unit is taken to PROGRESS page 2, read, and put
    /// back on the page it came from as near as one key allows (it is left on PROGRESS).</summary>
    private async Task ReadTopOfDescentAsync(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        double? Find() => CduScreens(sim).Select(s => ParseTopOfDescent(s.Lines)).FirstOrDefault(d => d != null);
        double? d = Find();
        if (d == null && sim.CalcWriteCanLand && sim.MaddogCduDataManager != null)
        {
            await CduKeyAsync(sim, MaddogCduUnit.FirstOfficer, "PROG");
            for (int page = 0; page < 3 && d == null; page++)
            {
                await Task.Delay(900);
                d = Find();
                if (d == null) await CduKeyAsync(sim, MaddogCduUnit.FirstOfficer, "NEXT");
            }
        }
        announcer.AnnounceImmediate(d is double nm ? $"{nm:0} miles to top of descent" : "The FMS shows no top of descent");
    }
}
