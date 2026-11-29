using Anomaly.Client.Shared;
using Anomaly.Client.Shared.Tgui;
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
/// DV808 on MetaStation's janitor closet: water vapor let out of a canister condenses as water in floor puddles and none is
/// lost, and vapor condensing over a juice puddle adds water to it instead of washing it away.
/// </summary>
public class PuddleCondensationGameplayTests
{
    private const int Second = 20;

    // The closet and the corridor beside it: a box wide enough that every tile the canister's air reaches is counted.
    private const int MinX = 138, MaxX = 158, MinY = 96, MaxY = 116;

    private readonly ITestOutputHelper _output;

    public PuddleCondensationGameplayTests(ITestOutputHelper output) => _output = output;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static RealHeadlessWorld Meta(ulong seed) => new(new LoopbackOptions { Seed = seed, TimeoutSteps = 40000 },
        MapJoinTests.MapConfig("metastation", MetaServer.Folder()), strict: false);

    private static (float Water, float Vapor, int Puddles) Box()
    {
        float water = 0, vapor = 0;
        int puddles = 0;
        for (int x = MinX; x <= MaxX; x++)
            for (int y = MinY; y <= MaxY; y++)
            {
                turf t = locate(x, y, 1);
                if (FloorPuddle.On(t) is { } p && Dm.num(Holder(p).get_reagent_amount(typeof(datum_reagent_water))) is var w && w > 0)
                {
                    water += w;
                    puddles++;
                }
                if (t is turf_open { air: datum_gas_mixture air })
                    vapor += Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
            }
        return (water, vapor, puddles);
    }

    private static T In<T>(RealHeadlessWorld w, Func<T> read)
    {
        using (w.World.Enter())
            return read();
    }

    [MetaServerFact]
    public void Vapor_let_out_of_a_canister_condenses_into_puddles_and_none_is_lost()
    {
        using var world = Meta(91);
        var player = world.Join("Janitor");
        var me = (mob_living_carbon_human)world.MobOf(player);
        using (world.World.Enter())
        {
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(me.drop_all_held_items());
        }
        world.Host.EnqueueConsoleLine("spawn /obj/machinery/portable_atmospherics/canister/water_vapor 150 107 1");
        world.Run(Second);
        var canister = In(world, () => Dm.each<obj_machinery_portable_atmospherics_canister_water_vapor>(locate(150, 107, 1).contents).FirstOrDefault());
        Assert.NotNull(canister);
        int runtimes0 = world.World.RuntimeErrorCount; // MetaStation's own boot logs some; count only this test's
        float canisterBefore = In(world, () => Dm.num(canister.air_contents.moles[typeof(datum_gas_water_vapor)]));
        var before = In(world, Box);

        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Entity, canister.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        world.Run(Second);
        UiWindowState ui = Assert.Single(player.Session.Replica.UiWindows.Tgui());
        Assert.Equal("Canister", ui.Interface);
        // Just above the room's one atmosphere, so the vapor comes out without flooding the station; then the valve
        // (canister.dm ui_act "pressure" with a number, and "valve").
        Assert.True(player.Session.UiAct(ui.Window, "pressure", UiValue.ObjectOf(("pressure", UiValue.Of("103.5")))));
        world.Run(5);
        Assert.True(player.Session.UiAct(ui.Window, "valve"));
        world.Run(Second);
        Assert.True(In(world, () => Dm.truthy(canister.valve_open)), "the valve is open");
        world.Run(5 * Second);
        Assert.True(player.Session.UiAct(ui.Window, "valve")); // closed again through the window: a fixed amount let out
        world.Run(Second);
        Assert.False(In(world, () => Dm.truthy(canister.valve_open)), "the valve is closed");

        // Run until the box's vapor stops falling (after it has risen).
        float last = float.MaxValue, peak = 0;
        int still = 0, seconds = 0;
        for (; seconds < 180 && still < 5; seconds++)
        {
            world.Run(Second);
            float vapor = In(world, () => Box().Vapor);
            peak = Math.Max(peak, vapor);
            still = vapor < peak && last - vapor < 0.005f ? still + 1 : 0;
            last = vapor;
        }
        float canisterAfter = In(world, () => Dm.num(canister.air_contents.moles[typeof(datum_gas_water_vapor)]));
        var after = In(world, Box);
        float released = (canisterBefore - canisterAfter) * FloorPuddle.UnitsPerMole;
        float found = (after.Water - before.Water) + FloorPuddle.UnitsPerMole * (after.Vapor - before.Vapor);
        _output.WriteLine($"after {seconds} s: canister {canisterBefore} -> {canisterAfter} mol ({released} u); puddles with water {after.Puddles}, water {after.Water} u, vapor {after.Vapor} mol (peak {peak}); found {found} u");
        Assert.True(after.Puddles > 0, "a closet floor tile has a puddle holding water");
        Assert.Equal(released, found, 1f);
        Assert.Equal(runtimes0, world.World.RuntimeErrorCount);
    }

