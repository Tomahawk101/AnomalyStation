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
/// DV827: welding fuel and oil splashed on a floor keep every unit in tg's fuel pool, which spreads over capacity as a puddle
/// does, and a lit pool burns by DV819's accounting: tg's ways of lighting it, its neighbours lit, water or an extinguisher
/// putting it out. "A tick" is one burn step: the burning component's process, called by hand where a test reads the air
/// around it.
/// </summary>
public class UrcFuelPoolTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public UrcFuelPoolTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Units(atom a) => a == null || QDELETED(a) ? 0 : Holder(a).total_volume;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    /// <summary>A sealed toy room of ordinary air; the floor is (2, 2) to (width - 1, height - 1).</summary>
    private static AudioRoom Room(int width = Width, int height = Height, ulong seed = 8270)
    {
        var r = new AudioRoom(width, height, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= width; x++)
                for (int y = 1; y <= height; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        return r;
    }

    private const int CellX = 4, CellY = 3;

    /// <summary>A one-tile room at (<see cref="CellX"/>, <see cref="CellY"/>), as <c>UrcBurnTests.OneTileRoom</c>: ordinary walls and a non-conducting floor.</summary>
    private static AudioRoom OneTileRoom()
    {
        var r = Room(7, 5);
        r.In(() =>
        {
            foreach (var (x, y) in new[] { (CellX - 1, CellY), (CellX + 1, CellY), (CellX, CellY - 1), (CellX, CellY + 1) })
                Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_closed_wall)));
            Floor(CellX, CellY).thermal_conductivity = 0;
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static obj_effect_decal_cleanable_fuel_pool Pool(int x = X, int y = Y) => Dm.locate<obj_effect_decal_cleanable_fuel_pool>(locate(x, y, 1));

    private static List<obj_effect_decal_cleanable_fuel_pool> Pools(int width = Width, int height = Height)
    {
        var pools = new List<obj_effect_decal_cleanable_fuel_pool>();
        for (int x = 1; x <= width; x++)
            for (int y = 1; y <= height; y++)
                pools.AddRange(Dm.each<obj_effect_decal_cleanable_fuel_pool>(locate(x, y, 1).contents));
        return pools;
    }

    /// <summary>Splashes a beaker of <paramref name="units"/> of <paramref name="reagent"/> onto <paramref name="onto"/>, the splash path a player's throw takes.</summary>
    private static obj_item_reagent_containers_cup_beaker Splash(turf onto, Type reagent, float units)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Floor(2, 2));
        Holder(beaker).maximum_volume = max(Holder(beaker).maximum_volume, units);
        Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        Waiting.NoSleep(beaker.splash_reagents(onto));
        return beaker;
    }

    private static obj_effect_decal_cleanable_fuel_pool Spilled(int x, int y, float units)
    {
        Splash(Floor(x, y), typeof(datum_reagent_fuel), units);
        return Pool(x, y);
    }

    private static datum_component_urc_burning Fire(atom a) => QDELETED(a) ? null : a.GetComponent(typeof(datum_component_urc_burning)) as datum_component_urc_burning;

    private static bool Burning(obj_effect_decal_cleanable_fuel_pool pool) => !QDELETED(pool) && Dm.truthy(pool.burning) && Fire(pool) != null;

    /// <summary>A dummy holding a lit welder, standing at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static (mob_living_carbon_human Who, obj_item_weldingtool Welder) Welder(AudioRoom r, int x = 2, int y = 2)
    {
        var who = r.Dummy(x, y);
        var welder = r.In(() =>
        {
            var w = Dm.@new<obj_item_weldingtool>(who.loc);
            Waiting.NoSleep(who.put_in_active_hand(w));
            Waiting.NoSleep(w.attack_self(who));
            Assert.True(Dm.truthy(w.welding), "the welder is lit");
            return w;
        });
        return (who, welder);
    }

    [Fact]
    public void P1_three_units_splashed_make_a_small_pool_that_keeps_them()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Splash(Floor(), typeof(datum_reagent_fuel), 3);
            Assert.Single(Pools());
            Assert.Equal(3, Amount(Pool(), typeof(datum_reagent_fuel)), 0.01f);
            Assert.Equal(0, Units(beaker), 4);
            Assert.Equal(0, Amount(FloorPuddle.On(Floor()), typeof(datum_reagent_fuel)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P2_twelve_units_stay_twelve_where_tg_kept_a_count_worth_ten()
    {
        var r = Room();
        r.In(() => Assert.Equal(12, Units(Spilled(X, Y, 12)), 0.01f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P3_over_capacity_the_excess_spreads_to_the_neighbouring_pools()
    {
        var r = Room();
        r.In(() =>
        {
            var pool = Spilled(X, Y, 100);
            Assert.Equal(100, Units(pool), 0.01f);
            Assert.Single(Pools());
            Splash(Floor(), typeof(datum_reagent_fuel), 50);
            float neighbours = Pools().Where(p => p != pool).Sum(Units);
            _output.WriteLine($"P3: origin {Units(pool):0.##} u, {Pools().Count - 1} neighbouring pools hold {neighbours:0.##} u");
            Assert.Equal(100, Units(pool), 0.01f);
            Assert.Equal(50, neighbours, 0.01f);
            Assert.Equal(150, Pools().Sum(Units), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P4_a_second_spill_adds_to_the_pool()
    {
        var r = Room();
        r.In(() =>
        {
            Spilled(X, Y, 12);
            Assert.Equal(24, Units(Spilled(X, Y, 12)), 0.01f);
            Assert.Single(Pools());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P5_oil_keeps_its_units_and_shares_a_pool_with_fuel()
    {
        var r = Room();
        r.In(() =>
        {
            Splash(Floor(), typeof(datum_reagent_fuel_oil), 20);
            Assert.Equal(20, Amount(Pool(), typeof(datum_reagent_fuel_oil)), 0.01f);
            Splash(Floor(9, 6), typeof(datum_reagent_fuel), 10);
            Splash(Floor(9, 6), typeof(datum_reagent_fuel_oil), 10);
            Assert.Single(Dm.each<obj_effect_decal_cleanable_fuel_pool>(Floor(9, 6).contents));
            Assert.Equal((10f, 10f), (Amount(Pool(9, 6), typeof(datum_reagent_fuel)), Amount(Pool(9, 6), typeof(datum_reagent_fuel_oil))));
        });
        r.AssertNoRuntimes();
    }

    /// <summary>One burn step run by <paramref name="step"/>: the units burnt and the tile's energy gain (J; a new hotspot's sample goes in as it is made), O2 used and CO2 and vapor made.</summary>
    private static (float Units, float Energy, float O2, float Co2, float H2O) Measure(obj_effect_decal_cleanable_fuel_pool pool, turf_open_floor floor, Action step)
    {
        var air = floor.air;
        float Moles(Type gas) => Dm.num(air.moles[gas]);
        float units = Units(pool), energy = air.temperature * Dm.num(air.heat_capacity());
        float o2 = Moles(typeof(datum_gas_oxygen)), co2 = Moles(typeof(datum_gas_carbon_dioxide)), h2o = Moles(typeof(datum_gas_water_vapor));
        step();
        return (units - Units(pool), air.temperature * Dm.num(air.heat_capacity()) - energy, o2 - Moles(typeof(datum_gas_oxygen)),
            Moles(typeof(datum_gas_carbon_dioxide)) - co2, Moles(typeof(datum_gas_water_vapor)) - h2o);
    }

    [Fact]
    public void P6_a_lit_pool_puts_its_fuels_energy_and_products_into_a_one_tile_room()
    {
        var r = OneTileRoom();
        var floor = r.In(() => Floor(CellX, CellY));
        var pool = r.In(() => Spilled(CellX, CellY, 30));
        float perUnit = r.In(() => UrcBurn.Energy.Of(new datum_reagent_fuel()).Value.Joules);
        // tg's hotspot samples the air as it is made and then sizes itself by its reactions, so its volume is read from the rule (as F19)
        float volume = r.In(() => UrcBurn.FlameVolume(perUnit, floor.air, 1725));
        var first = r.In(() => Measure(pool, floor, () => Waiting.NoSleep(pool.fire_act(1000, 100))));
        var fire = r.In(() =>
        {
            var hotspot = Assert.IsType<obj_effect_hotspot>(floor.active_hotspot);
            _output.WriteLine($"P6: first hotspot {hotspot.temperature:0.#} K, {volume:0.##} L");
            Assert.Equal(1725, hotspot.temperature, 0.5f);
            Assert.Equal(UrcBurn.HotspotVolume, volume, 0.01f);
            var f = Fire(pool);
            STOP_PROCESSING(SSobj, f);
            return f;
        });
        var ticks = new List<(float Units, float Energy, float O2, float Co2, float H2O)> { first };
        r.Step(2 * Second);
        while (r.In(() => Burning(pool)) && ticks.Count < 40)
        {
            var (before, hotspotBefore) = r.In(() => (floor.air.temperature, floor.active_hotspot != null));
            var m = r.In(() => Measure(pool, floor, () => fire.process(2)));
            if (m.Units > 0 && Math.Abs(m.Energy - perUnit) > perUnit * 0.01f)
                _output.WriteLine($"P6 tick {ticks.Count + 1}: air {before:0.#} K, hotspot before {hotspotBefore}, after {r.In(() => floor.active_hotspot != null)}; {m.Units:0.###} u, {m.Energy / 1000:0.#} kJ");
            if (m.Units > 0)
                ticks.Add(m);
            r.Step(2 * Second);
        }
        foreach (var m in ticks.Take(ticks.Count - 1)) // the last may burn the remainder only
        {
            Assert.Equal(1.0f, m.Units, 0.001f);
            Assert.Equal(perUnit, m.Energy, perUnit * 0.01f);
            Assert.Equal(0.0771f, m.O2, 0.0771f * 0.01f);
            Assert.Equal(0.0514f, m.Co2, 0.0514f * 0.01f);
            Assert.Equal(0.0514f, m.H2O, 0.0514f * 0.01f);
        }
        float end = r.In(() => floor.air.temperature);
        _output.WriteLine($"P6: {perUnit / 1000:0.#} kJ/u; out after {ticks.Count} ticks; air {end:0.#} K; pool deleted {r.In(() => QDELETED(pool))}");
        Assert.InRange(ticks.Count, 29, 31);
        Assert.True(r.In(() => QDELETED(pool)), "the burnt-out pool is deleted");
        Assert.Equal(4600, end, 4600 * 0.05f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P7_every_one_of_tgs_ways_lights_a_pool()
    {
        var r = Room();
        var flame = Welder(r);
        var (byFire, byWelder, byBullet, byLighter, byMob, bySparks) = r.In(() =>
            (Spilled(3, 3, 10), Spilled(6, 3, 10), Spilled(9, 3, 10), Spilled(3, 7, 10), Spilled(6, 7, 10), Spilled(10, 7, 10)));
        r.In(() =>
        {
            Waiting.NoSleep(byFire.fire_act(1000, 100));
            Assert.True(Burning(byFire), "fire_act");
            Waiting.NoSleep(byWelder.base_item_interaction(flame.Who, flame.Welder, Dm.list()));
            Assert.True(Burning(byWelder), "a lit welder");
            Waiting.NoSleep(byBullet.bullet_act(Dm.@new<obj_projectile_bullet>(Floor(9, 2))));
            Assert.True(Burning(byBullet), "a bullet with damage");
        });
        var thrower = r.Dummy(3, 5);
        var lighter = r.In(() =>
        {
            var l = Dm.@new<obj_item_lighter>(thrower.loc);
            l.set_lit(TRUE);
            Waiting.Detach(l.throw_at(Floor(3, 7), 7, 1, thrower));
            return l;
        });
        r.Step(Second);
        r.In(() => Assert.True(Burning(byLighter), $"a lit lighter thrown onto it (it landed at {lighter.x},{lighter.y})"));
        var walker = r.Dummy(6, 6);
        r.In(() =>
        {
            Waiting.NoSleep(walker.adjust_fire_stacks(5));
            walker.ignite_mob();
            Waiting.NoSleep(walker.Move(Floor(6, 7), NORTH));
            Assert.True(Burning(byMob), "a mob on fire walking in");
            do_sparks(1, TRUE, Floor(10, 7));
            Assert.True(Burning(bySparks), "sparks on its tile");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P8_pools_light_their_neighbours_and_pools_and_puddles_light_each_other()
    {
        var r = Room();
        var (first, second) = r.In(() => (Spilled(7, 7, 10), Spilled(8, 7, 10)));
        r.In(() => Waiting.NoSleep(first.fire_act(1000, 100)));
        r.Step(Second);
        r.In(() => Assert.True(Burning(second), "the neighbouring pool"));

        var puddle = r.In(() =>
        {
            var p = Spilled(3, 3, 10);
            var vodka = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(4, 3));
            Waiting.NoSleep(Holder(vodka).add_reagent(typeof(datum_reagent_consumable_ethanol_vodka), 20));
            Waiting.NoSleep(p.fire_act(1000, 100));
            return vodka;
        });
        r.Step(Second);
        r.In(() => Assert.NotNull(Fire(puddle)));

        var unlitPool = r.In(() =>
        {
            var vodka = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor(10, 3));
            Waiting.NoSleep(Holder(vodka).add_reagent(typeof(datum_reagent_consumable_ethanol_vodka), 20));
            Assert.True(Waiting.NoSleep(UrcBurn.TryLight(vodka, null, null)));
            return Spilled(11, 3, 10);
        });
        int steps = 0;
        while (!r.In(() => Burning(unlitPool)) && steps < 3 * Second)
        {
            r.Step();
            steps++;
        }
        _output.WriteLine($"P8: the pool beside the burning puddle lit after {steps / (float)Second:0.##} s");
        r.In(() => Assert.True(Burning(unlitPool), "the pool beside a burning puddle"));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P9_water_puts_a_pool_out_and_it_can_be_lit_again()
    {
        var r = Room();
        var flame = Welder(r);
        var pool = r.In(() => Spilled(X, Y, 30));
        r.In(() =>
        {
            Waiting.NoSleep(pool.fire_act(1000, 100));
            var fire = Fire(pool);
            STOP_PROCESSING(SSobj, fire);
            fire.process(2);
            var splash = Dm.@new<datum_reagents>(5);
            Waiting.NoSleep(splash.add_reagent(typeof(datum_reagent_water), 5));
            Waiting.NoSleep(splash.expose(Floor(), TOUCH));
            Assert.False(Burning(pool), "out at once");
            Assert.False(QDELETED(pool));
            Assert.Equal(28, Units(pool), 0.1f);
        });
        r.Step(2 * Second + 1);
        r.In(() =>
        {
            Assert.Null(Floor().active_hotspot);
            Assert.Equal(28, Units(pool), 0.1f);
            Waiting.NoSleep(pool.base_item_interaction(flame.Who, flame.Welder, Dm.list()));
            Assert.True(Burning(pool), "relit with a welder");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P10_a_pool_made_without_fuel_holds_five_units_a_burn_stack_and_a_merge_adds_them()
    {
        var r = Room();
        r.In(() =>
        {
            var plain = Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor(3, 3));
            var four = Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor(6, 3), 4);
            Assert.Equal(15, Amount(plain, typeof(datum_reagent_fuel)), 0.01f);
            Assert.Equal(20, Amount(four, typeof(datum_reagent_fuel)), 0.01f);
            var second = Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor(3, 3), 2);
            Assert.True(QDELETED(second), "the second pool merged");
            Assert.Equal(25, Units(plain), 0.01f);
            Assert.Single(Dm.each<obj_effect_decal_cleanable_fuel_pool>(Floor(3, 3).contents));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P11_fuel_splashed_onto_space_makes_no_pool()
    {
        var r = Room();
        r.In(() =>
        {
            Waiting.NoSleep(Floor().ChangeTurf(typeof(turf_open_space)));
            Dm.@new<obj_structure_lattice>(locate(X, Y, 1));
            var beaker = Splash(locate(X, Y, 1), typeof(datum_reagent_fuel), 12);
            Assert.Empty(Pools());
            Assert.Equal(0, Units(beaker), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P12_soap_washes_the_pool_away_with_its_fuel()
    {
        var r = Room();
        var bob = r.Join(X - 1, Y, "Bob");
        var pool = r.In(() => Spilled(X, Y, 12));
        var soap = r.In(() => Dm.@new<obj_item_soap>(bob.loc));
        r.Step(2);
        r.In(() => Waiting.NoSleep(bob.put_in_active_hand(soap)));
        Click(r, bob, pool);
        r.Step(10 * Second);
        r.In(() =>
        {
            // tg's sink, kept in DESIGN.md section 7's ledger: cleaning deletes the pool and the fuel in it
            Assert.True(QDELETED(pool), "the pool is washed away");
            Assert.Empty(Pools());
            Assert.Equal(0, Amount(FloorPuddle.On(Floor()), typeof(datum_reagent_fuel)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P13_a_spill_on_a_placed_pool_and_a_placed_pool_on_a_spill_keep_every_unit()
    {
        var r = Room();
        r.In(() =>
        {
            var placed = Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor());
            Splash(Floor(), typeof(datum_reagent_fuel), 12);
            Assert.Same(placed, Pool());
            Assert.Equal(27, Units(placed), 0.01f);
            var vent = Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor()); // a vent clog's pool: tg's merge adds its burn_stacks, none
            Assert.True(QDELETED(vent));
            Assert.Equal(27, Units(placed), 0.01f);
            Dm.@new<obj_effect_decal_cleanable_fuel_pool>(Floor(), 2);
            Assert.Equal(37, Units(placed), 0.01f);
            Assert.Single(Pools());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void P14_unholy_water_a_fuel_subtype_lands_in_the_pool_and_burns_as_fuel()
    {
        var r = Room();
        r.In(() =>
        {
            Splash(Floor(), typeof(datum_reagent_fuel_unholywater), 12);
            var pool = Pool();
            Assert.Equal(12, Amount(pool, typeof(datum_reagent_fuel_unholywater)), 0.01f);
            Waiting.NoSleep(pool.fire_act(1000, 100));
            Assert.True(Burning(pool));
            Assert.Equal(11, Units(pool), 0.01f); // the first tick at once: fuel's 0.2 u times the rate multiplier 5
            Assert.Equal(1725, Assert.IsType<obj_effect_hotspot>(Floor().active_hotspot).temperature, 0.5f);
            Assert.Equal(UrcBurn.Energy.Of(new datum_reagent_fuel()).Value, UrcBurn.Energy.Of(new datum_reagent_fuel_unholywater()).Value);
        });
        r.AssertNoRuntimes();
    }
}
