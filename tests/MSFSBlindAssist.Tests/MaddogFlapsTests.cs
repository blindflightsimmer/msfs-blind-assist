using System.Globalization;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Tests.FirstOfficer;
using E = MSFSBlindAssist.FirstOfficer.Maddog.MaddogStateEvaluator;

namespace MSFSBlindAssist.Tests;

/// <summary>The Maddog's flap lever and its dial-a-flap detent. The lever figures were read off the aircraft on 2026-12-22 (MD-83, SP1).</summary>
public class MaddogFlapsTests
{
    [Theory]
    [InlineData(25.0, 0)]        // stowed: the module holds -5 and the drum shows 25
    [InlineData(25.1, 0)]        // one wheel notch from stowed
    [InlineData(29.9, 0)]
    [InlineData(5.0, 5)]
    [InlineData(20.0, 20)]
    [InlineData(24.0, 24)]
    public void The_drum_shows_a_dialled_angle_as_itself(double drum, double degrees) => Assert.Equal(degrees, MaddogFlaps.Dialled(drum), 3);

    [Theory]
    [InlineData(0, 0u)] [InlineData(5, 1000u)] [InlineData(20, 2500u)] [InlineData(24, 2900u)]
    public void The_selector_command_carries_hundredths_above_500(int degrees, uint parameter) => Assert.Equal(parameter, MaddogFlaps.DialParameter(degrees));

    [Fact]
    public void The_dial_offers_what_the_manual_allows()
    {
        Assert.Equal(Enumerable.Range(0, 25).Except(new[] { 14 }), MaddogFlaps.DialChoices.Keys.Select(k => (int)k));
        Assert.Equal("Stowed", MaddogFlaps.DialChoices[0]);
    }

    /// <summary>A dialled angle is a seventh stop, and every fixed stop above it moves up by one.</summary>
    [Theory]
    [InlineData(0, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(5, new[] { 0, 1, 3, 4, 5, 6 })]
    [InlineData(12, new[] { 0, 1, 2, 4, 5, 6 })]
    [InlineData(20, new[] { 0, 1, 2, 3, 5, 6 })]
    public void The_fixed_stops_make_room_for_the_dialled_one(double dial, int[] stops) =>
        Assert.Equal(stops, Enumerable.Range(0, 6).Select(d => MaddogFlaps.Stop(d, dial)!.Value));

    [Theory]
    [InlineData(5, 2, 51.173)] [InlineData(8, 2, 55.353)] [InlineData(12, 3, 60.926)] [InlineData(20, 4, 72.070)]
    public void The_dialled_stop_sits_between_its_neighbours(double dial, int stop, double lever)
    {
        Assert.Equal(stop, MaddogFlaps.Stop(MaddogFlaps.Dial, dial));
        Assert.Equal(lever, MaddogFlaps.LeverAt(MaddogFlaps.Dial, dial), 2);
    }

    [Fact]
    public void Without_a_dialled_angle_there_is_no_dialled_stop() => Assert.Null(MaddogFlaps.Stop(MaddogFlaps.Dial, 0));

    [Theory]
    [InlineData(0, 0.0)] [InlineData(1, 44.0)] [InlineData(2, 59.532)] [InlineData(3, 65.105)] [InlineData(4, 83.217)] [InlineData(5, 99.935)]
    public void Every_fixed_detent_is_known_by_the_lever(int detent, double lever)
    {
        Assert.Equal(lever, MaddogFlaps.LeverAt(detent, 0), 2);
        Assert.Equal(detent, MaddogFlaps.DetentOf(lever));
        Assert.Null(MaddogFlaps.DialledAt(lever));
        Assert.Equal(MaddogXDefinition.FlapDetents[detent], MaddogFlaps.Words(lever));
    }

    [Theory]
    [InlineData(51.173, "Flaps 5, takeoff detent")]
    [InlineData(58.14, "Flaps 10, takeoff detent")]     // the map's coarse match calls this 11
    [InlineData(62.32, "Flaps 13, takeoff detent")]
    [InlineData(72.07, "Flaps 20, takeoff detent")]
    public void A_dialled_lever_says_its_own_angle(double lever, string words)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(MaddogFlaps.Dial, MaddogFlaps.DetentOf(lever));
            Assert.Equal(words, MaddogFlaps.Words(lever));
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    /// <summary>The First Officer must never take flaps 5 for flaps up, whatever the simulator's own flap index says there.</summary>
    [Theory]
    [InlineData(1, 51.173, 2)] [InlineData(0, 51.173, 2)] [InlineData(4, 72.07, 3)] [InlineData(1, 60.926, 3)]
    [InlineData(1, 44, 1)] [InlineData(4, 83.217, 4)] [InlineData(2, 44, 2)]
    public void The_first_officer_reads_a_dialled_lever_as_takeoff_flaps(double index, double lever, double position)
    {
        var s = new E();
        s.SetSimConnect(SeededSimConnectCache.ConnectedWith((E.Flaps, index), (E.FlapLever, lever)));
        Assert.Equal(position, s.GetValue(E.Flaps));
    }

    [Fact]
    public void The_first_officer_falls_back_on_the_index_when_the_lever_is_unread()
    {
        var s = new E();
        s.SetSimConnect(SeededSimConnectCache.ConnectedWith((E.Flaps, 3)));
        Assert.Equal(3, s.GetValue(E.Flaps));
    }

    [Fact]
    public void The_dial_and_its_detent_are_lists_on_the_flap_panel()
    {
        var def = new MaddogXDefinition();
        var vars = def.GetVariables();
        var panel = def.GetPanelControls()[MaddogXDefinition.FlapPanel];
        Assert.Contains(MaddogXDefinition.FlapSelectorKey, panel);
        Assert.Equal(panel.IndexOf(MaddogFlaps.LeverKey), panel.IndexOf(MaddogXDefinition.FlapSelectorKey) + 1);   // dialled first, then the lever
        Assert.DoesNotContain(MaddogXDefinition.FlapSelectorKey, def.GetPanelDisplayVariables()[MaddogXDefinition.FlapPanel]);

        var dial = vars[MaddogXDefinition.FlapSelectorKey];
        Assert.Equal("Stowed", dial.ValueDescriptions[dial.DescriptionKeyFor(25)]);
        Assert.Equal("5 degrees", dial.ValueDescriptions[dial.DescriptionKeyFor(5)]);

        var lever = vars[MaddogFlaps.LeverKey];
        Assert.Equal(7, lever.ValueDescriptions.Count);
        Assert.Equal("Takeoff detent, the dialled angle", lever.ValueDescriptions[lever.DescriptionKeyFor(51.173)]);
        Assert.Equal("11", lever.ValueDescriptions[lever.DescriptionKeyFor(59.532)]);
        // last in the list, so arrowing between the fixed detents never picks it
        Assert.Equal(lever.ValueDescriptions.Keys.Max(), lever.DescriptionKeyFor(72.07));
    }
}
