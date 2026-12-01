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
/// DV849: a soup pot that boils over (tg: at 95% full, a dirty foam, then every reagent halved) spills the half it loses onto the floor
/// under it as a splash lands. A mapped range's pot holds meatball soup's ingredients, 178 u of water and 10 u of orange juice: the
/// first ingredient transfer at the soup's 450 K takes it past 190 u. The juice is a marker that neither the soup nor the ingredients
/// touch, so its halves can be counted exactly; the soup reaction itself turns water into soup in the same ticks. Everything is
/// measured in the tick of the boil-over, before the foam (a 0.1-scaled copy of the pot, made on top of it) dissolves onto the floor.
/// </summary>
public class UrcSoupSpillTests(ITestOutputHelper output)
{
    private const int RangeX = 5, RangeY = 4;
    private const float Water = 178, Juice = 10;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static turf Below() => locate(RangeX, RangeY, 1);

    /// <summary>The range, made as the map loader makes it, its pot filled and its burners on; with <paramref name="spaceUnder"/> its tile is open space on a lattice.</summary>
    private static (AudioRoom R, obj_item_reagent_containers_cup_soup_pot Pot) Kitchen(ulong seed, bool spaceUnder = false)
    {
        var r = new AudioRoom(13, 9, seed: seed);
        mob_living_carbon_human bob = r.Join(4, 4, "Bob");
        r.In(() =>
        {
            ADD_TRAIT(bob, TRAIT_ADVANCEDTOOLUSER, "test");
            ((area)get_area(locate(4, 4, 1))).requires_power = FALSE; // the toy room has no APC
            for (int x = 1; x <= 13; x++)
                for (int y = 1; y <= 9; y++)
                    if (locate(x, y, 1) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        var range = r.In(() =>
        {
            float previous = SSatoms.initialized;
            SSatoms.initialized = INITIALIZATION_INNEW_MAPLOAD; // a mapped range comes with its soup pot on the burners
            var made = Dm.@new<obj_machinery_oven_range>(Below());
            SSatoms.initialized = previous;
            DmList late = SSatoms.late_loaders;
            SSatoms.late_loaders = Dm.list();
            foreach (atom lateLoader in Dm.each_cast<atom>(late))
                lateLoader.LateInitialize();
            return made;
        });
        r.Step(2);
        var stove = r.In(() => (datum_component_stove)range.GetComponent(typeof(datum_component_stove)));
        var pot = r.In(() => (obj_item_reagent_containers_cup_soup_pot)stove.container);
        foreach (Type ingredient in new[] { typeof(obj_item_food_meatball), typeof(obj_item_food_grown_carrotlike_carrot), typeof(obj_item_food_grown_potato) })
        {
            var held = r.In(() => (obj_item)Dm.@new(ingredient, bob.loc));
            r.Step(2);
            r.In(() => Waiting.NoSleep(bob.put_in_hands(held)));
            r.In(() => Assert.Equal(ITEM_INTERACT_SUCCESS, Waiting.NoSleep(pot.item_interaction(bob, held))));
        }
        r.In(() =>
        {
            Waiting.NoSleep(Holder(pot).add_reagent(typeof(datum_reagent_water), Water));
            Waiting.NoSleep(Holder(pot).add_reagent(typeof(datum_reagent_consumable_orangejuice), Juice));
            if (spaceUnder)
            {
                Dm.@new<obj_structure_lattice>(Below());
                Waiting.NoSleep(Below().ChangeTurf(typeof(turf_open_space)));
                Assert.False(QDELETED(range), "the range was deleted by the change to space");
                Assert.Same(Below(), range.loc);
            }
            stove.turn_on();
        });
        return (r, pot);
    }

    /// <summary>What the room's floors and air hold: the puddle under the range, every puddle's units, and the water vapor in the air.</summary>
    private static (obj_effect_decal_cleanable_mixed_spill Under, float Puddles, float Vapor) Floors()
    {
        float puddles = 0, vapor = 0;
        for (int x = 1; x <= 13; x++)
            for (int y = 1; y <= 9; y++)
            {
                if (FloorPuddle.On(locate(x, y, 1)) is { } p)
                    puddles += Holder(p).total_volume;
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    vapor += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
            }
        return (FloorPuddle.On(Below()), puddles, vapor);
    }

    /// <summary>The pot's units and its ingredients' reagents, the units the boil-over can move.</summary>
    private static float Kept(obj_item_reagent_containers_cup_soup_pot pot)
        => Holder(pot).total_volume + Dm.each_cast<obj_item>(pot.added_ingredients).Sum(i => i.reagents is datum_reagents held ? held.total_volume : 0);

    /// <summary>Steps one tick at a time until the pot's juice is halved; returns the tick and the pot and floors just before it.</summary>
    private static (int Tick, float Juice, float Kept, float Vapor) UntilBoilOver(AudioRoom r, obj_item_reagent_containers_cup_soup_pot pot)
    {
        for (int tick = 1; tick <= 600 * Second; tick++)
        {
            var before = r.In(() => (Juice: Amount(pot, typeof(datum_reagent_consumable_orangejuice)), Kept: Kept(pot), Floors().Vapor));
            r.Step();
            if (r.In(() => Amount(pot, typeof(datum_reagent_consumable_orangejuice))) < before.Juice * 0.75f)
                return (tick, before.Juice, before.Kept, before.Vapor);
        }
        throw new Xunit.Sdk.XunitException(r.In(() => $"no boil-over in 600 s: the pot holds {Holder(pot).total_volume:0.0} u at {Holder(pot).chem_temp:0.0} K"));
    }

    [Fact]
    public void S1_S3_the_boil_over_halves_the_pot_as_tg_and_its_lost_half_lands_under_it_with_the_water_as_vapor()
    {
        var (r, pot) = Kitchen(7491);
        var (tick, juiceBefore, keptBefore, vaporBefore) = UntilBoilOver(r, pot);
        r.In(() =>
        {
            var (under, puddles, vaporAfter) = Floors();
            float juicePot = Amount(pot, typeof(datum_reagent_consumable_orangejuice)), juiceFloor = Amount(under, typeof(datum_reagent_consumable_orangejuice));
            float vapor = vaporAfter - vaporBefore, keptAfter = Kept(pot);
            output.WriteLine($"S1: boil-over at tick {tick} ({tick / (float)Second:0.00} s), pot at {Holder(pot).chem_temp:0.0} K; juice {juiceBefore:0.000} u -> pot {juicePot:0.000} u + floor {juiceFloor:0.000} u");
            output.WriteLine($"S1: pot and ingredients {keptBefore:0.000} u -> {keptAfter:0.000} u; the floor's puddles {puddles:0.000} u"
                + (under == null ? "; no puddle under the pot" : " (" + string.Join(", ", Dm.each_cast<datum_reagent>(Holder(under).reagent_list).Select(x => $"{x.name} {Dm.num(x.volume):0.000}")) + $") at {Holder(under).chem_temp:0.0} K"));
            output.WriteLine($"S1: all of it after {keptAfter + puddles + vapor * FloorPuddle.UnitsPerMole:0.000} u (the soup reaction's own change in this tick included)");
            output.WriteLine($"S3: {vapor:0.0000} mol water vapor ({vapor * FloorPuddle.UnitsPerMole:0.000} u) added; water left in the puddle {Amount(under, typeof(datum_reagent_water)):0.000} u; water in the pot {Amount(pot, typeof(datum_reagent_water)):0.000} u");
            Assert.Equal(juiceBefore / 2, juicePot, 0.01f);
            Assert.Equal(juiceBefore / 2, juiceFloor, 0.01f);
            Assert.Equal(0, Amount(under, typeof(datum_reagent_water)), 0.01f);
            Assert.True(vapor * FloorPuddle.UnitsPerMole > 50, "the spilled water boiled off as vapor");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S2_over_open_space_the_boil_over_halves_the_pot_as_tg_and_nothing_lands()
    {
        var (r, pot) = Kitchen(7492, spaceUnder: true);
        var (tick, juiceBefore, _, _) = UntilBoilOver(r, pot);
        r.In(() =>
        {
            float juicePot = Amount(pot, typeof(datum_reagent_consumable_orangejuice)), puddles = Floors().Puddles;
            output.WriteLine($"S2: boil-over at tick {tick} over {Below().type}; juice {juiceBefore:0.000} u -> pot {juicePot:0.000} u; the room's puddles {puddles:0.000} u");
            Assert.True(isgroundlessturf(Below()));
            Assert.Equal(juiceBefore / 2, juicePot, 0.01f);
            Assert.Equal(0, puddles, 0.001f);
        });
        r.AssertNoRuntimes();
    }
}
