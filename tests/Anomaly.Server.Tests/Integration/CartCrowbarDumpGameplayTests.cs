using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using Anomaly.Server.Tests.M3Maps.R4;
using static Anomaly.Core.Tg.Builtins;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV800 through a real server on MetaStation: a player with a crowbar clicks the janitor closet's cart and waits out tg's
/// five-second do_after (janitor.dm:251-263). The load is exposed to the tile once, as in tg; the juice and the sugar stay as a
/// puddle and the oxygen becomes gas (other_reagents.dm:999).
/// </summary>
public class CartCrowbarDumpGameplayTests
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;
    private static float Units<T>(atom a) where T : datum_reagent => Dm.num(Holder(a).get_reagent_amount(typeof(T)));
    private static void Add<T>(atom a, float units) where T : datum_reagent =>
        Waiting.NoSleep(Holder(a).add_reagent(typeof(T), units));

    // DV802: the closet's custodial floor drain, one tile north of the cart.
    [MetaServerFact]
    public void The_closet_cart_rolled_onto_the_floor_drain_empties_without_a_puddle_or_a_wet_floor()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 84, TimeoutSteps = 20000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Visitor");
        obj_structure_mop_bucket_janitorialcart cart;
        turf grate;
        var messages = new List<string>();
        player.Client.ServerTextReceived += message => messages.Add(message.Html ?? "");
        using (world.World.Enter())
        {
            grate = locate(148, 107, 1);
            var drain = Assert.Single(Dm.each<obj_structure_fluff_shower_drain_custodial>(grate.contents));
            Assert.True(Dm.truthy(drain.anchored));
            cart = Assert.Single(Dm.each<obj_structure_mop_bucket_janitorialcart>(locate(148, 106, 1).contents));
            Add<datum_reagent_consumable_orangejuice>(cart, 30);
            Add<datum_reagent_water>(cart, 20);
            Waiting.NoSleep(cart.Move(grate, Dm.NORTH));
            Assert.Same(grate, cart.loc);
            var visitor = world.MobOf(player);
            Waiting.NoSleep(visitor.forceMove(locate(149, 107, 1)));
            Waiting.NoSleep(visitor.drop_all_held_items());
            Waiting.NoSleep(visitor.put_in_active_hand(Dm.@new<obj_item_crowbar>(visitor.loc)));
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, cart.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(6 * Second);
        Assert.Contains(messages, line => line.Contains("mop bucket down the custodial floor drain", StringComparison.Ordinal));
        using (world.World.Enter())
        {
            Assert.Equal(0, Holder(cart).total_volume);
            Assert.Null(FloorPuddle.On(grate));
            Assert.Null(grate.GetComponent(typeof(datum_component_wet_floor)));
        }
    }

    [MetaServerFact]
    public void The_closet_cart_dumped_by_crowbar_leaves_its_liquid_as_a_puddle_and_its_oxygen_as_gas()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 83, TimeoutSteps = 20000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Visitor");
        obj_structure_mop_bucket_janitorialcart cart;
        float oxygenBefore;
        var messages = new List<string>();
        player.Client.ServerTextReceived += message => messages.Add(message.Html ?? "");
        using (world.World.Enter())
        {
            cart = Assert.Single(Dm.each<obj_structure_mop_bucket_janitorialcart>(locate(148, 106, 1).contents));
            Add<datum_reagent_consumable_orangejuice>(cart, 30);
            Add<datum_reagent_consumable_sugar>(cart, 10);
            Add<datum_reagent_oxygen>(cart, 40);
            oxygenBefore = Oxygen();
            var visitor = world.MobOf(player);
            Waiting.NoSleep(visitor.forceMove(locate(149, 107, 1)));
            Waiting.NoSleep(visitor.drop_all_held_items());
            Waiting.NoSleep(visitor.put_in_active_hand(Dm.@new<obj_item_crowbar>(visitor.loc)));
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, cart.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(3 * Second);
        using (world.World.Enter())
            Assert.Equal(80, Holder(cart).total_volume); // the do_after is still running
        world.Run(3 * Second);
        Assert.Contains(messages, line => line.Contains("You dumped the contents", StringComparison.Ordinal));
        using (world.World.Enter())
        {
            Assert.Equal(0, Holder(cart).total_volume);
            var puddle = FloorPuddle.On((turf)cart.loc);
            Assert.NotNull(puddle);
            Assert.Equal(30, Units<datum_reagent_consumable_orangejuice>(puddle));
            Assert.Equal(10, Units<datum_reagent_consumable_sugar>(puddle));
            Assert.Equal(40, Holder(puddle).total_volume); // no liquid oxygen
            // 40 u of oxygen is 2 mol; count the closet around the cart, since the gas spreads at once.
            Assert.True(Oxygen() > oxygenBefore + 1, $"the oxygen became gas ({oxygenBefore} -> {Oxygen()} mol)");
            Assert.True(player.Session.Replica.TryGet(puddle.dm_id, out _), "the puddle reached the client");
        }

        static float Oxygen()
        {
            float total = 0;
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                        total += Dm.num(air.moles[typeof(datum_gas_oxygen)]);
            return total;
        }
    }
}
