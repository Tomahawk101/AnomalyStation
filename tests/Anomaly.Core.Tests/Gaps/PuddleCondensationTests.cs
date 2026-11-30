using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;
using static Anomaly.Core.Tests.Gaps.GapsHarness;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV808 in a sealed toy room at 293.15 K: water vapor that tg's reaction condenses on a solid floor lands as water in the
/// tile's puddle (20 u a mole), only as much as the puddle has room for; the condensation's own wash spares the puddle; and a
/// puddle's water does not dry (DV805) into air that would condense it straight back.
/// </summary>
public class PuddleCondensationTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleCondensationTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Vapor(turf_open t) => Dm.num(t.air.moles[typeof(datum_gas_water_vapor)]);

    private static float Water(obj_effect_decal_cleanable_mixed_spill p)
        => p == null || QDELETED(p) ? 0 : Dm.num(Holder(p).get_reagent_amount(typeof(datum_reagent_water)));

    private static AudioRoom Room()
    {
        var r = new AudioRoom(Width, Height, seed: 8170);
        // The toy room's floor is indestructible, not a solid floor a puddle lies on: lay iron everywhere, so vapor that drifts
        // condenses into puddles wherever it goes.
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x = X, int y = Y)
        => locate(x, y, 1) as turf_open_floor_iron ?? (turf_open_floor)Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));

    // tg's own way to put gas on a tile; it also wakes the tile for the air subsystem, so the gas moves and reacts.
    private static void AddVapor(turf_open t, float moles)
        => t.atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_WATER_VAPOR, moles, t.air.temperature));

    private static obj_effect_decal_cleanable_mixed_spill Puddle(turf t, Type reagent, float units)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(t);
        Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    private static void Pass(turf_open t) => Waiting.NoSleep(t.air.react(t));

    /// <summary>Every tile's puddle water plus 20 times every tile's vapor.</summary>
    private static float TotalWater()
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
            {
                turf t = locate(x, y, 1);
                total += Water(FloorPuddle.On(t));
                if (t is turf_open { air: datum_gas_mixture }) total += FloorPuddle.UnitsPerMole * Vapor((turf_open)t);
            }
        return total;
    }

    [Fact]
    public void A1_condensing_vapor_lands_as_water_in_a_new_puddle_at_the_airs_temperature()
    {
        var r = Room();
        r.In(() =>
        {
            var t = Floor();
            AddVapor(t, MOLES_GAS_VISIBLE);
            float before = Vapor(t), air = t.air.temperature;
            Pass(t);
            var p = FloorPuddle.On(t);
            Assert.NotNull(p);
            Assert.Equal(5, Water(p), 2);
            Assert.Equal(before - MOLES_GAS_VISIBLE, Vapor(t), 4);
            Assert.InRange(Holder(p).chem_temp, air - 0.5f, air + 0.5f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A2a_vapor_condensing_over_a_minute_loses_no_water()
    {
        var r = Room();
        float before = r.In(() =>
        {
            AddVapor(Floor(), 2);
            return TotalWater();
        });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        r.Step(60 * Second);
        _output.WriteLine($"A2a: 60 s took {clock.ElapsedMilliseconds} ms");
        float after = r.In(TotalWater);
        _output.WriteLine($"A2a: total water {before} -> {after} u");
        Assert.Equal(before, after, 0.1f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A2b_a_drying_water_puddle_over_a_minute_loses_no_water()
    {
        var r = Room();
        float before = r.In(() =>
        {
            Puddle(Floor(), typeof(datum_reagent_water), 100);
            return TotalWater();
        });
        r.Step(60 * Second);
        float after = r.In(TotalWater);
        _output.WriteLine($"A2b: total water {before} -> {after} u");
        Assert.Equal(before, after, 0.1f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A3_a_full_puddle_takes_no_vapor_and_a_nearly_full_one_only_what_fits()
    {
        var r = Room();
        r.In(() =>
        {
            var full = Floor();
            var p = Puddle(full, typeof(datum_reagent_water), 100);
            AddVapor(full, 1);
            float before = Vapor(full);
            Pass(full);
            Assert.Equal(before, Vapor(full), 4);
            Assert.Equal(100, Holder(p).total_volume, 2);

            var near = Floor(X + 3);
            var q = Puddle(near, typeof(datum_reagent_water), 98);
            AddVapor(near, 1);
            before = Vapor(near);
            Pass(near);
            Assert.Equal(100, Holder(q).total_volume, 2);
            Assert.Equal(before - 0.1f, Vapor(near), 4);
        });
        r.AssertNoRuntimes();
    }

    // In tg each wash or freeze costs the vapor it condenses; vapor a full puddle cannot take must not buy them over and over.
    [Theory]
    [InlineData(293.15f)]
    [InlineData(150f)]
    public void A3b_a_full_puddle_under_vapor_is_not_washed_wetted_or_frozen_pass_after_pass(float temperature)
    {
        var r = Room();
        r.In(() =>
        {
            var t = Floor();
            t.air.temperature = temperature;
            t.air.temperature_archived = temperature;
            var p = Puddle(t, typeof(datum_reagent_consumable_orangejuice), 100);
            AddVapor(t, 1);
            float before = Vapor(t);
            var dirt = Dm.@new<obj_effect_decal_cleanable_dirt>(t); // one decal: a second would merge into it (cleanable.dm:106)
            for (int pass = 1; pass <= 5; pass++)
            {
                Pass(t);
                Assert.False(QDELETED(dirt), $"pass {pass} washed the tile");
                Assert.Null(t.GetComponent(typeof(datum_component_wet_floor)));
                Assert.Equal(before, Vapor(t), 4);
                Assert.Equal(100, Holder(p).total_volume, 2);
            }
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A4_condensing_on_a_juice_puddle_adds_water_and_keeps_the_puddle()
    {
        var r = Room();
        r.In(() =>
        {
            var t = Floor();
            var p = Puddle(t, typeof(datum_reagent_consumable_orangejuice), 30);
            AddVapor(t, MOLES_GAS_VISIBLE);
            Pass(t);
            Assert.Same(p, FloorPuddle.On(t));
            Assert.Equal(30, Dm.num(Holder(p).get_reagent_amount(typeof(datum_reagent_consumable_orangejuice))), 2);
            Assert.Equal(5, Water(p), 2);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A4b_a_puddle_marked_for_condensation_survives_its_wash_and_an_unmarked_one_does_not()
    {
        var r = Room();
        r.In(() =>
        {
            var t = Floor();
            var p = Puddle(t, typeof(datum_reagent_consumable_orangejuice), 30);
            var marked = FloorPuddle.SpareFromWash(t);
            Assert.Same(p, marked);
            Waiting.NoSleep(p.wash(CLEAN_WASH));
            Assert.False(QDELETED(p));
            Assert.Equal(30, Holder(p).total_volume, 2);
            FloorPuddle.EndSparing(marked);
            Waiting.NoSleep(p.wash(CLEAN_WASH));
            Assert.True(QDELETED(p));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A5_any_other_wash_still_washes_a_puddle_away()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle(Floor(), typeof(datum_reagent_consumable_orangejuice), 30);
            Waiting.NoSleep(p.wash(CLEAN_WASH));
            Assert.True(QDELETED(p));
        });
        r.AssertNoRuntimes();
    }

    private static float HeldAir(float kelvin, int seconds)
    {
        var r = Room();
        turf_open_floor t = null;
        obj_effect_decal_cleanable_mixed_spill p = null;
        void Hold()
        {
            t.air.temperature = kelvin;
            t.air.temperature_archived = kelvin;
            t.air.assert_gas(typeof(datum_gas_water_vapor));
            t.air.moles[typeof(datum_gas_water_vapor)] = 0.24f;
        }
        r.In(() =>
        {
            t = Floor();
            p = Puddle(t, typeof(datum_reagent_water), 30);
            Hold();
        });
        for (int tick = 0; tick < seconds * Second; tick++)
        {
            r.Step();
            r.In(Hold);
        }
        float water = r.In(() => Water(p));
        bool wet = r.In(() => t.GetComponent(typeof(datum_component_wet_floor)) != null);
        Assert.True(wet, "the floor under the puddle is wet");
        r.AssertNoRuntimes();
        return water;
    }

    [Fact]
    public void A6a_water_does_not_dry_into_air_at_the_condensation_threshold()
        => Assert.Equal(30, HeldAir(T20C, 10), 2);

    [Fact]
    public void A6b_water_dries_as_before_into_warm_air()
    {
        float water = HeldAir(310, 10);
        _output.WriteLine($"A6b: 30 u -> {water} u at 310 K");
        Assert.InRange(30 - water, 10 / 1.5f - 1, 10 / 1.5f + 1);
    }

    [Fact]
    public void A7_vapor_below_the_deposition_point_lands_cold_and_the_floor_is_permafrost()
    {
        var r = Room();
        r.In(() =>
        {
            var t = Floor();
            t.air.temperature = 150;
            t.air.temperature_archived = 150;
            AddVapor(t, MOLES_GAS_VISIBLE);
            Pass(t);
            var p = FloorPuddle.On(t);
            Assert.NotNull(p);
            float ice = Dm.num(Holder(p).get_reagent_amount(typeof(datum_reagent_consumable_ice)));
            Assert.Equal(5, Water(p) + ice / 1.09f, 2); // tg's ice recipe makes 1.09 u of ice a unit of water (others.dm:944)
            var wet = t.GetComponent(typeof(datum_component_wet_floor)) as datum_component_wet_floor;
            Assert.NotNull(wet);
            Assert.True(Dm.eq(wet.highest_strength, TURF_WET_PERMAFROST));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A8_over_a_groundless_tile_the_vapor_goes_as_in_tg()
    {
        var r = Room();
        r.In(() =>
        {
            var t = (turf_open)Waiting.NoSleep(locate(X, Y, 1).ChangeTurf(typeof(turf_open_water))); // groundless here: space and water (is_helpers.cs:515)
            Assert.True(isgroundlessturf(t));
            AddVapor(t, MOLES_GAS_VISIBLE);
            float before = Vapor(t);
            Pass(t);
            Assert.Equal(before - MOLES_GAS_VISIBLE, Vapor(t), 4);
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                    Assert.Null(FloorPuddle.On(locate(x, y, 1)));
        });
        r.AssertNoRuntimes();
    }
}
