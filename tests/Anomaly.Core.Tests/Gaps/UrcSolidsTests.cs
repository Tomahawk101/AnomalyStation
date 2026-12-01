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
/// DV830: tg's floor decals of a solid (ants, uranium goo, flour, salt, carbon dirt, confetti, glitter, industrial waste) hold
/// exactly the units spilled, at any amount and with no cap, in a decal of exactly their type; what lands without tg's exposure
/// and a puddle's reaction products go to the same decal; fire turns an ant pile into fire ants of the same amount. DV831: a
/// running step tramples salt.trample_units of a salt pile.
/// </summary>
public class UrcSolidsTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public UrcSolidsTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static AudioRoom Room(ulong seed)
    {
        var r = new AudioRoom(Width, Height, seed: seed);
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

    /// <summary>The decals of exactly <typeparamref name="T"/> on (x, y).</summary>
    private static T[] Decals<T>(int x = X, int y = Y) where T : atom
        => Dm.each<T>(locate(x, y, 1).contents).Where(d => d.GetType() == typeof(T) && !QDELETED(d)).ToArray();

    /// <summary>The units of <paramref name="reagent"/> in <paramref name="a"/>, 0 when it is gone or holds nothing.</summary>
    private static float Units(atom a, Type reagent)
        => a == null || QDELETED(a) || a.reagents == null ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float Puddled(Type reagent, int x = X, int y = Y)
        => FloorPuddle.On(Floor(x, y)) is { } p ? Units(p, reagent) : 0;

    private static obj_item_reagent_containers_cup_beaker Beaker(atom loc, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(loc);
        Holder(beaker).maximum_volume = max(Holder(beaker).maximum_volume, contents.Sum(c => c.Units));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        return beaker;
    }

    /// <summary>A beaker of <paramref name="contents"/> splashed on the floor at (x, Y): tg's expose_turf, then the landing.</summary>
    private static void SplashAt(int x, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Beaker(Floor(x), contents);
        Waiting.NoSleep(beaker.splash_reagents(Floor(x)));
        Assert.Equal(0, Holder(beaker).total_volume);
    }

    private static void Splash(params (Type Reagent, float Units)[] contents) => SplashAt(X, contents);

    private static readonly Type Ants = typeof(datum_reagent_ants), FireAnts = typeof(datum_reagent_ants_fire);

    /// <summary>Splashes <paramref name="units"/> of <paramref name="reagent"/> and checks that all of it is in one decal <typeparamref name="T"/>, none in a puddle.</summary>
    private T Piled<T>(string row, Type reagent, float units) where T : atom
    {
        Splash((reagent, units));
        var decal = Assert.Single(Decals<T>());
        _output.WriteLine($"{row}: {units} u {reagent.Name}: {typeof(T).Name} {Units(decal, reagent)} u, puddle {Puddled(reagent)} u");
        Assert.Equal(units, Units(decal, reagent), 4);
        Assert.Null(FloorPuddle.On(Floor()));
        return decal;
    }

    [Fact]
    public void D1_five_units_of_ants_make_a_pile_of_five()
    {
        var r = Room(8301);
        r.In(() => Piled<obj_effect_decal_cleanable_ants>("D1", Ants, 5));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D2_twenty_units_of_ants_make_a_pile_of_twenty_that_scoops_whole()
    {
        var r = Room(8302);
        var bob = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            var pile = Piled<obj_effect_decal_cleanable_ants>("D2", Ants, 20);
            var cup = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(X - 1));
            Waiting.NoSleep(pile.item_interaction(bob, cup));
            _output.WriteLine($"D2: scooped {Units(cup, Ants)} u; pile gone {QDELETED(pile)}");
            Assert.Equal(20, Units(cup, Ants), 4);
            Assert.True(QDELETED(pile));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D3_four_hundred_units_of_ants_make_one_uncapped_pile()
    {
        var r = Room(8303);
        r.In(() => Piled<obj_effect_decal_cleanable_ants>("D3", Ants, 400));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D4_ants_and_fire_ants_keep_separate_piles()
    {
        var r = Room(8304);
        r.In(() =>
        {
            Splash((Ants, 10));
            Splash((FireAnts, 10));
            var plain = Assert.Single(Decals<obj_effect_decal_cleanable_ants>());
            var fire = Assert.Single(Decals<obj_effect_decal_cleanable_ants_fire>());
            _output.WriteLine($"D4: ants {Units(plain, Ants)} u, fire ants {Units(fire, FireAnts)} u");
            Assert.Equal(10, Units(plain, Ants), 4);
            Assert.Equal(0, Units(plain, FireAnts), 4);
            Assert.Equal(10, Units(fire, FireAnts), 4);
            Assert.Null(FloorPuddle.On(Floor()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D5_fire_turns_a_pile_into_fire_ants_of_the_same_amount()
    {
        var r = Room(8305);
        r.In(() =>
        {
            var pile = Piled<obj_effect_decal_cleanable_ants>("D5", Ants, 20);
            Waiting.NoSleep(pile.fire_act(1000, 100));
            var fire = Assert.Single(Decals<obj_effect_decal_cleanable_ants_fire>());
            _output.WriteLine($"D5: fire ants {Units(fire, FireAnts)} u, plain pile gone {QDELETED(pile)}");
            Assert.Equal(20, Units(fire, FireAnts), 4);
            Assert.True(QDELETED(pile));
            Assert.Empty(Decals<obj_effect_decal_cleanable_ants>());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D6_uranium_and_radium_share_one_goo()
    {
        var r = Room(8306);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_uranium), 2));
            Splash((typeof(datum_reagent_uranium_radium), 5));
            var goo = Assert.Single(Decals<obj_effect_decal_cleanable_greenglow>());
            _output.WriteLine($"D6: uranium {Units(goo, typeof(datum_reagent_uranium))} u, radium {Units(goo, typeof(datum_reagent_uranium_radium))} u");
            Assert.Equal(2, Units(goo, typeof(datum_reagent_uranium)), 4);
            Assert.Equal(5, Units(goo, typeof(datum_reagent_uranium_radium)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D7_a_second_flour_splash_adds_to_the_first()
    {
        var r = Room(8307);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_consumable_flour), 5));
            Splash((typeof(datum_reagent_consumable_flour), 5));
            var patch = Assert.Single(Decals<obj_effect_decal_cleanable_food_flour>());
            _output.WriteLine($"D7: flour {Units(patch, typeof(datum_reagent_consumable_flour))} u");
            Assert.Equal(10, Units(patch, typeof(datum_reagent_consumable_flour)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D8_the_lookup_matches_the_exact_decal_type()
    {
        var r = Room(8308);
        r.In(() =>
        {
            Splash((FireAnts, 10));
            Splash((Ants, 12));
            var fire = Assert.Single(Decals<obj_effect_decal_cleanable_ants_fire>());
            var plain = Assert.Single(Decals<obj_effect_decal_cleanable_ants>());
            SplashAt(X + 2, (typeof(datum_reagent_toxin_acid_industrial_waste), 10));
            SplashAt(X + 2, (typeof(datum_reagent_uranium), 5));
            var waste = Assert.Single(Decals<obj_effect_decal_cleanable_greenglow_waste>(X + 2));
            var glow = Assert.Single(Decals<obj_effect_decal_cleanable_greenglow>(X + 2));
            _output.WriteLine($"D8: plain {Units(plain, Ants)} u beside fire {Units(fire, FireAnts)} u (fire pile's ants {Units(fire, Ants)}); " +
                $"goo {Units(glow, typeof(datum_reagent_uranium))} u beside waste {Units(waste, typeof(datum_reagent_toxin_acid_industrial_waste))} u (waste's uranium {Units(waste, typeof(datum_reagent_uranium))})");
            Assert.Equal(12, Units(plain, Ants), 4);
            Assert.Equal(10, Units(fire, FireAnts), 4);
            Assert.Equal(0, Units(fire, Ants), 4);
            Assert.Equal(5, Units(glow, typeof(datum_reagent_uranium)), 4);
            Assert.Equal(10, Units(waste, typeof(datum_reagent_toxin_acid_industrial_waste)), 4);
            Assert.Equal(0, Units(waste, typeof(datum_reagent_uranium)), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D9_half_a_unit_of_salt_makes_a_pile_of_half_a_unit()
    {
        var r = Room(8309);
        r.In(() => Piled<obj_effect_decal_cleanable_food_salt>("D9", typeof(datum_reagent_consumable_salt), 0.5f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D10_carbon_confetti_and_glitter_decals_hold_their_units()
    {
        const string Red = "#ff0000", Green = "#00ff00";
        var r = Room(8310);
        r.In(() =>
        {
            SplashAt(X - 2, (typeof(datum_reagent_carbon), 3));
            SplashAt(X, (typeof(datum_reagent_confetti), 3));
            var beaker = Beaker(Floor(X + 2));
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_glitter), 3,
                Dm.list(Dm.kv("colors", Dm.list(Dm.kv(Red, 1), Dm.kv(Green, 1)))), no_react: TRUE));
            Waiting.NoSleep(beaker.splash_reagents(Floor(X + 2)));
            var dirt = Assert.Single(Decals<obj_effect_decal_cleanable_dirt>(X - 2));
            var confetti = Assert.Single(Decals<obj_effect_decal_cleanable_confetti>());
            var glitter = Assert.Single(Decals<obj_effect_decal_cleanable_glitter>(X + 2));
            _output.WriteLine($"D10: dirt {Units(dirt, typeof(datum_reagent_carbon))} u, confetti {Units(confetti, typeof(datum_reagent_confetti))} u, " +
                $"glitter {Units(glitter, typeof(datum_reagent_glitter))} u coloured {glitter.color}");
            Assert.Equal(3, Units(dirt, typeof(datum_reagent_carbon)), 4);
            Assert.Equal(3, Units(confetti, typeof(datum_reagent_confetti)), 4);
            Assert.Equal(3, Units(glitter, typeof(datum_reagent_glitter)), 4);
            Assert.Contains(Dm.str(glitter.color), new[] { Red, Green });
            Assert.Null(FloorPuddle.On(Floor(X - 2)));
            Assert.Null(FloorPuddle.On(Floor(X)));
            Assert.Null(FloorPuddle.On(Floor(X + 2)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D11_industrial_waste_adds_up_and_dissolves_at_ten_units()
    {
        var waste = typeof(datum_reagent_toxin_acid_industrial_waste);
        var r = Room(8311);
        r.In(() =>
        {
            Splash((waste, 5));
            var goo = Assert.Single(Decals<obj_effect_decal_cleanable_greenglow_waste>());
            var acid = Floor().GetComponent(typeof(datum_component_acid)) as datum_component_acid;
            _output.WriteLine($"D11: after 5 u: goo {Units(goo, waste)} u, active {goo.active}; tg's acid coating {(acid == null ? "none" : $"acid_volume {Dm.num(acid.acid_volume)}")}");
            Assert.Equal(5, Units(goo, waste), 4);
            Assert.NotNull(acid);
            Assert.False(Dm.truthy(goo.active));
            Splash((waste, 5));
            Assert.Same(goo, Assert.Single(Decals<obj_effect_decal_cleanable_greenglow_waste>()));
            _output.WriteLine($"D11: after 10 u: goo {Units(goo, waste)} u, active {goo.active}, timer {goo.dissolve_timer != null}; puddle {Puddled(waste)} u");
            Assert.Equal(10, Units(goo, waste), 4);
            Assert.True(Dm.truthy(goo.active));
            Assert.Null(FloorPuddle.On(Floor()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D12_a_beaker_of_ants_and_water_thrown_at_a_person_leaves_the_rest_in_a_pile_and_a_puddle()
    {
        var water = typeof(datum_reagent_water);
        var r = Room(8312);
        var bob = r.Dummy(X, Y);
        r.In(() =>
        {
            var beaker = Beaker(Floor(X + 2), (Ants, 10), (water, 10));
            Waiting.NoSleep(beaker.splash_reagents(bob, null, was_thrown: TRUE));
            float soakedAnts = Units(bob, Ants), soakedWater = Units(bob, water);
            float piled = Decals<obj_effect_decal_cleanable_ants>().Sum(p => Units(p, Ants)), puddled = Puddled(water);
            _output.WriteLine($"D12 (seed 8312): soaked ants {soakedAnts}, water {soakedWater}; pile {piled} u ants, puddle {puddled} u water, puddle ants {Puddled(Ants)}");
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.Equal(10 - soakedAnts, piled, 4);
            Assert.Equal(10 - soakedWater, puddled, 4);
            Assert.Equal(0, Puddled(Ants));
            Assert.Equal(20 - soakedAnts - soakedWater, piled + puddled, 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D13_ants_a_person_vomits_go_to_a_pile_not_the_puddle()
    {
        var r = Room(8313);
        var bob = r.Dummy(X, Y);
        r.In(() =>
        {
            var stomach = (datum_reagents)((obj_item_organ_stomach)bob.get_organ_slot(ORGAN_SLOT_STOMACH)).reagents;
            Waiting.NoSleep(stomach.add_reagent(Ants, 6));
            Waiting.NoSleep(bob.setDir(EAST));
            Assert.Equal(TRUE, Waiting.NoSleep(bob.vomit(MOB_VOMIT_FORCE, distance: 0, purge_ratio: 0.1f)));
            float piled = Decals<obj_effect_decal_cleanable_ants>().Sum(p => Units(p, Ants));
            float inVomit = Dm.each<obj_effect_decal_cleanable_vomit>(Floor().contents).Sum(v => Units(v, Ants));
            float left = Dm.num(stomach.get_reagent_amount(Ants));
            _output.WriteLine($"D13: pile {piled} u, puddle {Puddled(Ants)} u, vomit decal {inVomit} u, stomach {left} u");
            Assert.True(piled > 0);
            Assert.Equal(0, Puddled(Ants));
            Assert.Equal(6, piled + inVomit + left, 2);
        });
        r.AssertNoRuntimes();
    }

    /// <summary>Moves <paramref name="who"/> onto (X, Y) from the tile west of it <paramref name="times"/> times.</summary>
    private static void Cross(mob_living_carbon_human who, int times, string intent)
    {
        who.move_intent = intent;
        for (int i = 0; i < times; i++)
        {
            Waiting.NoSleep(who.forceMove(Floor(X - 1)));
            Waiting.NoSleep(who.forceMove(Floor()));
        }
        Waiting.NoSleep(who.forceMove(Floor(X - 1)));
    }

    [Fact]
    public void D14_a_one_unit_salt_pile_survives_two_runs_and_any_walking()
    {
        var salt = typeof(datum_reagent_consumable_salt);
        var r = Room(8314);
        var bob = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            var pile = Piled<obj_effect_decal_cleanable_food_salt>("D14", salt, 1);
            Cross(bob, 5, MOVE_INTENT_WALK);
            _output.WriteLine($"D14: after 5 walks {Units(pile, salt)} u");
            Assert.Equal(1, Units(pile, salt), 4);
            Cross(bob, 2, MOVE_INTENT_RUN);
            _output.WriteLine($"D14: after 2 runs {Units(pile, salt)} u");
            Assert.Equal(0.32f, Units(pile, salt), 0.005f);
            Assert.False(QDELETED(pile));
            Cross(bob, 1, MOVE_INTENT_RUN);
            _output.WriteLine($"D14: after 3 runs, gone {QDELETED(pile)}");
            Assert.True(QDELETED(pile));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D15_six_runs_take_two_point_oh_four_units_from_a_twenty_unit_pile()
    {
        var salt = typeof(datum_reagent_consumable_salt);
        var r = Room(8315);
        var bob = r.Dummy(X - 1, Y);
        r.In(() =>
        {
            var pile = Piled<obj_effect_decal_cleanable_food_salt>("D15", salt, 20);
            Cross(bob, 6, MOVE_INTENT_RUN);
            _output.WriteLine($"D15: after 6 runs {Units(pile, salt)} u");
            Assert.Equal(17.96f, Units(pile, salt), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D16_carbon_made_in_a_puddle_leaves_for_the_dirt()
    {
        var water = typeof(datum_reagent_water);
        var r = Room(8316);
        r.In(() =>
        {
            var landing = Dm.@new<datum_reagents>(10f, NO_REACT);
            Waiting.NoSleep(landing.add_reagent(water, 10));
            Assert.True(Waiting.NoSleep(FloorPuddle.KeepOnFloor(Floor(), landing)));
            var puddle = FloorPuddle.On(Floor());
            var pool = Holder(puddle);
            pool.maximum_volume += 3;
            Waiting.NoSleep(pool.add_reagent(typeof(datum_reagent_carbon), 3));
            Waiting.NoSleep(puddle.update_puddle());
            var dirt = Assert.Single(Decals<obj_effect_decal_cleanable_dirt>());
            _output.WriteLine($"D16: dirt {Units(dirt, typeof(datum_reagent_carbon))} u; puddle carbon {Puddled(typeof(datum_reagent_carbon))} u, water {Puddled(water)} u");
            Assert.Equal(3, Units(dirt, typeof(datum_reagent_carbon)), 4);
            Assert.Equal(0, Puddled(typeof(datum_reagent_carbon)));
            Assert.Equal(10, Puddled(water), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void D17_a_mapped_pile_keeps_its_map_amount_and_adds_the_spill()
    {
        var r = Room(8317);
        r.In(() =>
        {
            var pile = Dm.@new<obj_effect_decal_cleanable_ants>(Floor());
            pile.reagent_amount = 5;
            Assert.Null(pile.reagents);
            Splash((Ants, 3));
            Assert.Same(pile, Assert.Single(Decals<obj_effect_decal_cleanable_ants>()));
            _output.WriteLine($"D17: pile {Units(pile, Ants)} u");
            Assert.Equal(8, Units(pile, Ants), 4);
        });
        r.AssertNoRuntimes();
    }
}
