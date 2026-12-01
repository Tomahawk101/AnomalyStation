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
/// DV-5a in a toy room: what a vomit purges from the stomach (tg's purge_ratio share, moved into the vomit decal) joins the
/// tile's floor puddle as liquid that reached the floor without tg's exposure, so nothing is removed as spent; gas reagents
/// still leave as gas and hot water still boils. Off a solid floor the share stays in the decal, as in tg. DV814: what tg's
/// clearing of the rest of the stomach removes after the purge lands the same way, so the stomach's juice is conserved.
/// </summary>
public class PuddleVomitTests
{
    private const int X = 6, Y = 4;

    private readonly ITestOutputHelper _output;

    public PuddleVomitTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static datum_reagents Stomach(mob_living_carbon who) => (datum_reagents)((obj_item_organ_stomach)who.get_organ_slot(ORGAN_SLOT_STOMACH)).reagents;

    private static obj_item_organ_stomach Belly(mob_living_carbon who) => (obj_item_organ_stomach)who.get_organ_slot(ORGAN_SLOT_STOMACH);

    private static float InStomach(mob_living_carbon who, Type reagent) => Dm.num(Stomach(who).get_reagent_amount(reagent));

    private static turf Tile(int x, int y = Y) => locate(x, y, 1);

    private static float PuddleAt(turf t, Type reagent) => Amount(FloorPuddle.On(t), reagent);

    private static float DecalAt(turf t, Type reagent) => Amount(Dm.locate<obj_effect_decal_cleanable_vomit>(t), reagent);

    /// <summary>Every puddle's and every vomit decal's <paramref name="reagent"/> in the room.</summary>
    private static float OnFloors(Type reagent)
    {
        float total = 0;
        for (int x = 1; x <= Dm.world.maxx; x++)
            for (int y = 1; y <= Dm.world.maxy; y++)
                total += PuddleAt(Tile(x, y), reagent) + DecalAt(Tile(x, y), reagent);
        return total;
    }

    private static float Gas(Type gas)
    {
        float total = 0;
        for (int x = 1; x <= Dm.world.maxx; x++)
            for (int y = 1; y <= Dm.world.maxy; y++)
                if (Tile(x, y) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[gas]);
        return total;
    }

    /// <summary>What tg's stomach clear (turf.dm:712-719) moves out of the stomach (DV814) of <paramref name="reagent"/> holding <paramref name="left"/> after the purge.</summary>
    private static float Cleared(mob_living_carbon who, Type reagent, float left)
    {
        float food = Dm.num(Belly(who).food_reagents[reagent]);
        return Dm.truthy(Belly(who).food_reagents[reagent]) ? min(max(left - food, 0), 10) : min(left, 10);
    }

    /// <summary>A sealed 13 x 9 room of iron floor at 293.15 K with a dummy on (X, Y) facing east.</summary>
    private static (AudioRoom R, mob_living_carbon_human Bob) Room(ulong seed)
    {
        var r = new AudioRoom(13, 9, seed: seed);
        r.In(() =>
        {
            for (int x = 1; x <= 13; x++)
                for (int y = 1; y <= 9; y++)
                    if (Tile(x, y) is turf_open and not turf_open_floor)
                        Waiting.NoSleep(Tile(x, y).ChangeTurf(typeof(turf_open_floor_iron)));
        });
        r.Step(Second);
        var bob = r.Dummy(X, Y);
        r.In(() => Waiting.NoSleep(bob.setDir(EAST)));
        return (r, bob);
    }

    private static void Swallow(mob_living_carbon who, Type reagent, float units, float? kelvin = null)
    {
        Waiting.NoSleep(Stomach(who).add_reagent(reagent, units));
        if (kelvin is float k)
            Stomach(who).set_temperature(k);
    }

