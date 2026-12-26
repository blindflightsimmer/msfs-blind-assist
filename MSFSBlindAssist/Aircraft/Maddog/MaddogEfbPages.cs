namespace MSFSBlindAssist.Aircraft.Maddog;

/// <summary>A text the tablet draws, in its own 1024 x 768 pixels (Y down).</summary>
internal sealed record EfbText(string Text, double X0, double Y0, double X1, double Y1)
{
    public double CX => (X0 + X1) / 2;
    public double CY => (Y0 + Y1) / 2;
}

/// <summary>A filled shape: a picture (<paramref name="Image"/> above 0) or a plain rectangle.</summary>
internal sealed record EfbFill(int Image, double X0, double Y0, double X1, double Y1)
{
    public double W => X1 - X0;
    public double H => Y1 - Y0;
    public bool Has(double x, double y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    public bool FullScreen => W > 900 && H > 700;
}

internal sealed record EfbSnapshot(IReadOnlyList<EfbText> Texts, IReadOnlyList<EfbFill> Fills)
{
    public static readonly EfbSnapshot Empty = new(Array.Empty<EfbText>(), Array.Empty<EfbFill>());
}

internal enum EfbKind
{
    Heading,
    /// <summary>Typed: click the box, send the characters, click beside it.</summary>
    Entry,
    /// <summary>Steps to its next value on every click.</summary>
    Cycle,
    /// <summary>A switch or box whose picture is drawn only while it is on.</summary>
    Toggle,
    /// <summary>One of several boxes; the chosen one has its picture drawn.</summary>
    Choice,
    Button,
    /// <summary>A framed button that is filled while its door is open or its service is on.</summary>
    Area,
    /// <summary>A result with its caption in the page picture.</summary>
    Value,
}

internal sealed record EfbControl(EfbKind Kind, string Label, double X = 0, double Y = 0)
{
    /// <summary>Half width of the place its value is drawn in.</summary>
    public double Reach { get; init; } = 45;
    public IReadOnlyList<string>? Options { get; init; }
    /// <summary>The boxes of a <see cref="EfbKind.Choice"/>, one per option.</summary>
    public IReadOnlyList<(double X, double Y)>? Points { get; init; }
    public string On { get; init; } = "Open";
    public string Off { get; init; } = "Closed";
    /// <summary>What a typed value has to look like, for the error message.</summary>
    public string? Hint { get; init; }
    /// <summary>Said once the press was delivered, for an action whose result the tablet does not show.</summary>
    public string? Pressed { get; init; }
}

/// <summary>One page of the tablet: the app, its tab, and what is on it.</summary>
internal sealed record EfbPage(string Id, string Name, string App, double TabX, double TabY, IReadOnlyList<EfbControl> Controls);

/// <summary>
/// The Maddog tablet's pages. Its captions are part of page pictures (package <c>Resources\EFB\*.png</c>) and only the values
/// are drawn as text, so what each place means is written down here, read off those pictures and pressed live 2026-12-12.
/// Pure: <see cref="Value"/>, <see cref="IsOn"/> and the list builders only look at what is drawn.
/// </summary>
internal static class MaddogEfbPages
{
    public const string Home = "home", TakeOff = "takeoff", Landing = "landing", Weight = "weight", Folder = "folder", Doors = "doors", Ground = "ground",
        Maintenance = "maintenance", Setup = "setup", Options = "options", Aging = "aging", Documents = "documents", Log = "log", LogHistory = "loghistory",
        LogDeferred = "logdeferred", LogReport = "logreport", Quick = "quick";

    private static EfbControl H(string label) => new(EfbKind.Heading, label);
    private static EfbControl E(string label, double x, double y, string? hint = null) => new(EfbKind.Entry, label, x, y) { Hint = hint };
    private static EfbControl C(string label, double x, double y, params string[] options) => new(EfbKind.Cycle, label, x, y) { Options = options.Length > 0 ? options : null };
    private static EfbControl T(string label, double x, double y) => new(EfbKind.Toggle, label, x, y);
    private static EfbControl B(string label, double x, double y) => new(EfbKind.Button, label, x, y);
    private static EfbControl A(string label, double x, double y, string on = "Open", string off = "Closed") => new(EfbKind.Area, label, x, y) { On = on, Off = off };
    private static EfbControl V(string label, double x, double y, double reach = 45) => new(EfbKind.Value, label, x, y) { Reach = reach };
    private static EfbControl Ch(string label, params (string, double, double)[] boxes) =>
        new(EfbKind.Choice, label) { Options = boxes.Select(b => b.Item1).ToArray(), Points = boxes.Select(b => (b.Item2, b.Item3)).ToArray() };