    [MetaServerFact]
    public void Vapor_condensing_over_a_juice_puddle_adds_water_and_does_not_wash_it_away()
    {
        using var world = Meta(92);
        var runtimes = new List<string>();
        var sink = world.World.RuntimeErrorSink;
        world.World.RuntimeErrorSink = e => { runtimes.Add(e.ToString().Split('\n')[0]); sink?.Invoke(e); };
        var player = world.Join("Chemist");
        turf tile;
        using (world.World.Enter())
        {
            var me = (mob_living_carbon_human)world.MobOf(player);
            Waiting.NoSleep(me.forceMove(locate(149, 107, 1)));
            me.set_combat_mode(Dm.TRUE);
            Waiting.NoSleep(me.drop_all_held_items());
            // 30 u, so the puddle has room for the water (a 100 u carton would fill it, and a full puddle takes no vapor).
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(me.loc);
            Waiting.NoSleep(Holder(beaker).add_reagent(typeof(datum_reagent_consumable_orangejuice), 30));
            Waiting.NoSleep(me.put_in_active_hand(beaker));
            tile = locate(148, 107, 1);
        }
        world.Run(Second);
        int runtimes0 = world.World.RuntimeErrorCount; // MetaStation's own boot logs some; count only this test's
        Assert.True(player.Session.Click(new ClickTarget(TargetKind.Turf, 0, 148, 107, 1), ClickButton.Right, ClickModifiers.None));
        world.Run(Second);
        obj_effect_decal_cleanable_mixed_spill puddle;
        float juice;
        using (world.World.Enter())
        {
            puddle = Assert.IsType<obj_effect_decal_cleanable_mixed_spill>(FloorPuddle.On(tile));
            juice = Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_consumable_orangejuice)));
            for (int x = 145; x <= 151; x++)
                for (int y = 103; y <= 109; y++)
                    if (locate(x, y, 1) is turf_open { air: datum_gas_mixture air } t)
                    {
                        float more = 0.3f - Dm.num(air.moles[typeof(datum_gas_water_vapor)]);
                        if (more > 0)
                            t.atmos_spawn_air(Dm.text("[]=[];TEMP=[]", GAS_WATER_VAPOR, more, air.temperature));
                    }
        }
        world.Run(5 * Second);
        using (world.World.Enter())
        {
            float water = QDELETED(puddle) ? 0 : Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_water)));
            _output.WriteLine($"juice {juice} u; after 5 s: puddle {(QDELETED(puddle) ? "gone" : Holder(puddle).total_volume + " u")}, water {water} u");
            Assert.False(QDELETED(puddle), "the puddle was not washed away");
            Assert.Same(puddle, FloorPuddle.On(tile));
            Assert.Equal(juice, Dm.num(Holder(puddle).get_reagent_amount(typeof(datum_reagent_consumable_orangejuice))), 1);
            Assert.True(water > 0, "condensed water joined the puddle");
        }
        _output.WriteLine("runtimes: " + string.Join(" | ", runtimes));
        Assert.Equal(runtimes0, world.World.RuntimeErrorCount);
    }
}
