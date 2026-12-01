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
/// DV827 through a real server, in MetaStation's janitor closet: a janitor dunks a mop in a bucket of welding fuel and mops five
/// tiles. tg's tenfold wetting fills no pool; each stroke's fuel goes to that tile's pool, so pools, mop and bucket together
/// still hold the bucket's fuel.
/// </summary>
public class MopFuelGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly (int X, int Y)[] Mopped = [(148, 106), (149, 106), (150, 106), (148, 108), (149, 108)];

    private static float Fuel(atom a) => a == null || QDELETED(a) || a.reagents == null ? 0
        : Dm.each<datum_reagent_fuel>(((datum_reagents)a.reagents).reagent_list).Sum(f => Dm.num(f.volume));

    private static obj_effect_decal_cleanable_fuel_pool Pool(int x, int y) => Dm.locate<obj_effect_decal_cleanable_fuel_pool>(locate(x, y, 1));

    private static float Pooled()
    {
        float total = 0;
        for (int x = 144; x <= 152; x++)
            for (int y = 102; y <= 110; y++)
                total += Dm.each<obj_effect_decal_cleanable_fuel_pool>(locate(x, y, 1).contents).Sum(Fuel);
        return total;
    }

    [MetaServerFact]
    public void G1_a_janitor_mops_fuel_and_the_pools_hold_only_the_strokes()
    {
        using var c = new UrcBurnGameplayTests.Closet(8275);
        var bucket = c.Hold(loc =>
        {
            var b = Dm.@new<obj_item_reagent_containers_cup_bucket>(loc);
            Waiting.NoSleep(((datum_reagents)b.reagents).add_reagent(typeof(datum_reagent_fuel), 30));
            return b;
        });
        using (c.World.World.Enter())
            Waiting.NoSleep(c.Me.drop_all_held_items()); // the bucket on the floor at the janitor's feet
        var mop = c.Hold(loc => Dm.@new<obj_item_mop>(loc));
        c.Combat(false);
        c.Use(bucket); // tg's dunk
        using (c.World.World.Enter())
            output.WriteLine($"G1: dunked: mop {Fuel(mop):0.###} u, bucket {Fuel(bucket):0.###} u");
        foreach (var (x, y) in Mopped)
        {
            Assert.True(c.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, x, y, 1), ClickButton.Left, ClickModifiers.None));
            c.World.Run(3 * Second); // tg's mop do_after
        }
        using (c.World.World.Enter())
        {
            float pools = Pooled(), inMop = Fuel(mop), inBucket = Fuel(bucket);
            output.WriteLine($"G1: pools {string.Join(", ", Mopped.Select(t => Fuel(Pool(t.X, t.Y)).ToString("0.###")))} u, {pools:0.###} u in all; mop {inMop:0.###} u, bucket {inBucket:0.###} u; sum {pools + inMop + inBucket:0.###} u");
            Assert.All(Mopped, t => Assert.InRange(Fuel(Pool(t.X, t.Y)), 0.5f, 1.5f));
            Assert.Equal(30, pools + inMop + inBucket, 0.05f);
        }
        Assert.Equal(0, c.NewRuntimes);
    }
}
