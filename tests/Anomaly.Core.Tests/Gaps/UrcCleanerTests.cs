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
/// DV847: a floor landing that carries more than 0 and less than 1 u of space cleaner (tg's wash amount) uses it up in the
/// cleaning; from 1 u on, tg's wash (exposed) or the puddle (unexposed) as before. The test is the landing's own cleaner, not
/// the tile's. Every check but the foam's runs in one tick.
/// </summary>
public class UrcCleanerTests
{
    private const int Width = 13, Height = 9, X = 6, Y = 4;

    private static readonly Type Cleaner = typeof(datum_reagent_space_cleaner), Juice = typeof(datum_reagent_consumable_orangejuice);

    private readonly ITestOutputHelper _output;

    public UrcCleanerTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static turf_open_floor Floor(int x = X, int y = Y) => (turf_open_floor)locate(x, y, 1);

    private static IEnumerable<turf> Tiles() =>
        Enumerable.Range(1, Width).SelectMany(x => Enumerable.Range(1, Height).Select(y => locate(x, y, 1)));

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

    /// <summary>The units of <paramref name="reagent"/> in the puddle on (X, Y).</summary>
    private static float Puddled(Type reagent) => FloorPuddle.On(Floor()) is { } p ? Dm.num(Holder(p).get_reagent_amount(reagent)) : 0;

    /// <summary>Every puddle's and every vomit decal's <paramref name="reagent"/> in the room.</summary>
    private static float OnFloors(Type reagent) => Tiles().Sum(t =>
        (FloorPuddle.On(t) is { } p ? Dm.num(Holder(p).get_reagent_amount(reagent)) : 0)
        + (Dm.locate<obj_effect_decal_cleanable_vomit>(t) is { } v && v.reagents != null ? Dm.num(Holder(v).get_reagent_amount(reagent)) : 0));

    /// <summary>A beaker of <paramref name="contents"/> splashed on the floor at (X, Y): tg's expose_turf, then the landing.</summary>
    private static void Splash(params (Type Reagent, float Units)[] contents)
    {
        var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker_large>(Floor());
        foreach (var (reagent, units) in contents)
            Waiting.NoSleep(Holder(beaker).add_reagent(reagent, units, no_react: TRUE));
        Waiting.NoSleep(beaker.splash_reagents(Floor()));
        Assert.Equal(0, Holder(beaker).total_volume);
    }

    private static obj_effect_decal_cleanable_mixed_spill Puddle(Type reagent, float units)
    {
        var puddle = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Floor());
        Waiting.NoSleep(Holder(puddle).add_reagent(reagent, units));
        return puddle;
    }

    /// <summary>A dummy on (X, Y) with <paramref name="units"/> of space cleaner in the stomach vomits (tg's purge, then DV814's clear).</summary>
    private void Vomits(string row, ulong seed, float units, Action<float> check)
    {
        var r = Room(seed);
        var bob = r.Dummy(X, Y);
        r.In(() =>
        {
            Waiting.NoSleep(bob.setDir(EAST));
            Waiting.NoSleep(((datum_reagents)((obj_item_organ_stomach)bob.get_organ_slot(ORGAN_SLOT_STOMACH)).reagents).add_reagent(Cleaner, units));
            Assert.Equal(TRUE, Waiting.NoSleep(bob.vomit(MOB_VOMIT_FORCE, purge_ratio: 0.1f)));
            float floors = OnFloors(Cleaner);
            _output.WriteLine($"{row}: {units} u swallowed; space cleaner in puddles and vomit {floors}, in the puddle on ({X},{Y}) {Puddled(Cleaner)}");
            check(floors);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C1_half_a_unit_of_cleaner_in_a_juice_splash_is_used_up()
    {
        var r = Room(8471);
        r.In(() =>
        {
            Splash((Cleaner, 0.5f), (Juice, 10));
            _output.WriteLine($"C1: puddle {Puddled(Juice)} u juice + {Puddled(Cleaner)} u space cleaner");
            Assert.Equal(10, Puddled(Juice), 4);
            Assert.Equal(0, Puddled(Cleaner));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C2_from_one_unit_tgs_wash_takes_the_old_puddle_and_spends_the_cleaner()
    {
        var r = Room(8472);
        r.In(() =>
        {
            var old = Puddle(Juice, 5);
            Splash((Cleaner, 1.5f), (Juice, 10));
            _output.WriteLine($"C2: old puddle deleted {QDELETED(old)}; puddle {Puddled(Juice)} u juice + {Puddled(Cleaner)} u space cleaner");
            Assert.True(QDELETED(old));
            Assert.Equal(10, Puddled(Juice), 4);
            Assert.Equal(0, Puddled(Cleaner));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C3_a_vomit_of_half_a_unit_of_cleaner_leaves_none()
        => Vomits("C3", 8473, 0.5f, floors => Assert.Equal(0, floors));

    [Fact]
    public void C4_a_cleaner_foams_trace_residue_is_used_up_as_it_lands()
    {
        var r = Room(8474);
        r.In(() => Assert.True(UrcTunables.Set(r.World, UrcTunables.FoamResidueShare, 0.01f)));
        var group = r.In(() =>
        {
            var carry = Dm.@new<datum_reagents>(50);
            Waiting.NoSleep(carry.add_reagent(Cleaner, 50, no_react: TRUE));
            Waiting.NoSleep(do_foam(2, null, Floor(), carry: carry));
            return locate<obj_effect_particle_effect_fluid_foam>(Floor()).group;
        });
        float start = r.In(() => group.dm_residue);
        for (int tick = 0; tick < 30 * Second && r.In(() => Dm.each<obj_effect_particle_effect_fluid_foam>().Any()); tick++)
            r.Step();
        r.Step(Second);
        r.In(() =>
        {
            _output.WriteLine($"C4: residue {start:0.####} u over {group.total_size} tiles, {start / max(1, group.total_size):0.####} u a tile; space cleaner in puddles {OnFloors(Cleaner)}, puddles {Tiles().Count(t => FloorPuddle.On(t) != null)}");
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded");
            Assert.True(start > 0 && start / max(1, group.total_size) < 1, "the residue lands under 1 u a tile");
            Assert.Equal(0, OnFloors(Cleaner));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void C5_a_vomit_of_ten_units_of_cleaner_keeps_it_in_the_puddle()
        => Vomits("C5", 8475, 10, _ => Assert.Equal(10, Puddled(Cleaner), 0.01f));

    [Fact]
    public void C6_a_trace_landing_on_a_cleaner_puddle_is_used_up_and_the_puddle_keeps_its_own()
    {
        var r = Room(8476);
        r.In(() =>
        {
            var puddle = Puddle(Cleaner, 20);
            Splash((Cleaner, 0.5f));
            _output.WriteLine($"C6: puddle {Puddled(Cleaner)} u space cleaner");
            Assert.False(QDELETED(puddle));
            Assert.Equal(20, Puddled(Cleaner), 4);
        });
        r.AssertNoRuntimes();
    }
}