    private static readonly string[] Conditions = { "DRY", "MED/POOR", "MED", "GOOD/MED", "GOOD" };
    private static readonly string[] OnOff = { "OFF", "ON" };
    private static readonly string[] FlapSettings = new[] { "OPTIMUM" }.Concat(Enumerable.Range(0, 25).Reverse().Select(i => i.ToString())).ToArray();

    private static EfbControl[] PerformanceInputs(bool landing) => new[]
    {
        H("Conditions"),
        E("Airport", 152, 137, "a four-letter airport code"), C("Runway", 323, 137), C("Runway condition", 152, 171, Conditions),
        landing ? C("Flap", 323, 171, "11/28", "15/40", "15/28") : C("Flap", 323, 171, FlapSettings),
        E("Wind, direction and knots, for example 270/10", 152, 205, "direction and speed, for example 270/10"), E("QNH", 323, 205), E("Temperature, degrees C", 152, 255),
    };

    public static readonly IReadOnlyList<EfbPage> Pages = new[]
    {
        new EfbPage(TakeOff, "Takeoff performance", "Performance", 422, 736, PerformanceInputs(false).Concat(new[]
        {
            C("Anti-ice", 323, 255, OnOff), C("Packs", 323, 289, OnOff), T("Force normal takeoff thrust", 177, 289),
            E("Runway start reduced by, meters", 744, 137), E("Runway end reduced by, meters", 888, 137), E("Takeoff weight", 763, 205),
            B("Calculate", 811, 284),
            H("Results"),
            V("Flap to set", 61, 448), V("Selected temperature or thrust", 256, 448, 70), V("V1", 537, 416), V("VR", 537, 478), V("V2", 537, 540), V("Reference speed, flap 40", 537, 602),
            V("Flap retraction speed", 757, 416), V("Slat retraction speed", 757, 478), V("Clean maneuvering speed", 757, 540), V("Maximum takeoff weight", 92, 570, 70),
        }).ToArray()),
        new EfbPage(Landing, "Landing performance", "Performance", 590, 736, PerformanceInputs(true).Concat(new[]
        {
            C("Reverse thrust", 323, 255, "YES", "NO"), E("Knots added to the reference speed", 133, 289), C("Autobrake", 323, 289, "MANUAL", "MAX", "MED", "MIN"),
            E("Landing weight", 763, 205), B("Calculate", 811, 284),
            H("Results"),
            V("Actual landing distance", 80, 448, 60), V("Factored landing distance", 240, 448, 60), V("Maneuvering speed, clean", 757, 416), V("Maneuvering speed, flaps 0 slats extended", 757, 478),
            V("Approach flap configuration", 691, 540, 40), V("Maneuvering speed in that configuration", 757, 540, 20), V("Landing flap configuration", 690, 602, 40), V("Reference speed", 757, 602, 20), V("Go-around speed", 537, 602),
            V("Maximum landing weight", 92, 570, 70),
        }).ToArray()),
        new EfbPage(Weight, "Weight and balance", "Weight and balance", 0, 0, new[]
        {
            H("Load"),
            E("Area A passengers", 162, 92), E("Area B passengers", 162, 127), V("Total passengers", 164, 161),
            E("Forward cargo", 380, 92), E("Aft cargo", 380, 127), V("Bags in the aft cargo hold", 380, 161),
            E("Fuel, left tank", 602, 92), E("Fuel, center tank", 602, 127), E("Fuel, right tank", 602, 161),
            // drawn by the MD-83 alone: how the center fuel is shared between its three tanks
            V("Fuel, forward auxiliary tank", 755, 92, 40), V("Fuel, main center tank", 755, 127, 40), V("Fuel, aft auxiliary tank", 755, 161, 40),
            E("Fuel on board, planned", 888, 92), V("Fuel on board, actual", 967, 92, 30), V("Taxi fuel", 887, 127), V("Trip fuel", 887, 161),
            B("Instant load, puts this fuel and payload in the aircraft now", 161, 630),
            H("Weights"),
            V("Dry operating weight", 142, 253), V("Zero fuel weight, planned", 142, 282), V("Zero fuel weight, actual", 234, 282), V("Takeoff weight, planned", 142, 311),
            V("Takeoff weight, actual", 234, 311), V("Landing weight", 142, 340),
            V("Dry operating index", 143, 388), V("Zero fuel index", 143, 416), V("Takeoff index", 143, 445), V("Zero fuel center of gravity, percent", 143, 500), V("Takeoff center of gravity, percent", 143, 529),
        }),
        new EfbPage(Folder, "Flight folder", "Flight folder", 0, 0, Array.Empty<EfbControl>()),
        new EfbPage(Doors, "Doors and stairs", "Aircraft services", 345, 735, new[]
        {
            A("Forward main door", 142, 151), A("Forward stair", 142, 223, "Extended", "Retracted"), A("Aft main door", 882, 551), A("Aft stair", 142, 550, "Extended", "Retracted"),
            A("Forward service door", 882, 186), A("Aft service door", 142, 469), A("Forward cargo door", 882, 291), A("Middle cargo door", 882, 369), A("Aft cargo door", 882, 449),
        }),
        new EfbPage(Ground, "Ground services", "Aircraft services", 511, 735, new[]
        {
            A("Ground power unit", 142, 200, "Connected", "Not connected"), A("Air start unit", 142, 550, "Connected", "Not connected"), A("Air conditioning unit", 882, 551, "Connected", "Not connected"),
            A("Refuel to the requested figures", 142, 398, "In progress", "Not started"),
            V("Fuel requested, left", 76, 403, 25), V("Fuel requested, center", 123, 403, 20), V("Fuel requested, right", 195, 403, 25),
            V("Fuel on board, left", 812, 403, 25), V("Fuel on board, center", 863, 403, 20), V("Fuel on board, right", 930, 403, 25),
            C("De-icing fluid", 882, 200), B("Ground de-icing", 882, 291),
        }),
        new EfbPage(Maintenance, "Maintenance hatches", "Aircraft services", 680, 735, new[]
        {
            A("Radome", 142, 151), A("Left gear door", 142, 398), A("Right gear door", 882, 398), A("Left engine cowl", 142, 525), A("Right engine cowl", 882, 525),
        }),
        new EfbPage(Setup, "Setup, general", "Setup", 345, 735, new[]
        {
            // drawn as boxes like the pause below them, but each is a one-off action
            B("Set the panel cold and dark", 249, 121) with { Pressed = "Cold and dark pressed." },
            B("Set the panel ready at the gate", 249, 154) with { Pressed = "Ready at the gate pressed." }, T("Pause at top of descent or on a failure", 250, 232),
        }),
        new EfbPage(Options, "Setup, airline options", "Setup", 511, 735, new[]
        {
            H("General"),
            Ch("Tail style", ("Flat", 160, 117), ("Cone", 336, 117)), Ch("Cockpit units", ("Kilograms and millibars", 160, 150), ("Pounds and inches", 336, 150)),
            Ch("Engine 1 model", ("JT8D-217A", 670, 118), ("JT8D-217C", 778, 118), ("JT8D-219", 887, 118)), Ch("Engine 2 model", ("JT8D-217A", 670, 151), ("JT8D-217C", 778, 151), ("JT8D-219", 887, 151)),
            H("Avionics and systems"),
            Ch("FMS", ("Honeywell", 160, 230), ("Canadian Marconi with PMS", 336, 230)), Ch("RMI type", ("DME, VOR and ADF", 160, 263), ("VOR only", 336, 263), ("VOR and ADF", 514, 263)),
            T("Head up flight display system", 336, 302), T("Autobrake system", 336, 335), T("Single knob altimeter", 336, 368), T("Thrust rating panel with EPR select", 336, 401), T("True airspeed and temperature indicator", 336, 434),
            H("Displays"),
            Ch("PFD style", ("Cross bar", 160, 510), ("Single cue", 336, 510)),
            T("Rising runway on the PFD", 336, 548), T("Ground speed on the PFD", 336, 581), T("Heading up in map mode", 336, 614), T("Wind on the navigation display", 336, 647), T("Armed altitude shown as a flight level", 336, 680),
            H("Other"),
            T("Gear warning inhibited above 1500 feet", 967, 510), T("Always sound the autopilot disconnect", 967, 543), T("Arm the altitude automatically", 967, 576), T("PFD wired to the opposite NAV", 967, 609),
            T("Headrests on the passenger seats", 967, 642), T("Engine type labels", 967, 675),
        }),
        new EfbPage(Aging, "Setup, aging and failures", "Setup", 679, 735, new[]
        {
            E("Total hours", 179, 133), E("Total cycles", 179, 165), E("Engine 1 hours", 407, 133), E("Engine 2 hours", 407, 165),
        }),
        new EfbPage(Documents, "Documents", "Documents", 0, 0, Array.Empty<EfbControl>()),
        new EfbPage(Log, "Technical log, status", "Technical log", 128, 88, LogHeader()),
        new EfbPage(LogHistory, "Technical log, history", "Technical log", 384, 88, LogHeader()),
        new EfbPage(LogDeferred, "Technical log, deferred defects", "Technical log", 640, 88, LogHeader()),
        new EfbPage(LogReport, "Technical log, report a malfunction", "Technical log", 896, 88, LogHeader().Append(B("Add the selected item", 696, 363)).ToArray()),
        new EfbPage(Quick, "Tablet settings", "Tablet settings", 0, 0, new[] { T("Flight mode", 516, 335), T("Night mode", 516, 478) }),
    };

