using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tests.M4bAudio;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.DmShim.Dm;
using static Anomaly.Core.Tests.Gaps.GapsHarness;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Core.Tests.Gaps;

/// <summary>
/// DV845: a reagent storm is an endless outside source. Each hit on a tile, a thing on it or an open container carries the storm's
/// 5 u (WEATHER_REAGENT_VOLUME) times <c>weather.hit_scale</c>; the floor homes it fills take that much without draining the storm's
/// holder; mobs keep tg's 5 u TOUCH exposure; a shower still draws from its own holder. "One storm tick" on a tile or mob is a direct
/// call of tg's <c>weather_act_turf</c> or <c>weather_act_mob</c> on a storm made with tg's constructor.
/// </summary>
public class UrcWeatherTests(ITestOutputHelper output)
{
    private const int X = 8, Y = 6;

    /// <summary>A toy room of iron floor on a station level, its area the central hallway, with Bob at (3, 4).</summary>
    private static (AudioRoom R, mob_living_carbon_human Bob) Room(ulong seed)
    {
        var r = new AudioRoom(15, 11, seed: seed);
        mob_living_carbon_human bob = r.Join(3, 4, "Bob");
        r.In(() =>
        {
            GLOB.station_levels_cache.len = 1;
            GLOB.station_levels_cache[1] = TRUE;
            SSmapping.z_list = Dm.list(Dm.@new<datum_space_level>(1, "station", Dm.list(Dm.kv(ZTRAIT_STATION, TRUE))));
            var a = (area)Dm.@new(typeof(area_station_hallway_primary_central));
            foreach (turf t in Dm.each<turf>(block(2, 2, 1, 14, 10, 1)))
            {
                t.change_area((area)t.loc, a);
                if (t is turf_open and not turf_open_floor_iron)
                    Waiting.NoSleep(t.ChangeTurf(typeof(turf_open_floor_iron)));
            }
            a.requires_power = FALSE;
        });
        r.Step(Second);
        return (r, bob);
    }

    /// <summary>A rain storm of <paramref name="reagent"/> made by tg's constructor (weather.dm:141), not started.</summary>
    private static datum_weather Storm(AudioRoom r, Type reagent) => r.In(() =>
        (datum_weather)Dm.@new(typeof(datum_weather_particle_rain_storm), Dm.list(1), Dm.list(Dm.kv(WEATHER_FORCED_REAGENT, reagent))));

    private static float Held(AudioRoom r, datum_weather storm) => r.In(() => ((datum_reagents)storm.weather_reagent_holder.reagents).total_volume);

    private static void Act(AudioRoom r, datum_weather storm, int x = X, int y = Y) => r.In(() => Waiting.NoSleep(storm.weather_act_turf((turf_open)locate(x, y, 1))));

    private static float Units<T>(AudioRoom r, int x = X, int y = Y) where T : atom => r.In(() =>
        Dm.locate<T>(locate(x, y, 1)) is { reagents: datum_reagents holder } ? holder.total_volume : 0);

    private static float Pool(AudioRoom r, int x = X, int y = Y) => Units<obj_effect_decal_cleanable_fuel_pool>(r, x, y);

    private static obj_item_reagent_containers_cup_beaker Beaker(AudioRoom r) => r.In(() => Dm.@new<obj_item_reagent_containers_cup_beaker>(locate(X, Y, 1)));

    private static float In(AudioRoom r, atom a) => r.In(() => ((datum_reagents)a.reagents).total_volume);

    private static float WetSeconds(AudioRoom r, int x = X) => r.In(() =>
        ((turf_open)locate(x, Y, 1)).GetComponent(typeof(datum_component_wet_floor)) is datum_component_wet_floor wet ? Dm.num(wet.max_time_left()) / SECONDS : 0);

