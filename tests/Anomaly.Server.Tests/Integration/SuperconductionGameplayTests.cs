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

/// <summary>
/// tg's superconduction through a real server: a plasma fire in MetaStation's janitor closet heats the closet's walls through
/// super_conduct (LINDA_turf_tile.dm:618). One wall is a plasma wall, the one tg wall that conducts (mineral_walls.dm:153), with a
/// heat capacity of 1 so that it melts; the floor it leaves takes its place in the air subsystem's list and conducts, with no runtime.
/// </summary>
public class SuperconductionGameplayTests
{
    private const int Second = 20;

    private readonly ITestOutputHelper _output;

    public SuperconductionGameplayTests(ITestOutputHelper output) => _output = output;

    [MetaServerFact]
    public void G1_a_wall_melted_by_a_fire_beside_it_is_replaced_without_a_runtime_and_its_floor_conducts()
    {
        using var world = new RealHeadlessWorld(new LoopbackOptions { Seed = 618, TimeoutSteps = 40000 },
            MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);
        var player = world.Join("Janitor");
        var me = (mob_living_carbon_human)world.MobOf(player);
        turf wall;
        var closet = new List<turf_open>();
        int runtimes;
        using (world.World.Enter())
        {
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.FALSE);
            var room = (area)get_area(locate(148, 107, 1));
            for (int x = 144; x <= 152; x++)
                for (int y = 102; y <= 110; y++)
                    if (locate(x, y, 1) is turf_open t && get_area(t) == room)
                        closet.Add(t);
            // The first closet wall, by scan order, beside a closet floor becomes the plasma wall (staged, as is the gas below).
            turf cell = closet.SelectMany(t => Dm.each(GLOB.cardinals).Select(d => get_step(t, Dm.num(d)) as turf))
                .First(n => n is turf_closed_wall);
            wall = (turf)Waiting.NoSleep(cell.ChangeTurf(typeof(turf_closed_wall_mineral_plasma)));
            // Every exposure marks it (atmos_expose: temperature >= heat_capacity) and adds 2% to burn_turf's chance_of_deletion
            // (max_fire_temperature_sustained += 1/4, times 8; LINDA_turf_tile.dm:131-141), so it heats over a few exposures, then melts.
            wall.heat_capacity = 1;
            _output.WriteLine($"closet {room.name}: {closet.Count} floor tiles; plasma wall at {wall.x},{wall.y}, heat_capacity 1");
            Waiting.NoSleep(me.drop_all_held_items());
            Waiting.NoSleep(me.put_in_active_hand(Dm.@new<obj_item_weldingtool>(me.loc)));
        }
        world.Run(Second);
        player.Session.Keybinding(KeybindingCode.ActivateInhand);
        world.Run(Second);
        using (world.World.Enter())
        {
            Assert.True(Dm.truthy(((obj_item)me.get_active_held_item()).get_temperature()), "the welder is lit");
            foreach (var t in closet)
                t.atmos_spawn_air(Dm.text("[]=20;[]=40;TEMP=[]", GAS_PLASMA, GAS_O2, T20C));
            runtimes = world.World.RuntimeErrorCount;
        }
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Left, ClickModifiers.None));

        int x0, y0, seconds = 0;
        turf replacement = null;
        using (world.World.Enter())
            (x0, y0) = ((int)wall.x, (int)wall.y);
        for (; seconds < 120 && replacement == null; seconds++)
        {
            world.Run(Second);
            using (world.World.Enter())
                if (locate(x0, y0, 1) is var now && now != wall)
                    replacement = now;
        }
        Assert.True(replacement != null, "the plasma wall melted within 120 s");
        float first;
        using (world.World.Enter())
        {
            first = replacement.temperature;
            _output.WriteLine($"t={seconds} s: {x0},{y0} is now {DmTypes.PathOf(replacement.GetType())} at {first} K");
        }
        world.Run(10 * Second);
        using (world.World.Enter())
        {
            float air = replacement is turf_open { air: datum_gas_mixture a } ? Dm.num(a.temperature) : 0;
            _output.WriteLine($"t={seconds + 10} s: {x0},{y0} at {replacement.temperature} K, its air {air} K; listed {Dm.@in(replacement, SSair.active_super_conductivity)}; new runtimes {world.World.RuntimeErrorCount - runtimes}");
            Assert.Same(replacement, locate(x0, y0, 1));
            Assert.True(replacement.temperature > first, $"the floor conducts: {first} -> {replacement.temperature} K");
            Assert.Equal(runtimes, world.World.RuntimeErrorCount);
        }
    }
}
