using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Motion;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV818 through a real server in MetaStation's janitor closet: a player drags a dead monkey into the closet's locker (tg's way of
/// stuffing a body into one) and closes it in; its rot sends miasma into the tile's air, which the player's gas analyzer names,
/// while the slurry stays in the monkey's blood. Pulled out onto the floor, its slurry pools under it. As setup, the test sets the
/// monkey's tg rot start_delay to 0, so rot begins at once instead of after tg's 6 minutes.
/// </summary>
public class UrcRotGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Slurry = typeof(datum_reagent_yuck);

    private static T In<T>(RealHeadlessWorld w, Func<T> f)
    {
        using (w.World.Enter())
            return f();
    }

    private static ClickTarget Entity(long id) => new(TargetKind.Entity, id, 0, 0, 0, 16, 16);

    /// <summary>The Custodial Closet's floor.</summary>
    private static IEnumerable<turf> Closet()
    {
        for (int x = 147; x <= 150; x++)
            for (int y = 106; y <= 109; y++)
                yield return locate(x, y, 1);
    }

    private static float Miasma() => Closet().Sum(t => t is turf_open { air: datum_gas_mixture air } ? Dm.num(air.moles[typeof(datum_gas_miasma)]) : 0);

    private static float Amount(atom a, Type reagent) => Dm.num(((datum_reagents)a.reagents).get_reagent_amount(reagent));

    private static void WalkTo(RealHeadlessWorld w, RealHeadlessWorld.Player p, double x, double y, int maxTicks = 20 * 20)
    {
        for (int ticks = 0; ticks < maxTicks; ticks++)
        {
            MotionState predicted = p.Session.Prediction.Predicted;
            double dx = x - predicted.X / 256.0, dy = y - predicted.Y / 256.0;
            if (Math.Sqrt(dx * dx + dy * dy) < 0.15)
                break;
            p.Keys = MoveKeys.Forward;
            p.Yaw = Math.Atan2(-dx, dy);
            w.Run(1);
        }
        p.Keys = MoveKeys.None;
        w.Run(10);
    }

    [MetaServerFact]
    public void G1_G2_a_dead_monkey_rots_in_the_closets_locker_and_its_slurry_pools_once_pulled_out()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 818, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        var texts = new List<string>();
        p.Client.ServerTextReceived += t => texts.Add(t.Html);
        mob_living_carbon_human me;
        mob_living_carbon_human_species_monkey monkey;
        obj_structure_closet locker;
        int runtimes;
        using (w.World.Enter())
        {
            me = (mob_living_carbon_human)w.MobOf(p);
            // the closet's own locker; where the map has none, the test stands an ordinary one in its corner
            locker = Closet().SelectMany(t => Dm.each<obj_structure_closet>(t.contents)).FirstOrDefault()
                ?? Dm.@new<obj_structure_closet>(locate(150, 106, 1));
            output.WriteLine($"scrubbers and vents in the closet: {Closet().Sum(t => Dm.each<obj_machinery_atmospherics_components_unary>(t.contents).Count())}");
            // the player stands on an open floor beside the locker, the monkey dies at the player's feet
            turf stand = Dm.each<turf>(orange(1, locker.loc)).OfType<turf_open_floor>().First(t => Closet().Contains(t) && !Dm.truthy(Waiting.NoSleep(t.is_blocked_turf(Dm.TRUE))));
            Waiting.NoSleep(me.forceMove(stand));
            monkey = Dm.@new<mob_living_carbon_human_species_monkey>(stand);
            Waiting.NoSleep(monkey.death());
            ((datum_component_rot)monkey.GetComponent(typeof(datum_component_rot))).start_delay = 0;
            Waiting.NoSleep(me.drop_all_held_items());
            me.set_combat_mode(Dm.FALSE);
            output.WriteLine($"locker {locker.type} at {locker.x},{locker.y}; player and monkey at {stand.x},{stand.y}");
        }
        w.Run(Second);
        runtimes = w.World.RuntimeErrorCount;

        // G1: open the locker, drag the monkey onto it (tg's 4 s stuffing do_after closes it in)
        if (!In(w, () => Dm.truthy(locker.opened)))
            Assert.True(p.Session.Click(Entity(locker.dm_id), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        Assert.True(In(w, () => Dm.truthy(locker.opened)), "the player opened the locker");
        Assert.True(p.Session.Drop(new DragRelease(Entity(monkey.dm_id), Entity(locker.dm_id), ClickButton.Left, ClickModifiers.None, 4)));
        w.Run(6 * Second);
        var (blood, miasma) = In(w, () =>
        {
            Assert.Same(locker, monkey.loc);
            Assert.False(Dm.truthy(locker.opened), "the stuffing closed the locker");
            return (Dm.num(monkey.get_blood_volume()), Miasma());
        });

        w.Run(90 * Second);
        Assert.True(p.Session.Click(Entity(locker.dm_id), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        w.Host.EnqueueConsoleLine("give Janitor /obj/item/analyzer");
        w.Run(Second);
        Assert.IsType<obj_item_analyzer>(In(w, () => me.get_active_held_item()));
        texts.Clear();
        p.Session.Keybinding(KeybindingCode.ActivateInhand); // Z: tg's attack_self, a scan of the player's tile beside the locker
        w.Run(Second);
        using (w.World.Enter())
        {
            string readout = texts.FirstOrDefault(t => t.Contains("Results of analysis of", StringComparison.Ordinal));
            Assert.True(readout != null, string.Join(" | ", texts));
            output.WriteLine(readout);
            Assert.Contains("Miasma", readout);
            float made = Miasma() - miasma, fell = blood - Dm.num(monkey.get_blood_volume());
            output.WriteLine($"G1: miasma made {made:0.####} mol, blood fell {fell:0.###} u, slurry in the blood {Amount(monkey, Slurry):0.###} u");
            Assert.True(made > 0, "miasma in the closet");
            Assert.Equal(20 / 0.69f * made, fell, 0.05f);
            Assert.Null(FloorPuddle.On((turf)locker.loc));
            Assert.Equal(fell * 0.31f, Amount(monkey, Slurry), 0.05f);
        }

        // G2: the opened locker set the monkey on its tile; the player pulls it a tile away onto the floor
        Assert.True(p.Session.Click(monkey.dm_id, ClickButton.Left, ClickModifiers.Ctrl));
        w.Run(Second);
        Assert.Same(monkey, In(w, () => me.pulling));
        var (sx, sy, lx, ly) = In(w, () => (Dm.num(me.x), Dm.num(me.y), Dm.num(locker.x), Dm.num(locker.y)));
        WalkTo(w, p, sx + (sx - lx), sy + (sy - ly));
        w.Run(60 * Second);
        using (w.World.Enter())
        {
            Assert.IsAssignableFrom<turf_open_floor>(monkey.loc);
            Assert.NotSame(locker.loc, monkey.loc);
            var puddle = FloorPuddle.On((turf)monkey.loc);
            float pooled = puddle == null ? 0 : Amount(puddle, Slurry);
            output.WriteLine($"G2: monkey at {monkey.x},{monkey.y}; slurry in the puddle under it {pooled:0.###} u");
            Assert.True(pooled > 0, "a puddle of organic slurry under the monkey");
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
