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
/// DV817 in a sealed toy room: the URC values (<see cref="UrcTunables"/>) read their defaults in a new world, the dev command
/// <c>urc</c> lists, sets, refuses and resets them per world, each moved number changes what a puddle does, and a world at its
/// defaults hashes as one that never read them. <c>urc boil</c> changes a boil rule's temperature live and resets it to the
/// starting table, not the built-in one. The room's air is 320 K, above the condensation point.
/// </summary>
public class UrcTunablesTests
{
    private const int Width = 15, Height = 9, Y = 4;

    private readonly ITestOutputHelper _output;

    public UrcTunablesTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Juice(atom a) => Amount(a, typeof(datum_reagent_consumable_orangejuice));

    private static float Volume(atom a) => a == null || QDELETED(a) ? 0 : Holder(a).total_volume;

    private static AudioRoom Room()
    {
        var r = new AudioRoom(Width, Height, seed: 8170);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                    {
                        gas.temperature = 320;
                        gas.temperature_archived = 320;
                    }
                }
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static string Urc(params string[] words) => DevCommands.Urc(words);

    private static obj_effect_decal_cleanable_mixed_spill Puddle(int x, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(x));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    private static obj_item_reagent_containers_cup_beaker_large Beaker(int x, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(x, Y + 2));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        return beaker;
    }

    /// <summary>Splashes <paramref name="units"/> of orange juice onto (<paramref name="x"/>, Y) from a large beaker, which it returns.</summary>
    private static obj_item_reagent_containers_cup_beaker_large SplashJuice(int x, float units)
    {
        var beaker = Beaker(x, (typeof(datum_reagent_consumable_orangejuice), units));
        Waiting.NoSleep(beaker.splash_reagents(Floor(x)));
        return beaker;
    }

    [Fact]
    public void T1_every_entry_reads_its_default_in_a_new_world_and_urc_lists_them_all()
    {
        var r = Room();
        string list = r.In(() =>
        {
            foreach (UrcTunables.Entry e in UrcTunables.All)
                Assert.Equal(e.Default, e.Value);
            return Urc();
        });
        _output.WriteLine(list);
        _output.WriteLine($"T1: {UrcTunables.All.Count} entries");
        Assert.Equal(51, UrcTunables.All.Count);
        Assert.Equal(UrcTunables.All.Count + 1, list.Split('\n').Length);
        foreach (UrcTunables.Entry e in UrcTunables.All)
            Assert.Contains(e.Name + " = ", list);
        Assert.Contains("puddle.capacity = 100 u (default 100, 10 to 1000)", list);
        Assert.Equal("puddle.capacity = 100 u (default 100, 10 to 1000): units of liquid one floor tile holds", r.In(() => Urc("puddle.capacity")));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2a_capacity_a_60_u_splash_spreads_past_one_tile_at_50_and_stays_on_one_at_the_default()
    {
        var r = Room();
        r.In(() =>
        {
            Assert.Contains("puddle.capacity = 50 u", Urc("puddle.capacity", "50"));
            SplashJuice(4, 60);
            Assert.Equal(50, Juice(FloorPuddle.On(Floor(4))), 0.01f);
            float beside = Juice(FloorPuddle.On(Floor(3))) + Juice(FloorPuddle.On(Floor(5))) + Juice(FloorPuddle.On(Floor(4, Y - 1))) + Juice(FloorPuddle.On(Floor(4, Y + 1)));
            Assert.Equal(10, beside, 0.01f);

            Urc("reset", "puddle.capacity");
            SplashJuice(11, 60);
            Assert.Equal(60, Juice(FloorPuddle.On(Floor(11))), 0.01f);
            Assert.Null(FloorPuddle.On(Floor(12)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2b_spread_tiles_at_1_nothing_spreads_and_the_rest_stays_in_the_beaker()
    {
        var r = Room();
        r.In(() =>
        {
            Urc("puddle.capacity", "10");
            Urc("puddle.spread_tiles", "1");
            var first = SplashJuice(4, 30);
            Assert.Equal(10, Juice(FloorPuddle.On(Floor(4))), 0.01f);
            Assert.Null(FloorPuddle.On(Floor(5)));
            Assert.Equal(20, Juice(first), 0.01f);

            Urc("reset", "puddle.spread_tiles");
            var second = SplashJuice(11, 30);
            Assert.Equal(10, Juice(FloorPuddle.On(Floor(11))), 0.01f);
            Assert.Equal(0, Volume(second), 0.01f);
            Assert.NotNull(FloorPuddle.On(Floor(12)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2c_drying_seconds_a_puddle_tick_dries_2_s_over_the_value()
    {
        var r = Room();
        r.In(() =>
        {
            Urc("puddle.drying_seconds", "20");
            var slow = Puddle(4, (typeof(datum_reagent_water), 30));
            slow.process(2);
            Assert.Equal(30 - 2f / 20, Amount(slow, typeof(datum_reagent_water)), 0.001f);

            Urc("reset", "puddle.drying_seconds");
            var fast = Puddle(11, (typeof(datum_reagent_water), 30));
            fast.process(2);
            Assert.Equal(30 - 2f / 1.5f, Amount(fast, typeof(datum_reagent_water)), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2d_touch_units_a_barefoot_step_takes_the_value_of_the_mix()
    {
        var r = Room();
        var walker = r.Dummy(2, Y);
        r.In(() =>
        {
            Assert.Null(walker.shoes);
            Urc("puddle.touch_units", "4");
            var p = Puddle(3, (typeof(datum_reagent_consumable_orangejuice), 30));
            Waiting.NoSleep(walker.forceMove(Floor(3)));
            Assert.Equal(26, Volume(p), 0.01f);

            Urc("reset", "puddle.touch_units");
            var q = Puddle(4, (typeof(datum_reagent_consumable_orangejuice), 30));
            Waiting.NoSleep(walker.forceMove(Floor(4)));
            Assert.Equal(29, Volume(q), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2e_drink_seconds_the_gulp_comes_after_the_value()
    {
        var r = Room();
        var drinker = r.Dummy(3, Y);
        var p = r.In(() =>
        {
            Urc("puddle.drink_seconds", "0.5");
            var p = Puddle(4, (typeof(datum_reagent_consumable_orangejuice), 30));
            Waiting.Detach(FloorPuddle.Drink(p, drinker));
            return p;
        });
        r.Step(Second);
        Assert.Equal(25, r.In(() => Volume(p)), 0.01f);

        r.In(() =>
        {
            Urc("reset", "puddle.drink_seconds");
            Waiting.Detach(FloorPuddle.Drink(p, drinker));
        });
        r.Step(Second);
        Assert.Equal(25, r.In(() => Volume(p)), 0.01f); // still kneeling at 1 s of 2
        r.Step(2 * Second);
        Assert.Equal(20, r.In(() => Volume(p)), 0.01f);
        r.AssertNoRuntimes();
    }

    /// <summary>The longest wet time left on the floor at (<paramref name="x"/>, Y), in deciseconds; 0 when dry.</summary>
    private static float WetTime(int x)
    {
        if (Floor(x).GetComponent(typeof(datum_component_wet_floor)) is not datum_component_wet_floor wet)
            return 0;
        float longest = 0;
        foreach (object strength in Dm.each(wet.time_left_list))
            longest = max(longest, Dm.num(wet.time_left_list[strength]));
        return longest;
    }

    [Fact]
    public void T2f_wet_floor_seconds_a_water_puddle_keeps_its_floor_wet_that_long()
    {
        var r = Room();
        var (slow, fast) = r.In(() =>
        {
            Urc("puddle.wet_floor_seconds", "20");
            var slow = Puddle(4, (typeof(datum_reagent_water), 30));
            slow.process(2);
            Urc("reset", "puddle.wet_floor_seconds");
            var fast = Puddle(11, (typeof(datum_reagent_water), 30));
            fast.process(2);
            return (WetTime(4), WetTime(11));
        });
        _output.WriteLine($"T2f: wet time {slow} ds at 20 s, {fast} ds at the default");
        Assert.True(slow >= 20 * SECONDS - 1, $"{slow}");
        Assert.True(fast <= 3 * SECONDS + 1, $"{fast}");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T2g_big_icon_units_a_30_u_puddle_is_small_under_40_and_big_at_the_default()
    {
        var r = Room();
        r.In(() =>
        {
            Urc("puddle.big_icon_units", "40");
            var p = Puddle(4, (typeof(datum_reagent_consumable_orangejuice), 30));
            Waiting.NoSleep(p.update_puddle());
            Assert.Equal("hitsplatter1", p.icon_state);

            Urc("reset", "puddle.big_icon_units");
            Waiting.NoSleep(p.update_puddle());
            Assert.Equal("floor1", p.icon_state);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T3_a_value_set_in_one_world_leaves_another_at_its_default()
    {
        var a = Room();
        var b = Room();
        a.In(() => Urc("puddle.capacity", "50"));
        Assert.Equal(50, a.In(() => UrcTunables.PuddleCapacity.Value));
        Assert.Equal(100, b.In(() => UrcTunables.PuddleCapacity.Value));
        Assert.Equal(100, UrcTunables.PuddleCapacity.Value); // outside a world: the default
    }

    [Fact]
    public void T4_out_of_range_is_refused_with_the_range_and_the_value_stays()
    {
        var r = Room();
        r.In(() =>
        {
            Urc("puddle.capacity", "50");
            foreach (string bad in new[] { "5", "1001", "NaN", "Infinity", "lots" })
            {
                string reply = Urc("puddle.capacity", bad);
                _output.WriteLine($"T4: {bad}: {reply}");
                Assert.Equal($"puddle.capacity takes 10 to 1000 u; '{bad}' refused", reply);
                Assert.Equal(50, UrcTunables.PuddleCapacity.Value);
            }
            Assert.StartsWith("no URC value 'puddle.size'", Urc("puddle.size", "5"));
        });
    }

    [Fact]
    public void T5_a_world_at_its_defaults_hashes_as_one_that_never_read_them_and_a_change_shows()
    {
        var r = Room();
        ulong untouched = r.World.ComputeStateHash();
        Assert.Equal(100, r.In(() => UrcTunables.PuddleCapacity.Value)); // the values exist from here
        Assert.Equal(untouched, r.World.ComputeStateHash());
        r.In(() => Urc("puddle.capacity", "50"));
        Assert.NotEqual(untouched, r.World.ComputeStateHash());
        r.In(() => Urc("puddle.capacity", "100"));
        Assert.Equal(untouched, r.World.ComputeStateHash());
        r.In(() => Urc("boil", "/datum/reagent/water", "350"));
        Assert.NotEqual(untouched, r.World.ComputeStateHash());
        r.In(() => Urc("reset"));
        Assert.Equal(untouched, r.World.ComputeStateHash());
    }

    [Fact]
    public void T5a_a_preset_is_refused_and_nothing_changes()
    {
        var r = Room();
        ulong before = r.World.ComputeStateHash();
        string reply = r.In(() => Urc("preset", "anything"));
        Assert.Equal("no URC preset 'anything'; the presets: real, tg", reply);
        Assert.Equal(before, r.World.ComputeStateHash());
        foreach (UrcTunables.Entry e in UrcTunables.All)
            Assert.Equal(e.Default, r.In(() => e.Value));
    }

    private static float BoilsOf(World world, Type reagent) => BoilTable.Of(world).Rules.Single(rule => rule.Reagent == reagent).Boils ?? float.NaN;

    [Fact]
    public void T6_a_water_puddle_boils_at_the_temperature_urc_boil_sets_and_not_after_reset()
    {
        var r = Room();
        r.In(() =>
        {
            Assert.Equal("/datum/reagent/water now boils at 350 K", Urc("boil", "/datum/reagent/water", "350"));
            var p = Puddle(4, (typeof(datum_reagent_water), 30));
            Holder(p).set_temperature(360);
            Assert.Equal(0, Amount(p, typeof(datum_reagent_water)), 4);

            Urc("reset", "boil");
            var q = Puddle(11, (typeof(datum_reagent_water), 30));
            Holder(q).set_temperature(360);
            Assert.Equal(30, Amount(q, typeof(datum_reagent_water)), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T7_hydrogen_set_to_boil_at_any_temperature_leaves_a_10_K_splash_and_stays_after_reset()
    {
        var r = Room();
        r.In(() =>
        {
            Assert.Equal("/datum/reagent/hydrogen now boils at any temperature", Urc("boil", "/datum/reagent/hydrogen", "ANY"));
            var cold = Beaker(4, (typeof(datum_reagent_hydrogen), 10));
            Holder(cold).set_temperature(10);
            Waiting.NoSleep(cold.splash_reagents(Floor(4)));
            Assert.Null(FloorPuddle.On(Floor(4)));

            Urc("reset", "boil");
            var again = Beaker(11, (typeof(datum_reagent_hydrogen), 10));
            Holder(again).set_temperature(10);
            Waiting.NoSleep(again.splash_reagents(Floor(11)));
            Assert.Equal(10, Amount(FloorPuddle.On(Floor(11)), typeof(datum_reagent_hydrogen)), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void T8_a_reagent_without_a_rule_or_a_bad_temperature_is_refused_and_the_table_stays()
    {
        var r = Room();
        r.In(() =>
        {
            IReadOnlyList<BoilRule> before = BoilTable.Current.Rules;
            Assert.Equal("no boil rule for '/datum/reagent/oxygen' (urc boil lists them)", Urc("boil", "/datum/reagent/oxygen", "100"));
            Assert.Equal("'-1' is neither a temperature in kelvin nor ANY", Urc("boil", "/datum/reagent/water", "-1"));
            Assert.Equal("'NaN' is neither a temperature in kelvin nor ANY", Urc("boil", "/datum/reagent/water", "NaN"));
            Assert.Same(before, BoilTable.Current.Rules);
        });
    }

    [Fact]
    public void T9_reset_restores_the_configs_starting_temperature_not_the_built_in_one()
    {
        var r = Room();
        BoilTable.Of(r.World).Set([.. BoilTable.DefaultRules.Select(rule => rule.Reagent == typeof(datum_reagent_water) ? rule with { Boils = 380 } : rule)], null);
        r.In(() => Urc("boil", "/datum/reagent/water", "360"));
        Assert.Equal(360, BoilsOf(r.World, typeof(datum_reagent_water)));
        string list = r.In(() => Urc("boil"));
        _output.WriteLine(list);
        Assert.Contains("/datum/reagent/water: 360 K (starting 380 K)", list);
        r.In(() => Urc("reset", "boil"));
        Assert.Equal(380, BoilsOf(r.World, typeof(datum_reagent_water)));
    }

    [Fact]
    public void T10_a_boil_temperature_set_in_one_world_leaves_another_unchanged()
    {
        var a = Room();
        var b = Room();
        a.In(() => Urc("boil", "/datum/reagent/water", "350"));
        Assert.Equal(350, BoilsOf(a.World, typeof(datum_reagent_water)));
        Assert.Equal((float)WATER_BOILING_POINT, BoilsOf(b.World, typeof(datum_reagent_water)));
    }
}
