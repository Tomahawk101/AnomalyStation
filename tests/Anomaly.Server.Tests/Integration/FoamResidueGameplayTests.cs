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
/// DV816 through a real server in MetaStation's janitor closet. G1: a player primes a small foam grenade (1 u fluorosurfactant,
/// 40 u water), drops it at the closet's east edge and walks to its west edge; the foam carries the water tg's reaction left,
/// scaled, and what it did not dose into the player lands as puddles when it fades. G2: tg's cleaner grenade, the player standing in the foam; tg's foam reaction
/// uses up the water, the player's doses come out of the space cleaner, and the little left lands as puddles, under tg's wash
/// threshold (DV828).
/// </summary>
public class FoamResidueGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Water = typeof(datum_reagent_water), Cleaner = typeof(datum_reagent_space_cleaner);

    private static IEnumerable<turf> Closet()
    {
        for (int x = 144; x <= 152; x++)
            for (int y = 102; y <= 110; y++)
                yield return locate(x, y, 1);
    }

    /// <summary>Water in the closet's puddles plus its water vapor in units (steam condenses and puddles dry, DV805, DV808).</summary>
    private static float ClosetWater() => Closet().Sum(t =>
        (FloorPuddle.On(t) is { } p ? Dm.num(((datum_reagents)p.reagents).get_reagent_amount(Water)) : 0)
        + (t is turf_open { air: datum_gas_mixture air } ? FloorPuddle.UnitsPerMole * Dm.num(air.moles[typeof(datum_gas_water_vapor)]) : 0));

    private static int Puddles() => Closet().Count(t => FloorPuddle.On(t) != null);

    private static float Share(datum_reagents holder, Type reagent) => Dm.num(holder.get_reagent_amount(reagent)) / holder.total_volume;

    /// <summary>
    /// The player primes the grenade in hand with the use-in-hand key and drops it, then <paramref name="after"/> runs; the
    /// group, its start residue and the start shares of water and space cleaner are read from the first foam, and the run
    /// ends when the last foam is gone (cap 60 s). Returns them with the puddle count at that moment.
    /// </summary>
    private static (datum_fluid_group Group, float Start, float Water, float Cleaner, int Puddles) Pop(RealHeadlessWorld w, RealHeadlessWorld.Player p, Action after = null)
    {
        w.Run(Second);
        p.Session.Keybinding(KeybindingCode.ActivateInhand); // prime
        w.Run(Second / 2);
        p.Session.Keybinding(KeybindingCode.DropItem);
        after?.Invoke();
        datum_fluid_group group = null;
        float start = 0, water = 0, cleaner = 0;
        int puddles = 0;
        for (int tick = 0; tick < 60 * Second; tick++)
        {
            w.Run(1);
            using (w.World.Enter())
            {
                var foam = Dm.each<obj_effect_particle_effect_fluid_foam>().FirstOrDefault();
                if (group == null && foam != null)
                {
                    var holder = (datum_reagents)foam.reagents;
                    (group, start, water, cleaner) = (foam.group, foam.group.dm_residue, Share(holder, Water), Share(holder, Cleaner));
                }
                if (group != null && foam == null)
                {
                    puddles = Puddles();
                    break;
                }
            }
        }
        return (group, start, water, cleaner, puddles);
    }

    [MetaServerFact]
    public void G1_a_water_foam_grenade_leaves_its_water_as_puddles()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 816, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        mob_living_carbon_human me;
        float before;
        int runtimes;
        using (w.World.Enter())
        {
            me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(locate(150, 107, 1)));
            Waiting.NoSleep(me.drop_all_held_items());
            // built as tg's cleaner grenade builds its own (chem_grenade.dm:504), with 1 u fluorosurfactant and 40 u water: a foam of a few tiles
            var grenade = Dm.@new<obj_item_grenade_chem_grenade_cleaner>(me.loc);
            var (one, two) = ((datum_reagents)((atom)grenade.beakers[1]).reagents, (datum_reagents)((atom)grenade.beakers[2]).reagents);
            Waiting.NoSleep(one.clear_reagents());
            Waiting.NoSleep(two.clear_reagents());
            Waiting.NoSleep(one.add_reagent(typeof(datum_reagent_fluorosurfactant), 1));
            Waiting.NoSleep(two.add_reagent(Water, 40));
            Waiting.NoSleep(me.put_in_active_hand(grenade));
            before = ClosetWater();
            runtimes = w.World.RuntimeErrorCount;
        }
        var (group, start, waterShare, _, puddles) = Pop(w, p, () => NukePullGameplayTests.WalkTo(w, p, 147, 107, 3 * Second));
        w.Run(Second);
        using (w.World.Enter())
        {
            output.WriteLine($"G1: player at {me.x},{me.y}; a foam seen {group != null}");
            Assert.NotNull(group);
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded within 60 s");
            float landed = ClosetWater() - before, startWater = start * waterShare, dosedWater = group.dm_dosed * waterShare;
            output.WriteLine($"G1: start {start:0.###} u ({startWater:0.###} u water), dosed {group.dm_dosed:0.###} u ({dosedWater:0.###} u water), water landed {landed:0.###} u, {puddles} puddles as the last foam ended");
            Assert.True(waterShare > 0, "the foam carries water");
            Assert.Equal(startWater - dosedWater, landed, 0.5f);
            Assert.True(puddles > 0, "puddles formed as the foam faded");
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }

    [MetaServerFact]
    public void G2_a_cleaner_grenade_leaves_its_undosed_space_cleaner_in_puddles()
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
            before = ClosetWater();
            runtimes = w.World.RuntimeErrorCount;
        }
        var (group, start, waterShare, cleanerShare, puddles) = Pop(w, p);
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.NotNull(group);
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded within 60 s");
            float landed = ClosetWater() - before, startCleaner = start * cleanerShare, dosedCleaner = group.dm_dosed * cleanerShare;
            float cleanerLanded = Closet().Sum(t => FloorPuddle.On(t) is { } puddle ? Dm.num(((datum_reagents)puddle.reagents).get_reagent_amount(Cleaner)) : 0);
            output.WriteLine($"G2: start {start:0.###} u ({startCleaner:0.###} u space cleaner), doses to the player {group.dm_dosed:0.###} u, water landed {landed:0.###} u, space cleaner in puddles {cleanerLanded:0.###} u over {puddles} puddles");
            Assert.True(group.dm_dosed > 0, "the player stood in the foam and was dosed");
            Assert.Equal(0, waterShare); // tg's foam reaction used the water up
            Assert.Equal(1, cleanerShare, 0.001f);
            Assert.Equal(0, landed, 0.5f);
            // no tile washed: a wash would have spent the cleaner that landed (DV828)
            Assert.Equal(Math.Max(0, startCleaner - dosedCleaner), cleanerLanded, 0.05f);
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
