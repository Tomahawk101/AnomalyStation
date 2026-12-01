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
/// DV818 in a sealed toy room at 293.15 K: a rotting body, a dried gib from a body and a moldy food item give up what they hold in
/// burps, part as miasma into their tile's air and the rest as organic slurry, conserved; tg's rot blockers, stasis, cold air and
/// a NO_REACT holder stop it. Where rot must have started, the test sets tg's rot start_delay to 0 as setup.
/// </summary>
public class UrcRotTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;
    private const float Blood = 560;

    private readonly ITestOutputHelper _output;

    public UrcRotTests(ITestOutputHelper output) => _output = output;

    private static readonly Type Slurry = typeof(datum_reagent_yuck);
    private static readonly Type Miasma = typeof(datum_gas_miasma);

    private static AudioRoom Room(float temperature = T20C)
    {
        var r = new AudioRoom(Width, Height, seed: 8180);
        r.In(() =>
        {
            foreach (turf t in Tiles())
            {
                if (t is turf_open and not turf_open_floor)
                    Waiting.NoSleep(t.ChangeTurf(typeof(turf_open_floor_iron)));
            }
            foreach (turf t in Tiles())
            {
                if (t is turf_open { air: datum_gas_mixture gas })
                {
                    gas.temperature = temperature;
                    gas.temperature_archived = temperature;
                }
            }
        });
        r.Step(Second);
        return r;
    }

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

    private static float Amount(atom a, Type reagent) => Dm.num(((datum_reagents)a.reagents).get_reagent_amount(reagent));

    /// <summary>Units of <paramref name="reagent"/> in every puddle in the room.</summary>
    private static float Puddled(Type reagent) => Tiles().SelectMany(t => Dm.each<obj_effect_decal_cleanable_mixed_spill>(t.contents)).Sum(p => Amount(p, reagent));

    /// <summary>Moles of <paramref name="gas"/> in the whole room's air.</summary>
    private static float Gas(Type gas) => Tiles().Sum(t => t is turf_open { air: datum_gas_mixture air } ? Dm.num(air.moles[gas]) : 0);

    private static datum_component_urc_rot Source(datum thing) => thing.GetComponent(typeof(datum_component_urc_rot)) as datum_component_urc_rot;

    private static datum_component_rot TgRot(datum thing) => thing.GetComponent(typeof(datum_component_rot)) as datum_component_rot;

    /// <summary>A human with tg's normal blood killed at (<paramref name="x"/>, <paramref name="y"/>); with <paramref name="soon"/>, tg's rot starts at once.</summary>
    private static mob_living_carbon_human Corpse(AudioRoom r, bool soon = true, int x = X, int y = Y)
    {
        var body = r.Dummy(x, y);
        r.In(() =>
        {
            body.set_blood_volume(Blood);
            Waiting.NoSleep(body.death());
            if (soon)
                TgRot(body).start_delay = 0;
        });
        return body;
    }

    private static void Tune(AudioRoom r, string name, float value) => Assert.True(UrcTunables.Set(r.World, UrcTunables.Find(name), value));

    private record struct Burp(float Time, float Elapsed, float Used);

    /// <summary>
    /// Runs <paramref name="seconds"/> of game time in one-second steps, noting each burp of <paramref name="source"/>
    /// (its time, the seconds since the one before and the units it used) and calling <paramref name="ledger"/> after it.
    /// </summary>
    private List<Burp> Watch(AudioRoom r, datum_component_urc_rot source, int seconds, Action ledger = null, string label = null)
    {
        var burps = new List<Burp>();
        var (seen, last, used) = r.In(() => (source.dm_burps, source.last_burp, source.dm_used));
        for (int s = 0; s < seconds; s++)
        {
            r.Step(Second);
            r.In(() =>
            {
                if (source.dm_burps == seen)
                    return;
                Assert.Equal(seen + 1, source.dm_burps);
                var burp = new Burp(world.time / SECONDS, (source.last_burp - last) / SECONDS, source.dm_used - used);
                burps.Add(burp);
                if (label != null)
                    _output.WriteLine($"{label}: burp at {burp.Time:0.#} s, {burp.Elapsed:0.#} s after the last, {burp.Used:0.###} u");
                (seen, last, used) = (source.dm_burps, source.last_burp, source.dm_used);
                ledger?.Invoke();
            });
        }
        return burps;
    }

    /// <summary>
    /// The ledger of a source that rots no water: stock left + units used = stock at start; units used = units_per_mole ×
    /// miasma made ÷ share = slurry made (placed, and owed to the next burp) ÷ (1 − share), each within 0.01 u.
    /// </summary>
    private static void Ledger(float start, float left, float used, float miasma, float slurry, float share = 0.69f)
    {
        Assert.Equal(start, left + used, 0.01f);
        Assert.Equal(used, 20 * miasma / share, 0.01f);
        Assert.Equal(used * (1 - share), slurry, 0.01f);
    }

    private void BodyLedger(mob_living_carbon_human body, datum_component_urc_rot source, float share = 0.69f) =>
        Ledger(Blood, Dm.num(body.get_blood_volume()), source.dm_used, Gas(Miasma), Puddled(Slurry) + Amount(body, Slurry) + source.dm_slurry_owed, share);

    [Fact]
    public void R1_R2_a_body_on_the_floor_gives_up_its_blood_as_miasma_and_slurry_until_spent()
    {
        var r = Room();
        var body = Corpse(r);
        var source = r.In(() => Source(body));
        Assert.NotNull(source);
        var burps = Watch(r, source, 120, () => BodyLedger(body, source), "R1");
        r.In(() =>
        {
            Assert.True(Gas(Miasma) > 0, "miasma in the room");
            Assert.True(Amount(FloorPuddle.On((turf)body.loc), Slurry) > 0, "slurry in the puddle under the body");
        });
        Assert.NotEmpty(burps);
        Assert.All(burps.Skip(1), b => Assert.InRange(b.Elapsed, 20, 40));

        // R2: on until the blood is spent (cap 1,200 s)
        burps.AddRange(Watch(r, source, 1080, () => BodyLedger(body, source), "R2"));
        r.In(() =>
        {
            _output.WriteLine($"R2: blood spent after {burps.Last().Time:0.#} s of game time ({burps.Count} burps); miasma {Gas(Miasma):0.###} mol, slurry {Puddled(Slurry):0.###} u");
            Assert.True(QDELETED(source), "the source ended");
            Assert.Equal(19.32f, Gas(Miasma), 0.05f);
            Assert.Equal(173.6f, Puddled(Slurry), 0.1f);
            Assert.True(Dm.num(body.get_blood_volume()) < 0.01f);
        });
        int count = r.In(() => source.dm_burps);
        r.Step(120 * Second);
        r.In(() => Assert.Equal(count, source.dm_burps));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R3_tgs_six_minute_delay_holds_rot_back()
    {
        var r = Room();
        var body = Corpse(r, soon: false);
        var source = r.In(() => Source(body));
        var burps = Watch(r, source, 300);
        Assert.NotEmpty(burps);
        r.In(() =>
        {
            Assert.Equal(0, Gas(Miasma), 0.0001f);
            Assert.Equal(Blood, Dm.num(body.get_blood_volume()), 0.001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R4_formaldehyde_holds_rot_back_until_it_is_taken_out()
    {
        var r = Room();
        var body = Corpse(r);
        r.In(() => Waiting.NoSleep(((datum_reagents)body.reagents).add_reagent(typeof(datum_reagent_toxin_formaldehyde), 15)));
        var source = r.In(() => Source(body));
        Watch(r, source, 120);
        r.In(() =>
        {
            Assert.Equal(0, Gas(Miasma), 0.0001f);
            Assert.Equal(Blood, Dm.num(body.get_blood_volume()), 0.001f);
            Waiting.NoSleep(((datum_reagents)body.reagents).remove_reagent(typeof(datum_reagent_toxin_formaldehyde), 15));
        });
        Watch(r, source, 120);
        r.In(() => Assert.True(Gas(Miasma) > 0, "miasma once the formaldehyde is out"));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R5_stasis_holds_rot_back()
    {
        var r = Room();
        var body = Corpse(r);
        r.In(() => ADD_TRAIT(body, TRAIT_STASIS, "urc_rot_test"));
        Watch(r, r.In(() => Source(body)), 120);
        r.In(() => Assert.Equal(0, Gas(Miasma), 0.0001f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R6_a_husk_does_not_rot()
    {
        var r = Room();
        var body = Corpse(r);
        r.In(() => body.become_husk(BURN));
        Watch(r, r.In(() => Source(body)), 120);
        r.In(() => Assert.Equal(0, Gas(Miasma), 0.0001f));
        r.AssertNoRuntimes();
    }

    /// <summary>A closed locker on the floor at (X, Y) holding <paramref name="body"/>.</summary>
    private static obj_structure_closet Shut(AudioRoom r, mob_living body) => r.In(() =>
    {
        var locker = Dm.@new<obj_structure_closet>(locate(X, Y, 1));
        Waiting.NoSleep(body.forceMove(locker));
        Assert.False(Dm.truthy(locker.opened));
        return locker;
    });

    [Fact]
    public void R7_a_body_in_a_locker_sends_its_gas_to_the_tile_and_keeps_its_slurry()
    {
        var r = Room();
        var body = Corpse(r);
        Shut(r, body);
        var source = r.In(() => Source(body));
        Watch(r, source, 120, () => BodyLedger(body, source), "R7");
        r.In(() =>
        {
            Assert.True(Gas(Miasma) > 0, "miasma in the tile's air");
            Assert.Equal(0, Tiles().Sum(t => Dm.each<obj_effect_decal_cleanable_mixed_spill>(t.contents).Count()));
            Assert.True(Amount(body, Slurry) > 0, "the slurry is in the bloodstream");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R8_a_revived_body_stops_rotting()
    {
        var r = Room();
        var body = Corpse(r);
        var source = r.In(() => Source(body));
        Watch(r, source, 60);
        var (used, puddled, miasma) = r.In(() =>
        {
            Waiting.NoSleep(body.revive(HEAL_ALL));
            Assert.NotEqual(DEAD, body.stat);
            return (source.dm_used, Puddled(Slurry), Gas(Miasma));
        });
        Assert.True(used > 0, "it rotted before the revival");
        r.Step(120 * Second);
        r.In(() =>
        {
            Assert.True(QDELETED(source), "the source ended");
            Assert.Equal(used, source.dm_used);
            Assert.Equal(puddled, Puddled(Slurry), 0.001f);
            Assert.True(Gas(Miasma) <= miasma + 0.0001f, "no miasma after the revival");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R9_a_full_bloodstream_takes_only_the_slurry_it_has_room_for()
    {
        var r = Room();
        var body = Corpse(r);
        var blood = (datum_reagents)r.In(() => body.reagents);
        r.In(() => Waiting.NoSleep(blood.add_reagent(typeof(datum_reagent_consumable_orangejuice), 900)));
        Shut(r, body);
        var source = r.In(() => Source(body));
        var burps = Watch(r, source, 720, () =>
        {
            BodyLedger(body, source);
            Assert.True(blood.total_volume <= blood.maximum_volume + 0.01f, $"the bloodstream holds {blood.total_volume} u");
        }, "R9");
        r.In(() =>
        {
            _output.WriteLine($"R9: bloodstream {blood.total_volume:0.###} / {blood.maximum_volume} u, blood {Dm.num(body.get_blood_volume()):0.###} u");
            Assert.Equal(blood.maximum_volume, blood.total_volume, 0.01f);
            Assert.Equal(0, burps.Last().Used, 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    private static List<obj_effect_decal_cleanable_blood_gibs> Gibs() =>
        Tiles().SelectMany(t => Dm.each<obj_effect_decal_cleanable_blood_gibs>(t.contents)).Where(g => !QDELETED(g)).ToList();

    /// <summary>A human with 560 u of blood gibbed at (X, Y); its gibs, settled.</summary>
    private static List<obj_effect_decal_cleanable_blood_gibs> Gibbed(AudioRoom r)
    {
        var body = r.Dummy(X, Y);
        r.In(() =>
        {
            body.set_blood_volume(Blood);
            Waiting.Detach(body.gib());
        });
        r.Step(5 * Second);
        return r.In(Gibs);
    }

    /// <summary>One gib of <paramref name="gibs"/> dried, the others removed so that only its gas is in the room.</summary>
    private static obj_effect_decal_cleanable_blood_gibs DryOne(AudioRoom r, List<obj_effect_decal_cleanable_blood_gibs> gibs) => r.In(() =>
    {
        foreach (var other in gibs.Skip(1))
            qdel(other);
        Waiting.NoSleep(gibs[0].dry());
        return gibs[0];
    });

    [Fact]
    public void R10_R11_a_gibbed_bodys_blood_is_shared_by_its_gibs_and_a_dried_gib_rots_its_share()
    {
        var r = Room();
        var gibs = Gibbed(r);
        r.In(() =>
        {
            _output.WriteLine($"R10: {gibs.Count} gibs holding {string.Join(", ", gibs.Select(g => g.dm_rot_stock.ToString("0.###")))} u");
            Assert.Equal(Blood, gibs.Sum(g => g.dm_rot_stock), 0.01f);
        });

        var gib = DryOne(r, gibs);
        float start = r.In(() => gib.dm_rot_stock);
        var source = r.In(() => Source(gib));
        Assert.NotNull(source);
        float dried = r.In(() => source.last_burp);
        var burps = Watch(r, source, 120, () => Ledger(start, gib.dm_rot_stock, source.dm_used, Gas(Miasma), Puddled(Slurry) + source.dm_slurry_owed, 0.5f), "R11");
        r.In(() =>
        {
            float covered = (source.last_burp - dried) / SECONDS;
            _output.WriteLine($"R11: {source.dm_used:0.###} u over {covered:0.#} s of burps ({source.dm_used / covered:0.###} u/s), {source.dm_used / 120:0.###} u/s over the run");
            Assert.True(Gas(Miasma) > 0, "miasma from the gib");
            Assert.True(Amount(FloorPuddle.On((turf)gib.loc), Slurry) > 0, "slurry in the puddle under the gib");
            Assert.InRange(source.dm_used / covered, 0.16f, 0.24f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R12_a_gib_from_no_body_gives_off_nothing()
    {
        var r = Room();
        r.In(() => Dm.@new<obj_effect_gibspawner_generic>(locate(X, Y, 1)));
        r.Step(5 * Second);
        var gib = DryOne(r, r.In(Gibs));
        r.In(() =>
        {
            Assert.Equal(0, gib.dm_rot_stock);
            Assert.Null(Source(gib));
        });
        r.Step(120 * Second);
        r.In(() => Assert.Equal(0, Gas(Miasma), 0.0001f));
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R13_a_gib_in_cold_air_does_not_rot()
    {
        var r = Room(250);
        var gib = DryOne(r, Gibbed(r));
        var source = r.In(() => Source(gib));
        Assert.NotEmpty(Watch(r, source, 120));
        r.In(() => Assert.Equal(0, Gas(Miasma), 0.0001f));
        r.AssertNoRuntimes();
    }

    /// <summary>
    /// A plain bread slice with 1 u of iron added (a reagent that does not rot), decomposed by its own component on a table at
    /// (X, Y); the moldy slice.
    /// </summary>
    private static obj_item_food Moldy(AudioRoom r) => r.In(() =>
    {
        turf tile = locate(X, Y, 1);
        Dm.@new<obj_structure_table>(tile);
        var slice = Dm.@new<obj_item_food_breadslice_plain>(tile);
        var holder = (datum_reagents)slice.reagents;
        holder.maximum_volume += 1;
        Waiting.NoSleep(holder.add_reagent(typeof(datum_reagent_iron), 1));
        Waiting.NoSleep(((datum_component_decomposition)slice.GetComponent(typeof(datum_component_decomposition))).decompose());
        return Dm.each<obj_item_food>(tile.contents).Single(f => !QDELETED(f) && f != slice);
    });

    private static float Rotting(atom food) =>
        Dm.each_cast<datum_reagent>(((datum_reagents)food.reagents).reagent_list).Where(UrcRot.Rots).Sum(x => Dm.num(x.volume));

    /// <summary>Runs <paramref name="food"/> until what rots in it is spent (cap 600 s); the units it rotted that were not water.</summary>
    private float Spend(AudioRoom r, atom food, float water = 0)
    {
        var source = r.In(() => Source(food));
        Assert.NotNull(source);
        float start = r.In(() => Rotting(food)) - water;
        for (int s = 0; s < 600 && !r.In(() => QDELETED(source)); s += 10)
            r.Step(10 * Second);
        r.In(() =>
        {
            _output.WriteLine($"food: {start:0.###} u not water rotted in {source.dm_burps} burps; miasma {Gas(Miasma):0.####} mol, slurry {Amount(food, Slurry):0.###} u");
            Assert.True(QDELETED(source), "what rots was spent within 600 s");
        });
        return start;
    }

    [Fact]
    public void R14_moldy_food_on_a_table_rots_into_miasma_and_its_own_slurry()
    {
        var r = Room();
        var food = Moldy(r);
        float iron = r.In(() => Amount(food, typeof(datum_reagent_iron)));
        float rotted = Spend(r, food);
        r.In(() =>
        {
            Assert.True(rotted > 0);
            Assert.Equal(rotted * 0.5f / 20, Gas(Miasma), 0.01f);
            Assert.Equal(rotted * 0.5f, Amount(food, Slurry), 0.05f);
            Assert.Equal(0, Puddled(Slurry), 0.0001f);
            Assert.Equal(iron, Amount(food, typeof(datum_reagent_iron)), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R15_water_in_moldy_food_leaves_as_vapor()
    {
        var r = Room();
        var food = Moldy(r);
        float vapor = r.In(() =>
        {
            var holder = (datum_reagents)food.reagents;
            holder.maximum_volume += 4;
            Waiting.NoSleep(holder.add_reagent(typeof(datum_reagent_water), 4));
            Assert.Equal(4, Amount(food, typeof(datum_reagent_water)), 0.0001f);
            return Gas(typeof(datum_gas_water_vapor));
        });
        float rotted = Spend(r, food, water: 4);
        r.In(() =>
        {
            Assert.Equal(0.2f, Gas(typeof(datum_gas_water_vapor)) - vapor, 0.001f);
            Assert.Equal(rotted * 0.5f / 20, Gas(Miasma), 0.01f);
            Assert.Equal(rotted * 0.5f, Amount(food, Slurry), 0.05f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R16_moldy_food_in_a_hand_still_rots()
    {
        var r = Room();
        var food = Moldy(r);
        var holder = r.Dummy(X + 1, Y);
        r.In(() => Assert.True(Dm.truthy(holder.put_in_hands((obj_item)food))));
        var source = r.In(() => Source(food));
        Watch(r, source, 120);
        r.In(() =>
        {
            Assert.Same(holder, food.loc);
            Assert.True(source.dm_used > 0, "it rotted in the hand");
            Assert.True(Gas(Miasma) > 0, "miasma around the holder");
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R17_the_bodys_share_is_read_at_each_burp()
    {
        var r = Room();
        Tune(r, "miasma.body_share", 1);
        var body = Corpse(r);
        var source = r.In(() => Source(body));
        Watch(r, source, 120, () => BodyLedger(body, source, 1), "R17 share 1");
        r.In(() => Assert.Equal(0, Puddled(Slurry), 0.0001f));

        Tune(r, "miasma.body_share", 0.05f);
        var burps = Watch(r, source, 45, label: "R17 share 0.05");
        Assert.NotEmpty(burps);
        Assert.Equal(0.02f * 20 / 0.05f * burps[0].Elapsed, burps[0].Used, 0.01f);
        Tune(r, "miasma.body_share", 0.69f);
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R18_a_source_with_no_open_tile_does_nothing()
    {
        var r = Room();
        var walled = Corpse(r);
        var nowhere = Corpse(r, x: X + 2);
        r.In(() =>
        {
            var wall = locate(1, 1, 1);
            Assert.IsNotType<turf_open>(wall);
            Waiting.NoSleep(walled.forceMove(wall));
        });
        r.In(() => Waiting.NoSleep(nowhere.moveToNullspace()));
        var a = r.In(() => Source(walled));
        var b = r.In(() => Source(nowhere));
        r.Step(120 * Second);
        r.In(() =>
        {
            Assert.True(a.dm_burps > 0 && b.dm_burps > 0, "the timers ran");
            Assert.Equal(0, a.dm_used + b.dm_used);
            Assert.Equal(Blood, Dm.num(walled.get_blood_volume()), 0.001f);
            Assert.Equal(Blood, Dm.num(nowhere.get_blood_volume()), 0.001f);
            Assert.Equal(0, Gas(Miasma), 0.0001f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void R19_a_no_react_holder_stops_rot()
    {
        var r = Room();
        var food = Moldy(r);
        r.In(() =>
        {
            var holder = (datum_reagents)food.reagents;
            holder.flags = Dm.bitor(holder.flags, NO_REACT);
        });
        Watch(r, r.In(() => Source(food)), 120);
        r.In(() => Assert.Equal(0, Gas(Miasma), 0.0001f));
        r.AssertNoRuntimes();
    }

    /// <summary>
    /// Section 7.4's one-off measurement, run only with ANOMALY_URC_ROT_MEASURE set: 20 dead humans in the sealed room, rot started at
    /// once, 10 minutes of game time; wall time, the air subsystem's active cells summed over each second, and the burps. Then the
    /// same with both burp tunables at 600 s, so no burp comes within the 10 minutes.
    /// </summary>
    [Fact]
    public void Measure_twenty_rotting_bodies()
    {
        if (Environment.GetEnvironmentVariable("ANOMALY_URC_ROT_MEASURE") is not { Length: > 0 })
            return;
        foreach (bool burping in new[] { true, false })
        {
            var r = Room();
            if (!burping)
            {
                Tune(r, "miasma.burp_min_seconds", 600);
                Tune(r, "miasma.burp_max_seconds", 600);
            }
            var bodies = Enumerable.Range(0, 20).Select(i => Corpse(r, x: 2 + i % 10, y: 3 + i / 10 * 3)).ToList();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            float cells = 0;
            for (int s = 0; s < 600; s++)
            {
                r.Step(Second);
                cells += r.In(() => SSair.active_turfs.len);
            }
            clock.Stop();
            int burps = r.In(() => bodies.Sum(b => Source(b)?.dm_burps ?? 0));
            _output.WriteLine($"7.4 {(burping ? "burps" : "no burps")}: wall {clock.Elapsed.TotalSeconds:0.00} s, active cells summed per second {cells}, burps {burps}, miasma {r.In(() => Gas(Miasma)):0.###} mol");
            r.AssertNoRuntimes();
        }
    }
}
