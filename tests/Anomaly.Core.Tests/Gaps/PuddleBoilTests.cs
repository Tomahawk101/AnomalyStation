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
/// DV810 in a sealed toy room: plain water boils off a floor puddle, open drinkware and an open bucket, jerrycan or watering
/// can at tg's WATER_BOILING_POINT, all of it at once, as water vapor in the tile's air (20 u a mole) at the liquid's
/// temperature. Heating vessels, closed containers and water's subtypes keep their water. Unless a test says otherwise the
/// room's air is 320 K, above the condensation point, so nothing condenses back during the check. DV811: the reagents of tg's
/// other gases leave a floor as their gas, at or above a boiling point or at any temperature, and stay in any container.
/// </summary>
public class PuddleBoilTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleBoilTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Water(atom a) => Amount(a, typeof(datum_reagent_water));

    private static AudioRoom Room(float air = 320)
    {
        var r = new AudioRoom(Width, Height, seed: 8100);
        r.In(() =>
        {
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture gas })
                    {
                        gas.temperature = air;
                        gas.temperature_archived = air;
                    }
                }
        });
        r.Step(Second);
        return r;
    }

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    /// <summary>Moles of <paramref name="gas"/> in the whole room's air.</summary>
    private static float Gas(Type gas)
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[gas]);
        return total;
    }

    private static float Vapor() => Gas(typeof(datum_gas_water_vapor));

    /// <summary>Every tile's puddle water and the water in every container on it, plus 20 times the room's vapor.</summary>
    private static float TotalWater()
    {
        float total = FloorPuddle.UnitsPerMole * Vapor();
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                foreach (obj thing in Dm.each<obj>(locate(x, y, 1).contents))
                    if (thing.reagents is datum_reagents)
                        total += Water(thing);
        return total;
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle(params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    private static T Cup<T>(float water, atom loc = null) where T : obj_item_reagent_containers_cup
    {
        var cup = Dm.@new<T>(loc ?? Floor());
        Waiting.NoSleep(Holder(cup).add_reagent(typeof(datum_reagent_water), water));
        return cup;
    }

    private static void Heat(atom a, float kelvin) => Holder(a).set_temperature(kelvin);

    [Fact]
    public void A1_a_water_puddle_at_the_boiling_point_leaves_as_vapor_at_once_and_is_deleted()
    {
        var r = Room();
        var p = r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            float before = Vapor();
            Heat(p, WATER_BOILING_POINT);
            Assert.Equal(0, Water(p), 4);
            Assert.Equal(before + 1.5f, Vapor(), 0.001f);
            return p;
        });
        r.Step(2);
        Assert.True(r.In(() => QDELETED(p)), "the empty puddle settled away");
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A2_below_the_boiling_point_nothing_boils()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            float before = Vapor();
            Heat(p, 372);
            Assert.Equal(30, Water(p), 0.01f);
            Assert.Equal(before, Vapor(), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A3_only_the_water_of_a_mixed_puddle_boils()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 20), (typeof(datum_reagent_consumable_orangejuice), 10));
            float before = Vapor();
            Heat(p, 400);
            Assert.Equal(0, Water(p), 4);
            Assert.Equal(10, Amount(p, typeof(datum_reagent_consumable_orangejuice)), 0.01f);
            Assert.False(QDELETED(p));
            Assert.Equal(before + 1.0f, Vapor(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A4_tgs_heating_step_boils_a_puddle_on_the_call_that_passes_the_boiling_point()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            Heat(p, T20C);
            float before = Vapor();
            int calls = 0;
            while (Holder(p).chem_temp < WATER_BOILING_POINT)
            {
                Assert.Equal(30, Water(p), 0.01f);
                Assert.True(++calls <= 3, "at most 3 calls");
                Waiting.NoSleep(Holder(p).expose_temperature(3800));
            }
            _output.WriteLine($"A4: {calls} calls, {Holder(p).chem_temp} K");
            Assert.Equal(0, Water(p), 4);
            Assert.Equal(before + 1.5f, Vapor(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A5_a_puddle_made_hot_without_a_signal_boils_on_its_tick()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            float before = TotalWater();
            Holder(p).chem_temp = 380;
            p.process(2);
            Assert.Equal(0, Water(p), 4);
            Assert.Equal(before, TotalWater(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A6_holy_water_does_not_boil()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water_holywater), 20), (typeof(datum_reagent_water), 10));
            float before = Vapor();
            Heat(p, 400);
            Assert.Equal(20, Amount(p, typeof(datum_reagent_water_holywater)), 0.01f);
            Assert.Equal(0, Water(p), 4);
            Assert.Equal(before + 0.5f, Vapor(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A7_a_boiled_puddle_in_a_room_that_condenses_loses_no_water_over_two_minutes()
    {
        var r = Room(T20C);
        float start = r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_water), 30));
            float total = TotalWater();
            Heat(p, 400);
            return total;
        });
        for (int s = 10; s <= 120; s += 10)
        {
            r.Step(10 * Second);
            float total = r.In(() =>
            {
                var tiles = new List<string>();
                for (int x = 1; x <= Width; x++)
                    for (int y = 1; y <= Height; y++)
                        if (FloorPuddle.On(locate(x, y, 1)) is { } q)
                            tiles.Add($"({x},{y}) {Water(q):0.###} u");
                _output.WriteLine($"A7 t={s} s: puddle water {string.Join(", ", tiles)}; vapor {Vapor():0.####} mol; total {TotalWater():0.###} u");
                return TotalWater();
            });
            Assert.Equal(start, total, 0.1f);
        }
        r.AssertNoRuntimes();
    }

    public static TheoryData<Type> Boiling => new()
    {
        typeof(obj_item_reagent_containers_cup_glass_drinkingglass), typeof(obj_item_reagent_containers_cup_glass_flask),
        typeof(obj_item_reagent_containers_cup_soda_cans), typeof(obj_item_reagent_containers_cup_bucket),
        typeof(obj_item_reagent_containers_cup_bucket_wooden), typeof(obj_item_reagent_containers_cup_jerrycan),
        typeof(obj_item_reagent_containers_cup_watering_can),
    };

    [Theory]
    [MemberData(nameof(Boiling))]
    public void A8_open_drinkware_and_open_vessels_boil_their_water(Type type)
    {
        var r = Room();
        r.In(() =>
        {
            var cup = (obj_item_reagent_containers_cup)Dm.@new(type, Floor());
            if (cup is obj_item_reagent_containers_cup_soda_cans can)
                Waiting.NoSleep(can.open_soda());
            Waiting.NoSleep(Holder(cup).add_reagent(typeof(datum_reagent_water), 20));
            Assert.Equal(20, Water(cup), 0.01f);
            var others = Dm.each_cast<datum_reagent>(Holder(cup).reagent_list).Where(x => x.type != typeof(datum_reagent_water)).ToDictionary(x => x.type, x => Dm.num(x.volume));
            float before = Vapor();
            Heat(cup, 380);
            Assert.Equal(0, Water(cup), 4);
            foreach (var (other, units) in others)
                Assert.Equal(units, Amount(cup, other), 0.01f);
            Assert.Equal(before + 1.0f, Vapor(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    public static TheoryData<Type> Heating => new()
    {
        typeof(obj_item_reagent_containers_cup_beaker), typeof(obj_item_reagent_containers_cup_mortar),
        typeof(obj_item_reagent_containers_cup_bottle), typeof(obj_item_reagent_containers_cup_tube),
        typeof(obj_item_reagent_containers_cup_coffeepot), typeof(obj_item_reagent_containers_cup_soup_pot),
        typeof(obj_item_reagent_containers_cup_bowl), typeof(obj_item_reagent_containers_cup_maunamug),
    };

    [Theory]
    [MemberData(nameof(Heating))]
    public void A9_heating_vessels_keep_their_water(Type type)
    {
        var r = Room();
        r.In(() =>
        {
            var cup = (obj_item_reagent_containers_cup)Dm.@new(type, Floor());
            Waiting.NoSleep(Holder(cup).add_reagent(typeof(datum_reagent_water), 20));
            float before = Vapor();
            Heat(cup, 500);
            Assert.Equal(20, Water(cup), 0.01f);
            Assert.Equal(before, Vapor(), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A10_a_capped_water_bottle_keeps_its_water_and_boils_once_uncapped()
    {
        var r = Room();
        var opener = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            var bottle = Dm.@new<obj_item_reagent_containers_cup_glass_waterbottle>(Floor());
            float before = Vapor();
            Heat(bottle, 500);
            Assert.Equal(49.5f, Water(bottle), 0.01f);
            Assert.Equal(before, Vapor(), 0.0001f);
            Waiting.NoSleep(bottle.click_alt(opener));
            Assert.True(Dm.truthy(bottle.is_open_container()), "the cap is off");
            float held = Water(bottle);
            before = Vapor();
            Heat(bottle, 501);
            _output.WriteLine($"A10: {held} u boiled");
            Assert.Equal(0, Water(bottle), 4);
            Assert.Equal(before + held / 20, Vapor(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A11_an_unopened_soda_can_keeps_its_water()
    {
        var r = Room();
        r.In(() =>
        {
            var can = Cup<obj_item_reagent_containers_cup_soda_cans>(20);
            float before = Vapor();
            Heat(can, 500);
            Assert.Equal(20, Water(can), 0.01f);
            Assert.Equal(before, Vapor(), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A13_a_glass_in_no_place_keeps_its_water()
    {
        var r = Room();
        r.In(() =>
        {
            var glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(null);
            Waiting.NoSleep(Holder(glass).add_reagent(typeof(datum_reagent_water), 20));
            Heat(glass, 400);
            Assert.Equal(20, Water(glass), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A14_liquid_plasma_boils_as_in_tg_in_both_kinds_of_cup()
    {
        var r = Room();
        r.In(() =>
        {
            foreach (var cup in new atom[] { Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(Floor()), Dm.@new<obj_item_reagent_containers_cup_beaker>(Floor()) })
            {
                Waiting.NoSleep(Holder(cup).add_reagent(typeof(datum_reagent_toxin_plasma), 20));
                float before = Dm.num(Floor().air.moles[typeof(datum_gas_plasma)]);
                Heat(cup, 330);
                Assert.Equal(0, Amount(cup, typeof(datum_reagent_toxin_plasma)), 4);
                Assert.Equal(before + 20, Dm.num(Floor().air.moles[typeof(datum_gas_plasma)]), 0.001f);
            }
        });
        r.AssertNoRuntimes();
    }

    // DV808's Condense returns the moles the puddle actually took: a puddle with room for less than the holder's rounding step
    // takes none, so none of the vapor may be removed. The puddle's room is set by its maximum volume.
    [Fact]
    public void A15_condensing_into_a_puddle_with_less_room_than_the_rounding_step_removes_only_what_it_took()
    {
        var r = Room(T20C);
        r.In(() =>
        {
            var t = Floor();
            var p = Puddle((typeof(datum_reagent_water), 30));
            Holder(p).maximum_volume = Holder(p).total_volume + 0.00003f;
            t.atmos_spawn_air(Dm.text("[]=1;TEMP=[]", GAS_WATER_VAPOR, t.air.temperature));
            float vapor = Dm.num(t.air.moles[typeof(datum_gas_water_vapor)]), water = Water(p);
            Waiting.NoSleep(t.air.react(t));
            float removed = vapor - Dm.num(t.air.moles[typeof(datum_gas_water_vapor)]), gained = Water(p) - water;
            _output.WriteLine($"A15: vapor removed {removed} mol ({removed * 20} u); puddle gained {gained} u");
            Assert.Equal(gained, removed * 20, 0.00001f);
        });
        r.AssertNoRuntimes();
    }

    private static float Hydrogen() => Gas(typeof(datum_gas_hydrogen));

    private static obj_item_reagent_containers_cup_beaker Beaker(params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Floor(X - 1));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        return beaker;
    }

    [Fact]
    public void B1_hydrogen_splashed_on_a_floor_leaves_as_gas_and_makes_no_puddle()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Beaker((typeof(datum_reagent_hydrogen), 10));
            float before = Hydrogen();
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            Assert.Null(FloorPuddle.On(Floor()));
            Assert.Equal(before + 0.5f, Hydrogen(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B2_hydrogen_splashed_with_juice_leaves_and_the_juice_stays()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Beaker((typeof(datum_reagent_hydrogen), 10), (typeof(datum_reagent_consumable_orangejuice), 20));
            float before = Hydrogen();
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            var p = FloorPuddle.On(Floor());
            Assert.Equal(20, Amount(p, typeof(datum_reagent_consumable_orangejuice)), 0.01f);
            Assert.Equal(0, Amount(p, typeof(datum_reagent_hydrogen)), 4);
            Assert.Equal(before + 0.5f, Hydrogen(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B3_hydrogen_arriving_in_a_puddle_as_a_reaction_product_would_leaves_as_gas()
    {
        var r = Room();
        var (p, before) = r.In(() =>
        {
            var p = Puddle((typeof(datum_reagent_consumable_orangejuice), 20));
            float before = Hydrogen();
            Waiting.NoSleep(Holder(p).add_reagent(typeof(datum_reagent_hydrogen), 10));
            return (p, before);
        });
        r.Step(2);
        r.In(() =>
        {
            Assert.Equal(20, Amount(p, typeof(datum_reagent_consumable_orangejuice)), 0.01f);
            Assert.Equal(0, Amount(p, typeof(datum_reagent_hydrogen)), 4);
            Assert.Equal(before + 0.5f, Hydrogen(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B4_hydrogen_in_a_beaker_stays_however_hot()
    {
        var r = Room();
        r.In(() =>
        {
            var beaker = Beaker((typeof(datum_reagent_hydrogen), 10));
            float before = Hydrogen();
            Heat(beaker, 500);
            Assert.Equal(10, Amount(beaker, typeof(datum_reagent_hydrogen)), 0.01f);
            Assert.Equal(before, Hydrogen(), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B5_hydrogen_stays_in_a_puddle_below_its_boiling_point_and_leaves_above_it()
    {
        var r = Room();
        r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            float before = Hydrogen();
            Waiting.NoSleep(Holder(p).add_reagent(typeof(datum_reagent_hydrogen), 10, reagtemp: 15));
            Assert.Equal(15, Holder(p).chem_temp, 0.01f);
            Assert.Equal(10, Amount(p, typeof(datum_reagent_hydrogen)), 0.01f);
            Assert.Equal(before, Hydrogen(), 0.0001f);
            Heat(p, 25);
            Assert.Equal(0, Amount(p, typeof(datum_reagent_hydrogen)), 4);
            Assert.Equal(before + 0.5f, Hydrogen(), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void B6_healium_leaves_a_puddle_at_any_temperature_even_on_a_tile_at_space_cold()
    {
        var r = Room(2.7f);
        // DV846: the boil rule alone, not near-vacuum boiling: air this cold reads under outside.vacuum_kpa, so the threshold is 0.
        Assert.True(UrcTunables.Set(r.World, UrcTunables.OutsideVacuumKpa, 0));
        r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            _output.WriteLine($"B6: the tile's air at {UrcOutside.Pressure(Floor()):0.000} kPa");
            float before = Gas(typeof(datum_gas_healium));
            Waiting.NoSleep(Holder(p).add_reagent(typeof(datum_reagent_healium), 10, reagtemp: 2.7f));
            Assert.Equal(0, Amount(p, typeof(datum_reagent_healium)), 4);
            Assert.Equal(before + 0.5f, Gas(typeof(datum_gas_healium)), 0.001f);
        });
        r.AssertNoRuntimes();
    }
}
