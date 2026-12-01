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
/// DV812 through a real server, in MetaStation's janitor closet at 250 K: a splash of water freezes by tg's ice recipe, the
/// tile is ice and the player slips crossing it, and kneeling to drink from the frozen puddle finds it frozen solid.
/// </summary>
public class PuddleIceGameplayTests
{
    private const int Second = 20;
    private const double West = Math.PI / 2; // Godot's yaw: 0 looks north, +90 degrees west

    private readonly ITestOutputHelper _output;

    public PuddleIceGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static T In<T>(RealHeadlessWorld world, Func<T> read)
    {
        using (world.World.Enter())
            return read();
    }

    private static float Amount(atom a, Type reagent) => a == null || QDELETED(a) ? 0 : Dm.num(Holder(a).get_reagent_amount(reagent));

    [MetaServerFact]
    public void G1_G2_a_splash_freezes_in_a_cold_closet_slips_the_player_and_is_frozen_solid_to_drink()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 812, TimeoutSteps = 40000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Janitor");
        var chat = new List<string>();
        player.Client.ServerTextReceived += message => chat.Add(message.Html ?? "");
        var me = (mob_living_carbon_human)world.MobOf(player);
        turf tile;
        int runtimes;
        using (world.World.Enter())
        {
            tile = locate(148, 107, 1);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.TRUE);
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    {
                        air.temperature = 250;
                        air.temperature_archived = 250;
                    }
            Waiting.NoSleep(me.drop_all_held_items());
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(me.loc);
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_water), 30));
            Waiting.NoSleep(me.put_in_active_hand(beaker));
            runtimes = world.World.RuntimeErrorCount;
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);

        // G1: the splash freezes; the player walks west across it and slips.
        obj_effect_decal_cleanable_mixed_spill puddle;
        using (world.World.Enter())
            puddle = Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(tile));
        int seconds = 0;
        for (; seconds < 120 && In(world, () => Amount(puddle, typeof(datum_reagent_water)) > 0); seconds++)
            world.Run(Second);
        float ice;
        using (world.World.Enter())
        {
            ice = Amount(puddle, typeof(datum_reagent_consumable_ice));
            var wet = tile.GetComponent(typeof(datum_component_wet_floor)) as datum_component_wet_floor;
            _output.WriteLine($"G1: froze in {seconds} s: {ice} u ice, {Amount(puddle, typeof(datum_reagent_water))} u water, puddle {Holder(puddle).chem_temp} K, wet {wet?.highest_strength}");
            Assert.Equal(0, Amount(puddle, typeof(datum_reagent_water)));
            Assert.True(ice > 0, "the puddle holds ice");
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.drop_all_held_items());
        }
        player.Yaw = West;
        player.Keys = MoveKeys.Forward;
        for (int i = 0; i < 4 * Second && In(world, () => me.mind.memories[typeof(datum_memory_was_slipped)]) == null; i++)
            world.Run(1);
        player.Keys = MoveKeys.None;
        world.Run(Second);
        using (world.World.Enter())
        {
            _output.WriteLine($"G1: the player at {me.x},{me.y}, slipped {me.mind.memories[typeof(datum_memory_was_slipped)] != null}");
            Assert.NotNull(me.mind.memories[typeof(datum_memory_was_slipped)]);
        }

        // G2: back beside the puddle and standing, an empty-handed left click (the drink action) finds it frozen solid.
        world.Run(10 * Second);
        using (world.World.Enter())
        {
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            Waiting.NoSleep(me.drop_all_held_items());
            ice = Amount(puddle, typeof(datum_reagent_consumable_ice));
        }
        world.Run(2 * Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(3 * Second);
        using (world.World.Enter())
        {
            _output.WriteLine($"G2: {ice} -> {Amount(puddle, typeof(datum_reagent_consumable_ice))} u ice; chat: {string.Join(" | ", chat.Where(c => c.Contains("frozen", StringComparison.Ordinal)))}");
            Assert.Equal(ice - obj_effect_decal_cleanable_mixed_spill.Touch, Amount(puddle, typeof(datum_reagent_consumable_ice)), 0.01f); // DV833: the hand touches the puddle first
            Assert.Equal(runtimes, world.World.RuntimeErrorCount);
        }
        Assert.Contains(chat, line => line.Contains("frozen solid", StringComparison.Ordinal));
    }
}
