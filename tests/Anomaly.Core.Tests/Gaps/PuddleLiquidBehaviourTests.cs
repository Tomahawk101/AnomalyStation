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
/// PF5 in a sealed toy room of 320 K air (above the condensation point, so dried water stays vapor): lube and cooking oil keep
/// their puddle's floor slippery (DV834), drying agent turns puddle water into vapor (DV835), liquid carpet uses 1 u a tile
/// (DV836), thermite melts one layer per full 30 u (DV837), and firefighting foam counts as more water against burning and
/// keeps its water from drying (DV838).
/// </summary>
public class PuddleLiquidBehaviourTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleLiquidBehaviourTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Water(atom a) => Amount(a, typeof(datum_reagent_water));

    private static void Tune(AudioRoom r, string name, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find(name), value));

    private static AudioRoom Room(ulong seed, float air = 320)
    {
        var r = new AudioRoom(Width, Height, seed: seed);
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

    private static turf Tile(int x = X, int y = Y) => locate(x, y, 1);

    private static obj_effect_decal_cleanable_mixed_spill PuddleOn(int x = X, int y = Y) => FloorPuddle.On(Tile(x, y));

    private static float Vapor()
    {
        float total = 0;
        for (int x = 1; x <= Width; x++)
            for (int y = 1; y <= Height; y++)
                if (Tile(x, y) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    /// <summary>Splashes a beaker of <paramref name="contents"/> onto the floor at (<paramref name="x"/>, <paramref name="y"/>), the splash path a player's throw takes.</summary>
    private static void Splash(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(Tile(2, 2));
        Holder(beaker).maximum_volume = max(Holder(beaker).maximum_volume, contents.Sum(c => c.Units));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units));
        Waiting.NoSleep(beaker.splash_reagents(Tile(x, y)));
    }

    private static void Splash(params (Type Reagent, float Units)[] contents) => Splash(X, Y, contents);

    private static obj_effect_decal_cleanable_mixed_spill Puddle(int x, int y, params (Type Reagent, float Units)[] contents)
    {
        var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Tile(x, y));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(p).add_reagent(reagent, units));
        return p;
    }

    /// <summary>The floor's wet strength: tg's wet_floor component's highest kind, or TURF_DRY without one.</summary>
    private static float Wet(int x = X, int y = Y)
        => Tile(x, y).GetComponent(typeof(datum_component_wet_floor)) is datum_component_wet_floor wet ? Dm.num(wet.highest_strength) : TURF_DRY;

    // DV834

    [Fact]
    public void L1_L2_a_lube_puddle_keeps_its_floor_lubed_and_the_floor_dries_by_tg_timer_once_it_goes()
    {
        var r = Room(83401);
        r.In(() => Splash((typeof(datum_reagent_lube), 10)));
        r.Step(30 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L1: lube in the puddle {Amount(PuddleOn(), typeof(datum_reagent_lube))}, wet {Wet()} at 30 s");
            Assert.Equal(TURF_WET_LUBE, Wet());
            Waiting.NoSleep(Tile().wash(CLEAN_SCRUB));
            Assert.Null(PuddleOn());
        });
        r.Step(20 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L2: wet {Wet()} 20 s after the puddle was washed away");
            Assert.Equal(TURF_DRY, Wet());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L3_under_one_unit_of_lube_does_not_lube_the_floor()
    {
        var r = Room(83402);
        r.In(() => Splash((typeof(datum_reagent_lube), 0.5f)));
        r.Step(20 * Second);
        r.In(() =>
        {
            Assert.Equal(0.5f, Amount(PuddleOn(), typeof(datum_reagent_lube)), 0.01f);
            Assert.Equal(TURF_DRY, Wet());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L4_L5_superlube_keeps_its_own_kind_and_corn_oil_lubes_as_tg_cooking_oil_does()
    {
        var r = Room(83403);
        r.In(() =>
        {
            Splash(4, 4, (typeof(datum_reagent_lube_superlube), 5));
            Splash(9, 4, (typeof(datum_reagent_consumable_nutriment_fat_oil_corn), 10));
        });
        r.Step(30 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L4: superlube {Amount(PuddleOn(4, 4), typeof(datum_reagent_lube_superlube))}, wet {Wet(4, 4)}; L5: corn oil {Amount(PuddleOn(9, 4), typeof(datum_reagent_consumable_nutriment_fat_oil_corn))}, wet {Wet(9, 4)}");
            Assert.Equal(TURF_WET_SUPERLUBE, Wet(4, 4));
            Assert.Equal(TURF_WET_LUBE, Wet(9, 4));
        });
        r.AssertNoRuntimes();
    }

    // DV835

    [Theory]
    [InlineData(20f, 13.30f, 0f, 0.335f)]
    [InlineData(3f, 0f, 0.55f, 0.15f)]
    public void L6_L7_drying_agent_turns_puddle_water_into_vapor_and_is_used_up(float water, float waterLeft, float agentLeft, float vapor)
    {
        var r = Room(83404);
        r.In(() =>
        {
            Puddle(X, Y, (typeof(datum_reagent_water), water));
            float before = Vapor();
            Splash((typeof(datum_reagent_drying_agent), 1));
            var p = PuddleOn();
            _output.WriteLine($"{water} u water + 1 u agent: water {Water(p)}, agent {Amount(p, typeof(datum_reagent_drying_agent))}, vapor +{Vapor() - before} mol");
            Assert.Equal(waterLeft, Water(p), 0.01f);
            Assert.Equal(agentLeft, Amount(p, typeof(datum_reagent_drying_agent)), 0.01f);
            Assert.Equal(vapor, Vapor() - before, 0.001f);
        });
        r.AssertNoRuntimes();
    }

    // DV836

    [Theory]
    [InlineData(20f, true, 19f)]
    [InlineData(0.7f, true, 0f)]
    [InlineData(0.3f, false, 0f)]
    public void L8_L9_L10_liquid_carpet_uses_one_unit_a_tile_and_a_small_share_vanishes(float units, bool carpeted, float left)
    {
        var r = Room(83405);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_carpet), units));
            _output.WriteLine($"{units} u carpet: tile {Tile().type.Name}, puddle {Amount(PuddleOn(), typeof(datum_reagent_carpet))}");
            Assert.Equal(carpeted, Tile() is turf_open_floor_carpet);
            Assert.Equal(left, Amount(PuddleOn(), typeof(datum_reagent_carpet)), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L11_a_big_carpet_spill_carpets_every_tile_it_spreads_to_at_one_unit_each()
    {
        var r = Room(83406);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_carpet), 250));
            int carpeted = 0, wet = 0;
            float liquid = 0;
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                {
                    carpeted += Tile(x, y) is turf_open_floor_carpet ? 1 : 0;
                    float here = Amount(PuddleOn(x, y), typeof(datum_reagent_carpet));
                    liquid += here;
                    if (here > 0)
                    {
                        wet++;
                        Assert.IsAssignableFrom<turf_open_floor_carpet>(Tile(x, y));
                    }
                }
            _output.WriteLine($"L11: {carpeted} carpeted tiles, {wet} holding carpet liquid, {liquid} u liquid");
            Assert.True(wet > 1, "the spill spread");
            Assert.Equal(250 - carpeted, liquid, 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L12_L13_the_colour_with_the_most_units_lays_its_carpet_and_the_puddle_keeps_its_step_across_the_turf_change()
    {
        var r = Room(83407);
        var walker = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_carpet_royal_black), 10), (typeof(datum_reagent_carpet_black), 5));
            var p = PuddleOn();
            _output.WriteLine($"L12: tile {Tile().type.Name}, royal black {Amount(p, typeof(datum_reagent_carpet_royal_black))}, black {Amount(p, typeof(datum_reagent_carpet_black))}");
            Assert.Equal(Dm.@new<datum_reagent_carpet_royal_black>().carpet_type, Tile().type);
            Assert.Equal(9, Amount(p, typeof(datum_reagent_carpet_royal_black)), 0.01f);
            Assert.Equal(5, Amount(p, typeof(datum_reagent_carpet_black)), 0.01f);
        });
        r.Step(2);
        r.In(() =>
        {
            var p = PuddleOn();
            float before = Holder(p).total_volume;
            Waiting.NoSleep(walker.forceMove(Tile()));
            _output.WriteLine($"L13: a barefoot step onto the carpeted tile takes {before - Holder(p).total_volume} u");
            Assert.Equal(UrcTunables.PuddleTouchUnits.Value, before - Holder(p).total_volume, 0.01f);
        });
        r.AssertNoRuntimes();
    }

    // DV837

    /// <summary>An iron floor on wood on plating at (<paramref name="x"/>, <paramref name="y"/>): three layers above the room's base.</summary>
    private static void Layered(int x, int y)
    {
        Waiting.NoSleep(Tile(x, y).ChangeTurf(typeof(turf_open_floor_plating)));
        Waiting.NoSleep(Tile(x, y).place_on_top(typeof(turf_open_floor_wood)));
        Waiting.NoSleep(Tile(x, y).place_on_top(typeof(turf_open_floor_iron)));
    }

    /// <summary>A reinforced wall (tg's resist list) on <see cref="Layered"/>'s floor, so 50 u and 30 u a layer melt to different turfs.</summary>
    private static void ReinforcedOnLayers(int x, int y)
    {
        Layered(x, y);
        Waiting.NoSleep(Tile(x, y).place_on_top(typeof(turf_closed_wall_r_wall)));
    }

    /// <summary>The turf types scraping (<paramref name="x"/>, <paramref name="y"/>) away layer by layer gives, until a scrape changes nothing.</summary>
    private static List<Type> Layers(int x, int y)
    {
        var types = new List<Type> { Tile(x, y).type };
        while (types.Count < 8)
        {
            Waiting.NoSleep(Tile(x, y).ScrapeAway(flags: CHANGETURF_INHERIT_AIR));
            if (Tile(x, y).type == types[^1])
                break;
            types.Add(Tile(x, y).type);
        }
        return types;
    }

    private static void Thermite(int x, int y, float units)
    {
        Waiting.NoSleep(Dm.@new<datum_reagent_thermite>().expose_turf(Tile(x, y), units));
        ((datum_component_thermite)Tile(x, y).GetComponent(typeof(datum_component_thermite))).thermite_melt();
    }

    [Fact]
    public void L14_L15_thermite_melts_one_layer_per_full_burn_require_up_to_three()
    {
        var r = Room(83408);
        var amounts = new (int X, float Units, int Layers)[] { (2, 25, 0), (4, 30, 1), (6, 60, 2), (8, 90, 3), (10, 200, 3) };
        List<Type> floor = null, wall = null;
        r.In(() =>
        {
            Layered(12, 2);
            floor = Layers(12, 2);
            ReinforcedOnLayers(12, 6);
            wall = Layers(12, 6);
            _output.WriteLine($"floor layers: {string.Join(" > ", floor.Select(t => t.Name))}; wall layers: {string.Join(" > ", wall.Select(t => t.Name))}");
            foreach (var (x, units, _) in amounts)
            {
                Layered(x, 4);
                Thermite(x, 4, units);
            }
            ReinforcedOnLayers(6, 7);
            Thermite(6, 7, 100);
        });
        r.Step(21 * Second);
        r.In(() =>
        {
            foreach (var (x, units, layers) in amounts)
            {
                _output.WriteLine($"L14: {units} u on the layered floor: {Tile(x, 4).type.Name}");
                Assert.Equal(floor[Math.Min(layers, floor.Count - 1)], Tile(x, 4).type);
            }
            _output.WriteLine($"L15: 100 u on a reinforced wall: {Tile(6, 7).type.Name}");
            Assert.Equal(wall[Math.Min(2, wall.Count - 1)], Tile(6, 7).type);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L16_the_units_per_layer_are_live()
    {
        var r = Room(83409);
        List<Type> floor = null;
        r.In(() =>
        {
            Layered(12, 2);
            floor = Layers(12, 2);
            Layered(X, Y);
        });
        Tune(r, "thermite.units_per_layer", 10);
        r.In(() => Thermite(X, Y, 30));
        r.Step(21 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L16: 30 u at 10 u a layer: {Tile().type.Name}");
            Assert.Equal(floor[Math.Min(3, floor.Count - 1)], Tile().type);
        });
        r.AssertNoRuntimes();
    }

    // DV838

    /// <summary>A dummy holding a lit welder, standing at (2, 2).</summary>
    private static (mob_living_carbon_human Who, obj_item_weldingtool Welder) Welder(AudioRoom r)
    {
        var who = r.Dummy(2, 2);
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
    public void L17_L18_firefighting_foam_counts_as_ten_units_of_water_against_burning()
    {
        var r = Room(83410);
        var flame = Welder(r);
        var foamed = r.In(() => Puddle(11, 7, (typeof(datum_reagent_consumable_ethanol), 20), (typeof(datum_reagent_firefighting_foam), 2)));
        var plain = r.In(() => Puddle(4, 3, (typeof(datum_reagent_consumable_ethanol), 20)));
        r.In(() =>
        {
            _output.WriteLine($"L17: ethanol boozepwr {Dm.@new<datum_reagent_consumable_ethanol>().boozepwr}");
            Assert.False(Waiting.NoSleep(UrcBurn.TryLight(foamed, flame.Who, flame.Welder)), "20 u ethanol with 2 u foam: strength 32.5");
            Assert.True(Waiting.NoSleep(UrcBurn.TryLight(plain, flame.Who, flame.Welder)), "20 u ethanol: strength 65");
        });
        Tune(r, "foam.water_equivalent", 1);
        r.In(() => Assert.True(Waiting.NoSleep(UrcBurn.TryLight(foamed, flame.Who, flame.Welder)), "L18: foam as plain water: strength 59.1"));
    }

    [Fact]
    public void L19_L21_a_foam_solution_keeps_its_water_and_floor_wet_but_still_boils()
    {
        var r = Room(83411);
        var p = r.In(() => Puddle(X, Y, (typeof(datum_reagent_water), 20), (typeof(datum_reagent_firefighting_foam), 1)));
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L19: water {Water(p)} after 60 s, wet {Wet()}");
            Assert.Equal(20, Water(p), 0.01f);
            Assert.Equal(TURF_WET_WATER, Wet());
            float before = Vapor();
            Holder(p).set_temperature(380);
            _output.WriteLine($"L21: at 380 K water {Water(p)}, vapor +{Vapor() - before} mol");
            Assert.Equal(0, Water(p), 0.01f);
            Assert.Equal(1, Vapor() - before, 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void L20_a_tenth_of_a_unit_of_foam_keeps_ten_units_of_water()
    {
        var r = Room(83412);
        var p = r.In(() => Puddle(X, Y, (typeof(datum_reagent_water), 20), (typeof(datum_reagent_firefighting_foam), 0.1f)));
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"L20: water {Water(p)} after 60 s, wet {Wet()}");
            Assert.Equal(10, Water(p), 0.02f);
            Assert.Equal(TURF_WET_WATER, Wet());
        });
        r.AssertNoRuntimes();
    }
}