    private static EfbControl[] LogHeader() => new[]
    {
        V("Registration", 190, 137, 60), V("Hours", 400, 137, 60), V("Cycles", 620, 137, 55), V("Last weekly check", 390, 185, 120), V("Last service check", 890, 185, 120),
        V("Last flight", 265, 233, 90), V("Departure", 490, 233, 75), V("Destination", 720, 233, 75),
    };

    public static EfbPage? Find(string id) => Pages.FirstOrDefault(p => p.Id == id);

    /// <summary>The home screen's tiles, 205 pixels wide and 192 high, five to a row. The technical log has one only while
    /// the Load Manager's realistic mode is on.</summary>
    public static (double X, double Y)? Tile(string app, bool withLog)
    {
        var order = new List<string> { "Setup", "Performance", "Weight and balance", "Flight folder", "Technical log", "Documents", "Aircraft services", "Charts" };
        if (!withLog) order.Remove("Technical log");
        int i = order.IndexOf(app);
        // the first row holds four tiles here, the fifth place is the status corner
        return i < 0 ? null : i < 4 ? (102 + 205 * i, 96) : (102 + 205 * (i - 4), 288);
    }

    public static bool HomeHasLog(EfbSnapshot s) => s.Fills.Count(f => f.Image > 0 && f.W is > 195 and < 212 && f.H is > 180 and < 200) >= 8;

