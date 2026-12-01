using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Xunit.Abstractions;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV846 through a real server, on the floor-puddle bench: the pen's air is removed (its windows keep it at 0 kPa) and the Chemist
/// wears an EVA suit, helmet and breath mask on an emergency oxygen tank. With <c>urc outside.fade_half_life 60</c> sent from the
/// console, a splash of orange juice onto the pen's far tile halves in a minute and puts no gas in the air.
/// </summary>
public class UrcOutsideGameplayTests(ITestOutputHelper output)
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    [Fact]
    public void G1_a_splash_on_a_breached_floor_halves_in_a_minute_with_a_60_s_half_life()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(8461, x: 12);
        using var w = b.World;
        int runtimes = w.World.RuntimeErrorCount;
        using (w.World.Enter())
        {
            foreach (var (x, y) in FloorPuddleGameplayTests.Pen.Tiles)
                ((datum_gas_mixture)((turf_open)locate(x, y, 1)).air).remove_ratio(1);
            var me = b.Me;
            if (me.wear_suit is obj_item worn)
                qdel(worn);
            Assert.True(Dm.truthy(Waiting.NoSleep(me.equip_to_slot_if_possible(Dm.@new<obj_item_clothing_suit_space_eva>(me.loc), ITEM_SLOT_OCLOTHING))));
            Assert.True(Dm.truthy(Waiting.NoSleep(me.equip_to_slot_if_possible(Dm.@new<obj_item_clothing_head_helmet_space_eva>(me.loc), ITEM_SLOT_HEAD))));
            Assert.True(Dm.truthy(Waiting.NoSleep(me.equip_to_slot_if_possible(Dm.@new<obj_item_clothing_mask_breath>(me.loc), ITEM_SLOT_MASK))));
            var tank = Dm.@new<obj_item_tank_internals_emergency_oxygen>(me.loc);
            Assert.True(Dm.truthy(Waiting.NoSleep(me.equip_to_slot_if_possible(tank, ITEM_SLOT_SUITSTORE))));
            Waiting.NoSleep(me.open_internals(tank));
            Assert.Same(tank, me.@internal);
        }
        w.Host.EnqueueConsoleLine("urc outside.fade_half_life 60");
        w.Run(Second);
        Assert.Contains("outside.fade_half_life = 60 s", w.Out.ToString());

        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash(); // combat-mode right-click on (12,10)
        // The bench lays (12,10) twice when it is the splash tile, so the tile is looked up again rather than taken from the bench.
        var floor = In(w, () => (turf_open)locate(12, 10, 1));
        var puddle = In(w, () => FloorPuddle.On(floor));
        Assert.NotNull(puddle);
        float splashed = In(w, () => Holder(puddle).total_volume);
        w.Run(64 * Second); // 65 s since the puddle was made: six fade ticks
        using (w.World.Enter())
        {
            var air = (datum_gas_mixture)floor.air;
            float left = Holder(puddle).total_volume, moles = Dm.num(air.total_moles()), kpa = Dm.num(air.return_pressure());
            output.WriteLine($"G1: splashed {splashed:0.000} u; {left:0.000} u after a minute; the tile's air {moles:0.0000} mol, {kpa:0.000} kPa (the Chemist's exhaled breath only), water vapor {Dm.num(air.moles[typeof(datum_gas_water_vapor)]):0.0000} mol");
            Assert.Equal(20, splashed, 0.01f);
            Assert.Equal(10, left, 0.2f);
            Assert.True(kpa <= UrcTunables.OutsideVacuumKpa.Value, "the tile stayed a vacuum");
            Assert.Equal(0, Dm.num(air.moles[typeof(datum_gas_water_vapor)]), 0.0001f);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            const int Ticks = 100;
            for (int i = 0; i < Ticks; i++)
                Waiting.NoSleep(UrcOutside.FadeAll(10));
            output.WriteLine($"G1: one fade tick over {UrcOutside.Watched} watched holders costs {clock.Elapsed.TotalMilliseconds * 1000 / Ticks:0.0} us");
        }
        Assert.Equal(0, w.World.RuntimeErrorCount - runtimes);
    }

    private static T In<T>(RealHeadlessWorld w, Func<T> f)
    {
        using (w.World.Enter())
            return f();
    }
}