    private static void Scale(AudioRoom r, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find("weather.hit_scale"), value));

    [Fact]
    public void X1_X2_a_fuel_storm_tick_lands_5_u_in_a_pool_and_the_storm_keeps_its_5_u()
    {
        var (r, _) = Room(8451);
        var storm = Storm(r, typeof(datum_reagent_fuel));
        Assert.Equal(5, Held(r, storm), 0.001f);
        Act(r, storm);
        output.WriteLine($"X1: pool {Pool(r):0.00}, holder {Held(r, storm):0.00}");
        Assert.Equal(5, Pool(r), 0.01f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        Act(r, storm);
        output.WriteLine($"X2: pool {Pool(r):0.00}, holder {Held(r, storm):0.00}");
        Assert.Equal(10, Pool(r), 0.01f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X3_an_open_beaker_under_the_storm_fills_5_u_a_hit_until_full()
    {
        var (r, _) = Room(8453);
        var storm = Storm(r, typeof(datum_reagent_fuel));
        var beaker = Beaker(r);
        var seen = new List<float>();
        for (int hit = 1; hit <= 11; hit++)
        {
            Act(r, storm);
            seen.Add(In(r, beaker));
            Assert.Equal(Math.Min(5 * hit, 50), seen[^1], 0.01f);
            Assert.Equal(5, Held(r, storm), 0.001f);
        }
        output.WriteLine($"X3: beaker {string.Join(", ", seen.Select(v => v.ToString("0.00")))}; holder {Held(r, storm):0.00}");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X4_a_mob_under_the_storm_gets_tgs_5_u_touch()
    {
        var (r, bob) = Room(8454);
        var storm = Storm(r, typeof(datum_reagent_fuel));
        float stacks = r.In(() => bob.fire_stacks);
        r.In(() => Waiting.NoSleep(storm.weather_act_mob(bob)));
        float added = r.In(() => bob.fire_stacks) - stacks;
        output.WriteLine($"X4: fire stacks +{added:0.00} (tg: 5 u / 10), holder {Held(r, storm):0.00}");
        Assert.Equal(0.5f, added, 0.001f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X5_an_ant_storm_tick_lands_a_pile_of_5_u()
    {
        var (r, _) = Room(8455);
        var storm = Storm(r, typeof(datum_reagent_ants));
        Act(r, storm);
        float pile = Units<obj_effect_decal_cleanable_ants>(r);
        output.WriteLine($"X5: ant pile {pile:0.00}, holder {Held(r, storm):0.00}");
        Assert.Equal(5, pile, 0.01f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X6_a_blood_storm_tick_lands_a_backed_splatter_of_5_u()
    {
        var (r, _) = Room(8456);
        var storm = Storm(r, typeof(datum_reagent_blood));
        Act(r, storm);
        // a splatter's units are its backed bloodiness, as UrcSourceTests reads them (its holder is made when it is scooped)
        var (bloodiness, unbacked) = r.In(() => Dm.locate<obj_effect_decal_cleanable_blood>(locate(X, Y, 1)) is { } s ? (s.bloodiness, s.dm_unbacked) : (0f, 0f));
        float units = (bloodiness - unbacked) * BLOOD_TO_UNITS_MULTIPLIER;
        output.WriteLine($"X6: splatter {units:0.00} u, bloodiness {bloodiness:0.##}, unbacked {unbacked:0.##}, holder {Held(r, storm):0.00}");
        Assert.Equal(5, units, 0.01f);
        Assert.Equal(50, bloodiness, 0.01f);
        Assert.Equal(0, unbacked, 0.01f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    // tg's water makes a floor slippery for at least 10 s and adds 1.5 s a unit only to a floor already wet (wet_floor.dm add_wet),
    // so the hit's size shows on the second hit: 10 s, then 10 s plus 1.5 s for each unit of the hit.
    [Fact]
    public void X7_a_water_storm_tick_wets_the_floor_by_5_u_and_leaves_no_puddle()
    {
        var (r, _) = Room(8457);
        var storm = Storm(r, typeof(datum_reagent_water));
        Act(r, storm);
        float first = WetSeconds(r);
        Act(r, storm);
        float wet = WetSeconds(r);
        bool puddle = r.In(() => FloorPuddle.On(locate(X, Y, 1)) != null);
        output.WriteLine($"X7: wet {first:0.##} s after one hit, {wet:0.##} s after two (+{wet - first:0.##} s), puddle {puddle}, holder {Held(r, storm):0.00}");
        Assert.Equal(10, first, 0.01f);
        Assert.Equal(10 + 1.5f * 5, wet, 0.01f);
        Assert.False(puddle);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X8_a_fuel_storm_on_100_tiles_lands_5_u_on_each()
    {
        var (r, _) = Room(8458);
        var storm = Storm(r, typeof(datum_reagent_fuel));
        var tiles = r.In(() => Dm.each<turf_open>(block(2, 2, 1, 14, 10, 1)).Where(t => !(t.x == 3 && t.y == 4)).Take(100).Select(t => ((int)Dm.num(t.x), (int)Dm.num(t.y))).ToList());
        Assert.Equal(100, tiles.Count);
        foreach (var (x, y) in tiles)
            Act(r, storm, x, y);
        var pools = tiles.Select(t => Pool(r, t.Item1, t.Item2)).ToList();
        output.WriteLine($"X8: first {pools[0]:0.00}, then {string.Join(", ", pools.Skip(1).Take(4).Select(v => v.ToString("0.00")))} ...; {pools.Count(v => Math.Abs(v - 5) < 0.01f)} of 100 at 5.00; total {pools.Sum():0.00}; holder {Held(r, storm):0.00}");
        Assert.All(pools, v => Assert.Equal(5, v, 0.01f));
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X10_hit_scale_3_gives_tgs_tile_effects_and_15_u_to_homes_and_containers()
    {
        var (r, _) = Room(8460);
        Scale(r, 3);
        var fuel = Storm(r, typeof(datum_reagent_fuel));
        var beaker = Beaker(r);
        Act(r, fuel);
        var water = Storm(r, typeof(datum_reagent_water));
        Act(r, water, X + 2, Y);
        Act(r, water, X + 2, Y);
        float wet = WetSeconds(r, X + 2);
        output.WriteLine($"X10: pool {Pool(r):0.00}, beaker {In(r, beaker):0.00}, wet {wet:0.##} s after two water hits, holders {Held(r, fuel):0.00} and {Held(r, water):0.00}");
        Assert.Equal(15, Pool(r), 0.01f);
        Assert.Equal(15, In(r, beaker), 0.01f);
        Assert.Equal(10 + 1.5f * 15, wet, 0.01f);
        Assert.Equal(5, Held(r, fuel), 0.001f);
        Assert.Equal(5, Held(r, water), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X11_hit_scale_half_gives_2_5_u()
    {
        var (r, _) = Room(8461);
        Scale(r, 0.5f);
        var storm = Storm(r, typeof(datum_reagent_fuel));
        var beaker = Beaker(r);
        Act(r, storm);
        output.WriteLine($"X11: pool {Pool(r):0.00}, beaker {In(r, beaker):0.00}, holder {Held(r, storm):0.00}");
        Assert.Equal(2.5f, Pool(r), 0.01f);
        Assert.Equal(2.5f, In(r, beaker), 0.01f);
        Assert.Equal(5, Held(r, storm), 0.001f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void X9_a_shower_still_drains_its_own_holder_by_what_lands()
    {
        var (r, _) = Room(8459);
        var shower = r.In(() => Dm.@new<obj_machinery_shower>(locate(X, Y, 1), SOUTH, FALSE));
        r.In(() =>
        {
            var holder = (datum_reagents)shower.reagents;
            Waiting.NoSleep(holder.clear_reagents());
            Waiting.NoSleep(holder.add_reagent(typeof(datum_reagent_fuel), 20));
        });
        float before = In(r, shower);
        r.In(() => Waiting.NoSleep(shower.expose_to_reagents(locate(X, Y, 1))));
        float after = In(r, shower), pool = Pool(r);
        output.WriteLine($"X9: shower {before:0.00} -> {after:0.00}, pool {pool:0.00}");
        Assert.True(pool > 0, "the shower's fuel landed");
        Assert.Equal(before - after, pool, 0.01f);
        r.AssertNoRuntimes();
    }
}
