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
/// DV798 through a real server. A thrown open container spills, by tg's own impact splash (reagent_containers.dm:224-276),
/// and that spill now stays on the floor as a puddle. A capped bottle does not splash in tg, and putting a container down
/// does not either. Fire on a puddle's tile heats its liquid, as a container's reagents_exposed_on_fire does, instead of
/// burning the decal away, so a plasma puddle boils.
/// </summary>
public class PuddleThrowAndFireGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleThrowAndFireGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float AllPuddles(FloorPuddleGameplayTests.Bench b)
    {
        float total = 0;
        for (int x = 8; x <= 15; x++)
            for (int y = 8; y <= 12; y++)
                if (FloorPuddle.On(locate(x, y, 1)) is { } puddle)
                    total += Holder(puddle).total_volume;
        return total;
    }

    [Fact]
    public void A_thrown_open_beaker_leaves_its_liquid_as_a_puddle_where_it_lands()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(961, pen: false);
        using var w = b.World;
        var beaker = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 30));
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.FALSE);
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"beaker at {beaker.x},{beaker.y}, holding {Holder(beaker).total_volume} u; puddles {AllPuddles(b)} u");
            Assert.True(beaker.loc is turf, "the beaker left the hand");
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.Equal(30, AllPuddles(b), 1);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_beaker_thrown_at_a_person_leaves_on_the_floor_only_what_did_not_soak_into_them()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(965, pen: false);
        using var w = b.World;
        var beaker = b.Beaker((typeof(datum_reagent_medicine_naloxone), 30));
        mob_living_carbon_human_dummy person;
        using (w.World.Enter())
        {
            // tg's dummy has no Life, so what it soaks up is not metabolized while the test counts.
            person = Dm.@new<mob_living_carbon_human_dummy>(locate(12, 10, 1)); // on the bench's solid floor
            b.Me.set_combat_mode(Dm.FALSE);
        }
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, person.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            float inPerson = Dm.num(Holder(person).get_reagent_amount(typeof(datum_reagent_medicine_naloxone)));
            _output.WriteLine($"beaker holding {Holder(beaker).total_volume} u; in the person {inPerson} u; puddles {AllPuddles(b)} u");
            Assert.Equal(0, Holder(beaker).total_volume);
            Assert.True(inPerson > 0, "naloxone soaked through the bare skin");
            Assert.Equal(30, inPerson + AllPuddles(b), 1);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_beaker_thrown_at_a_puddle_joins_it_and_hitting_the_puddle_is_no_unported_notice()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(963, pen: false);
        using var w = b.World;
        var balloons = new List<string>();
        b.Player.Client.ServerTextReceived += t => { if (t.Type == "balloon") balloons.Add(t.Html); };
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);

        // The owner's case: an open beaker of vodka thrown at the juice puddle. tg's throw hits the atom aimed at
        // (obj/hitby, whose take_damage an effect ignores, effects.dm:21), and the beaker's impact splash joins the puddle.
        b.Beaker((typeof(datum_reagent_consumable_ethanol_vodka), 10));
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.FALSE);
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            float total = QDELETED(puddle) ? 0 : Holder(puddle).total_volume;
            _output.WriteLine($"after the throw: puddle {(QDELETED(puddle) ? "gone" : total + " u")}; balloons: {string.Join(" | ", balloons)}");
            Assert.Same(puddle, FloorPuddle.On(b.Floor));
            Assert.Equal(30, total, 1);
        }

        // A crowbar and a bare fist in combat mode, as tg's cleanable takes them (cleanable.dm:126): nothing to hit.
        b.Hold(loc => Dm.@new<obj_item_crowbar>(loc));
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.TRUE);
        w.Run(Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
            Waiting.NoSleep(b.Me.drop_all_held_items());
        w.Run(Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);

        var guarded = DmWorldState.Of(w.World).DeferredSites.Where(s => s.Contains("mixed_spill", StringComparison.Ordinal)).ToList();
        _output.WriteLine("deferred sites naming the puddle: " + string.Join(" | ", guarded));
        Assert.Empty(guarded);
        Assert.DoesNotContain(balloons, t => t.Contains("not ported yet"));
        using (w.World.Enter())
            Assert.False(QDELETED(puddle));
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_thrown_capped_bottle_and_a_dropped_beaker_spill_nothing()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(962, pen: false);
        using var w = b.World;
        var bottle = b.Hold(loc => Dm.@new<obj_item_reagent_containers_cup_glass_waterbottle>(loc));
        float inBottle;
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            inBottle = Holder(bottle).total_volume;
            Assert.False(Dm.truthy(bottle.is_open_container())); // starts capped
        }
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ToggleThrowMode);
        w.Run(5);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            Assert.Equal(inBottle, Holder(bottle).total_volume);
            Assert.Equal(0, AllPuddles(b));
        }

        var beaker = b.Beaker((typeof(datum_reagent_consumable_orangejuice), 30));
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.DropItem);
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.True(beaker.loc is turf, "the beaker was put down");
            Assert.Equal(30, Holder(beaker).total_volume);
            Assert.Equal(0, AllPuddles(b));
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [MetaServerFact]
    public void A_fire_on_a_plasma_puddles_tile_boils_it_instead_of_burning_the_puddle_away()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 86, TimeoutSteps = 20000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Chemist");
        var me = (mob_living_carbon_human)world.MobOf(player);
        turf tile;
        using (world.World.Enter())
        {
            tile = locate(148, 107, 1);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.TRUE);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_reagent_containers_cup_bottle_plasma>(me.loc)));
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        float plasmaBefore;
        using (world.World.Enter())
        {
            puddle = FloorPuddle.On(tile);
            Assert.NotNull(puddle);
            Assert.Equal(30, Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma))), 1);
            plasmaBefore = Dm.num(((turf_open)tile).air.moles[typeof(datum_gas_plasma)]);
            // A fire on the tile (staged). A lasting fire's hotspot exposes everything on its tile on each of its ticks
            // (LINDA_fire.dm:211-215), and each exposure moves the liquid 2% of the way to the fire's heat (holder.dm:769), so
            // the tile burns for ten ticks.
            ((turf_open)tile).hotspot_expose(1000, 100);
            for (int burning = 0; burning < 10; burning++)
            {
                foreach (atom thing in Dm.each<atom>(tile.contents).ToArray())
                {
                    if (!QDELETED(thing))
                        Waiting.NoSleep(thing.fire_act(1000, 100));
                }
            }
        }
        world.Run(Second);
        using (world.World.Enter())
        {
            float left = QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma)));
            float gas = 0, co2 = 0;
            for (int x = 144; x <= 152; x++)
                for (int y = 103; y <= 111; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture a })
                    {
                        gas += Dm.num(a.moles[typeof(datum_gas_plasma)]);
                        co2 += Dm.num(a.moles[typeof(datum_gas_carbon_dioxide)]);
                    }
            _output.WriteLine($"after the fire: puddle {(QDELETED(puddle) ? "gone" : left + " u")}; air plasma {plasmaBefore} -> {gas} mol; CO2 {co2} mol");
            Assert.Equal(0, left);
            Assert.True(gas > plasmaBefore + 1 || co2 > 1, "the puddle's plasma reached the air rather than vanishing with the decal");
        }
    }
}