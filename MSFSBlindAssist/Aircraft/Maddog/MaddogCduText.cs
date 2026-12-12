using System.Globalization;
using System.Text;

namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>
/// The Maddog X's FMS control display units, published by the aircraft as SimConnect client data
/// <c>MaddogX CDU1/CDU2 Data Atrb</c> (measured live 2026-12-12): 680 bytes = [0] unit type (0 Honeywell, else the CMA-900),
/// [1] EXEC light, [2] MENU light, [3] MSG light, [4] OFST light, [5] DSPY light, then from 8 the 14 x 24 characters and from
/// 344 one attribute byte per character (0x80 small font, 0x10 reverse video). Pure.
/// </summary>
internal static class MaddogCduText
{
    public const int Rows = 14, Cols = 24, TextAt = 8, AttributesAt = 344, DataSize = 680;

    public static string AreaName(int unit) => $"MaddogX CDU{unit} Data Atrb";

    public static char Glyph(byte b) => b switch
    {
        (byte)'{' => '[', (byte)'}' => ']',
        (byte)'[' or (byte)']' => '#',      // the empty entry box
        (byte)'$' => '°',
        (byte)'!' => '↓',
        >= 32 and < 127 => (char)b,
        _ => ' ',
    };

    public static MaddogCduScreen? Decode(MaddogCduUnit unit, ReadOnlySpan<byte> data)
    {
        if (data.Length < DataSize) return null;
        var lines = new string[Rows];
        for (int r = 0; r < Rows; r++)
        {
            var sb = new StringBuilder(Cols);
            for (int c = 0; c < Cols; c++) sb.Append(Glyph(data[TextAt + r * Cols + c]));
            lines[r] = sb.ToString();
        }
        return new MaddogCduScreen { Unit = unit, Lines = lines, Raw = data[..DataSize].ToArray() };
    }

    /// <summary>The unit's own lights, as a pilot names them.</summary>
    public static IEnumerable<string> Lights(MaddogCduScreen s)
    {
        if (s.Raw.Length < 6) yield break;
        if (s.Raw[1] != 0) yield return "EXEC";
        if (s.Raw[3] != 0) yield return "Message";
        if (s.Raw[2] != 0) yield return "Menu";
        if (s.Raw[4] != 0) yield return "Offset";
        if (s.Raw[5] != 0) yield return "Display";
    }

    public static bool IsHoneywell(MaddogCduScreen? s) => s == null || s.Raw.Length == 0 || s.Raw[0] == 0;

    /// <summary>The key numbers of <c>CM1_FMS_event</c>. The Honeywell and Canadian Marconi units put different page keys on the
    /// same numbers (17 is CLB on one, blank on the other; 19 is DES or VNAV).</summary>
    public static int? KeyNumber(string key, bool honeywell) => key switch
    {
        _ when key.Length == 5 && key.StartsWith("LSK", StringComparison.Ordinal) && key[3] is >= '1' and <= '6' => key[3] - '0' + (key[4] == 'R' ? 6 : 0),
        "INIT_REF" => 13, "DIR_INTC" => honeywell ? 14 : null, "RTE" => 15, "LEGS" => 16,
        "CLB" => honeywell ? 17 : null, "CRZ" => honeywell ? 18 : null, "DES" => 19, "VNAV" => honeywell ? null : 19,
        "PREV" => 21, "NEXT" => 22, "MENU" => 23, "FIX" => 24, "DEP_ARR" => 25, "HOLD" => 26, "PROG" => 27, "EXEC" => 28,
        _ when key.Length == 1 && key[0] is >= '1' and <= '9' => 29 + key[0] - '1',
        "DOT" => 38, "0" => 39, "PLUS" => 40,
        _ when key.Length == 1 && key[0] is >= 'A' and <= 'Z' => 41 + key[0] - 'A',
        "SPACE" => 67, "DEL" => 68, "SLASH" => 69, "CLR" => 70,
        _ => null,
    };

    public static string? KeyForChar(char c) => c switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => c.ToString(),
        >= 'a' and <= 'z' => c.ToString().ToUpper(CultureInfo.InvariantCulture),
        '.' => "DOT", '/' => "SLASH", '-' or '+' => "PLUS", ' ' => "SPACE",
        _ => null,
    };

    /// <summary>"231/6000A" the way a pilot says it: speed then altitude, with at or above / at or below. Null when the text is
    /// not a restriction.</summary>
    public static string? Restriction(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^(\.?\d{2,3})?/?(FL\d{3}|\d{3,5})([AB])?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        string alt = m.Groups[2].Value.StartsWith("FL", StringComparison.Ordinal) ? "flight level " + m.Groups[2].Value[2..] : m.Groups[2].Value + " feet";
        string how = m.Groups[3].Value switch { "A" => "at or above ", "B" => "at or below ", _ => "at " };
        string speed = m.Groups[1].Success ? (m.Groups[1].Value.StartsWith('.') ? $"Mach {m.Groups[1].Value}, " : $"{m.Groups[1].Value} knots, ") : "";
        return speed + how + alt;
    }
}
