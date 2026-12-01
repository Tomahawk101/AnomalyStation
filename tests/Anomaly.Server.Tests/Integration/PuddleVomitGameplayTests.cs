using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>Notes the stomach's orange juice, the juice on the floor and whether the tile ahead is open as each vomit starts.</summary>
public class datum_test_urc_vomit_probe : datum
{
    public readonly List<(float Stomach, float Floor, bool TwoTiles)> Vomits = new();

    public Func<float> FloorJuice;

    [SignalHandler]
    public object on_vomited(object source = null, object distance = null, object force = null)
    {
        var who = (mob_living_carbon)source;
        var stomach = (datum_reagents)((obj_item_organ_stomach)who.get_organ_slot(ORGAN_SLOT_STOMACH)).reagents;
        bool open = Dm.num(distance) >= 1 && get_step(get_turf(who), who.dir) is turf ahead && !Dm.truthy(Waiting.NoSleep(ahead.is_blocked_turf()));
        Vomits.Add((Dm.num(stomach.get_reagent_amount(typeof(datum_reagent_consumable_orangejuice))), FloorJuice(), open));
        return null;
    }
}

/// <summary>
/// DV813 and DV814 through a real server in MetaStation's janitor closet: a player drinks orange juice and then tg's organic slurry,
/// throws up, and what each vomit purges from the stomach lands in the floor puddles under and in front of them.
/// </summary>
public class PuddleVomitGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static readonly Type Juice = typeof(datum_reagent_consumable_orangejuice);

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    /// <summary>Orange juice in the closet's floor puddles and vomit decals.</summary>
    private static float FloorJuice()
    {
        float total = 0;
        for (int x = 145; x <= 151; x++)
            for (int y = 103; y <= 109; y++)
                total += Amount(FloorPuddle.On(locate(x, y, 1)), Juice) + Amount(Dm.locate<obj_effect_decal_cleanable_vomit>(locate(x, y, 1)), Juice);
        return total;
    }

    /// <summary>What is left in the stomach after one vomit tile: tg's purge (10 %), then its stomach clear of up to 10 u of a reagent that is not the stomach's food.</summary>
    private static float AfterTile(float stomach) => 0.9f * stomach - Math.Min(0.9f * stomach, 10);

    private static float Left(RealHeadlessWorld w, atom glass, Type reagent)
    {
        using (w.World.Enter())
            return Amount(glass, reagent);
    }

    [MetaServerFact]
    public void G1_a_player_who_drank_juice_throws_it_up_into_the_puddle()
    {
        using var w = new RealHeadlessWorld(new LoopbackOptions { Seed = 813, TimeoutSteps = 60000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var p = w.Join("Janitor");
        mob_living_carbon_human me;
        datum_test_urc_vomit_probe probe;
        int runtimes;
        using (w.World.Enter())
        {
            me = (mob_living_carbon_human)w.MobOf(p);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            probe = Dm.@new<datum_test_urc_vomit_probe>();
            probe.FloorJuice = FloorJuice;
            probe.RegisterSignal(me, COMSIG_CARBON_VOMITED, nameof(probe.on_vomited));
            runtimes = w.World.RuntimeErrorCount;
        }

        // the ordinary self-drink: the glass in hand, clicks on oneself at the mouth
        void Drink(Type reagent, float units)
        {
            obj_item_reagent_containers_cup_glass_drinkingglass glass;
            using (w.World.Enter())
            {
                glass = Dm.@new<obj_item_reagent_containers_cup_glass_drinkingglass>(me.loc);
                Waiting.NoSleep(Holder(glass).add_reagent(reagent, units));
                Waiting.NoSleep(me.drop_all_held_items());
                Waiting.NoSleep(me.put_in_active_hand(glass));
            }
            w.Run(Second);
            for (int gulp = 0; gulp < 10 && Left(w, glass, reagent) > 0; gulp++)
            {
                Assert.True(p.Session.Click(new ClickTarget(TargetKind.Entity, me.dm_id, 0, 0, 0, 16, 16, AimZone.Head), ClickButton.Left, ClickModifiers.None));
                for (int t = 0; t < 2 * Second; t++)
                    Tick();
            }
            using (w.World.Enter())
                Assert.Equal(0, Amount(glass, reagent), 0.01f);
        }

        // one tick; each vomit is checked in the tick it happens, since the player may throw up again a few seconds later
        int checkedVomits = 0;
        float juiceThrownUp = 0;
        void Tick()
        {
            w.Run(1);
            using (w.World.Enter())
                for (; checkedVomits < probe.Vomits.Count; checkedVomits++)
                {
                    var (stomach, floorBefore, twoTiles) = probe.Vomits[checkedVomits];
                    // DV814: the purge and the clear both land, so everything that left the stomach is on the floor
                    float purged = stomach - (twoTiles ? AfterTile(AfterTile(stomach)) : AfterTile(stomach));
                    float landed = FloorJuice() - floorBefore;
                    output.WriteLine($"vomit {checkedVomits + 1}: stomach juice {stomach:0.###} u before, {(twoTiles ? "two tiles" : "one tile")}; purged {purged:0.###} u, landed {landed:0.###} u");
                    Assert.Equal(purged, landed, 0.05f);
                    juiceThrownUp += landed;
                }
        }

        void WaitForVomits(int count, int seconds)
        {
            for (int tick = 0; tick < seconds * Second && checkedVomits < count; tick++)
                Tick();
            Assert.True(checkedVomits >= count, $"the slurry made the player throw up {count} time(s) within {seconds} s");
        }

        // The juice leaves the stomach for the blood within about half a minute, sooner than the slurry's first vomit, so the
        // juice is drunk once the slurry has started its vomiting cycle (tg's yuck: a vomit every third metabolism tick).
        Drink(typeof(datum_reagent_yuck), 15);
        WaitForVomits(1, 120);
        Drink(Juice, 30);
        WaitForVomits(2, 60);
        using (w.World.Enter())
        {
            Assert.True(juiceThrownUp > 0, "a vomit purged orange juice");
            var here = (turf)me.loc;
            var ahead = get_step(here, me.dir);
            Assert.True(Amount(FloorPuddle.On(here), Juice) + Amount(FloorPuddle.On(ahead), Juice) > 0, "a puddle under or in front of the player holds orange juice");
            Assert.Equal(0, w.World.RuntimeErrorCount - runtimes);
        }
    }
}
