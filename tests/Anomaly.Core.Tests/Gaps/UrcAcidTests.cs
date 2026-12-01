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
/// DV844: on a floor, acid stays as liquid in the puddle, a damp powder pile or the industrial-waste goo, and tg's coating on
/// that tile reads its volume and power from them, spends from them what it uses, and does not decay by itself; a puddle with
/// acid.coat_min_units of acid keeps its floor coated. Coats elsewhere are tg's. DV816: foam.residue_share scales a foam's
/// residue and floor budget. "Total" is the acid in every feed plus every unfed floor coat (PF1 §7, a fed coat holding none of
/// its own); what moved onto items and mobs counts as used.
/// </summary>
public class UrcAcidTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private static readonly Type Sulfuric = typeof(datum_reagent_toxin_acid), Waste = typeof(datum_reagent_toxin_acid_industrial_waste),
        Water = typeof(datum_reagent_water), Fuel = typeof(datum_reagent_fuel);

    private readonly ITestOutputHelper _output;

    public UrcAcidTests(ITestOutputHelper output) => _output = output;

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

    private static void Tune(AudioRoom r, string name, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find(name), value));

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) || a.reagents == null ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static datum_component_acid Coat(atom a) => a.GetComponent(typeof(datum_component_acid)) is datum_component_acid coat && !QDELETED(coat) ? coat : null;

    private static float CoatUnits(atom a) => Coat(a) is { } coat ? Dm.num(coat.acid_volume) : 0;

    private static string Show(atom a) => Coat(a) is { } coat ? $"coat {Dm.num(coat.acid_volume):0.00} u at power {Dm.num(coat.acid_power):0.##} (fed {UrcAcid.Fed(coat)})" : "no coat";

    /// <summary>The acid in every feed plus every unfed floor coat in the room.</summary>
    private static float Total() => Tiles().Sum(t => UrcAcid.Units(t) + (Coat(t) is { } coat && !UrcAcid.Fed(coat) ? Dm.num(coat.acid_volume) : 0));

    private static obj_item_reagent_containers_cup_beaker Beaker(atom loc, params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_bluespace>(loc);
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        return beaker;
    }

    /// <summary>
    /// A beaker of <paramref name="contents"/> splashed on the floor at (X, Y): tg's expose_turf, then the landing. The beaker
    /// is deleted after it: left on the tile it would be one more target of the coat (tg's process_turf).
    /// </summary>
    private static void Splash(params (Type Reagent, float Units)[] contents)
    {
        var beaker = Beaker(Floor(), contents);
        Waiting.NoSleep(beaker.splash_reagents(Floor()));
        Assert.Equal(0, Holder(beaker).total_volume);
        qdel(beaker);
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle() => FloorPuddle.On(Floor());

    /// <summary>The seconds one acid tick stands for (SSacid's wait).</summary>
    private static float TickSeconds() => Dm.num(SSacid.wait) / 10;

    private AudioRoom Splashed(ulong seed, string row, params (Type Reagent, float Units)[] contents)
    {
        var r = Room(seed);
        r.In(() => Splash(contents));
        r.In(() => _output.WriteLine($"{row}: after the splash: puddle {Amount(Puddle(), Sulfuric):0.00} u; {Show(Floor())}"));
        return r;
    }

    [Fact]
    public void A1_splashed_acid_stays_in_its_puddle_and_feeds_a_coat_that_does_not_decay()
    {
        var r = Splashed(8441, "A1", (Sulfuric, 20));
        foreach (int s in new[] { 2, 4, 6 })
        {
            r.Step(2 * Second);
            r.In(() => _output.WriteLine($"A1: {s} s: puddle {Amount(Puddle(), Sulfuric):0.00} u; {Show(Floor())}; Total {Total():0.00}"));
        }
        r.Step(54 * Second);
        r.In(() =>
        {
            _output.WriteLine($"A1: 60 s: puddle {Amount(Puddle(), Sulfuric):0.00} u; {Show(Floor())}");
            Assert.Equal(20, Amount(Puddle(), Sulfuric), 2);
            Assert.Equal(20, CoatUnits(Floor()), 2);
            Assert.True(UrcAcid.Fed(Coat(Floor())));
            Assert.Equal(20, Total(), 2);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A2_a_metal_item_in_the_puddle_takes_tgs_share_each_second_from_the_puddle()
    {
        var r = Splashed(8442, "A2", (Sulfuric, 20));
        r.Step(2 * Second);
        var item = r.In(() => Dm.@new<obj_item_crowbar>(Floor()));
        float spt = r.In(TickSeconds), used = 0, before = r.In(() => Amount(Puddle(), Sulfuric));
        int uses = 0;
        for (int tick = 0; tick < 10 * Second; tick++)
        {
            r.Step();
            r.In(() =>
            {
                float now = Amount(Puddle(), Sulfuric), drop = before - now;
                if (drop > 0)
                {
                    float share = min(before * 0.05f, 20) * spt;
                    _output.WriteLine($"A2: tick {tick}: puddle {before:0.00} -> {now:0.00} u (used {drop:0.000}, tg's share {share:0.000})");
                    Assert.Equal(share, drop, 2);
                    used += drop;
                    uses++;
                }
                before = now;
            });
        }
        r.In(() =>
        {
            _output.WriteLine($"A2: {uses} uses, {used:0.00} u in all; puddle {Amount(Puddle(), Sulfuric):0.00} u; {Show(Floor())}; item {(QDELETED(item) ? "melted" : Show(item))}");
            Assert.True(uses > 0, "the item took acid");
            Assert.True(QDELETED(item) || Coat(item) != null, "the item has tg's acid coat or is gone");
            Assert.Equal(20 - used, Amount(Puddle(), Sulfuric), 2);
            Assert.Equal(20 - used, Total(), 2);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A3_a_beaker_scooping_the_puddle_takes_the_acid_back_and_the_coat_goes()
    {
        var r = Splashed(8443, "A3", (Sulfuric, 20));
        r.Step(2 * Second);
        var beaker = r.In(() => Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(X - 1)));
        r.In(() => Waiting.NoSleep(Holder(Puddle()).trans_to(beaker, 20)));
        r.Step(Second);
        r.In(() =>
        {
            _output.WriteLine($"A3: beaker {Amount(beaker, Sulfuric):0.00} u; puddle {(Puddle() == null ? "gone" : $"{Amount(Puddle(), Sulfuric):0.00} u")}; {Show(Floor())}");
            Assert.Equal(20, Amount(beaker, Sulfuric), 2);
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A3b_a_fed_coat_goes_at_its_next_tick_once_its_puddle_is_empty()
    {
        var r = Splashed(8455, "A3b", (Sulfuric, 20));
        r.Step(2 * Second);
        var coat = r.In(() => Coat(Floor()));
        r.In(() => Waiting.NoSleep(Holder(Puddle()).remove_reagent(Sulfuric, 20)));
        int ticks = 0, wait = r.In(() => (int)(Dm.num(SSacid.wait) / 10 * Second));
        while (ticks < 5 * Second && !r.In(() => QDELETED(coat)))
        {
            r.Step();
            ticks++;
        }
        _output.WriteLine($"A3b: the coat went {ticks} ticks after the puddle emptied (an acid tick is {wait} ticks)");
        Assert.True(r.In(() => QDELETED(coat)));
        Assert.InRange(ticks, 1, wait);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A4_mopping_washes_away_the_puddle_and_the_coat()
    {
        var r = Splashed(8444, "A4", (Sulfuric, 20));
        r.Step(2 * Second);
        r.In(() => Waiting.NoSleep(Floor().wash(CLEAN_SCRUB))); // a mop's clean (cleaner.dm: the cleaning_strength the mop's element gives)
        r.Step(Second);
        r.In(() =>
        {
            _output.WriteLine($"A4: puddle {(Puddle() == null ? "gone" : $"{Amount(Puddle(), Sulfuric):0.00} u")}; {Show(Floor())}");
            Assert.Null(Puddle());
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A5_industrial_waste_under_ten_units_is_held_by_its_goo_which_feeds_the_coat()
    {
        var r = Splashed(8445, "A5", (Waste, 5));
        obj_effect_decal_cleanable_greenglow_waste goo = null;
        r.In(() =>
        {
            goo = Assert.Single(Dm.each<obj_effect_decal_cleanable_greenglow_waste>(Floor().contents));
            _output.WriteLine($"A5: goo {Amount(goo, Waste):0.00} u; {Show(Floor())}; Total {Total():0.00}");
        });
        r.Step(60 * Second);
        r.In(() =>
        {
            _output.WriteLine($"A5: 60 s: goo {Amount(goo, Waste):0.00} u; {Show(Floor())}; Total {Total():0.00}");
            Assert.Equal(5, Amount(goo, Waste), 2);
            Assert.Equal(5, CoatUnits(Floor()), 2);
            Assert.True(UrcAcid.Fed(Coat(Floor())));
            Assert.Equal(5, Total(), 2);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A6_scooping_the_waste_goo_ends_its_coat()
    {
        var r = Splashed(8446, "A6", (Waste, 5));
        r.Step(2 * Second);
        var beaker = r.In(() => Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor(X - 1)));
        r.In(() => Waiting.NoSleep(Holder(Dm.locate<obj_effect_decal_cleanable_greenglow_waste>(Floor())).trans_to(beaker, 5)));
        r.Step(Second);
        r.In(() =>
        {
            _output.WriteLine($"A6: beaker {Amount(beaker, Waste):0.00} u; {Show(Floor())}");
            Assert.Equal(5, Amount(beaker, Waste), 2);
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    // tg's water rule (acid.dm:235-240) kept as a state of the puddle: power = acidpwr × (acid + water) ÷ acid. Water dries
    // (DV805), so the exact factors are checked in the same tick as each splash and the coat against the feed a tick later.
    [Fact]
    public void A7_water_joins_the_puddle_and_raises_the_coats_power_by_tgs_rule()
    {
        var r = Splashed(8447, "A7", (Sulfuric, 10));
        float acidpwr = r.In(() => Dm.num(Coat(Floor()).acid_power)); // tg's coat starts at the acid's acidpwr
        Tune(r, "puddle.drying_seconds", 60); // the water barely dries between the splashes
        r.Step(2 * Second);
        r.In(() => _output.WriteLine($"A7: base: {Show(Floor())}; acidpwr {acidpwr}"));
        for (int splash = 1; splash <= 2; splash++)
        {
            int factor = splash + 1;
            r.In(() =>
            {
                float waterBefore = Amount(Puddle(), Water);
                Splash((Water, 10));
                float water = Amount(Puddle(), Water), acid = Amount(Puddle(), Sulfuric);
                _output.WriteLine($"A7: water {factor - 1}: puddle {Amount(Puddle(), Sulfuric):0.00} u acid, {water:0.00} u water (was {waterBefore:0.00}); feed power {UrcAcid.Power(Floor()):0.##}; {Show(Floor())}");
                Assert.Equal(acidpwr * (acid + water) / acid, UrcAcid.Power(Floor()), 2);
                Assert.InRange(UrcAcid.Power(Floor()), acidpwr * factor * 0.99f, acidpwr * factor + 0.01f);
            });
            r.Step(Second);
            r.In(() =>
            {
                float water = Amount(Puddle(), Water);
                _output.WriteLine($"A7: 1 s later: {water:0.00} u water; {Show(Floor())}; feed power {UrcAcid.Power(Floor()):0.##} (x{(10 + water) / 10:0.###}); Total {Total():0.00}");
                Assert.Equal(10, Amount(Puddle(), Sulfuric), 2);
                Assert.Equal(10, CoatUnits(Floor()), 2);
                Assert.Equal(UrcAcid.Power(Floor()), Dm.num(Coat(Floor()).acid_power), 1);
                Assert.Equal(10, Total(), 2);
            });
        }
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A8_acid_thrown_at_a_wall_coats_the_wall_as_in_tg_and_nothing_lands()
    {
        var r = Room(8448);
        var wall = r.In(() => (turf)Waiting.NoSleep(Floor(X + 1).ChangeTurf(typeof(turf_closed_wall))));
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Sulfuric, 10));
            Waiting.NoSleep(beaker.splash_reagents(wall, null, was_thrown: TRUE));
            _output.WriteLine($"A8: wall {Show(wall)}; floor puddle {Amount(Puddle(), Sulfuric):0.00} u, {Show(Floor())}; beaker {Holder(beaker).total_volume} u");
            Assert.Equal(10, CoatUnits(wall), 2);
            Assert.False(UrcAcid.Fed(Coat(wall)));
        });
        r.Step(3 * Second);
        r.In(() =>
        {
            _output.WriteLine($"A8: 3 s: wall {Show(wall)}; floor puddle {Amount(Puddle(), Sulfuric):0.00} u, {Show(Floor())}");
            Assert.True(CoatUnits(wall) < 10, "the wall's coat decays as tg's");
            Assert.Equal(0, Amount(Puddle(), Sulfuric));
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    // tg's decal deletes itself on a closed turf (decal.dm, NeverShouldHaveComeHere), so waste leaves no goo on a wall; the wall's
    // coat has no feed and decays as tg's.
    [Fact]
    public void A8b_waste_thrown_at_a_wall_leaves_a_coat_that_decays_as_in_tg()
    {
        var r = Room(8457);
        var wall = r.In(() => (turf)Waiting.NoSleep(Floor(X + 1).ChangeTurf(typeof(turf_closed_wall))));
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Waste, 5));
            Waiting.NoSleep(beaker.splash_reagents(wall, null, was_thrown: TRUE));
            qdel(beaker);
            int goos = Tiles().Sum(t => Dm.each<obj_effect_decal_cleanable_greenglow_waste>(t.contents).Count(g => !QDELETED(g)));
            _output.WriteLine($"A8b: waste goo in the room: {goos}; wall {Show(wall)}; floor {Show(Floor())}");
            Assert.Equal(0, goos);
            Assert.Equal(5, CoatUnits(wall), 2);
            Assert.False(UrcAcid.Fed(Coat(wall)));
        });
        int seconds = 0;
        while (seconds < 60 && r.In(() => Coat(wall)) != null)
        {
            r.Step(Second);
            seconds++;
            r.In(() => _output.WriteLine($"A8b: {seconds} s: wall {Show(wall)}"));
        }
        r.In(() =>
        {
            _output.WriteLine($"A8b: the wall's coat lasted {seconds} s");
            Assert.Null(Coat(wall));
            Assert.InRange(seconds, 1, 10);
        });
        r.AssertNoRuntimes();
    }

    // A misc turf (asteroid) is no floor that holds puddles: the waste's goo forms there and the coat stays tg's and decays (the
    // goo's units and the coat's are then a copy, PF2's old limit, off floors only).
    [Fact]
    public void A8c_waste_splashed_on_asteroid_leaves_its_goo_and_a_coat_that_decays_as_in_tg()
    {
        var r = Room(8458);
        var rock = r.In(() => (turf)Waiting.NoSleep(Floor(X + 1).ChangeTurf(typeof(turf_open_misc_asteroid))));
        obj_effect_decal_cleanable_greenglow_waste goo = null;
        r.In(() =>
        {
            var beaker = Beaker(Floor(), (Waste, 5));
            Waiting.NoSleep(beaker.splash_reagents(rock));
            qdel(beaker);
            goo = Dm.locate<obj_effect_decal_cleanable_greenglow_waste>(rock);
            _output.WriteLine($"A8c: goo {Amount(goo, Waste):0.00} u; asteroid {Show(rock)}");
            Assert.False(UrcAcid.Fed(Coat(rock)));
        });
        int seconds = 0;
        while (seconds < 60 && r.In(() => Coat(rock)) != null)
        {
            r.Step(Second);
            seconds++;
            r.In(() => _output.WriteLine($"A8c: {seconds} s: asteroid {Show(rock)}"));
        }
        r.In(() =>
        {
            _output.WriteLine($"A8c: the asteroid's coat lasted {seconds} s; goo {Amount(goo, Waste):0.00} u");
            Assert.Equal(5, Amount(goo, Waste), 2);
            Assert.Null(Coat(rock));
            Assert.InRange(seconds, 1, 10);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A9_acid_that_spreads_keeps_every_tile_it_covers_coated_from_its_own_puddle()
    {
        var r = Splashed(8449, "A9", (Sulfuric, 150));
        r.Step(5 * Second);
        r.In(() =>
        {
            foreach (turf t in Tiles().Where(t => FloorPuddle.On(t) != null))
                _output.WriteLine($"A9: ({t.x},{t.y}): puddle {Amount(FloorPuddle.On(t), Sulfuric):0.00} u; {Show(t)}");
            _output.WriteLine($"A9: Total {Total():0.00}");
            var wet = Tiles().Where(t => Amount(FloorPuddle.On(t), Sulfuric) >= 1).ToList();
            Assert.True(wet.Count > 1, "the acid spread");
            foreach (turf t in wet)
            {
                Assert.True(Coat(t) is { } coat && UrcAcid.Fed(coat), $"({t.x},{t.y}) has a fed coat");
                Assert.Equal(Amount(FloorPuddle.On(t), Sulfuric), CoatUnits(t), 2);
            }
            Assert.Equal(150, Total(), 2);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A10_half_a_unit_of_acid_in_a_puddle_keeps_no_coat()
    {
        var r = Room(8450);
        var puddle = r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            Waiting.NoSleep(Holder(p).add_reagent(Sulfuric, 0.5f));
            return p;
        });
        r.Step(5 * Second);
        r.In(() =>
        {
            _output.WriteLine($"A10: puddle {Amount(puddle, Sulfuric):0.00} u; {Show(Floor())}");
            Assert.Equal(0.5f, Amount(puddle, Sulfuric), 2);
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    // tg's coat deletes itself on an UNACIDABLE parent and datum/component/New then CRASHes (PF1's S12); the puddle tries none.
    [Fact]
    public void A10b_an_acid_puddle_on_an_unacidable_floor_makes_no_coat()
    {
        var r = Room(8456);
        var puddle = r.In(() =>
        {
            Floor().resistance_flags = Dm.bitor(Floor().resistance_flags, UNACIDABLE);
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
            Waiting.NoSleep(Holder(p).add_reagent(Sulfuric, 20));
            return p;
        });
        r.Step(5 * Second);
        r.In(() =>
        {
            _output.WriteLine($"A10b: puddle {Amount(puddle, Sulfuric):0.00} u; {Show(Floor())}");
            Assert.Equal(20, Amount(puddle, Sulfuric), 2);
            Assert.Null(Coat(Floor()));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A11_a_runner_crossing_the_puddle_takes_tgs_feet_burns_from_it_and_never_below_ten_units()
    {
        var r = Splashed(8451, "A11", (Sulfuric, 20));
        Tune(r, "puddle.touch_units", 0); // the barefoot touch (DV806) would take its own share of the mix
        r.Step(2 * Second);
        var runner = r.In(() =>
        {
            var human = Dm.@new<mob_living_carbon_human>(Floor(X - 1));
            human.move_intent = MOVE_INTENT_RUN;
            return human;
        });
        r.In(() =>
        {
            float start = Amount(Puddle(), Sulfuric), used = 0;
            int burns = 0;
            for (int crossing = 1; crossing <= 20; crossing++)
            {
                float before = Amount(Puddle(), Sulfuric), share = min(before * 0.05f, 20);
                Waiting.NoSleep(runner.forceMove(Floor()));
                Waiting.NoSleep(runner.forceMove(Floor(X - 1)));
                float drop = before - Amount(Puddle(), Sulfuric);
                if (drop > 0)
                {
                    burns++;
                    used += drop;
                    Assert.Equal(min(share, before - 10), drop, 2);
                }
                _output.WriteLine($"A11: crossing {crossing}: puddle {before:0.00} -> {Amount(Puddle(), Sulfuric):0.00} u (tg's share {share:0.00}); {Show(Floor())}");
            }
            _output.WriteLine($"A11: {burns} burns took {used:0.00} u; puddle {Amount(Puddle(), Sulfuric):0.00} u");
            Assert.True(burns > 0, "the runner's feet were burned");
            Assert.Equal(start - used, Amount(Puddle(), Sulfuric), 2);
            Assert.True(Amount(Puddle(), Sulfuric) >= 10 - 0.01f);
        });
        r.AssertNoRuntimes();
    }

    private static datum_reagents Carry(Type reagent, float units)
    {
        var carry = Dm.@new<datum_reagents>(units);
        Waiting.NoSleep(carry.add_reagent(reagent, units, no_react: TRUE));
        return carry;
    }

    private static float Pooled() => Tiles().SelectMany(t => Dm.each<obj_effect_decal_cleanable_fuel_pool>(t.contents)).Where(p => !QDELETED(p))
        .Sum(p => Dm.each<datum_reagent_fuel>(Holder(p).reagent_list).Sum(f => Dm.num(f.volume)));

    /// <summary>A foam of 50 u welding fuel at (X, Y), tg's default scale, run until it ends; prints its residue at the start.</summary>
    private float FuelFoam(AudioRoom r, string row)
    {
        var group = r.In(() =>
        {
            Waiting.NoSleep(do_foam(2, null, locate(X, Y, 1), carry: Carry(Fuel, 50)));
            return locate<obj_effect_particle_effect_fluid_foam>(locate(X, Y, 1)).group;
        });
        float residue = group.dm_residue;
        for (int tick = 0; tick < 60 * Second && r.In(() => Dm.each<obj_effect_particle_effect_fluid_foam>().Any()); tick++)
            r.Step();
        r.Step(Second);
        Assert.False(r.In(() => Dm.each<obj_effect_particle_effect_fluid_foam>().Any()), "the foam ended");
        float pooled = r.In(Pooled);
        _output.WriteLine($"{row}: dm_residue at start {residue:0.00} u; pools {pooled:0.00} u");
        return residue;
    }

    [Fact]
    public void A12_at_the_default_share_a_fuel_foam_leaves_tgs_scaled_load()
    {
        var r = Room(8452);
        Assert.Equal(50 * FOAM_REAGENT_SCALE, FuelFoam(r, "A12"), 2);
        Assert.Equal(50 * FOAM_REAGENT_SCALE, r.In(Pooled), 2);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A13_a_share_of_one_over_the_scale_leaves_the_source()
    {
        var r = Room(8453);
        Tune(r, "foam.residue_share", 0.3125f);
        Assert.Equal(50, FuelFoam(r, "A13"), 2);
        Assert.Equal(50, r.In(Pooled), 2);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void A14_acid_in_a_damp_powder_pile_feeds_the_coat()
    {
        var r = Splashed(8454, "A14", (Sulfuric, 5), (typeof(datum_reagent_iron), 15));
        r.Step(60 * Second);
        r.In(() =>
        {
            var pile = PowderPile.On(Floor());
            _output.WriteLine($"A14: 60 s: pile {Amount(pile, Sulfuric):0.00} u acid, {Amount(pile, typeof(datum_reagent_iron)):0.00} u iron; puddle {Amount(Puddle(), Sulfuric):0.00} u; {Show(Floor())}");
            Assert.NotNull(pile);
            Assert.Equal(5, Amount(pile, Sulfuric), 2);
            Assert.Equal(5, CoatUnits(Floor()), 2);
            Assert.True(UrcAcid.Fed(Coat(Floor())));
            Assert.Equal(5, Total(), 2);
        });
        r.AssertNoRuntimes();
    }
}