    // ---------------- reading ----------------

    /// <summary>Lit and answering: the backmost picture covers the screen. Dark, it is a plain black rectangle.</summary>
    public static bool IsAwake(EfbSnapshot s) => s.Fills.FirstOrDefault(f => f.FullScreen) is { Image: > 0 };

    /// <summary>Lit and past its start picture, which stands alone on the screen while the tablet starts.</summary>
    public static bool IsReady(EfbSnapshot s) => IsAwake(s) && s.Fills.Count + s.Texts.Count > 1;

    /// <summary>Which of the two tablets to read, highest first: a lit one, then the one that draws most.</summary>
    public static (bool Lit, int Calls) TabletRank(EfbSnapshot s, int calls) => (IsAwake(s), calls);

    public static string? Value(EfbSnapshot s, double x, double y, double reach)
    {
        var t = s.Texts.Where(t => Math.Abs(t.CX - x) <= reach && Math.Abs(t.CY - y) <= 14 && t.Text.Trim(' ', '-', '?').Length > 0).OrderBy(t => t.X0).ToList();
        return t.Count == 0 ? null : string.Join(" ", t.Select(q => q.Text.Trim()));
    }

    public static bool IsOn(EfbSnapshot s, EfbControl c) => c.Kind == EfbKind.Area
        ? s.Fills.Any(f => f.Image == 0 && f.W is > 150 and < 210 && f.H is > 40 and < 60 && f.Has(c.X, c.Y))
        : BoxDrawn(s, c.X, c.Y);

    private static bool BoxDrawn(EfbSnapshot s, double x, double y) => s.Fills.Any(f => f.Image > 0 && f.W < 90 && f.H < 40 && f.Has(x, y));

    public static string? Chosen(EfbSnapshot s, EfbControl c)
    {
        for (int i = 0; i < c.Points!.Count; i++) if (BoxDrawn(s, c.Points[i].X, c.Points[i].Y)) return c.Options![i];
        return null;
    }

