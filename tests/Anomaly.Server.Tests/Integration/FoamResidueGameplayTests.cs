using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV816 through a real server on MetaStation. G1: in the central primary hallway a player primes a small foam grenade (1 u
/// fluorosurfactant, 40 u water), throws it 7 tiles down the hallway and steps 4 tiles back; the foam never reaches the player,
/// and the water tg's reaction left, scaled, lands as puddles when it fades. G2: in the janitor closet, tg's cleaner grenade with
/// the player standing in the foam; tg's foam reaction uses up the water, the player's doses come out of the space cleaner, and
/// the little left, under tg's 1 u wash amount a tile, is used up in the cleaning as it lands (DV847): no cleaner puddles.
/// </summary>
public class FoamResidueGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Water = typeof(datum_reagent_water), Cleaner = typeof(datum_reagent_space_cleaner);

    private static IEnumerable<turf> Square(int cx, int cy, int radius)
    {
        for (int x = cx - radius; x <= cx + radius; x++)
            for (int y = cy - radius; y <= cy + radius; y++)
                yield return locate(x, y, 1);
    }

    private static IEnumerable<turf> Closet() => Square(148, 106, 4);

    /// <summary>Water in <paramref name="tiles"/>' puddles plus their water vapor in units (steam condenses and puddles dry, DV805, DV808).</summary>
    private static float WaterIn(IEnumerable<turf> tiles) => tiles.Sum(t =>
        (FloorPuddle.On(t) is { } p ? Dm.num(((datum_reagents)p.reagents).get_reagent_amount(Water)) : 0)
        + (t is turf_open { air: datum_gas_mixture air } ? FloorPuddle.UnitsPerMole * Dm.num(air.moles[typeof(datum_gas_water_vapor)]) : 0));

    private static int Puddles(IEnumerable<turf> tiles) => tiles.Count(t => FloorPuddle.On(t) != null);

    private static float Share(datum_reagents holder, Type reagent) => Dm.num(holder.get_reagent_amount(reagent)) / holder.total_volume;

    /// <summary>
    /// The player primes the grenade in hand with the use-in-hand key, then <paramref name="release"/> lets it go (a drop by
    /// default); the group, its start residue and the start shares of water and space cleaner are read from the first foam, and
    /// the run ends when the last foam is gone (cap 60 s). Returns them with the puddle count in <paramref name="region"/> at that
    /// moment and the most foam tiles seen at once.
    /// </summary>
    private static (datum_fluid_group Group, float Start, float Water, float Cleaner, int Puddles, int MostFoam) Pop(
        RealHeadlessWorld w, RealHeadlessWorld.Player p, IEnumerable<turf> region, Action release = null)
    {
        w.Run(Second);
        p.Session.Keybinding(KeybindingCode.ActivateInhand); // prime
        w.Run(Second / 2);
        if (release != null)
            release();
        else
            p.Session.Keybinding(KeybindingCode.DropItem);
        datum_fluid_group group = null;
        float start = 0, water = 0, cleaner = 0;
        int puddles = 0, most = 0;
        for (int tick = 0; tick < 60 * Second; tick++)
        {
            w.Run(1);
            using (w.World.Enter())
            {
                var foams = Dm.each<obj_effect_particle_effect_fluid_foam>().ToList();
                most = Math.Max(most, foams.Count);
                if (group == null && foams.Count > 0)
                {
                    var holder = (datum_reagents)foams[0].reagents;
                    (group, start, water, cleaner) = (foams[0].group, foams[0].group.dm_residue, Share(holder, Water), Share(holder, Cleaner));
                }
                if (group != null && foams.Count == 0)
                {
                    puddles = Puddles(region);
                    break;
                }
            }
        }
        return (group, start, water, cleaner, puddles, most);
    }

    // MetaStation's central primary hallway (rows 113-116 from x 97 to 117, closed doors at x 96 and x 118). The grenade lands at
    // L, 7 tiles west of the player's start P (a grenade's throw reaches it); Q is 4 tiles further east, 11 from L.
    private const int Hy = 114, Lx = 101, Px = 108, Qx = 112;

    [MetaServerFact]
    public void G1_a_thrown_water_foam_grenade_leaves_its_water_as_puddles()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 816, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        mob_living_carbon_human me;
        obj_item_grenade_chem_grenade_cleaner grenade;
        List<turf> square;
        float before;
        int runtimes;
        using (w.World.Enter())
        {
            square = Square(Lx, Hy, 8).ToList();
            var landing = locate(Lx, Hy, 1);
            output.WriteLine($"G1: {landing.loc} at L ({Lx},{Hy}), P ({Px},{Hy}), Q ({Qx},{Hy})");
            Assert.IsType<area_station_hallway_primary_central>(landing.loc);
            for (int x = Lx; x <= Qx; x++)
            {
                var tile = locate(x, Hy, 1);
                Assert.IsAssignableFrom<turf_open_floor>(tile);
                Assert.Same(landing.loc, tile.loc);
                Assert.DoesNotContain(Dm.each_cast<atom>(tile.contents), a => Dm.truthy(a.density));
            }
            Assert.DoesNotContain(square, t => isspaceturf(t) || t is turf_open_openspace);
            me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(locate(Px, Hy, 1)));
            Waiting.NoSleep(me.drop_all_held_items());
            // built as tg's cleaner grenade builds its own (chem_grenade.dm:504), with 1 u fluorosurfactant and 40 u water: a foam of a few tiles
            grenade = Dm.@new<obj_item_grenade_chem_grenade_cleaner>(me.loc);
            var (one, two) = ((datum_reagents)((atom)grenade.beakers[1]).reagents, (datum_reagents)((atom)grenade.beakers[2]).reagents);
            Waiting.NoSleep(one.clear_reagents());
            Waiting.NoSleep(two.clear_reagents());
            Waiting.NoSleep(one.add_reagent(typeof(datum_reagent_fluorosurfactant), 1));
            Waiting.NoSleep(two.add_reagent(Water, 40));
            Waiting.NoSleep(me.put_in_active_hand(grenade));
            before = WaterIn(square);
            runtimes = w.World.RuntimeErrorCount;
        }
        turf landed = null;
        var (group, start, waterShare, _, puddles, most) = Pop(w, p, square, () =>
        {
            // thrown with the crosshair on L's middle, as FlightGameplayTests throws
            (float ox, float oy, int z) = p.Session.Prediction.RenderPosition();
            double eastE = (ox - 0.5) * 2, northE = (oy - 0.5) * 2, upE = WorldScale.DefaultEyeHeight;
            double dx = (Lx - 0.5) * 2 - eastE, dy = (Hy - 0.5) * 2 - northE, dz = -upE, length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            Assert.True(p.Session.Throw(new ClickTarget(TargetKind.Turf, 0, Lx, Hy, 1, 16, 16),
                PlaySession.AimOf(new PickRay(eastE, northE, upE, z, dx / length, dy / length, dz / length, 30))));
            w.Run(Second);
            using (w.World.Enter())
                landed = grenade.loc as turf;
            NukePullGameplayTests.WalkTo(w, p, Qx, Hy, 3 * Second);
        });
        w.Run(Second);
        using (w.World.Enter())
        {
            output.WriteLine($"G1: grenade landed at {landed?.x},{landed?.y}; player at {me.x},{me.y}; a foam seen {group != null}, {most} tiles at its largest");
            Assert.NotNull(landed);
            Assert.InRange(Dm.num(landed.x), Lx - 1, Lx + 1);
            Assert.InRange(Dm.num(landed.y), Hy - 1, Hy + 1);
            Assert.NotNull(group);
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded within 60 s");
            float gained = WaterIn(square) - before;
            float startWater = start * waterShare, dosedWater = group.dm_dosed * waterShare;
            output.WriteLine($"G1: start {start:0.###} u ({startWater:0.###} u water), dosed {group.dm_dosed:0.###} u ({dosedWater:0.###} u water), "
                + $"water gained {gained:0.###} u in the 17x17 square around L, {puddles} puddles as the last foam ended");
            Assert.Equal(0, group.dm_dosed);
            Assert.True(waterShare > 0, "the foam carries water");
            Assert.Equal(startWater - dosedWater, gained, 0.5f);
            Assert.True(puddles > 0, "puddles formed as the foam faded");
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }

    [MetaServerFact]
    public void G2_a_cleaner_grenade_leaves_no_cleaner_puddles()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 816, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        float before;
        int runtimes;
        using (w.World.Enter())
        {
            var me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_grenade_chem_grenade_cleaner>(me.loc)));
            before = WaterIn(Closet());
            runtimes = w.World.RuntimeErrorCount;
        }
        var (group, start, waterShare, cleanerShare, puddles, _) = Pop(w, p, Closet());
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.NotNull(group);
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded within 60 s");
            float landed = WaterIn(Closet()) - before, startCleaner = start * cleanerShare, dosedCleaner = group.dm_dosed * cleanerShare;
            float cleanerLanded = Closet().Sum(t => FloorPuddle.On(t) is { } puddle ? Dm.num(((datum_reagents)puddle.reagents).get_reagent_amount(Cleaner)) : 0);
            output.WriteLine($"G2: start {start:0.###} u ({startCleaner:0.###} u space cleaner), doses to the player {group.dm_dosed:0.###} u, water landed {landed:0.###} u, undosed space cleaner {startCleaner - dosedCleaner:0.###} u over {group.total_size} tiles, space cleaner in puddles {cleanerLanded:0.###} u, {puddles} puddles as the last foam ended");
            Assert.True(group.dm_dosed > 0, "the player stood in the foam and was dosed");
            Assert.Equal(0, waterShare); // tg's foam reaction used the water up
            Assert.Equal(1, cleanerShare, 0.001f);
            Assert.Equal(0, landed, 0.5f);
            Assert.True(startCleaner - dosedCleaner > 0, "some space cleaner was left after the doses");
            Assert.Equal(0, cleanerLanded); // DV847: under 1 u a tile it is used up in the cleaning
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
