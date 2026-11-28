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
/// A floor puddle (DV798) meets tg's own heat path with no new code. A player splashes room-temperature liquid plasma onto a
/// MetaStation floor; it stays (it boils only at 50 °C, toxin_reagents.dm:84). Then they use an igniter in hand on that tile.
/// tg's sparks heat an unsealed object's reagents to 1000 K (effects_sparks.dm:108-115). The puddle is one, so its plasma boils
/// into the tile's air as hot plasma gas (toxin_reagents.dm:130-140).
/// </summary>
public class PlasmaPuddleSparkGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PlasmaPuddleSparkGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    [MetaServerFact]
    public void Sparks_from_an_igniter_boil_a_room_temperature_plasma_puddle_into_hot_plasma_gas()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 85, TimeoutSteps = 20000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Chemist");
        var me = (mob_living_carbon_human)world.MobOf(player);
        turf tile;
        float plasmaBefore;
        using (world.World.Enter())
        {
            tile = locate(148, 107, 1); // the janitor closet's drain tile: open floor with station air
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.TRUE);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_reagent_containers_cup_bottle_plasma>(me.loc)));
            plasmaBefore = Plasma();
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        using (world.World.Enter())
        {
            puddle = FloorPuddle.On(tile);
            Assert.NotNull(puddle);
            float liquid = Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma)));
            _output.WriteLine($"puddle: {liquid} u plasma at {Holder(puddle).chem_temp} K; air plasma {plasmaBefore} mol");
            Assert.Equal(30, liquid, 1); // room temperature: it stays as liquid
            // Stand on the puddle with an igniter (the move is staged; the use in hand is the ordinary action).
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.forceMove(tile));
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_assembly_igniter>(me.loc)));
        }
        world.Run(Second);
        player.Session.Keybinding(KeybindingCode.ActivateInhand);
        world.Run(2 * Second);
        using (world.World.Enter())
        {
            float left = QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma)));
            float gas = Plasma();
            var air = ((turf_open)tile).air;
            _output.WriteLine($"after the spark: puddle {(QDELETED(puddle) ? "gone" : left + " u")}; air plasma {gas} mol; tile {Dm.num(air.temperature)} K; " +
                $"CO2 {Dm.num(air.moles[typeof(datum_gas_carbon_dioxide)])} mol; hotspot {Dm.locate<obj_effect_hotspot>(tile) != null}");
            Assert.Equal(0, left);
            // 30 u of liquid plasma is 30 mol of gas (toxin_reagents.dm:136). Some may already be burning, so count what is left,
            // plus the CO2 the fire made from it.
            float co2 = 0;
            for (int x = 144; x <= 152; x++)
                for (int y = 103; y <= 111; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture a })
                        co2 += Dm.num(a.moles[typeof(datum_gas_carbon_dioxide)]);
            Assert.True(gas > plasmaBefore + 1 || co2 > 1, $"the puddle's plasma reached the air (plasma {plasmaBefore} -> {gas} mol, CO2 {co2} mol)");
        }

        static float Plasma()
        {
            float total = 0;
            for (int x = 144; x <= 152; x++)
                for (int y = 103; y <= 111; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                        total += Dm.num(air.moles[typeof(datum_gas_plasma)]);
            return total;
        }
    }
}
