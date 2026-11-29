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
/// DV803 on MetaStation's janitor closet, which has real air: a floor puddle shares heat with its tile's air through tg's
/// temperature_share. A hot room boils a plasma puddle. One exchange conserves the energy of the puddle and the air
/// together. A fresh puddle (tg's 300 K liquid on 293 K air) warms its tile toward its own temperature and no further. These use orange juice, which
/// does not evaporate (DV805), so that they measure the heat sharing alone.
/// </summary>
public class PuddleAirHeatGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public PuddleAirHeatGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static (RealHeadlessWorld World, RealHeadlessWorld.Player Player, turf Tile) Closet(ulong seed)
    {
        var world = new RealHeadlessWorld(new LoopbackOptions { Seed = seed, TimeoutSteps = 20000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Chemist");
        using (world.World.Enter())
        {
            var me = world.MobOf(player);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            ((mob_living)me).set_combat_mode(Dm.TRUE);
            return (world, player, locate(148, 107, 1));
        }
    }

    private static obj_effect_decal_cleanable_mixed_spill Splash<T>(RealHeadlessWorld world, RealHeadlessWorld.Player player, turf tile) where T : obj_item, new()
    {
        using (world.World.Enter())
        {
            var me = world.MobOf(player);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<T>(me.loc)));
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        using (world.World.Enter())
            return Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(tile));
    }

    private static void SetClosetTemperature(float kelvin)
    {
        for (int x = 145; x <= 151; x++)
            for (int y = 103; y <= 109; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                {
                    air.temperature = kelvin;
                    air.temperature_archived = kelvin;
                }
    }

    [MetaServerFact]
    public void A_hot_room_boils_a_plasma_puddle_with_no_fire()
    {
        var (world, player, tile) = Closet(87);
        using var _ = world;
        var puddle = Splash<obj_item_reagent_containers_cup_bottle_plasma>(world, player, tile);
        using (world.World.Enter())
        {
            Assert.Equal(30, Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma))), 1);
            SetClosetTemperature(420); // a hot room, no hotspot
        }
        float liquid = 30;
        for (int waited = 0; waited < 60 && liquid > 0; waited++)
        {
            world.Run(Second);
            using (world.World.Enter())
                liquid = QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_toxin_plasma)));
        }
        using (world.World.Enter())
        {
            float gas = Dm.num(((turf_open)tile).air.moles[typeof(datum_gas_plasma)]);
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if ((x, y) != (148, 107) && locate(x, y, 1) is turf_open { air: datum_gas_mixture a })
                        gas += Dm.num(a.moles[typeof(datum_gas_plasma)]);
            _output.WriteLine($"plasma left as liquid {liquid} u; plasma in the closet's air {gas} mol");
            Assert.Equal(0, liquid);
            Assert.True(gas > 20, "the puddle boiled into the air");
            // No fire was started for this; hot plasma gas in air may then light itself, as tg's own plasma fire does.
        }
    }

    [MetaServerFact]
    public void One_exchange_conserves_the_energy_of_a_cold_rooms_air_and_a_warm_puddle()
    {
        var (world, player, tile) = Closet(88);
        using var _ = world;
        var puddle = Splash<obj_item_reagent_containers_cup_glass_bottle_juice_orangejuice>(world, player, tile);
        using (world.World.Enter())
        {
            SetClosetTemperature(250); // a cold room; the puddle is near 300 K
            var air = ((turf_open)tile).air;
            var pool = Holder(puddle);
            float puddleBefore = pool.chem_temp, airBefore = Dm.num(air.temperature);
            double before = Dm.num(air.thermal_energy()) + Dm.num(pool.heat_capacity()) * pool.chem_temp;
            puddle.process(2);
            double after = Dm.num(air.thermal_energy()) + Dm.num(pool.heat_capacity()) * pool.chem_temp;
            _output.WriteLine($"puddle {puddleBefore} -> {pool.chem_temp} K; air {airBefore} -> {Dm.num(air.temperature)} K; energy {before} -> {after} J");
            Assert.True(pool.chem_temp < puddleBefore, "the puddle cooled");
            Assert.True(Dm.num(air.temperature) > airBefore, "the air warmed by what the puddle gave up");
            Assert.Equal(before, after, before * 1e-4); // energy conserved, to float rounding
        }
    }

    [MetaServerFact]
    public void A_fresh_puddle_warms_its_tile_toward_its_own_temperature_and_no_further()
    {
        var (world, player, tile) = Closet(89);
        using var _ = world;
        float airBefore, roomBefore;
        using (world.World.Enter())
        {
            airBefore = Dm.num(((turf_open)tile).air.temperature);
            roomBefore = RoomTemperature();
        }
        Splash<obj_item_reagent_containers_cup_glass_bottle_juice_orangejuice>(world, player, tile);
        world.Run(10 * Second);
        using (world.World.Enter())
        {
            float airAfter = Dm.num(((turf_open)tile).air.temperature), roomAfter = RoomTemperature();
            // tg makes a new liquid at 300 K (DEFAULT_REAGENT_TEMPERATURE) and station air is 293 K, so a fresh puddle is a
            // little warm: its own tile shows it (about a degree).
            _output.WriteLine($"the tile's air {airBefore} -> {airAfter} K; the closet's mean {roomBefore} -> {roomAfter} K");
            // The puddle warms its tile toward its own 300 K and never past it.
            Assert.True(airAfter > airBefore && airAfter <= 300.01f, $"the tile moved {airAfter - airBefore} K, to {airAfter} K");
        }
    }

    private static float RoomTemperature()
    {
        float sum = 0;
        int tiles = 0;
        for (int x = 145; x <= 151; x++)
            for (int y = 103; y <= 109; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                {
                    sum += Dm.num(air.temperature);
                    tiles++;
                }
        return sum / tiles;
    }

    // DV805: a water puddle keeps its floor wet through tg's own wet-floor component while it lasts, and dries into vapour.
    [MetaServerFact]
    public void A_water_puddle_keeps_its_floor_wet_and_dries_into_the_air()
    {
        var (world, player, tile) = Closet(90);
        using var _ = world;
        float vapourBefore;
        using (world.World.Enter())
            vapourBefore = Vapour();
        var puddle = Splash<obj_item_reagent_containers_cup_bottle_water>(world, player, tile);
        world.Run(30 * Second);
        using (world.World.Enter())
        {
            float water = QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_water)));
            _output.WriteLine($"after 30 s: {water} u of water left; floor wet {tile.GetComponent(typeof(datum_component_wet_floor)) != null}");
            Assert.InRange(water, 1, 15); // 30 u at 1.5 s a unit: about 10 u left
            Assert.NotNull(tile.GetComponent(typeof(datum_component_wet_floor)));
        }
        world.Run(30 * Second);
        using (world.World.Enter())
        {
            float gained = Vapour() - vapourBefore;
            _output.WriteLine($"after 60 s: puddle {(QDELETED(puddle) ? "gone" : Holder(puddle).total_volume + " u")}; vapour gained {gained} mol");
            Assert.True(QDELETED(puddle), "the puddle dried away");
            Assert.InRange(gained, 1.2f, 1.6f); // 30 u is 1.5 mol of vapour; nothing lost
        }

        static float Vapour()
        {
            float total = 0;
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                        total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
            return total;
        }
    }
}