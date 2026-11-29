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
/// DV807 through a real server. A hot held item used on a floor puddle heats its liquid as it heats a cup's, by tg's
/// reagents_item_heatable (reagents_item_heatable.dm:14): each use moves the liquid 2% of the way to the item's heat
/// (holder.dm:769). An unlit welder does nothing new. Spilled welding fuel is tg's own fuel pool, which a lit welder ignites.
/// </summary>
public class PuddleHeldFlameGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleHeldFlameGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static ClickTarget On(atom a) => new(TargetKind.Entity, a.dm_id, 0, 0, 0, 16, 16);

    private static obj_item_weldingtool Welder(FloorPuddleGameplayTests.Bench b, bool lit)
    {
        var welder = b.Hold(loc => Dm.@new<obj_item_weldingtool>(loc));
        if (lit)
        {
            b.World.Run(Second);
            b.Player.Session.Keybinding(KeybindingCode.ActivateInhand);
            b.World.Run(Second);
        }
        using (b.World.World.Enter())
            Assert.Equal(lit, Dm.truthy(welder.get_temperature()));
        return welder;
    }

    [Fact]
    public void A_lit_welder_heats_a_puddle_by_tgs_step_and_an_unlit_one_does_nothing()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(971);
        using var w = b.World;
        var balloons = new List<string>();
        b.Player.Client.ServerTextReceived += t => { if (t.Type == "balloon") balloons.Add(t.Html); };
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        float before;
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            before = Holder(puddle).chem_temp;
        }

        Welder(b, lit: false);
        Assert.True(b.Player.Session.Click(On(puddle), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.Equal(before, Holder(puddle).chem_temp);
            Assert.Equal(20, Holder(puddle).total_volume, 1);
        }
        Assert.DoesNotContain(balloons, t => t.Contains("heated"));

        var welder = Welder(b, lit: true);
        float heat;
        using (w.World.Enter())
        {
            heat = Dm.num(welder.get_temperature());
            before = Holder(puddle).chem_temp;
        }
        Assert.True(b.Player.Session.Click(On(puddle), ClickButton.Left, ClickModifiers.None));
        w.Run(2);
        using (w.World.Enter())
        {
            float expected = MathF.Round(before + (heat - before) * 0.02f);
            _output.WriteLine($"welder at {heat} K: puddle {before} K -> {Holder(puddle).chem_temp} K (tg's step: {expected} K)");
            // Within a degree: DV803 keeps moving the liquid toward the room's air between the reading and the click.
            Assert.InRange(Holder(puddle).chem_temp, expected - 1, expected + 1);
        }
        w.Run(Second);
        _output.WriteLine("balloons: " + string.Join(" | ", balloons));
        Assert.Contains(balloons, t => t.Contains("heated"));
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void An_extinguisher_cools_a_puddle_it_is_used_on_and_still_sprays_the_bare_floor()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(972);
        using var w = b.World;
        var balloons = new List<string>();
        b.Player.Client.ServerTextReceived += t => { if (t.Type == "balloon") balloons.Add(t.Html); };
        b.Beaker((typeof(datum_reagent_water), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        var extinguisher = b.Hold(loc => Dm.@new<obj_item_extinguisher>(loc));
        float before, tankBefore, lastUse;
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            before = Holder(puddle).chem_temp;
        }
        w.Run(Second);
        b.Player.Session.Keybinding(KeybindingCode.ActivateInhand); // safety off
        w.Run(Second);
        using (w.World.Enter())
        {
            Assert.False(Dm.truthy(extinguisher.safety));
            tankBefore = Holder(extinguisher).total_volume;
            lastUse = Dm.num(extinguisher.last_use);
        }

        // On the puddle: tg's element cools it with one unit of the tank, and nothing is sprayed.
        Assert.True(b.Player.Session.Click(On(puddle), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            _output.WriteLine($"extinguisher on the puddle: {before} K -> {Holder(puddle).chem_temp} K; tank {tankBefore} -> {Holder(extinguisher).total_volume} u");
            Assert.True(Holder(puddle).chem_temp < before, "the puddle cooled");
            Assert.Equal(tankBefore - 1, Holder(extinguisher).total_volume, 1);
            Assert.Equal(lastUse, Dm.num(extinguisher.last_use));
        }
        Assert.Contains(balloons, t => t.Contains("cooled"));

        // On the bare floor past it: the extinguisher sprays as before.
        w.Run(2 * Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 12, 10, 1), ClickButton.Left, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
            Assert.True(Dm.num(extinguisher.last_use) > lastUse, "the extinguisher sprayed");
        _output.WriteLine("balloons: " + string.Join(" | ", balloons));
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [MetaServerFact]
    public void A_lit_welder_held_to_a_plasma_puddle_boils_it_into_the_air()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 87, TimeoutSteps = 20000 },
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
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_weldingtool>(me.loc)));
        }
        world.Run(Second);
        player.Session.Keybinding(KeybindingCode.ActivateInhand); // light it
        world.Run(Second);
        for (int use = 0; use < 3 && !In(world, () => QDELETED(puddle)); use++)
        {
            Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
            world.Run(Second);
        }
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
            _output.WriteLine($"after the welder: puddle {(QDELETED(puddle) ? "gone" : left + " u")}; air plasma {plasmaBefore} -> {gas} mol; CO2 {co2} mol");
            Assert.Equal(0, left);
            Assert.True(gas > plasmaBefore + 1 || co2 > 1, "the puddle's plasma boiled into the air");
        }
    }

    [MetaServerFact]
    public void Spilled_welding_fuel_is_tgs_fuel_pool_and_a_lit_welder_ignites_it()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 88, TimeoutSteps = 20000 },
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
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(me.loc);
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_fuel), 30));
            Waiting.NoSleep(me.put_in_active_hand(beaker));
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        obj_effect_decal_cleanable_fuel_pool pool;
        using (world.World.Enter())
        {
            Assert.Null(FloorPuddle.On(tile)); // fuel is spent on the tile: it becomes its own pool, not URC liquid
            pool = Dm.each<obj_effect_decal_cleanable_fuel_pool>(tile.contents).Single();
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_weldingtool>(me.loc)));
        }
        world.Run(Second);
        player.Session.Keybinding(KeybindingCode.ActivateInhand);
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, pool.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(5);
        using (world.World.Enter())
        {
            bool burning = QDELETED(pool) || Dm.each<obj_effect_hotspot>(tile.contents).Any();
            _output.WriteLine($"fuel pool {(QDELETED(pool) ? "burned away" : "still there")}; hotspot on its tile: {Dm.each<obj_effect_hotspot>(tile.contents).Any()}");
            Assert.True(burning, "the lit welder ignited the fuel pool");
        }
    }

    private static T In<T>(RealHeadlessWorld w, Func<T> read)
    {
        using (w.World.Enter())
            return read();
    }
}
