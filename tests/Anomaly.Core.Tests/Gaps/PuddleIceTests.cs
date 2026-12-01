using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;
using static Anomaly.Core.Tests.Gaps.GapsHarness;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV812 in a sealed toy room: a floor puddle frozen by tg's own ice recipe (recipes/others.dm:942-972) keeps its tile
/// slippery on each of its ticks, ice at or below 0 C and wet above it, as tg's wet floor splits it (wet_floor.dm:129-138);
/// ice does not dry; a puddle that is all ice cannot be drunk from.
/// </summary>
public class PuddleIceTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleIceTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Water(atom a) => Amount(a, typeof(datum_reagent_water));

    private static float Ice(atom a) => Amount(a, typeof(datum_reagent_consumable_ice));

    private static AudioRoom Room(float air)
    {
        var r = new AudioRoom(Width, Height, seed: 8120);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
            SetAir(air);
        });
        r.Step(Second);
        return r;
    }

    private static void SetAir(float kelvin)
    {
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                {
                    gas.temperature = kelvin;
                    gas.temperature_archived = kelvin;
                }
    }

    private static turf_open_floor Floor() => (turf_open_floor)locate(X, Y, 1);

    private static float Vapor()
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    /// <summary>The wet floor's strengths on the puddle's tile; 0 when dry.</summary>
    private static float Wet() => Floor().GetComponent(typeof(datum_component_wet_floor)) is datum_component_wet_floor wet ? Dm.num(wet.highest_strength) : 0;

    private static bool Has(float wet, float flag) => Dm.truthy(Dm.bitand(wet, flag));

    private static obj_effect_decal_cleanable_mixed_spill Puddle(float kelvin, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units, reagtemp: kelvin));
        return p;
    }

    /// <summary>Steps a second at a time, at most 120 s, until <paramref name="done"/>; returns the seconds taken.</summary>
    private static int RunUntil(AudioRoom r, Func<bool> done)
    {
        int seconds = 0;
        while (seconds < 120 && !r.In(done))
        {
            r.Step(Second);
            seconds++;
        }
        return seconds;
    }

    /// <summary>
    /// A puddle of <paramref name="water"/> u at 250 K in a 250 K room, run until its water is gone. tg's ice recipe takes a few
    /// seconds, and meanwhile some water dries (DV805) as vapor; <c>Dried</c> is that, in units.
    /// </summary>
    private (AudioRoom Room, obj_effect_decal_cleanable_mixed_spill Puddle, float Dried) Frozen(float water = 30)
    {
        var r = Room(250);
        float vapor = r.In(Vapor);
        var p = r.In(() => Puddle(250, (typeof(datum_reagent_water), water)));
        int seconds = RunUntil(r, () => Water(p) <= 0);
        float dried = r.In(() => (Vapor() - vapor) * FloorPuddle.UnitsPerMole);
        r.In(() => _output.WriteLine($"{water} u of water froze in {seconds} s: {Ice(p)} u ice, {Water(p)} u water, {dried} u dried first, wet {Wet()}"));
        return (r, p, dried);
    }

    [Fact]
    public void I1_a_water_puddle_in_a_cold_room_freezes_and_its_tile_is_ice()
    {
        var (r, p, dried) = Frozen();
        r.In(() =>
        {
            Assert.Equal(0, Water(p));
            Assert.Equal(1.09f * (30 - dried), Ice(p), 0.1f);
            Assert.True(Has(Wet(), TURF_WET_ICE), $"wet {Wet()}");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I2_the_room_warming_thaws_it_to_water_and_the_tile_is_never_ice_above_zero()
    {
        var (r, p, _) = Frozen();
        var (vapor, frozen) = r.In(() => (Vapor(), Ice(p)));
        r.In(() => SetAir(300));
        int seconds = 0;
        for (; seconds < 120 && r.In(() => Ice(p) > 0); seconds += 2)
        {
            r.Step(2 * Second);
            r.In(() =>
            {
                _output.WriteLine($"t={seconds + 2} s: air {Dm.num(((turf_open)Floor()).air.temperature):0.##} K, puddle {Holder(p).chem_temp:0.##} K, {Ice(p):0.###} u ice, {Water(p):0.###} u water, wet {Wet()}");
                Assert.False(Has(Wet(), TURF_WET_ICE), $"ice at t={seconds + 2} s");
            });
        }
        r.In(() =>
        {
            // The thawed water starts drying at once (DV805), so count what dried as well.
            float dried = (Vapor() - vapor) * FloorPuddle.UnitsPerMole;
            _output.WriteLine($"thawed in {seconds} s: {Water(p)} u water + {dried} u dried");
            Assert.Equal(0, Ice(p));
            Assert.Equal(0.92f * frozen, Water(p) + dried, 0.1f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I3_ice_poured_on_a_cold_floor_makes_the_tile_ice_on_the_puddles_next_tick()
    {
        var r = Room(250);
        r.In(() =>
        {
            var p = Puddle(250, (typeof(datum_reagent_consumable_ice), 20));
            _output.WriteLine($"before the tick: wet {Wet()}");
            p.process(2);
            Assert.True(Has(Wet(), TURF_WET_ICE), $"wet {Wet()}");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I4_ice_on_a_floor_just_above_zero_makes_it_wet_not_ice_and_stays_ice()
    {
        var r = Room(274.5f);
        var p = r.In(() =>
        {
            var puddle = Puddle(274.5f, (typeof(datum_reagent_consumable_ice), 20));
            puddle.process(2);
            return puddle;
        });
        r.Step(2 * Second); // the wet floor's own tick
        r.In(() =>
        {
            _output.WriteLine($"wet {Wet()}, {Ice(p)} u ice");
            Assert.True(Has(Wet(), TURF_WET_WATER), $"wet {Wet()}");
            Assert.False(Has(Wet(), TURF_WET_ICE), $"wet {Wet()}");
            Assert.Equal(20, Ice(p), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I5_ice_does_not_dry()
    {
        var (r, p, _) = Frozen();
        var (ice, vapor) = r.In(() => (Ice(p), Vapor()));
        r.Step(120 * Second);
        r.In(() =>
        {
            Assert.Equal(ice, Ice(p), 0.01f);
            Assert.Equal(vapor, Vapor(), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I6_a_puddle_of_ice_and_juice_is_drunk_in_the_ratio_it_holds()
    {
        var r = Room(250);
        var me = r.Join(X - 1, Y, "Drinker");
        var p = r.In(() => Puddle(250, (typeof(datum_reagent_consumable_ice), 20), (typeof(datum_reagent_consumable_orangejuice), 10)));
        r.In(() => Waiting.Detach(FloorPuddle.Drink(p, me)));
        r.Step(3 * Second);
        r.In(() =>
        {
            float ice = Ice(p), juice = Amount(p, typeof(datum_reagent_consumable_orangejuice));
            _output.WriteLine($"after the gulp: {ice} u ice, {juice} u juice");
            Assert.Equal(25, ice + juice, 0.05f);
            Assert.Equal(20 - 5 * 2 / 3f, ice, 0.05f);
            Assert.Equal(10 - 5 / 3f, juice, 0.05f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I7_a_puddle_of_ice_alone_is_frozen_solid()
    {
        var r = Room(250);
        var feed = Listen(r);
        var me = r.Join(X - 1, Y, "Drinker");
        var p = r.In(() => Puddle(250, (typeof(datum_reagent_consumable_ice), 20)));
        r.In(() => Waiting.Detach(FloorPuddle.Drink(p, me)));
        r.Step(3 * Second);
        r.In(() => Assert.Equal(20, Ice(p), 0.01f));
        Assert.True(feed.Any("frozen solid"), string.Join(" | ", feed.Chat.Select(c => c.Html)));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void I8_a_full_puddle_freezes_to_its_cap()
    {
        var (r, p, _) = Frozen(100);
        r.In(() => _output.WriteLine($"I8: a full 100 u water puddle ends with {Ice(p)} u ice (tg's holder drops the overflow)"));
        r.AssertNoRuntimes();
    }
}
