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
/// DV815 through a real server in MetaStation's janitor closet: a player injects a monkey with an overdose of Gore and orange
/// juice; tg's overdose gibs it, its bloodstream lands as a puddle, and the player samples the juice from that puddle.
/// </summary>
public class GibBloodstreamGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice);

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    private static IEnumerable<obj_effect_decal_cleanable_mixed_spill> Puddles()
    {
        for (int x = 145; x <= 155; x++)
            for (int y = 102; y <= 112; y++)
                if (FloorPuddle.On(locate(x, y, 1)) is { } puddle)
                    yield return puddle;
    }

    [MetaServerFact]
    public void G1_G2_a_monkey_gibbed_by_gore_leaves_its_blood_juice_in_a_puddle_a_syringe_can_draw()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 815, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        mob_living_carbon_human me;
        mob_living_carbon_human_species_monkey monkey;
        obj_item_reagent_containers_syringe_lethal syringe;
        int runtimes;
        using (w.World.Enter())
        {
            me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            monkey = Dm.@new<mob_living_carbon_human_species_monkey>(locate(150, 107, 1));
            // tg's 15 u syringe cannot hold the dose; tg's 50 u lethal-injection syringe injects all of it in one click
            syringe = Dm.@new<obj_item_reagent_containers_syringe_lethal>(me.loc);
            Waiting.NoSleep(Holder(syringe).add_reagent(typeof(datum_reagent_drug_kronkaine_gore), 25));
            Waiting.NoSleep(Holder(syringe).add_reagent(Juice, 5));
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(syringe));
            me.set_combat_mode(Dm.FALSE);
            runtimes = w.World.RuntimeErrorCount;
        }
        w.Run(Second);

        // G1: the ordinary injection, a left click on the monkey
        Assert.True(p.Session.Click(new ClickTarget(TargetKind.Entity, monkey.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        float inMonkey = 0, gore = 0;
        for (int tick = 0; tick < 60 * Second; tick++)
        {
            w.Run(1);
            using (w.World.Enter())
            {
                if (QDELETED(monkey))
                    break;
                inMonkey = Amount(monkey, Juice);
                gore = Amount(monkey, typeof(datum_reagent_drug_kronkaine_gore));
            }
        }
        w.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        using (w.World.Enter())
        {
            Assert.True(QDELETED(monkey), $"the monkey was not gibbed within 60 s; Gore in it: {gore} u");
            float puddled = Puddles().Sum(x => Amount(x, Juice));
            output.WriteLine($"G1: orange juice in the monkey just before the gib {inMonkey:0.###} u, in the puddles after {puddled:0.###} u");
            Assert.Equal(inMonkey, puddled, 0.1f);
            puddle = Puddles().Where(x => Amount(x, Juice) > 0).OrderByDescending(x => Amount(x, Juice)).First();
        }

        // G2: the player samples it, a right click with an empty syringe (DV799)
        obj_item_reagent_containers_syringe sampler;
        using (w.World.Enter())
        {
            Waiting.NoSleep(me.drop_all_held_items());
            sampler = Dm.@new<obj_item_reagent_containers_syringe>(me.loc);
            Waiting.NoSleep(me.put_in_active_hand(sampler));
        }
        w.Run(Second);
        Assert.True(p.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Right, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            float drawn = Amount(sampler, Juice);
            output.WriteLine($"G2: the syringe drew {drawn:0.###} u of orange juice");
            Assert.True(drawn > 0, "the syringe holds orange juice");
            Assert.Equal(runtimes, w.World.RuntimeErrorCount);
        }
    }
}
