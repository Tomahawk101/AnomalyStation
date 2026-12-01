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
/// DV827, DV828, DV818 in a sealed toy room of iron floor: a floor home (fuel pool, solid decal, real blood splatter) receives
/// only what its source gives up. A mop's tenfold wetting fills nothing and its stroke's share moves; a foam or chemical smoke
/// fills homes from its carried load; fuel that lands without tg's exposure goes to the pool. A splatter of a blood that is not
/// blood is look only. Gibs hold blood only when the body goes with them.
/// </summary>
public class UrcSourceTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;
    private const float Blood = 560;

    private static readonly Type Fuel = typeof(datum_reagent_fuel), Oil = typeof(datum_reagent_fuel_oil), Water = typeof(datum_reagent_water);

    private readonly ITestOutputHelper _output;

    public UrcSourceTests(ITestOutputHelper output) => _output = output;

    private static AudioRoom Room(ulong seed)
    {
        var r = new AudioRoom(Width, Height, seed: seed);
        r.In(() =>
        {
            foreach (turf t in Tiles())
                if (t is turf_open and not turf_open_floor)
                    Waiting.NoSleep(t.ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        return r;
    }

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) || a.reagents == null ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static float FuelIn(atom a) => a == null || QDELETED(a) || a.reagents == null ? 0
        : Dm.each<datum_reagent_fuel>(Holder(a).reagent_list).Sum(f => Dm.num(f.volume));

    private static List<T> All<T>() where T : atom => Tiles().SelectMany(t => Dm.each<T>(t.contents)).Where(a => !QDELETED(a)).ToList();

    /// <summary>Every fuel-type unit in every fuel pool in the room.</summary>
    private static float Pooled() => All<obj_effect_decal_cleanable_fuel_pool>().Sum(FuelIn);

    private static float PuddledFuel() => All<obj_effect_decal_cleanable_mixed_spill>().Sum(FuelIn);

    private static float Puddled(Type reagent) => All<obj_effect_decal_cleanable_mixed_spill>().Sum(p => Amount(p, reagent));

    private static obj_effect_decal_cleanable_fuel_pool Pool(int x = X, int y = Y) => Dm.locate<obj_effect_decal_cleanable_fuel_pool>(locate(x, y, 1));

    private static obj_item_reagent_containers_cup_beaker Beaker(atom loc, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(loc);
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        return beaker;
    }

    private static datum_reagents Carry(Type reagent, float units)
    {
        var carry = Dm.@new<datum_reagents>(units);
        Waiting.NoSleep(carry.add_reagent(reagent, units, no_react: TRUE));
        return carry;
    }

    private static obj_item_mop Mop(params (Type Reagent, float Units)[] contents)
    {
        var mop = Dm.@new<obj_item_mop>(Floor(2, 2));
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(mop).add_reagent(reagent, units, no_react: TRUE));
        return mop;
    }

    /// <summary>A foam of <paramref name="units"/> of <paramref name="reagent"/> at (X, Y), tg's default scale; its group.</summary>
    private static datum_fluid_group Foam(AudioRoom r, Type reagent, float units) => r.In(() =>
    {
        Waiting.NoSleep(do_foam(2, null, locate(X, Y, 1), carry: Carry(reagent, units)));
        return locate<obj_effect_particle_effect_fluid_foam>(locate(X, Y, 1)).group;
    });

    /// <summary>Steps until no <typeparamref name="T"/> is left (cap 60 s), then a second more.</summary>
    private static void RunOut<T>(AudioRoom r) where T : obj_effect_particle_effect_fluid
    {
        for (int tick = 0; tick < 60 * Second && r.In(() => Dm.each<T>().Any()); tick++)
            r.Step();
        r.Step(Second);
        Assert.False(r.In(() => Dm.each<T>().Any()), $"no {typeof(T).Name} is left");
    }

    /// <summary>15 tiles, none next to another's pool spread: rows 3 and 6, every tile from x 2.</summary>
    private static IEnumerable<turf_open_floor> Fifteen() =>
        Enumerable.Range(2, 11).Select(x => Floor(x, 3)).Concat(Enumerable.Range(2, 4).Select(x => Floor(x, 6)));

    [Fact]
    public void R1_a_fuel_mop_puts_one_unit_a_stroke_in_the_pools()
    {
        var r = Room(8401);
        var janitor = r.Dummy(2, 2);
        r.In(() =>
        {
            var mop = Mop((Fuel, 15));
            var tiles = Fifteen().ToList();
            foreach (var tile in tiles)
                mop.apply_reagents(null, tile, janitor, TRUE);
            float pools = Pooled(), left = Holder(mop).total_volume;
            _output.WriteLine($"R1: pools {pools:0.###} u ({string.Join(", ", tiles.Select(t => FuelIn(Dm.locate<obj_effect_decal_cleanable_fuel_pool>(t)).ToString("0.##")))}), mop {left:0.###} u");
            foreach (var tile in tiles)
                Assert.Equal(1, FuelIn(Dm.locate<obj_effect_decal_cleanable_fuel_pool>(tile)), 0.01f);
            Assert.Equal(0, left, 0.01f);
            Assert.Equal(15, pools + left, 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R2_a_water_and_fuel_mop_puts_the_fuel_share_of_a_stroke_in_the_pool()
    {
        var r = Room(8402);
        var janitor = r.Dummy(2, 2);
        r.In(() =>
        {
            var mop = Mop((Water, 10), (Fuel, 5));
            mop.apply_reagents(null, Floor(), janitor, TRUE);
            _output.WriteLine($"R2: pool {FuelIn(Pool()):0.###} u, mop {Holder(mop).total_volume:0.###} u ({Amount(mop, Water):0.###} water, {Amount(mop, Fuel):0.###} fuel)");
            Assert.Equal(5f / 15, FuelIn(Pool()), 0.01f);
            Assert.Equal(14, Holder(mop).total_volume, 0.01f);
            Assert.Equal(10 - 10f / 15, Amount(mop, Water), 0.01f); // tg's stroke takes each reagent's share once
            Assert.Equal(5 - 5f / 15, Amount(mop, Fuel), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R3_a_fuel_splash_keeps_every_unit_in_its_pool()
    {
        var r = Room(8403);
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Fuel, 20));
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            _output.WriteLine($"R3: pools {Pooled():0.###} u, beaker {Holder(beaker).total_volume} u, puddles {PuddledFuel()} u");
            Assert.Equal(20, Pooled(), 0.01f);
            Assert.Equal(0, Holder(beaker).total_volume, 4);
            Assert.Equal(0, PuddledFuel(), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R4_a_fuel_foam_leaves_its_carried_load_in_pools()
    {
        var r = Room(8404);
        var group = Foam(r, Fuel, 50);
        RunOut<obj_effect_particle_effect_fluid_foam>(r);
        r.In(() =>
        {
            _output.WriteLine($"R4: pools {Pooled():0.###} u over {All<obj_effect_decal_cleanable_fuel_pool>().Count} pools, puddles {PuddledFuel():0.###} u; foam total_size {group.total_size}");
            Assert.Equal(50 * FOAM_REAGENT_SCALE, Pooled(), 0.01f);
            Assert.Equal(0, PuddledFuel(), 4);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R5_a_person_in_a_fuel_foam_and_its_pools_share_its_carried_load()
    {
        var r = Room(8405);
        r.Dummy(X, Y);
        var group = Foam(r, Fuel, 50);
        RunOut<obj_effect_particle_effect_fluid_foam>(r);
        r.In(() =>
        {
            // tg's doses go on after the carried load is spent (DV816, FoamResidueTests.O4), so only the pools are bounded by it
            _output.WriteLine($"R5: pools {Pooled():0.###} u, dosed {group.dm_dosed:0.###} u, sum {Pooled() + group.dm_dosed:0.###} u");
            Assert.True(group.dm_dosed > 0, "the dummy was dosed");
            Assert.True(Pooled() <= 50 * FOAM_REAGENT_SCALE + 0.01f, $"pools hold {Pooled()} u");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R6_a_fuel_smoke_leaves_no_more_than_it_carried_in_pools()
    {
        var r = Room(8406);
        r.In(() => Waiting.NoSleep(do_chem_smoke(2, null, locate(X, Y, 1), Fuel, 50)));
        RunOut<obj_effect_particle_effect_fluid_smoke_chem>(r);
        r.In(() =>
        {
            _output.WriteLine($"R6: pools {Pooled():0.###} u over {All<obj_effect_decal_cleanable_fuel_pool>().Count} pools");
            Assert.True(Pooled() <= 50.01f, $"pools hold {Pooled()} u of a 50 u smoke");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R7_an_ant_foam_leaves_no_more_ants_than_it_carried()
    {
        var r = Room(8407);
        Foam(r, typeof(datum_reagent_ants), 30);
        RunOut<obj_effect_particle_effect_fluid_foam>(r);
        r.In(() =>
        {
            float piled = All<obj_effect_decal_cleanable_ants>().Sum(p => Amount(p, typeof(datum_reagent_ants)));
            _output.WriteLine($"R7: {All<obj_effect_decal_cleanable_ants>().Count} piles holding {piled:0.###} u, puddles {Puddled(typeof(datum_reagent_ants)):0.###} u");
            Assert.True(piled <= 30 * FOAM_REAGENT_SCALE + 0.01f, $"piles hold {piled} u");
        });
        r.AssertNoRuntimes();
    }

    private static List<obj_effect_decal_cleanable_blood_gibs> Gibs() => All<obj_effect_decal_cleanable_blood_gibs>();

    [Fact]
    public void R8_gibs_from_a_living_head_splat_hold_no_blood()
    {
        var r = Room(8408);
        var subject = r.Dummy(X, Y);
        float after = r.In(() =>
        {
            subject.set_blood_volume(Blood);
            Waiting.NoSleep(subject.dna.add_mutation(typeof(datum_mutation_headless), MUTATION_SOURCE_ACTIVATED));
            return Dm.num(subject.get_blood_volume());
        });
        // tg's own loss when the head comes off (the dismember's bleeding), the same before RF: the gibs take nothing more
        const float Dismembered = 522;
        r.Step(5 * Second);
        r.In(() =>
        {
            var gibs = Gibs();
            _output.WriteLine($"R8: head {(subject.get_bodypart(BODY_ZONE_HEAD) == null ? "gone" : "kept")}; {gibs.Count} gibs holding {string.Join(", ", gibs.Select(g => g.dm_rot_stock.ToString("0.###")))} u; blood {after} u");
            Assert.NotEmpty(gibs);
            Assert.All(gibs, g => Assert.Equal(0, g.dm_rot_stock));
            Assert.Equal(Dismembered, after, 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R9_a_gibbed_bodys_gibs_share_its_blood()
    {
        var r = Room(8409);
        var body = r.Dummy(X, Y);
        r.In(() =>
        {
            body.set_blood_volume(Blood);
            Waiting.Detach(body.gib());
        });
        r.Step(5 * Second);
        r.In(() =>
        {
            var gibs = Gibs();
            _output.WriteLine($"R9: {gibs.Count} gibs holding {gibs.Sum(g => g.dm_rot_stock):0.###} u");
            Assert.Equal(Blood, gibs.Sum(g => g.dm_rot_stock), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R10_vomited_fuel_lands_in_a_pool_not_the_puddle()
    {
        var r = Room(8410);
        var bob = r.Dummy(X, Y);
        r.In(() =>
        {
            var stomach = (datum_reagents)((obj_item_organ_stomach)bob.get_organ_slot(ORGAN_SLOT_STOMACH)).reagents;
            Waiting.NoSleep(stomach.add_reagent(Fuel, 10));
            Assert.Equal(TRUE, Waiting.NoSleep(bob.vomit(MOB_VOMIT_FORCE, purge_ratio: 0.1f)));
            float left = Dm.num(stomach.get_reagent_amount(Fuel));
            _output.WriteLine($"R10: stomach {left:0.###} u, pools {Pooled():0.###} u, puddles {PuddledFuel():0.###} u");
            Assert.True(Pooled() > 0, "the vomited fuel is in a pool");
            Assert.Equal(0, PuddledFuel(), 4);
            Assert.Equal(10, left + Pooled(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R11_fuel_thrown_at_a_person_leaves_the_rest_in_a_pool()
    {
        var r = Room(8411);
        r.In(() =>
        {
            var person = Dm.@new<mob_living_carbon_human_dummy>(Floor());
            var beaker = Beaker(Floor(X + 2), (Fuel, 20));
            Waiting.NoSleep(beaker.splash_reagents(person, null, was_thrown: TRUE));
            float soaked = Amount(person, Fuel);
            _output.WriteLine($"R11: soaked {soaked:0.###} u, pools {Pooled():0.###} u, puddles {PuddledFuel():0.###} u, beaker {Holder(beaker).total_volume} u");
            Assert.Equal(20 - soaked, Pooled(), 0.01f);
            Assert.Equal(0, PuddledFuel(), 4);
        });
        r.AssertNoRuntimes();
    }

    // ---- rows on RF's own API ----

    private static readonly Type Waste = typeof(datum_reagent_toxin_acid_industrial_waste);

    /// <summary>Industrial waste in every goo in the room.</summary>
    private static float Gooed() => All<obj_effect_decal_cleanable_greenglow_waste>().Sum(g => Amount(g, Waste));

    [Fact]
    public void R21_spewed_industrial_waste_is_half_in_a_goo_and_half_still_in_its_beaker()
    {
        var r = Room(8422);
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Waste, 40));
            Waiting.NoSleep(((datum_reagent_toxin_acid_industrial_waste)Holder(beaker).has_reagent(Waste)).spew_waste(2));
            float left = Amount(beaker, Waste);
            _output.WriteLine($"R21: beaker {left:0.###} u, goo {Gooed():0.###} u, total {left + Gooed():0.###} u");
            Assert.Equal(20, left, 0.01f);
            Assert.Equal(20, Gooed(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R22_a_merge_past_critical_capacity_spews_and_keeps_every_unit()
    {
        var r = Room(8423);
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Waste, 30));
            Waiting.NoSleep(Holder(beaker).add_reagent(Waste, 20)); // on_merge spews before add_reagent adds the 20 u
            float left = Amount(beaker, Waste);
            _output.WriteLine($"R22: beaker {left:0.###} u, goo {Gooed():0.###} u, total {left + Gooed():0.###} u; beaker deleted {QDELETED(beaker)}");
            Assert.True(Gooed() > 0, "it spewed");
            Assert.Equal(50, left + Gooed(), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R12_a_reagent_with_no_holder_gives_nothing()
    {
        var r = Room(8412);
        r.In(() => Assert.Equal(0, Waiting.NoSleep(UrcSource.GiveUp(new datum_reagent_fuel(), 5))));
        r.AssertNoRuntimes();
    }

    /// <summary>A beaker of <paramref name="units"/> of <paramref name="blood"/>'s reagent, which carries tg's blood element as blood drawn from a body does (blood.dm:430).</summary>
    private static obj_item_reagent_containers_cup_beaker BloodBeaker(Type blood, float units)
    {
        var type = (datum_blood_type)get_blood_type(blood);
        var beaker = Beaker(Floor(), (type.reagent_type, units));
        var reagent = (datum_reagent)Holder(beaker).has_reagent(type.reagent_type);
        Waiting.NoSleep(reagent.AddElement(typeof(datum_element_blood_reagent), null, type));
        return beaker;
    }

    private static obj_effect_decal_cleanable_blood Splatter() => Dm.locate<obj_effect_decal_cleanable_blood>(Floor());

    /// <summary>What an empty beaker gets when <paramref name="who"/> clicks the splatter with it (tg's scoop, cleanable.dm:97).</summary>
    private static datum_reagents Scoop(mob_living who, obj_effect_decal_cleanable_blood splatter)
    {
        var cup = Dm.@new<obj_item_reagent_containers_cup_beaker>(Floor());
        Waiting.NoSleep(splatter.item_interaction(who, cup, Dm.list()));
        return Holder(cup);
    }

    private static float Backed(obj_effect_decal_cleanable_blood s) => (s.bloodiness - s.dm_unbacked) * BLOOD_TO_UNITS_MULTIPLIER;

    [Fact]
    public void R13_spilled_synthetic_oil_is_a_pool_and_its_splatter_only_a_look()
    {
        var r = Room(8413);
        var who = r.Dummy(X + 1, Y);
        r.In(() =>
        {
            var beaker = BloodBeaker(typeof(datum_blood_type_oil), 5);
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            var splatter = Splatter();
            var cup = Scoop(who, splatter);
            _output.WriteLine($"R13: pool {FuelIn(Pool()):0.###} u; splatter bloodiness {splatter.bloodiness}, unbacked {splatter.dm_unbacked}; scooped {cup.total_volume} u; beaker {Holder(beaker).total_volume} u, puddles {PuddledFuel()} u");
            Assert.Equal(5, Amount(Pool(), Oil), 0.01f);
            Assert.Equal(50, splatter.bloodiness, 3);
            Assert.Equal(50, splatter.dm_unbacked, 3);
            Assert.Equal(0, cup.total_volume);
            Assert.Equal(5, Pooled() + Holder(beaker).total_volume + PuddledFuel() + Backed(splatter), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R14_fifty_units_of_synthetic_oil_make_a_full_look_and_a_fifty_unit_pool()
    {
        var r = Room(8414);
        r.In(() =>
        {
            Waiting.NoSleep(BloodBeaker(typeof(datum_blood_type_oil), 50).splash_reagents(Floor()));
            var splatter = Splatter();
            _output.WriteLine($"R14: pools {Pooled():0.###} u (origin {FuelIn(Pool()):0.###}); splatter {splatter.bloodiness}, unbacked {splatter.dm_unbacked}");
            Assert.Equal(50, Pooled(), 0.01f);
            Assert.Equal(BLOOD_POOL_MAX, splatter.bloodiness, 3);
            Assert.Equal(BLOOD_POOL_MAX, splatter.dm_unbacked, 3);
        });
        r.AssertNoRuntimes();
    }

    // DV844: the acid stays in the puddle, which feeds the coat (its volume reads the puddle's acid, so it is not counted again).
    [Fact]
    public void R15_xeno_acid_stays_in_a_puddle_that_feeds_its_coat_and_its_splatter_is_only_a_look()
    {
        var r = Room(8415);
        r.In(() =>
        {
            var beaker = BloodBeaker(typeof(datum_blood_type_xeno), 10);
            Waiting.NoSleep(beaker.splash_reagents(Floor()));
            var splatter = Splatter();
            var acid = Floor().GetComponent(typeof(datum_component_acid)) as datum_component_acid;
            float coating = acid != null ? Dm.num(acid.acid_volume) : 0;
            float puddled = Puddled(typeof(datum_reagent_toxin_acid));
            _output.WriteLine($"R15: coating {coating} u (fed {acid != null && UrcAcid.Fed(acid)}), puddle {puddled} u; splatter {splatter.bloodiness}, unbacked {splatter.dm_unbacked}");
            Assert.Equal(10, puddled, 0.01f);
            Assert.Equal(10, coating, 0.01f);
            Assert.True(UrcAcid.Fed(acid));
            Assert.Equal(splatter.bloodiness, splatter.dm_unbacked, 3);
            Assert.Equal(10, puddled + Backed(splatter), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R16_a_blood_foam_leaves_no_more_blood_in_splatters_than_it_carried()
    {
        var r = Room(8416);
        Foam(r, typeof(datum_reagent_blood), 20);
        RunOut<obj_effect_particle_effect_fluid_foam>(r);
        r.In(() =>
        {
            var splatters = All<obj_effect_decal_cleanable_blood>().Where(s => s is not obj_effect_decal_cleanable_blood_gibs).ToList();
            float backed = splatters.Sum(Backed);
            _output.WriteLine($"R16: {splatters.Count} splatters, backed {backed:0.###} u; puddles {Puddled(typeof(datum_reagent_blood)):0.###} u");
            Assert.True(backed <= 20 * FOAM_REAGENT_SCALE + 0.01f, $"splatters hold {backed} u");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R18_blood_then_oil_scoops_only_the_blood()
    {
        var r = Room(8418);
        var who = r.Dummy(X + 1, Y);
        r.In(() =>
        {
            Waiting.NoSleep(Beaker(Floor(), (typeof(datum_reagent_blood), 10)).splash_reagents(Floor()));
            Waiting.NoSleep(BloodBeaker(typeof(datum_blood_type_oil), 5).splash_reagents(Floor()));
            var splatter = Splatter();
            Assert.Single(All<obj_effect_decal_cleanable_blood>());
            float bloodiness = splatter.bloodiness, unbacked = splatter.dm_unbacked;
            var cup = Scoop(who, splatter);
            _output.WriteLine($"R18: splatter {bloodiness}, unbacked {unbacked}; scooped {Dm.num(cup.get_reagent_amount(typeof(datum_reagent_blood)))} u blood, {Dm.num(cup.get_reagent_amount(Oil))} u oil; pool {FuelIn(Pool())} u");
            Assert.Equal(150, bloodiness, 3);
            Assert.Equal(50, unbacked, 3);
            Assert.Equal(10, Dm.num(cup.get_reagent_amount(typeof(datum_reagent_blood))), 0.01f);
            Assert.Equal(0, Dm.num(cup.get_reagent_amount(Oil)));
            Assert.Equal(5, Amount(Pool(), Oil), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R19_a_look_only_oil_splatter_keeps_its_look_and_the_pool_keeps_its_oil()
    {
        var r = Room(8419);
        r.In(() =>
        {
            Waiting.NoSleep(BloodBeaker(typeof(datum_blood_type_oil), 5).splash_reagents(Floor()));
            var splatter = Splatter();
            for (int i = 0; i < 300; i++)
                splatter.process(1);
            _output.WriteLine($"R19: can_dry {splatter.can_dry}, dried {Dm.truthy(splatter.dried)}, bloodiness {splatter.bloodiness}, unbacked {splatter.dm_unbacked}; pool {FuelIn(Pool())} u");
            // tg's oil splatter never dries (blood_types.dm:296); nothing it shows is held, so nothing is lost
            Assert.False(Dm.truthy(splatter.can_dry));
            Assert.Equal(splatter.bloodiness, splatter.dm_unbacked, 3);
            Assert.Equal(5, Amount(Pool(), Oil), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R19b_a_look_only_slime_splatter_dries_away_and_the_puddle_keeps_its_jelly()
    {
        var r = Room(8421);
        r.In(() =>
        {
            Waiting.NoSleep(BloodBeaker(typeof(datum_blood_type_slime), 5).splash_reagents(Floor()));
            var splatter = Splatter();
            var jelly = ((datum_blood_type)get_blood_type(typeof(datum_blood_type_slime))).reagent_type;
            for (int i = 0; i < 300; i++)
                splatter.process(1);
            _output.WriteLine($"R19b: dried {Dm.truthy(splatter.dried)}, bloodiness {splatter.bloodiness}, unbacked {splatter.dm_unbacked}; puddle {Puddled(jelly)} u");
            Assert.True(Dm.truthy(splatter.dried), "the look dried");
            Assert.Equal(5, Puddled(jelly), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R20_both_parts_of_a_splatter_dry_at_the_rate()
    {
        var r = Room(8420);
        r.In(() =>
        {
            Waiting.NoSleep(Beaker(Floor(), (typeof(datum_reagent_blood), 10)).splash_reagents(Floor()));
            Waiting.NoSleep(BloodBeaker(typeof(datum_blood_type_oil), 5).splash_reagents(Floor()));
            var splatter = Splatter();
            for (int i = 0; i < 100; i++)
                splatter.process(1);
            _output.WriteLine($"R20: blood {Backed(splatter):0.###} u, unbacked {splatter.dm_unbacked:0.###}, bloodiness {splatter.bloodiness:0.###}");
            Assert.Equal(8.30f, Backed(splatter), 0.02f);
            Assert.Equal(33.0f, splatter.dm_unbacked, 0.2f);
            Assert.Equal(116, splatter.bloodiness, 0.4f);
        });
        r.AssertNoRuntimes();
    }
}