    /// <summary>The texts no control of the page claims, joined into lines: hints, the flight number, warnings.</summary>
    public static IReadOnlyList<string> Loose(EfbSnapshot s, EfbPage page)
    {
        bool Claimed(EfbText t) => page.Controls.Any(c => c.Kind is EfbKind.Entry or EfbKind.Cycle or EfbKind.Value or EfbKind.Button
            && Math.Abs(t.CX - c.X) <= (c.Kind == EfbKind.Button ? 80 : c.Reach) && Math.Abs(t.CY - c.Y) <= 14);
        return Lines(s.Texts.Where(t => !Claimed(t) && t.Text.Trim(' ', '-').Length > 0 && t.Text.Trim() is not ("TOWCG" or "ZFWCG" or "ZFI" or "TOI"))).Select(l => l.Text).ToList();
    }

    /// <summary>Texts on the same height make one line.</summary>
    public static IReadOnlyList<(string Text, double X, double Y)> Lines(IEnumerable<EfbText> texts)
    {
        var lines = new List<List<EfbText>>();
        foreach (var t in texts.OrderBy(t => t.CY).ThenBy(t => t.X0))
        {
            if (lines.Count > 0 && Math.Abs(lines[^1][0].CY - t.CY) <= 7) lines[^1].Add(t);
            else lines.Add(new() { t });
        }
        return lines.Select(l => (string.Join(" ", l.OrderBy(t => t.X0).Select(t => t.Text.Trim())), l.Average(t => t.CX), l[0].CY)).ToList();
    }

    /// <summary>The flight folder's section list, left of x 246 below the flight number.</summary>
    public static IReadOnlyList<(string Text, double X, double Y)> FolderSections(EfbSnapshot s) => Lines(s.Texts.Where(t => t.X1 < 246 && t.CY is > 125 and < 700));

    public static IReadOnlyList<string> FolderText(EfbSnapshot s) =>
        Lines(s.Texts.Where(t => t.X0 >= 246 && t.CY is > 120 and < 703)).Select(l => l.Text.Trim('-', ' ', '_', '=', '.')).Where(l => l.Length > 0).ToList();

    /// <summary>The white page arrows: up at the top right of the text, down at the bottom right.</summary>
    public static bool HasPageArrow(EfbSnapshot s, bool down) => s.Fills.Any(f => f.Image > 0 && f.W is > 50 and < 75 && f.H is > 50 and < 75 && f.X0 > 940 && (down ? f.Y0 > 500 : f.Y0 < 300));

    /// <summary>Rows of the flight plan list that opens over the page.</summary>
    public static IReadOnlyList<(string Text, double X, double Y)> PlanList(EfbSnapshot s) =>
        Lines(s.Texts.Where(t => t.CX is > 362 and < 662 && t.CY is > 206 and < 568 && t.Text.Trim() is not ("TOWCG" or "ZFWCG")));

    /// <summary>The GSX menu: its title, then its rows.</summary>
    public static IReadOnlyList<(string Text, double X, double Y)> GsxRows(EfbSnapshot s) => Lines(s.Texts.Where(t => t.CX is > 256 and < 769 && t.CY is > 95 and < 673));

    /// <summary>The flight plan buttons in the bottom left bar: "Load OFP", and "Import from SimBrief" beside it when the
    /// Maddog Manager has a SimBrief pilot ID.</summary>
    public static IReadOnlyList<(double X, double Y)> PlanButtons(EfbSnapshot s) =>
        s.Fills.Where(f => f.Image > 0 && f.W is > 240 and < 270 && f.H is > 40 and < 60 && f.Y0 > 690).Select(f => ((f.X0 + f.X1) / 2, (f.Y0 + f.Y1) / 2)).Distinct().OrderBy(p => p.Item1).ToList();

    public static bool HasAutoFill(EfbSnapshot s) => s.Fills.Any(f => f.Image > 0 && f.W is > 160 and < 185 && f.Has(497, 285));

    /// <summary>The characters to send for a typed value; null when it cannot be typed.</summary>
    public static string? Typed(EfbControl c, string text)
    {
        string t = text.Trim().ToUpperInvariant();
        if (c.Label.StartsWith("Wind", StringComparison.Ordinal))
        {
            var p = t.Split(new[] { '/', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 2 && int.TryParse(p[0], out int d) && int.TryParse(p[1], out int k) && d is >= 0 and <= 360 && k is >= 0 and <= 99) return $"{d:000}{k:00}";
            return p.Length == 1 && p[0].Length == 5 && p[0].All(char.IsAsciiDigit) ? p[0] : null;
        }
        if (c.Label == "Airport") return t.Length == 4 && t.All(char.IsAsciiLetterOrDigit) ? t : null;
        return t.Length is > 0 and < 8 && t.All(ch => char.IsAsciiDigit(ch) || ch is '-' or '.') ? t : null;
    }
}
