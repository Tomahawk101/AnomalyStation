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
/// DV827 through a real server, in MetaStation's janitor closet: a chemist splashes welding fuel on the floor, where tg's fuel
/// pool keeps every unit, lights it with a welder, and sprays it out with an extinguisher, leaving the rest of the fuel.
/// </summary>
public class UrcFuelPoolGameplayTests
{
    private const int Second = 20, X = 148, Y = 107;

    private readonly ITestOutputHelper _output;

    public UrcFuelPoolGameplayTests(ITestOutputHelper output) => _output = output;

    private static float Fuel(atom pool) => QDELETED(pool) ? 0 : ((datum_reagents)pool.reagents).total_volume;

    private static bool Burning(obj_effect_decal_cleanable_fuel_pool pool)
        => !QDELETED(pool) && Dm.truthy(pool.burning) && pool.GetComponent(typeof(datum_component_urc_burning)) != null;

    private static bool Hotspot() => ((turf_open)locate(X, Y, 1)).active_hotspot != null;

    /// <summary>The player splashes a 30 u beaker of welding fuel on the floor (a right click in combat mode), then lights it with a welder.</summary>
    private obj_effect_decal_cleanable_fuel_pool SplashAndLight(UrcBurnGameplayTests.Closet c)
    {
        c.Hold(loc =>
        {
            var beaker = Dm.@new<obj_item_reagent_containers_cup_beaker>(loc);
            Waiting.NoSleep(((datum_reagents)beaker.reagents).add_reagent(typeof(datum_reagent_fuel), 30));
            return beaker;
        });
        c.Combat(true);
        Assert.True(c.Player.Session.Click(new ClickTarget(TargetKind.Turf, 0, X, Y, 1), ClickButton.Right, ClickModifiers.None));
        c.World.Run(Second);
        obj_effect_decal_cleanable_fuel_pool pool;
        using (c.World.World.Enter())
        {
            pool = Dm.each<obj_effect_decal_cleanable_fuel_pool>(locate(X, Y, 1).contents).Single();
            _output.WriteLine($"the splash left a pool of {Fuel(pool):0.###} u");
            Assert.Equal(30, Fuel(pool), 0.1f);
        }
        c.LitWelder();
        c.Use(pool);
        using (c.World.World.Enter())
            Assert.True(Burning(pool), "lit");
        return pool;
    }

    [MetaServerFact]
    public void G1_a_chemist_lights_spilled_welding_fuel_with_a_welder_and_it_burns_its_units()
    {
        using var c = new UrcBurnGameplayTests.Closet(8271, "Chemist");
        float start;
        using (c.World.World.Enter())
            start = c.Air();
        var pool = SplashAndLight(c);
        bool hotspot = false;
        for (int step = 0; step < 9 * Second; step++) // 10 s after the click: Use ran the first second
        {
            c.World.Run(1);
            using (c.World.World.Enter())
                hotspot |= Hotspot();
        }
        using (c.World.World.Enter())
        {
            _output.WriteLine($"G1: the pool holds {Fuel(pool):0.###} u after 10 s; closet air {start:0.##} -> {c.Air():0.##} K");
            Assert.True(Burning(pool), "still burning");
            Assert.True(hotspot, "a hotspot on its tile");
            Assert.InRange(Fuel(pool), 24f, 25f);
            Assert.True(c.Air() > start, "the closet warmed");
        }
        Assert.Equal(0, c.NewRuntimes);
    }

    [MetaServerFact]
    public void G2_a_chemist_sprays_a_burning_pool_out_and_its_fuel_stays()
    {
        using var c = new UrcBurnGameplayTests.Closet(8272, "Chemist");
        var pool = SplashAndLight(c);
        var extinguisher = c.Hold(loc => Dm.@new<obj_item_extinguisher>(loc));
        c.Combat(false);
        c.UseInHand();
        using (c.World.World.Enter())
            Assert.False(Dm.truthy(extinguisher.safety), "the safety is off");
        c.Use(pool);
        c.World.Run(4 * Second);
        using (c.World.World.Enter())
        {
            _output.WriteLine($"G2: burning {Burning(pool)}; fuel left {Fuel(pool):0.###} u; hotspot {Hotspot()}");
            Assert.False(Burning(pool), "out");
            Assert.True(Fuel(pool) > 0, "its fuel stays");
            Assert.False(Hotspot(), "no hotspot 4 s later");
        }
        Assert.Equal(0, c.NewRuntimes);
    }
}