    private static void Vomit(mob_living_carbon who, float purge = 0.1f, float distance = 0)
        => Assert.Equal(TRUE, Waiting.NoSleep(who.vomit(MOB_VOMIT_FORCE, distance: distance, purge_ratio: purge)));

    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice);

    [Fact]
    public void V1_the_purged_share_lands_in_the_puddle_and_the_decal_keeps_none()
    {
        var (r, bob) = Room(5101);
        r.In(() =>
        {
            Swallow(bob, Juice, 50);
            Vomit(bob);
            float cleared = Cleared(bob, Juice, 45);
            _output.WriteLine($"V1: stomach {InStomach(bob, Juice)}, puddle {PuddleAt(Tile(X), Juice)}, decal {DecalAt(Tile(X), Juice)}; tg's clear moved {cleared}");
            Assert.Equal(5 + cleared, PuddleAt(Tile(X), Juice), 0.01f);
            Assert.Equal(0, DecalAt(Tile(X), Juice), 0.01f);
            Assert.Equal(50, InStomach(bob, Juice) + OnFloors(Juice), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V2_a_vomit_reaching_two_tiles_leaves_a_puddle_on_each()
    {
        var (r, bob) = Room(5102);
        r.In(() =>
        {
            Swallow(bob, Juice, 50);
            float first = 0.1f * 50, cleared1 = Cleared(bob, Juice, 50 - first);
            float second = 0.1f * (50 - first - cleared1), cleared2 = Cleared(bob, Juice, 50 - first - cleared1 - second);
            Vomit(bob, distance: 1);
            _output.WriteLine($"V2: puddles {PuddleAt(Tile(X), Juice)} and {PuddleAt(Tile(X + 1), Juice)} (expected {first} + {cleared1}, {second} + {cleared2}); stomach {InStomach(bob, Juice)}");
            Assert.Equal(first + cleared1, PuddleAt(Tile(X), Juice), 0.01f);
            Assert.Equal(second + cleared2, PuddleAt(Tile(X + 1), Juice), 0.01f);
            Assert.Equal(0, DecalAt(Tile(X), Juice) + DecalAt(Tile(X + 1), Juice), 0.01f);
            Assert.Equal(50, InStomach(bob, Juice) + OnFloors(Juice), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V3_a_purged_gas_reagent_leaves_as_its_gas()
    {
        var (r, bob) = Room(5103);
        r.In(() =>
        {
            Swallow(bob, Juice, 20);
            Swallow(bob, typeof(datum_reagent_nitrogen), 10);
            float before = Gas(typeof(datum_gas_nitrogen));
            Vomit(bob);
            _output.WriteLine($"V3: nitrogen gas {before} -> {Gas(typeof(datum_gas_nitrogen))} mol; puddle juice {PuddleAt(Tile(X), Juice)}");
            Assert.Equal(0, OnFloors(typeof(datum_reagent_nitrogen)), 0.001f);
            Assert.Equal(before + 10f / FloorPuddle.UnitsPerMole, Gas(typeof(datum_gas_nitrogen)), 0.001f); // 1 u purged, 9 u cleared (DV814)
            Assert.Equal(2 + 10, PuddleAt(Tile(X), Juice), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V4_hot_purged_water_boils_off_as_vapor()
    {
        var (r, bob) = Room(5104);
        r.In(() =>
        {
            Swallow(bob, typeof(datum_reagent_water), 30, kelvin: 380);
            float before = Gas(typeof(datum_gas_water_vapor));
            Vomit(bob);
            _output.WriteLine($"V4: vapor {before} -> {Gas(typeof(datum_gas_water_vapor))} mol");
            Assert.Equal(0, OnFloors(typeof(datum_reagent_water)), 0.001f);
            Assert.Equal(before + (3f + 10) / FloorPuddle.UnitsPerMole, Gas(typeof(datum_gas_water_vapor)), 0.001f); // purged and cleared (DV814)
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V5_over_space_the_share_stays_in_the_decal_as_in_tg()
    {
        var (r, bob) = Room(5105);
        r.In(() =>
        {
            Waiting.NoSleep(Tile(X).ChangeTurf(typeof(turf_open_space)));
            Dm.@new<obj_structure_lattice>(Tile(X));
            Swallow(bob, Juice, 50);
            Vomit(bob);
            var decal = Dm.locate<obj_effect_decal_cleanable_vomit>(Tile(X));
            _output.WriteLine($"V5: decal {(decal == null ? "none" : Amount(decal, Juice) + " u")}; stomach {InStomach(bob, Juice)}");
            Assert.Null(FloorPuddle.On(Tile(X)));
            if (decal != null)
                Assert.Equal(5 + 10, Amount(decal, Juice), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V6_a_full_puddle_spreads_the_purged_share_to_its_neighbours()
    {
        var (r, bob) = Room(5106);
        r.In(() =>
        {
            var p = Dm.@new<obj_effect_decal_cleanable_mixed_spill>(Tile(X));
            Waiting.NoSleep(Holder(p).add_reagent(Juice, 99));
            Swallow(bob, Juice, 50);
            Vomit(bob);
            _output.WriteLine($"V6: own tile {PuddleAt(Tile(X), Juice)}, all floors {OnFloors(Juice)}, stomach {InStomach(bob, Juice)}");
            Assert.True(OnFloors(Juice) - PuddleAt(Tile(X), Juice) > 3.9f, "the excess spread to the neighbouring tiles");
            Assert.Equal(99 + 50, OnFloors(Juice) + InStomach(bob, Juice), 0.01f);
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V7_a_zero_purge_changes_nothing()
    {
        var (r, bob) = Room(5107);
        r.In(() =>
        {
            Swallow(bob, Juice, 50);
            Vomit(bob, purge: 0);
            Assert.Equal(50, InStomach(bob, Juice), 0.01f);
            Assert.Null(FloorPuddle.On(Tile(X)));
        });
        r.AssertNoRuntimes();
    }

    [Fact]
    public void V8_a_reagent_a_splash_would_spend_is_kept_when_it_lands_without_exposure()
    {
        var (r, bob) = Room(5108);
        r.In(() =>
        {
            Swallow(bob, typeof(datum_reagent_space_cleaner), 10);
            Vomit(bob);
            _output.WriteLine($"V8: puddle space cleaner {PuddleAt(Tile(X), typeof(datum_reagent_space_cleaner))}");
            Assert.Equal(10, PuddleAt(Tile(X), typeof(datum_reagent_space_cleaner)), 0.01f); // 1 u purged, 9 u cleared (DV814); a splash would wash with it
        });
        r.AssertNoRuntimes();
    }
}
