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
            // A cold room; the puddle is near 300 K. Only the live air changes: the archive is LINDA's own, taken when it
            // processes the tile, and the exchange must not depend on it.
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture room })
                        room.temperature = 250;
            var air = ((turf_open)tile).air;
            var pool = Holder(puddle);
            float puddleBefore = pool.chem_temp, airBefore = Dm.num(air.temperature);
            // tg's conduction step (gas_mixture.dm:445) on the live temperatures and heat capacities
            float heat = CALCULATE_CONDUCTION_ENERGY(Defines.OPEN_HEAT_TRANSFER_COEFFICIENT * (airBefore - puddleBefore), Dm.num(pool.heat_capacity()), Dm.num(air.heat_capacity()));
            float expectedAir = airBefore - heat / Dm.num(air.heat_capacity());
            double before = Dm.num(air.thermal_energy()) + Dm.num(pool.heat_capacity()) * pool.chem_temp;
            puddle.process(2);
            double after = Dm.num(air.thermal_energy()) + Dm.num(pool.heat_capacity()) * pool.chem_temp;
            _output.WriteLine($"puddle {puddleBefore} -> {pool.chem_temp} K; air {airBefore} -> {Dm.num(air.temperature)} K; energy {before} -> {after} J");
            Assert.True(pool.chem_temp < puddleBefore, "the puddle cooled");
            Assert.True(Dm.num(air.temperature) > airBefore, "the air warmed by what the puddle gave up");
            Assert.Equal(before, after, before * 1e-4); // energy conserved, to float rounding
            Assert.Equal(expectedAir, Dm.num(air.temperature), 0.05f); // and by tg's step on the real 50 K difference
        }
    }

    // A puddle laid on a tile LINDA has let sleep (its archive never taken) keeps the energy of itself and the air around it,
    // tick by tick: the exchange works on the air's live state.
    [MetaServerFact]
    public void A_puddle_on_a_sleeping_hallway_tile_keeps_the_energy_of_itself_and_the_air_around_it()
    {
        const int X = 65, Y = 134; // MetaStation's Port Primary Hallway
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 97, TimeoutSteps = 40000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        world.Join("Chemist");
        world.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        using (world.World.Enter())
        {
            // laid as a splash lands (FloorPuddle.KeepOnFloor), at tg's 300 K, on the still hallway
            var source = Dm.@new<datum_reagents>(30f);
            Waiting.NoSleep(source.add_reagent(typeof(datum_reagent_consumable_orangejuice), 30, reagtemp: 300));
            Waiting.NoSleep(FloorPuddle.KeepOnFloor(locate(X, Y, 1), source));
            puddle = FloorPuddle.On(locate(X, Y, 1));
            Assert.NotNull(puddle);
        }
        double Energy()
        {
            var pool = Holder(puddle);
            double total = Dm.num(pool.heat_capacity()) * pool.chem_temp;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (locate(X + dx, Y + dy, 1) is turf_open { air: datum_gas_mixture air })
                        total += Dm.num(air.thermal_energy());
            return total;
        }
        double start;
        using (world.World.Enter())
            start = Energy();
        double worst = 0;
        float first = 0;
        for (int tick = 1; tick <= 100; tick++)
        {
            world.Run(1);
            using (world.World.Enter())
            {
                worst = Math.Max(worst, Math.Abs(Energy() - start));
                if (tick == 30)
                    first = Holder(puddle).chem_temp;
            }
        }
        _output.WriteLine($"energy of the puddle and the 3x3 of air: {start} J; worst drift over 100 ticks {worst} J; the puddle at tick 30 {first} K");
        Assert.True(worst <= start * 1e-4, $"the energy drifted by {worst} J of {start} J");
        Assert.InRange(first, 293f, 300.01f); // a 300 K puddle under 293 K air cools toward it, never past it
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

    private static float Water(obj_effect_decal_cleanable_mixed_spill puddle)
        => QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_water)));

    private static float VapourIn(int minX, int maxX, int minY, int maxY)
    {
        float total = 0;
        for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
                if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
        return total;
    }

    private static string VapourAround(turf tile)
        => string.Join(", ", new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(d =>
            locate(tile.x + d.Item1, tile.y + d.Item2, 1) is turf_open { air: datum_gas_mixture air }
                ? $"({d.Item1},{d.Item2}) {Dm.num(air.moles[typeof(datum_gas_water_vapor)]):0.###}" : $"({d.Item1},{d.Item2}) -"));

    // DV805 and DV808: a water puddle keeps its floor wet through tg's own wet-floor component while it lasts and dries into vapour,
    // but not into air that would condense it straight back; nothing is lost, and warm air dries what is left.
    [MetaServerFact]
    public void A_water_puddle_keeps_its_floor_wet_dries_until_the_air_is_full_and_loses_nothing()
    {
        var (world, player, tile) = Closet(90);
        using var _ = world;
        float vapourBefore;
        using (world.World.Enter())
            vapourBefore = Vapour();
        var puddle = Splash<obj_item_reagent_containers_cup_bottle_water>(world, player, tile);
        float total;
        bool wetAt60 = true, coolAt60 = true, fullAt60 = true;
        using (world.World.Enter())
            total = Water(puddle) + FloorPuddle.UnitsPerMole * (Vapour() - vapourBefore); // the water right after the splash
        world.Run(30 * Second);
        using (world.World.Enter())
        {
            float water = Water(puddle);
            _output.WriteLine($"after 30 s: {water} u of water left; floor wet {tile.GetComponent(typeof(datum_component_wet_floor)) != null}");
            Assert.InRange(water, 1, 15); // 30 u at 1.5 s a unit: about 10 u left
            Assert.NotNull(tile.GetComponent(typeof(datum_component_wet_floor)));
        }
        for (int s = 30; s < 60; s += 2) // F1: the water and the tile's vapour, every puddle tick up to 60 s
        {
            world.Run(2 * Second);
            using (world.World.Enter())
                _output.WriteLine($"  t={s + 2} s: water {Water(puddle):0.###} u; air {((turf_open)tile).air.temperature:0.#} K; vapour on the tile and beside it: {VapourAround(tile)}; puddle temp {(QDELETED(puddle) ? 0 : Holder(puddle).chem_temp):0.#} K");
        }
        using (world.World.Enter())
        {
            float water = Water(puddle), gained = Vapour() - vapourBefore;
            _output.WriteLine($"after 60 s: puddle {(QDELETED(puddle) ? "gone" : water + " u")}; vapour gained {gained} mol; vapour on the tile and beside it: {VapourAround(tile)}");
            Assert.Equal(total, water + FloorPuddle.UnitsPerMole * gained, 0.5f); // nothing lost
            if (water > 0) // held, not stuck: the air would condense this tick's drying straight back (DV808)
            {
                var air = ((turf_open)tile).air;
                wetAt60 = tile.GetComponent(typeof(datum_component_wet_floor)) != null;
                coolAt60 = air.temperature <= Defines.WATER_VAPOR_CONDENSATION_POINT;
                fullAt60 = Dm.num(air.moles[typeof(datum_gas_water_vapor)]) + Math.Min(water, 2 / FloorPuddleWaterDrying) / FloorPuddle.UnitsPerMole >= Defines.MOLES_GAS_VISIBLE;
                _output.WriteLine($"held at 60 s? floor wet {wetAt60}, air at or below 303.15 K {coolAt60}, the tile's vapour and one tick's drying reach 0.25 mol {fullAt60}");
            }
        }
        world.Run(60 * Second);
        using (world.World.Enter())
        {
            // What was left at 60 s was held, not stuck: rule 3 holds it only while the tile's own vapour is high, and tg's air
            // moves a small difference on only now and then, so it dries in steps and is gone within the next minute.
            _output.WriteLine($"after 120 s: {Water(puddle)} u of water left");
            Assert.Equal(0, Water(puddle), 2);
        }
        world.Run(180 * Second);
        using (world.World.Enter())
            _output.WriteLine($"after 300 s: {Water(puddle)} u of water left; vapour on the tile and beside it: {VapourAround(tile)}");


        // Where the air can take it, it still dries (warm air is the deterministic stand-in for an opened door).
        using (world.World.Enter())
            SetClosetTemperature(310);
        world.Run(10 * Second);
        using (world.World.Enter())
        {
            float gained = Vapour() - vapourBefore;
            _output.WriteLine($"at 310 K, 10 s later: puddle {(QDELETED(puddle) ? "gone" : Water(puddle) + " u")}; vapour gained {gained} mol");
            Assert.True(QDELETED(puddle), "the puddle dried away in warm air");
            Assert.InRange(gained, 1.2f, 1.6f); // 30 u is 1.5 mol of vapour; nothing lost
        }

        static float Vapour() => VapourIn(145, 151, 103, 109);
    }

    /// <summary>tg's 1.5 s a unit (other_reagents.dm:171), as the puddle dries.</summary>
    private const float FloorPuddleWaterDrying = obj_effect_decal_cleanable_mixed_spill.WaterDryingSeconds;

    // F1's open-corridor case: the same 30 u splash on a MetaStation hallway tile with ordinary station air. Nothing is lost;
    // the run prints how far it dries.
    [MetaServerFact]
    public void A_water_puddle_in_an_open_hallway_loses_nothing_as_it_dries()
    {
        const int X = 65, Y = 134; // Port Primary Hallway
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 95, TimeoutSteps = 40000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Janitor");
        turf tile;
        float vapourBefore;
        using (world.World.Enter())
        {
            var me = (mob_living)world.MobOf(player);
            Waiting.NoSleep(me.forceMove(locate(X - 1, Y, 1)));
            me.set_combat_mode(Dm.TRUE);
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_reagent_containers_cup_bottle_water>(me.loc)));
            tile = locate(X, Y, 1);
            vapourBefore = Vapour();
        }
        world.Run(Second);
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, X, Y, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        float total;
        using (world.World.Enter())
        {
            puddle = Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(tile));
            total = Water(puddle) + FloorPuddle.UnitsPerMole * (Vapour() - vapourBefore);
        }
        foreach (int at in new[] { 30, 60, 120, 300 })
        {
            world.Run((at == 30 ? 29 : at - (at == 60 ? 30 : at == 120 ? 60 : 120)) * Second);
            using (world.World.Enter())
            {
                float water = Water(puddle), gained = Vapour() - vapourBefore;
                _output.WriteLine($"hallway after {at} s: {water} u of water left; vapour gained {gained} mol; air {((turf_open)tile).air.temperature:0.#} K; vapour on the tile and beside it: {VapourAround(tile)}");
                if (at == 60)
                    Assert.Equal(total, water + FloorPuddle.UnitsPerMole * gained, 0.5f);
            }
        }

        static float Vapour() => VapourIn(55, 75, 124, 144);
    }
}