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
/// DV816 through a real server in MetaStation's janitor closet: a player primes tg's cleaner grenade, drops it and stands in
/// the foam. tg's foam reaction uses up the grenade's water (and fluorosurfactant), so the foam carries only the space
/// cleaner, scaled; the player's doses come out of that residue, and what is left of it washes the floor as it lands, so no
/// water and no space cleaner is left in a puddle.
/// </summary>
public class FoamResidueGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Water = typeof(datum_reagent_water);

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

    [MetaServerFact]
    public void G1_a_cleaner_grenade_leaves_its_water_less_what_the_player_was_dosed()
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
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_grenade_chem_grenade_cleaner>(me.loc)));
            before = ClosetWater();
            runtimes = w.World.RuntimeErrorCount;
        }
        w.Run(Second);
        p.Session.Keybinding(KeybindingCode.ActivateInhand); // prime
        w.Run(Second / 2);
        p.Session.Keybinding(KeybindingCode.DropItem);

        datum_fluid_group group = null;
        float start = 0, waterShare = 0, cleanerShare = 0;
        for (int tick = 0; tick < 60 * Second; tick++)
        {
            w.Run(1);
            using (w.World.Enter())
            {
                var foam = Dm.locate<obj_effect_particle_effect_fluid_foam>(me.loc);
                if (group == null && foam != null)
                {
                    var holder = (datum_reagents)foam.reagents;
                    (group, start, waterShare, cleanerShare) = (foam.group, foam.group.dm_residue, Dm.num(holder.get_reagent_amount(Water)) / holder.total_volume,
                        Dm.num(holder.get_reagent_amount(typeof(datum_reagent_space_cleaner))) / holder.total_volume);
                }
                if (group != null && !Dm.each<obj_effect_particle_effect_fluid_foam>().Any())
                    break;
            }
        }
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.NotNull(group);
            Assert.False(Dm.each<obj_effect_particle_effect_fluid_foam>().Any(), "the foam faded within 60 s");
            float landed = ClosetWater() - before, startWater = start * waterShare, dosedWater = group.dm_dosed * waterShare;
            float cleanerLanded = Closet().Sum(t => FloorPuddle.On(t) is { } puddle ? Dm.num(((datum_reagents)puddle.reagents).get_reagent_amount(typeof(datum_reagent_space_cleaner))) : 0);
            output.WriteLine($"G1: start {start:0.###} u ({startWater:0.###} u water, {start * cleanerShare:0.###} u space cleaner), doses to the player {group.dm_dosed:0.###} u ({dosedWater:0.###} u water), water landed {landed:0.###} u, space cleaner in puddles {cleanerLanded:0.###} u, {Closet().Count(t => FloorPuddle.On(t) != null)} puddles");
            Assert.True(group.dm_dosed > 0, "the player stood in the foam and was dosed");
            Assert.Equal(0, waterShare); // tg's foam reaction used the water up
            Assert.Equal(1, cleanerShare, 0.001f);
            Assert.Equal(0, landed, 0.5f);
            Assert.Equal(0, cleanerLanded, 0.001f);
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
