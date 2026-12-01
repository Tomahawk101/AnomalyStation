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
/// DV828: a floor landing keeps every unit but those tg's own tile effect turned into something else on that exposure, counted
/// per reagent and amount. Below tg's thresholds, where tg's effect does nothing, and for the share of a thrown spill that never
/// reached the floor, the units stay in the puddle; puddle transfers keep sub-hundredth units. DV829: a blood splatter dries by
/// blood.dry_units_per_second. Every check runs in one tick, so nothing dries into the air meanwhile.
/// </summary>
public class PuddleSpentRuleTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleSpentRuleTests(ITestOutputHelper output) => _output = output;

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

    /// <summary>The units of <paramref name="reagent"/> (its exact volume, not the rounded total) in the puddle on (x, y).</summary>
    private static float Puddled(Type reagent, int x = X, int y = Y)
        => FloorPuddle.On(Floor(x, y)) is { } p ? Dm.num(Holder(p).get_reagent_amount(reagent)) : 0;

    private static T On<T>(int x = X, int y = Y) where T : datum => Dm.locate<T>(locate(x, y, 1));

    private static obj_item_reagent_containers_cup_beaker Beaker(atom loc, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(loc);
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        return beaker;
    }

    /// <summary>A beaker of <paramref name="contents"/> splashed on the floor at (X, Y): tg's expose_turf, then the landing.</summary>
    private static void Splash(params (Type Reagent, float Units)[] contents)
    {
        var beaker = Beaker(Floor(), contents);
        Waiting.NoSleep(beaker.splash_reagents(Floor()));
        Assert.Equal(0, Holder(beaker).total_volume);
    }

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

    /// <summary>Splashes <paramref name="units"/> of <paramref name="reagent"/> and checks that all of it stayed in the puddle.</summary>
    private void KeptBelowThreshold(string row, Type reagent, float units)
    {
        Splash((reagent, units));
        _output.WriteLine($"{row}: {units} u {reagent.Name}: puddle {Puddled(reagent)} u");
        Assert.Equal(units, Puddled(reagent), 4);
    }

    /// <summary>
    /// Splashes <paramref name="units"/> of <paramref name="reagent"/> and checks that all of it went to its own decal
    /// <typeparamref name="T"/> (DV830), none to the puddle.
    /// </summary>
    private void PiledBelowThreshold<T>(string row, Type reagent, float units) where T : atom
    {
        Splash((reagent, units));
        float piled = On<T>() is { } decal ? Dm.num(Holder(decal).get_reagent_amount(reagent)) : 0;
        _output.WriteLine($"{row}: {units} u {reagent.Name}: {typeof(T).Name} {piled} u, puddle {Puddled(reagent)} u");
        Assert.Equal(units, piled, 4);
        Assert.Null(FloorPuddle.On(Floor()));
    }

    [Fact]
    public void S1_five_units_of_ants_make_a_pile_of_five()
    {
        var r = Room(8281);
        r.In(() => PiledBelowThreshold<obj_effect_decal_cleanable_ants>("S1", typeof(datum_reagent_ants), 5));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S2_two_units_of_uranium_make_goo_of_two()
    {
        var r = Room(8282);
        r.In(() => PiledBelowThreshold<obj_effect_decal_cleanable_greenglow>("S2", typeof(datum_reagent_uranium), 2));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S3_half_a_unit_of_salt_makes_a_pile_of_half_a_unit()
    {
        var r = Room(8283);
        r.In(() => PiledBelowThreshold<obj_effect_decal_cleanable_food_salt>("S3", typeof(datum_reagent_consumable_salt), 0.5f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S4_half_a_unit_of_thermite_stays_liquid_and_coats_nothing()
    {
        var r = Room(8284);
        r.In(() =>
        {
            KeptBelowThreshold("S4", typeof(datum_reagent_thermite), 0.5f);
            Assert.Null(Floor().GetComponent(typeof(datum_component_thermite)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S5_half_a_unit_of_space_cleaner_does_not_wash_the_puddle_away_and_is_used_up()
    {
        var r = Room(8285);
        r.In(() =>
        {
            var puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            Waiting.NoSleep(Holder(puddle).add_reagent(typeof(datum_reagent_water), 10));
            Splash((typeof(datum_reagent_space_cleaner), 0.5f));
            float water = Puddled(typeof(datum_reagent_water)), cleaner = Puddled(typeof(datum_reagent_space_cleaner));
            _output.WriteLine($"S5: puddle {water} u water + {cleaner} u space cleaner");
            Assert.False(QDELETED(puddle));
            Assert.Equal(10, water, 4);
            Assert.Equal(0, cleaner); // DV847: under tg's 1 u wash amount the landing's cleaner is used up
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S6_half_a_unit_of_firefighting_foam_stays_liquid_and_makes_no_foam()
    {
        var r = Room(8286);
        r.In(() =>
        {
            KeptBelowThreshold("S6", typeof(datum_reagent_firefighting_foam), 0.5f);
            Assert.Null(On<obj_effect_particle_effect_fluid_foam>());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S7_two_units_of_blood_stay_liquid_and_make_no_splatter()
    {
        var r = Room(8287);
        r.In(() =>
        {
            KeptBelowThreshold("S7", typeof(datum_reagent_blood), 2);
            Assert.Null(On<obj_effect_decal_cleanable_blood>());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S8_fifty_units_of_blood_fill_the_splatter_to_its_cap_and_the_rest_stays_liquid()
    {
        var r = Room(8288);
        r.In(() =>
        {
            Splash((typeof(datum_reagent_blood), 50));
            var splatter = On<obj_effect_decal_cleanable_blood>();
            float inSplatter = Dm.num(splatter.bloodiness) * BLOOD_TO_UNITS_MULTIPLIER, puddled = Puddled(typeof(datum_reagent_blood));
            _output.WriteLine($"S8: splatter bloodiness {splatter.bloodiness} ({inSplatter} u), puddle {puddled} u");
            Assert.Equal(BLOOD_POOL_MAX, Dm.num(splatter.bloodiness), 3);
            Assert.Equal(20, puddled, 4);
            Assert.Equal(50, inSplatter + puddled, 4);
        });
        r.AssertNoRuntimes();
    }

    [Theory]
    [InlineData(typeof(datum_blood_type_oil))]
    [InlineData(typeof(datum_blood_type_slime))]
    public void S9_a_non_blood_blood_keeps_its_own_form_and_its_splatter_is_only_a_look(Type bloodType)
    {
        var r = Room(8289);
        r.In(() =>
        {
            var type = (datum_blood_type)get_blood_type(bloodType);
            Assert.True(Dm.truthy(Dm.bitand(type.blood_flags, BLOOD_COVER_TURFS)), $"{bloodType.Name} covers turfs");
            var beaker = Beaker(Floor(), (type.reagent_type, 5));
            var reagent = (datum_reagent)Holder(beaker).has_reagent(type.reagent_type);
            Waiting.NoSleep(reagent.AddElement(typeof(datum_element_blood_reagent), null, type)); // as blood drawn from a body (blood.dm:430)
            Waiting.NoSleep(beaker.splash_reagents(Floor()));

            var splatter = On<obj_effect_decal_cleanable_blood>();
            float puddled = Puddled(type.reagent_type);
            float pooled = On<obj_effect_decal_cleanable_fuel_pool>() is { } pool ? Dm.num(Holder(pool).get_reagent_amount(type.reagent_type)) : 0;
            _output.WriteLine($"S9 {bloodType.Name} ({type.reagent_type.Name}): splatter bloodiness {splatter?.bloodiness}, look only {splatter?.dm_unbacked}, puddle {puddled} u, fuel pool {pooled} u");
            Assert.Equal(50, Dm.num(splatter.bloodiness), 3);
            Assert.Equal(50, splatter.dm_unbacked, 3); // DV828: look only
            // its own form keeps the units: oil its fuel pool, slime jelly the puddle
            Assert.Equal(5, pooled + puddled, 4);
            Assert.Equal(type.reagent_type == typeof(datum_reagent_fuel_oil) ? 5 : 0, pooled, 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S10_metalgen_with_no_material_stays_liquid_and_leaves_the_floor_unchanged()
    {
        var r = Room(8290);
        r.In(() =>
        {
            KeptBelowThreshold("S10", typeof(datum_reagent_metalgen), 5);
            Assert.IsType<turf_open_floor_iron>(Floor());
            Assert.False(Dm.truthy(length(Floor().custom_materials)), "no material was set");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S11_carpet_on_a_carpet_tile_stays_liquid()
    {
        var r = Room(8291);
        r.In(() =>
        {
            Waiting.NoSleep(Floor().ChangeTurf(typeof(turf_open_floor_carpet)));
            KeptBelowThreshold("S11", typeof(datum_reagent_carpet), 10);
        });
        r.AssertNoRuntimes();
    }

    // tg's acid component deletes itself on an UNACIDABLE parent (acid.dm:41-43) and its New then CRASHes (_component.dm:59),
    // so tg's splash stops there: the beaker keeps its acid, and the ledger is closed.
    [Fact]
    public void S12_acid_on_an_unacidable_floor_crashes_as_in_tg_and_nothing_is_lost()
    {
        var r = Room(8292);
        r.In(() =>
        {
            Floor().resistance_flags = Dm.bitor(Floor().resistance_flags, UNACIDABLE);
            var beaker = Beaker(Floor(), (typeof(datum_reagent_toxin_acid), 10));
            Assert.Throws<DmCrashException>(() => Waiting.NoSleep(beaker.splash_reagents(Floor())));
            _output.WriteLine($"S12: beaker {Holder(beaker).total_volume} u, puddle {Puddled(typeof(datum_reagent_toxin_acid))} u");
            Assert.Equal(10, Holder(beaker).total_volume, 4);
            Assert.Null(Holder(beaker).dm_spent);
            Assert.Null(Floor().GetComponent(typeof(datum_component_acid)));
        });
    }

    // Under 0.05 u tg rounds the acid to 0 and acid_act does nothing (toxin_reagents.dm:1314, turf.dm:633).
    [Fact]
    public void S12b_acid_too_little_to_coat_stays_liquid()
    {
        var r = Room(8392);
        r.In(() =>
        {
            KeptBelowThreshold("S12b", typeof(datum_reagent_toxin_acid), 0.04f);
            Assert.Null(Floor().GetComponent(typeof(datum_component_acid)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S13_flour_spilled_on_a_window_lands_whole_on_the_floor_below()
    {
        var r = Room(8293);
        float vapor = r.In(() => Gas(typeof(datum_gas_water_vapor)));
        r.In(() =>
        {
            var window = Dm.@new<obj_structure_window_fulltile>(Floor(X + 1));
            var beaker = Beaker(Floor(), (typeof(datum_reagent_consumable_flour), 10), (typeof(datum_reagent_water), 10));
            Waiting.NoSleep(beaker.splash_reagents(window, null, was_thrown: TRUE));
        });
        // DV842: the flour and water react into flour paste over ticks while some of the water dries, so a little flour is left
        int ticks = UntilPasteMade(r, X, Y);
        r.In(() =>
        {
            float flour = Puddled(typeof(datum_reagent_consumable_flour)), water = Puddled(typeof(datum_reagent_water)), paste = Puddled(typeof(datum_reagent_flour_paste));
            float dried = FloorPuddle.UnitsPerMole * (Gas(typeof(datum_gas_water_vapor)) - vapor);
            _output.WriteLine($"S13: after {ticks} ticks puddle {water} u water, {flour} u flour, {paste} u flour paste; {dried} u water dried; flour decals {Dm.each<obj_effect_decal_cleanable_food_flour>().Count()}");
            Assert.Equal(10, flour + paste / 2, 0.01f);
            Assert.Equal(10, water + dried + paste / 2, 0.01f);
            Assert.InRange(paste, 15, 20);
            Assert.Empty(Dm.each<obj_effect_decal_cleanable_food_flour>());
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S13b_thermite_spilled_on_a_wall_coats_the_wall_and_only_the_water_lands()
    {
        var r = Room(8294);
        r.In(() =>
        {
            var wall = Waiting.NoSleep(Floor(X + 1).ChangeTurf(typeof(turf_closed_wall))) as turf;
            var beaker = Beaker(Floor(), (typeof(datum_reagent_thermite), 10), (typeof(datum_reagent_water), 10));
            Waiting.NoSleep(beaker.splash_reagents(wall, null, was_thrown: TRUE));
            var coating = wall.GetComponent(typeof(datum_component_thermite)) as datum_component_thermite;
            float thermite = Puddled(typeof(datum_reagent_thermite)), water = Puddled(typeof(datum_reagent_water));
            _output.WriteLine($"S13b: wall thermite {coating?.amount}; puddle {water} u water, {thermite} u thermite");
            Assert.Equal(10, Dm.num(coating.amount), 4);
            Assert.Equal(10, water, 4);
            Assert.Equal(0, thermite, 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S14_the_floor_share_of_ants_thrown_at_a_person_goes_to_a_pile()
    {
        var r = Room(8295);
        r.In(() =>
        {
            var person = Dm.@new<mob_living_carbon_human_dummy>(Floor());
            var beaker = Beaker(Floor(X + 2), (typeof(datum_reagent_ants), 20));
            Waiting.NoSleep(beaker.splash_reagents(person, null, was_thrown: TRUE));
            float soaked = Dm.num(Holder(person).get_reagent_amount(typeof(datum_reagent_ants))), puddled = Puddled(typeof(datum_reagent_ants));
            float piled = Dm.each<obj_effect_decal_cleanable_ants>().Sum(p => Dm.num(Holder(p).get_reagent_amount(typeof(datum_reagent_ants))));
            _output.WriteLine($"S14: soaked into the person {soaked} u, puddle {puddled} u, ant piles {Dm.each<obj_effect_decal_cleanable_ants>().Count()} holding {piled} u");
            Assert.Single(Dm.each<obj_effect_decal_cleanable_ants>());
            Assert.Equal(0, puddled);
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.Equal(20, soaked + piled, 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S15_ten_landings_of_a_third_of_ten_units_keep_every_ten_thousandth()
    {
        var r = Room(8296);
        r.In(() =>
        {
            for (int i = 0; i < 10; i++)
            {
                var landing = Dm.@new<datum_reagents>(10f, NO_REACT);
                Waiting.NoSleep(landing.add_reagent(typeof(datum_reagent_water), 3.3333f));
                Assert.True(Waiting.NoSleep(FloorPuddle.KeepOnFloor(Floor(), landing)));
                Assert.Equal(0, Dm.num(landing.get_reagent_amount(typeof(datum_reagent_water))), 5);
            }
            float water = Puddled(typeof(datum_reagent_water));
            _output.WriteLine($"S15: puddle water {water:R} u");
            Assert.Equal(33.333f, water, 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    /// <summary>A splatter of <paramref name="units"/> at (X, Y).</summary>
    private static obj_effect_decal_cleanable_blood Splatter(float units)
    {
        var splatter = Dm.@new<obj_effect_decal_cleanable_blood>(Floor());
        Waiting.NoSleep(splatter.adjust_bloodiness(units / BLOOD_TO_UNITS_MULTIPLIER - Dm.num(splatter.bloodiness)));
        return splatter;
    }

    /// <summary>Runs <paramref name="splatter"/>'s drying by hand, a second at a time, for <paramref name="seconds"/>.</summary>
    private static void Dry(obj_effect_decal_cleanable_blood splatter, int seconds)
    {
        for (int i = 0; i < seconds; i++)
            splatter.process(1);
    }

    [Fact]
    public void S16_a_five_unit_splatter_dries_at_its_rate()
    {
        var r = Room(8297);
        r.In(() =>
        {
            var splatter = Splatter(5);
            Dry(splatter, 293);
            _output.WriteLine($"S16: after 293 s bloodiness {splatter.bloodiness}, dried {splatter.dried}");
            Assert.False(Dm.truthy(splatter.dried), "wet at 293 s");
            Dry(splatter, 2);
            _output.WriteLine($"S16: after 295 s bloodiness {splatter.bloodiness}, dried {splatter.dried}");
            Assert.True(Dm.truthy(splatter.dried), "dried at 295 s");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S17_a_twenty_unit_splatter_loses_its_rate_from_bloodiness_and_reagents_alike()
    {
        var r = Room(8298);
        r.In(() =>
        {
            var splatter = Splatter(20);
            var holder = (datum_reagents)Waiting.NoSleep(splatter.lazy_init_reagents());
            Dry(splatter, 300);
            float units = Dm.num(splatter.bloodiness) * BLOOD_TO_UNITS_MULTIPLIER;
            _output.WriteLine($"S17: after 300 s {units} u by bloodiness, {holder.total_volume} u in its reagents, dried {splatter.dried}");
            Assert.Equal(14.90f, units, 0.05f);
            Assert.Equal(14.90f, holder.total_volume, 0.05f);
            Assert.False(Dm.truthy(splatter.dried));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S18_gases_and_clf3_are_still_spent_whole()
    {
        var r = Room(8299);
        r.In(() =>
        {
            float o2 = Gas(typeof(datum_gas_oxygen));
            Splash((typeof(datum_reagent_oxygen), 5));
            Assert.Equal(0.25f, Gas(typeof(datum_gas_oxygen)) - o2, 0.001f);
            Assert.Null(FloorPuddle.On(Floor()));

            float plasma = Gas(typeof(datum_gas_plasma));
            var beaker = Beaker(Floor(X, Y + 2), (typeof(datum_reagent_toxin_plasma), 2));
            Holder(beaker).set_temperature(400);
            Waiting.NoSleep(beaker.splash_reagents(Floor(X, Y + 2)));
            _output.WriteLine($"S18: O2 +{Gas(typeof(datum_gas_oxygen)) - o2} mol, plasma +{Gas(typeof(datum_gas_plasma)) - plasma} mol");
            Assert.Equal(2, Gas(typeof(datum_gas_plasma)) - plasma, 0.001f);
            Assert.Null(FloorPuddle.On(Floor(X, Y + 2)));

            var far = Floor(X + 4, Y);
            var clf3 = Beaker(far, (typeof(datum_reagent_clf3), 5));
            Waiting.NoSleep(clf3.splash_reagents(far));
            Assert.Null(FloorPuddle.On(locate(X + 4, Y, 1)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void S19_a_foam_over_three_tiles_lands_every_ten_thousandth()
    {
        var r = Room(8300);
        r.In(() =>
        {
            // a corridor of three floors, walled all round, so the foam covers exactly three tiles
            for (int x = 1; x <= Width; x++)
                for (int y = 1; y <= Height; y++)
                    if (y != Y || Math.Abs(x - X) > 1)
                        Waiting.NoSleep(locate(x, y, 1).ChangeTurf(typeof(turf_closed_wall)));
        });
        var (group, start) = r.In(() =>
        {
            // tg scales the load by FOAM_REAGENT_SCALE: a 10 u residue, 3.3333 u a tile
            var carry = Dm.@new<datum_reagents>(50f);
            Waiting.NoSleep(carry.add_reagent(typeof(datum_reagent_consumable_orangejuice), 10 / FOAM_REAGENT_SCALE, no_react: TRUE));
            Waiting.NoSleep(do_foam(1, null, Floor(), carry: carry));
            var g = locate<obj_effect_particle_effect_fluid_foam>(Floor()).group;
            return (g, g.dm_residue);
        });
        for (int tick = 0; tick < 30 * Second && r.In(() => Dm.each<obj_effect_particle_effect_fluid_foam>().Count()) > 0; tick++)
            r.Step();
        r.In(() =>
        {
            float landed = Enumerable.Range(X - 1, 3).Sum(x => Puddled(typeof(datum_reagent_consumable_orangejuice), x));
            _output.WriteLine($"S19: total_size {group.total_size}, start {start:R}, share {start / group.total_size:R}; landed {landed:R}");
            Assert.Equal(3, group.total_size);
            // each transfer quantises to tg's CHEMICAL_QUANTISATION_LEVEL (holder.dm), at most half of it a tile: not a hundredth
            Assert.Equal(start, landed, 3 * CHEMICAL_QUANTISATION_LEVEL / 2);
        });
        r.AssertNoRuntimes();
    }
}
