using System.Text;
using System.Xml;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Services;
using MSFSBlindAssist.SimConnect.Maddog;

namespace MSFSBlindAssist.Tests;

/// <summary>The Leonardo Maddog X's pure pieces: command strings, CDU text, flight modes, typed values, the annunciator table and
/// the tablet's pages. Figures are the ones measured live 2026-12-12.</summary>
public class MaddogXTests
{
    private static MaddogCduScreen Cdu(params (int Row, string Text)[] lines)
    {
        var data = new byte[MaddogCduText.DataSize];
        Array.Fill(data, (byte)' ', MaddogCduText.TextAt, MaddogCduText.Rows * MaddogCduText.Cols);
        foreach (var (row, text) in lines) Encoding.ASCII.GetBytes(text.PadRight(24)[..24]).CopyTo(data, MaddogCduText.TextAt + row * 24);
        return MaddogCduText.Decode(MaddogCduUnit.Captain, data)!;
    }

    [Fact]
    public void Commands_and_clicks_are_written_the_way_the_module_reads_them()
    {
        Assert.Equal("16777216 100 * 70124 + (>L:maddogEventIDParam,number)", MaddogRpn.Set(70124, 100));
        Assert.Equal("536870912 7 + (>L:CM1_FMS_event,number)", MaddogRpn.Click("CM1_FMS:7", MaddogRpn.LeftPress));
        Assert.Equal("(>K:BAROMETRIC)", MaddogRpn.Click("k:BAROMETRIC", MaddogRpn.LeftPress));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaddogRpn.Set(1, 128));
    }

    [Fact]
    public void The_altitude_window_goes_by_thousands_then_hundreds()
    {
        static int Sum(IEnumerable<string> plan) => plan.Sum(p => (p.Contains("70124") ? 1 : -1) * (p.StartsWith("16777216 1 ") ? 1000 : 100));
        foreach (var (from, to) in new[] { (5000.0, 12000.0), (12000, 4500), (4900, 5100), (300, 37000), (10000, 9900) })
            Assert.Equal(to - from, Sum(MaddogXDefinition.AltitudePlan(from, to)));
    }

    [Fact]
    public void A_large_turn_is_split_into_what_one_command_carries()
    {
        Assert.Equal(new[] { MaddogRpn.Set(70121, 100), MaddogRpn.Set(70121, 75) }, MaddogXDefinition.Deltas(70121, 70127, 175));
        Assert.Equal(new[] { MaddogRpn.Set(70127, 3) }, MaddogXDefinition.Deltas(70121, 70127, -3));
        Assert.Empty(MaddogXDefinition.Deltas(70121, 70127, 0));
    }

    [Theory]
    [InlineData("231/6000A", "231 knots, at or above 6000 feet")]
    [InlineData("250/10000", "250 knots, at 10000 feet")]
    [InlineData("4000B", "at or below 4000 feet")]
    [InlineData(".76/FL310", "Mach .76, at flight level 310")]
    [InlineData("RTE 1", null)]
    public void Crossing_restrictions_are_read_in_words(string text, string? words) => Assert.Equal(words, MaddogCduText.Restriction(text));

    [Fact]
    public void Takeoff_speeds_come_off_the_takeoff_page()
    {
        var s = Cdu((0, "     TAKEOFF REF    1/2"), (1, " FLAPS              V1"), (2, "11                 138KT"), (3, "                    VR"), (4, "                   141KT"),
            (5, "                    V2"), (6, "                   149KT"));
        Assert.Equal((138, 141, 149), MaddogXDefinition.ParseTakeoffSpeeds(s.Lines));
        Assert.Null(MaddogXDefinition.ParseTakeoffSpeeds(Cdu((0, "     TAKEOFF REF    1/2"), (1, "                     V1"), (2, "                   ---KT")).Lines));
    }

    [Fact]
    public void The_exec_light_is_told_as_a_change_not_yet_active()
    {
        var data = new byte[MaddogCduText.DataSize];
        data[1] = 1;
        var s = MaddogCduText.Decode(MaddogCduUnit.Captain, data)!;
        Assert.Contains("not active until EXEC", MaddogXDefinition.CduFooter(s));
        Assert.Null(MaddogCduText.Decode(MaddogCduUnit.Captain, new byte[10]));
    }

    [Fact]
    public void Canadian_Marconi_units_have_vnav_where_Honeywell_has_des()
    {
        Assert.Equal(19, MaddogCduText.KeyNumber("DES", honeywell: true));
        Assert.Null(MaddogCduText.KeyNumber("CLB", honeywell: false));
        Assert.Equal(7, MaddogCduText.KeyNumber("LSK1R", honeywell: true));
    }

    [Fact]
    public void Flight_mode_changes_say_the_new_modes_and_a_lost_altitude_arm()
    {
        // thrust, armed roll, armed pitch, roll, pitch
        Assert.Equal(new[] { "Heading select", "Altitude armed" }, MaddogXDefinition.FmaChange(new[] { 6, 0, 0, 1, 1 }, new[] { 6, 0, 5, 2, 1 }));
        Assert.Equal(new[] { "Altitude capture" }, MaddogXDefinition.FmaChange(new[] { 6, 0, 5, 2, 1 }, new[] { 6, 0, 0, 2, 2 }));
        Assert.Equal(new[] { "Altitude not armed" }, MaddogXDefinition.FmaChange(new[] { 6, 0, 5, 2, 1 }, new[] { 6, 0, 0, 2, 1 }));
        Assert.Equal("No flare", MaddogFma.Word(MaddogFma.Pitch, 13));
    }

    [Theory]
    [InlineData("1013", 29.91)] [InlineData("29.92", 29.92)] [InlineData("2992", 29.92)] [InlineData("500", null)]
    public void Altimeter_settings_are_taken_in_hectopascals_or_inches(string text, double? hg) => Assert.Equal(hg, MaddogXDefinition.ParseBaro(text));

    [Fact]
    public void Ils_frequency_and_course_are_typed_together_or_alone()
    {
        Assert.Equal((110.3, 271), MaddogXDefinition.ParseNav("110.30/271"));
        Assert.Equal((null, 271), MaddogXDefinition.ParseNav("271"));
        Assert.Equal((109.5, null), MaddogXDefinition.ParseNav("109.5"));
        Assert.Null(MaddogXDefinition.ParseNav("119.5"));
        Assert.Null(MaddogXDefinition.ParseNav("EGLL"));
    }

    [Fact]
    public void Overhead_messages_are_found_in_memory_and_read_in_full_words()
    {
        Assert.Equal("Left generator off", MaddogXDefinition.SpeakMessage("L GEN OFF"));
        Assert.Equal("Left and right CSD oil pressure low", MaddogXDefinition.SpeakMessage("L & R CSD OIL PRESS LO"));
        Assert.Equal("GPWS fail", MaddogXDefinition.SpeakMessage("GPWS FAIL"));
        Assert.Equal("Flight recorder off", MaddogXDefinition.SpeakMessage("FLT RECORDER OFF"));
        Assert.Null(MaddogMemory.FindTable(new byte[4096]));
    }

    [Fact]
    public void A_knob_is_turned_in_quick_bursts_that_stop_short_and_then_slowly()
    {
        Assert.Equal((0, 1), MaddogXDefinition.KnobNotches(2, 100));
        Assert.Equal((0, 6), MaddogXDefinition.KnobNotches(13, 100));
        for (double away = 13.5; away <= 100; away += 0.5)
        {
            var (quick, slow) = MaddogXDefinition.KnobNotches(away, 100);
            Assert.Equal(0, slow);
            Assert.InRange(1.5 + 12 * (quick - 1), 0, away);   // measured: 1.5 for the first, 12 for each behind it
        }
        Assert.Equal((4, 0), MaddogXDefinition.KnobNotches(4, 10));   // the audio panels do not speed up
    }

    [Fact]
    public void An_altimeter_window_is_read_off_its_four_digits()
    {
        Assert.Equal(29.92, MaddogXDefinition.ComposeHg(new double?[] { 2, 9, 9, 2 }));
        Assert.Equal(30.12, MaddogXDefinition.ComposeHg(new double?[] { 2, 1, 0, 3 }));
        Assert.Null(MaddogXDefinition.ComposeHg(new double?[] { 2, null, 0, 3 }));
        Assert.Null(MaddogXDefinition.ComposeHg(new double?[] { 0, 0, 0, 0 }));   // not published yet
    }

    [Fact]
    public void Only_the_MD83_has_the_auxiliary_tank_pumps()
    {
        const string pump = "MDX_ovhd_aux_fwd_A_pump_switch1";
        Assert.Equal("MD-82", MaddogXDefinition.NotFitted(pump, 0));
        Assert.Equal("MD-88", MaddogXDefinition.NotFitted(pump, 2));
        Assert.Null(MaddogXDefinition.NotFitted(pump, 1));
        Assert.Null(MaddogXDefinition.NotFitted(pump, null));   // unread: never refused
        Assert.Null(MaddogXDefinition.NotFitted("MDX_ovhd_L_fwd_pump_switch1", 0));
    }

    [Fact]
    public void A_needle_is_called_alive_once_per_approach()
    {
        var n = new MaddogXDefinition.NeedleAlive(127);
        Assert.False(n.Process(60, true, false));    // tuned while already inside: nothing came alive
        Assert.False(n.Process(127, true, false));
        Assert.False(n.Process(120, true, false));
        Assert.True(n.Process(-100, true, false));
        Assert.False(n.Process(127, true, false));
        Assert.False(n.Process(40, true, false));
        Assert.False(n.Process(0, false, false));    // station lost: armed again
        n.Process(-127, true, false);
        Assert.True(n.Process(-90, true, false));
    }

    // ---------------- tablet ----------------

    private static EfbText T(string text, double x, double y, double w, double h = 15) => new(text, x, y, x + w, y + h);
    private static EfbFill F(int image, double x0, double y0, double x1, double y1) => new(image, x0, y0, x1, y1);
    private static readonly EfbPage Takeoff = MaddogEfbPages.Find(MaddogEfbPages.TakeOff)!;
    private static EfbControl Ctl(EfbPage p, string label) => p.Controls.First(c => c.Label.StartsWith(label, StringComparison.Ordinal));

    // Performance, takeoff, EGLL 27L, as drawn 2026-12-12
    private static readonly EfbSnapshot TakeoffShown = new(new[]
    {
        T("MD82-217A/C", 46, 26, 125, 18), T("EGLL", 131, 129, 43), T("27L", 309, 129, 29), T("DRY", 135, 163, 36), T("15", 313, 163, 20), T("270/08", 127, 197, 51), T("1009", 305, 197, 37),
        T("18", 143, 247, 19), T("OFF", 306, 247, 35), T("ON", 310, 281, 26), T("0", 739, 129, 11), T("0", 883, 129, 11), T("51000", 740, 197, 47), T("(HW 7 / XW 0)", 98, 221, 103, 18),
        T("118", 521, 407, 33, 18), T("147", 741, 407, 33, 18), T("15.0", 47, 439, 29, 18), T("50", 207, 439, 24, 18), T("123", 521, 469, 30, 18), T("176", 741, 469, 30, 18),
        T("132", 521, 531, 33, 18), T("217", 739, 531, 35, 18), T("65723 KG", 47, 561, 90, 18), T("122", 521, 593, 33, 18),
    }, new[] { F(96, 1, 1, 1024, 768) });

    [Fact]
    public void Tablet_fields_and_results_are_read_by_their_place()
    {
        string? V(string label) { var c = Ctl(Takeoff, label); return MaddogEfbPages.Value(TakeoffShown, c.X, c.Y, c.Reach); }
        Assert.Equal("EGLL", V("Airport"));
        Assert.Equal("27L", V("Runway"));
        Assert.Equal("51000", V("Takeoff weight"));
        Assert.Equal("65723 KG", V("Maximum takeoff weight"));
        Assert.Equal("176", V("Slat retraction speed"));
        Assert.Equal(new[] { "MD82-217A/C", "(HW 7 / XW 0)" }, MaddogEfbPages.Loose(TakeoffShown, Takeoff));
        var sp = MaddogEfbBridge.Speeds(MaddogEfbPages.TakeOff, TakeoffShown)!.Value;
        Assert.Equal(new double[] { 118, 123, 132 }, sp.Calls);
        Assert.Equal(new double[] { 118, 132, 147, 176 }, sp.Bugs);
    }

    [Fact]
    public void A_switch_is_on_while_its_picture_is_drawn()
    {
        var c = Ctl(Takeoff, "Force normal");
        Assert.False(MaddogEfbPages.IsOn(TakeoffShown, c));
        Assert.True(MaddogEfbPages.IsOn(new(Array.Empty<EfbText>(), new[] { F(96, 1, 1, 1024, 768), F(83, 146, 276, 212, 303) }), c));
        var gpu = Ctl(MaddogEfbPages.Find(MaddogEfbPages.Ground)!, "Ground power");
        Assert.True(MaddogEfbPages.IsOn(new(Array.Empty<EfbText>(), new[] { F(0, 53, 177, 233, 225) }), gpu));
    }

    [Fact]
    public void Panel_states_are_buttons_that_say_they_were_pressed()
    {
        var setup = MaddogEfbPages.Find(MaddogEfbPages.Setup)!;
        foreach (var label in new[] { "Set the panel cold and dark", "Set the panel ready at the gate" })
        {
            var c = Ctl(setup, label);
            Assert.Equal(EfbKind.Button, c.Kind);
            Assert.False(string.IsNullOrEmpty(c.Pressed));
        }
        Assert.Equal(EfbKind.Toggle, Ctl(setup, "Pause at top").Kind);   // a setting that stays on
    }

    [Fact]
    public void A_dark_tablet_has_a_plain_black_back()
    {
        Assert.True(MaddogEfbPages.IsAwake(TakeoffShown));
        Assert.False(MaddogEfbPages.IsAwake(new(Array.Empty<EfbText>(), new[] { F(0, 1, 1, 1024, 768), F(57, 1, 1, 205, 192) })));
        Assert.False(MaddogEfbPages.IsAwake(EfbSnapshot.Empty));
        Assert.True(MaddogEfbPages.IsReady(TakeoffShown));
    }

    /// <summary>MD-83, 2026-12-26: while it starts, the lit tablet draws one picture, as many calls as the dark one's black
    /// rectangle. The dark one came first in memory and was read, so the power toggle switched the lit one off again.</summary>
    [Fact]
    public void A_starting_tablet_is_picked_over_the_dark_one_but_is_not_ready()
    {
        EfbSnapshot dark = new(Array.Empty<EfbText>(), new[] { F(0, 1, 1, 1024, 768) });
        EfbSnapshot starting = new(Array.Empty<EfbText>(), new[] { F(55, 1, 1, 1024, 768) });
        Assert.Same(starting, new[] { dark, starting }.OrderByDescending(s => MaddogEfbPages.TabletRank(s, 1)).First());
        Assert.True(MaddogEfbPages.IsAwake(starting));
        Assert.False(MaddogEfbPages.IsReady(starting));
        Assert.False(MaddogEfbPages.IsReady(dark));
    }

    [Theory]
    [InlineData("Wind", "270/8", "27008")] [InlineData("Wind", "27010", "27010")] [InlineData("Wind", "400/10", null)]
    [InlineData("Airport", "egll", "EGLL")] [InlineData("Airport", "LHR", null)] [InlineData("Temperature", "-5", "-5")] [InlineData("QNH", "abc", null)]
    public void Typed_values_are_checked_before_any_key_is_sent(string label, string typed, string? keys) => Assert.Equal(keys, MaddogEfbPages.Typed(Ctl(Takeoff, label), typed));

    [Fact]
    public void Every_tablet_page_has_a_home_tile_and_distinct_labels()
    {
        Assert.Equal((102, 288), MaddogEfbPages.Tile("Documents", withLog: false));
        Assert.Equal((307, 96), MaddogEfbPages.Tile("Performance", withLog: false));
        foreach (var p in MaddogEfbPages.Pages)
        {
            Assert.Empty(p.Controls.GroupBy(c => c.Label).Where(g => g.Count() > 1).Select(g => $"{p.Id}: {g.Key}"));
            if (p.Id != MaddogEfbPages.Quick) Assert.NotNull(MaddogEfbPages.Tile(p.App, withLog: true));
        }
    }

    [Fact]
    public void Simbrief_files_are_the_two_Leonardo_formats_from_simbrief_only()
    {
        var doc = new XmlDocument();
        doc.LoadXml("<OFP><origin><icao_code>EGLL</icao_code></origin><destination><icao_code>LIRF</icao_code></destination><fms_downloads><directory>https://www.simbrief.com/ofp/flightplans/</directory>"
            + "<pmr><name>PMDG</name><link>a.rte</link></pmr><mdr><name>Leonardo MD80</name><link>EGLLLIRF_MDR_1.mdr</link></mdr><mda><name>Leonardo MD80 (ACARS)</name><link>EGLLLIRF_MDA_1.txt</link></mda></fms_downloads></OFP>");
        Assert.Equal(new[] { "EGLLLIRF.mdr", "EGLLLIRF_ACARS.txt" }, MaddogSimBrief.Files(doc).Select(f => f.FileName));
        doc.LoadXml(doc.OuterXml.Replace("www.simbrief.com", "example.com"));
        Assert.Empty(MaddogSimBrief.Files(doc));
    }

    /// <summary>A CDU that shows a key some time after its press, and never saw one released before it looked.</summary>
    private static async Task<(string Pad, char? Missed)> TypeOn(string text, Func<int, int> frameMs, int full = 24)
    {
        string pad = "", down = "";
        int now = 0, frame = 0, next = frameMs(0);
        var typer = new MaddogCduTyper(() => pad.PadRight(24),
            (k, press) => { down = press ? k : ""; return true; },
            ms =>
            {
                for (int end = now + ms; now < end; now += 10)
                    if (now >= next)
                    {
                        next = now + frameMs(++frame);
                        if (down == "CLR") pad = pad[..^1];
                        else if (down == "PLUS") pad = pad.EndsWith('-') ? pad[..^1] + "+" : pad + "-";
                        else if (down.Length > 0 && pad.Length < full) pad += down == "SPACE" ? " " : down;
                        down = "";      // one key per frame, once
                    }
                return Task.CompletedTask;
            });
        return (pad, await typer.TypeAsync(text)) is var (_, missed) ? (pad, missed) : default;
    }

    [Theory]
    [InlineData(40)]
    [InlineData(150)]
    [InlineData(400)]
    [InlineData(1000)]
    public async Task Every_letter_arrives_however_slowly_the_aircraft_looks(int frame)
    {
        Assert.Equal(("BIKFEGGW", null), await TypeOn("bikfeggw", _ => frame));
        Assert.Equal(("BIKFEGGW", null), await TypeOn("BIKFEGGW", n => n % 3 == 0 ? frame : 40));
    }

    [Fact]
    public async Task Signs_and_spaces_are_typed_and_a_full_scratchpad_names_the_letter()
    {
        Assert.Equal(("-05", null), await TypeOn("-05", _ => 60));
        Assert.Equal(("+12", null), await TypeOn("+12", _ => 60));
        Assert.Equal(("A B", null), await TypeOn("A B", _ => 60));
        Assert.Equal(("EGL", 'L'), await TypeOn("EGLL", _ => 60, full: 3));
    }

    [Fact]
    public void Presses_are_spaced_further_apart_than_knob_notches()
    {
        Assert.Equal(MaddogRpn.GapMs, MaddogRpn.GapAfter(MaddogRpn.Set(70113, 49)));
        Assert.Equal(MaddogRpn.GapMs, MaddogRpn.GapAfter(MaddogRpn.Click("pedestal:1", MaddogRpn.LeftPress)));
        Assert.Equal(MaddogRpn.KnobGapMs, MaddogRpn.GapAfter(MaddogRpn.Click("radio:3", MaddogRpn.WheelUp)));
        Assert.True(MaddogRpn.GapMs >= 110);
    }

    /// <summary>A pitch window with a given step, for the wheel walk.</summary>
    private static async Task<(double Value, int Notches)> WalkWheel(double from, double to, double step, double tolerance, bool reversed = false)
    {
        double v = from; int notches = 0;
        await MaddogXDefinition.StepByNotchAsync(() => Task.FromResult<double?>(v),
            (up, n) => { v += (up ^ reversed ? step : -step) * n; notches += n; return Task.FromResult(true); }, to, tolerance);
        return (Math.Round(v, 3), notches);
    }

    [Theory]
    [InlineData(250, 280, 1, false, 280, 30)]
    [InlineData(250, 280, 10, false, 280, 3)]
    [InlineData(280, 210, 1, false, 210, 70)]
    [InlineData(250, 255, 1, true, 255, 7)]     // the first notch went the wrong way
    [InlineData(250, 283, 10, false, 280, 3)]   // as near as a step allows
    public async Task The_pitch_wheel_walks_to_a_speed_whatever_its_step(double from, double to, double step, bool reversed, double ends, int notches) =>
        Assert.Equal((ends, notches), await WalkWheel(from, to, step, 0.5, reversed));

    [Fact]
    public void The_pitch_wheel_works_the_mode_that_is_flying()
    {
        Assert.True(MaddogXDefinition.Wheel(1)!.Value.UpRaises);        // nose up: a higher vertical speed
        Assert.False(MaddogXDefinition.Wheel(4)!.Value.UpRaises);       // nose up: a lower speed
        Assert.False(MaddogXDefinition.Wheel(5)!.Value.UpRaises);
        Assert.Null(MaddogXDefinition.Wheel(3));                        // altitude hold: left alone
        Assert.Null(MaddogXDefinition.Wheel(9));                        // glideslope: inhibited
        Assert.Equal("Pitch Mach 0.76", MaddogXDefinition.WheelWords(5, 760));
        Assert.Equal("Pitch speed 280 knots", MaddogXDefinition.WheelWords(4, 280));
    }

    [Fact]
    public void A_rating_is_the_one_lamp_lit()
    {
        double? Read(string key, string lit) => key.EndsWith(lit, StringComparison.Ordinal) ? 1 : 0;
        Assert.Equal("Climb", MaddogXDefinition.LitRating(k => Read(k, "trp_cl_adv1")));
        Assert.Equal("", MaddogXDefinition.LitRating(_ => 0));       // none lit
        Assert.Null(MaddogXDefinition.LitRating(_ => 1));            // panel test: every lamp
        Assert.Null(MaddogXDefinition.LitRating(_ => null));         // not read yet
    }

    [Theory]
    [InlineData(1.0, 1.0, 2.0, 0.0, "Minimum")]
    [InlineData(1.0, 1.0, 4.0, 0.0, "Maximum")]
    [InlineData(1.0, 1.0, 2.0, 1.0, null)]   // armed
    [InlineData(1.0, 1.0, 1.0, 0.0, null)]   // selector off
    [InlineData(0.0, 1.0, 2.0, 0.0, null)]   // gear up
    [InlineData(1.0, 0.0, 2.0, 0.0, null)]   // no autobrake fitted
    public void Autobrake_chosen_but_not_armed(double gear, double fitted, double knob, double arm, string? said) =>
        Assert.Equal(said, MaddogXDefinition.AutobrakeNotArmed(gear, fitted, knob, arm));

    [Fact]
    public void Rollout_reminder_needs_the_autopilot_in_rollout_at_taxi_speed()
    {
        Assert.True(MaddogXDefinition.AutopilotStillInRollout(1, 13, 20));
        Assert.False(MaddogXDefinition.AutopilotStillInRollout(1, 13, 60));
        Assert.False(MaddogXDefinition.AutopilotStillInRollout(0, 13, 20));
        Assert.False(MaddogXDefinition.AutopilotStillInRollout(1, 2, 20));
    }

    [Theory]
    [InlineData(22.0, 1.0, true)]    // FMS speed
    [InlineData(6.0, 18.0, true)]    // VNAV descent
    [InlineData(31.0, 0.0, true)]    // performance descent
    [InlineData(6.0, 1.0, false)]    // speed select, vertical speed
    [InlineData(24.0, 18.0, false)]  // FMS OVRD in VNAV descent: the window's speed held (KMCO, 2026-12-21)
    [InlineData(25.0, 19.0, false)]  // the same at its limit
    public void The_fms_has_the_speed(double thrust, double pitch, bool fms) =>
        Assert.Equal(fms, MaddogXDefinition.FmsHasSpeed(thrust, pitch));

    [Fact]
    public void Each_autopilot_button_says_its_own_state_not_the_axis_mode()
    {
        // heading hold, nothing armed: only Heading hold is active; AUTOLAND is no longer read as "Heading hold"
        Assert.Equal("Active", MaddogFma.ButtonState("Heading hold", 1, 0, 3, 6));
        Assert.Equal("Not armed", MaddogFma.ButtonState("AUTOLAND", 1, 0, 3, 6));
        Assert.Equal("Off", MaddogFma.ButtonState("Heading select", 1, 0, 3, 6));
        // AUTOLAND pressed: Land armed, then the localizer captured
        Assert.Equal("Armed", MaddogFma.ButtonState("AUTOLAND", 1, 1, 3, 6));
        Assert.Equal("Armed, Localizer track", MaddogFma.ButtonState("AUTOLAND", 7, 1, 9, 6));
        Assert.Equal("Not armed", MaddogFma.ButtonState("ILS", 7, 1, 9, 6));
        Assert.Equal("Off", MaddogFma.ButtonState("VOR LOC", 7, 1, 9, 6));
        Assert.Equal("Active, Rollout", MaddogFma.ButtonState("AUTOLAND", 13, 0, 14, 3));
        // ILS pressed and captured: the localizer is the ILS button's; a localizer with no glideslope is VOR LOC's
        Assert.Equal("Armed", MaddogFma.ButtonState("ILS", 1, 2, 3, 6));
        Assert.Equal("Active, Localizer capture", MaddogFma.ButtonState("ILS", 6, 0, 8, 6));
        Assert.Equal("Active, Localizer track", MaddogFma.ButtonState("VOR LOC", 7, 0, 3, 6));
        Assert.Equal("Not armed", MaddogFma.ButtonState("ILS", 7, 0, 3, 6));
        // pitch and thrust buttons
        Assert.Equal("Active, VNAV descent", MaddogFma.ButtonState("VNAV", 14, 0, 18, 22));
        Assert.Equal("Capturing", MaddogFma.ButtonState("Altitude hold", 1, 0, 2, 6));
        Assert.Equal("Active, Speed", MaddogFma.ButtonState("SPD SEL", 1, 0, 3, 6));
        Assert.Equal("Off", MaddogFma.ButtonState("MACH SEL", 1, 0, 3, 6));
        Assert.Equal("Active, E P R climb", MaddogFma.ButtonState("EPR LIM", 2, 0, 4, 18));
        Assert.Null(MaddogFma.ButtonState("Autopilot", 1, 0, 3, 6));
    }

    /// <summary>The center pump lists were silent under NVDA (2026-12-21): the read before the move reports the OLD position, and
    /// written into the list before the screen reader looked, it read as no change.</summary>
    [Fact]
    public async Task A_picked_list_ignores_the_position_it_is_leaving()
    {
        const string pump = "MDX_ovhd_ctr_aft_pump_switch1", other = "MDX_ovhd_ctr_fwd_pump_switch1";
        var def = new MaddogXDefinition();
        using var announcer = new MSFSBlindAssist.Accessibility.ScreenReaderAnnouncer(IntPtr.Zero);
        bool Kept(string key) => def.ProcessSimVarUpdate(key, 2, announcer);
        TaskCompletionSource first = new(), second = new();
        int refreshed = 0;
        bool secondRan = false, keptAtRefresh = true;
        void Refresh() { refreshed++; keptAtRefresh = Kept(pump); }

        Assert.False(Kept(pump));
        var a = def.LatestAsync(pump, _ => first.Task, Refresh);
        Assert.True(Kept(pump));
        Assert.False(Kept(other));

        // a second pick while the first still moves: held until both are done
        var b = def.LatestAsync(pump, _ => { secondRan = true; return second.Task; }, Refresh);
        first.SetResult();
        await a;
        Assert.True(Kept(pump));
        Assert.Equal(0, refreshed);

        // a failed move lets go too, and only then is the aircraft's position asked for
        second.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => b);
        Assert.True(secondRan);
        Assert.False(Kept(pump));
        Assert.Equal(1, refreshed);
        Assert.False(keptAtRefresh);
    }

    [Fact]
    public void The_modes_row_says_the_whole_annunciator()
    {
        Assert.Equal("Steering Heading hold, Land armed. Pitch Altitude hold, Altitude armed. Thrust Speed.", MaddogFma.Summary(6, 1, 1, 3, 5));
        Assert.Equal("Steering no mode. Pitch no mode. Thrust no mode.", MaddogFma.Summary(0, 0, 0, 0, 0));
    }
}
