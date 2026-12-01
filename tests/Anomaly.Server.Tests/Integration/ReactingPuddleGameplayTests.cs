using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV801 through a real server: one player splashes two beakers onto the same floor tile and the liquids react in the puddle
/// with tg's own recipes. Vodka on orange juice makes a screwdriver a syringe draws back (drinks_alcoholic.dm:80); water on
/// potassium explodes (pyrotechnics.dm:165); electrolysis' oxygen leaves the puddle as gas (others.dm:707), and so does its
/// hydrogen (DV811).
/// </summary>
public class ReactingPuddleGameplayTests
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;
    private static float Units<T>(atom a) where T : datum_reagent => Dm.num(Holder(a).get_reagent_amount(typeof(T)));

    // The moles of a gas in the air around the bench's floor tile.
    private static float GasAround<T>(turf floor) where T : datum_gas
    {
        float total = 0;
        int fx = (int)floor.x, fy = (int)floor.y;
        for (int x = fx - 5; x <= fx + 5; x++)
            for (int y = fy - 5; y <= fy + 5; y++)
                if (Builtins.locate(x, y, floor.z) is turf_open { air: datum_gas_mixture air })
                    total += Dm.num(air.moles[typeof(T)]);
        return total;
    }

    [Fact]
    public void Vodka_splashed_on_orange_juice_makes_a_screwdriver_puddle_a_syringe_reads_back()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(951, pen: false);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        b.Beaker((typeof(datum_reagent_consumable_ethanol_vodka), 10));
        b.Splash();
        w.Run(3 * Second);
        Assert.Same(puddle, b.Puddle());
        float made;
        using (w.World.Enter())
        {
            made = Units<datum_reagent_consumable_ethanol_screwdrivercocktail>(puddle);
            // 1 vodka and 2 orange juice make 3 screwdriver; nothing is lost.
            Assert.Equal(30, made, 1);
            Assert.Equal(30, Holder(puddle).total_volume, 1);
            b.Me.set_combat_mode(Dm.FALSE);
        }
        var syringe = b.Hold(loc => Dm.@new<obj_item_reagent_containers_syringe>(loc));
        w.Run(Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Right, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
            Assert.Equal(Holder(syringe).total_volume, Units<datum_reagent_consumable_ethanol_screwdrivercocktail>(syringe), 2);
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void Water_splashed_on_potassium_explodes_on_the_floor()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(952, pen: false, x: 5, y: 4);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_potassium), 20));
        b.Splash();
        // DV839: potassium, a solid, lands as a powder pile; the water splashed on it dissolves it into a puddle, where it reacts
        using (w.World.Enter())
            Assert.Equal(20, Dm.num(((datum_reagents)PowderPile.On(b.Floor).reagents).get_reagent_amount(typeof(datum_reagent_potassium))), 4);
        float health;
        using (w.World.Enter())
            health = Dm.num(b.Me.health);
        var water = b.Beaker((typeof(datum_reagent_water), 20));
        b.Splash();
        w.Run(3 * Second);
        var left = b.Puddle();
        using (w.World.Enter())
        {
            Assert.Equal(0, Holder(water).total_volume);
            Assert.True(left == null || Units<datum_reagent_potassium>(left) == 0, "the potassium reacted");
            Assert.True(Dm.num(b.Me.health) < health, "the blast hurt the chemist beside it");
        }
    }

    [Fact]
    public void A_gas_forming_reaction_product_leaves_the_puddle_and_the_rest_stays()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(953, pen: false);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_water), 25));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        // Electrolysis: 1 liquid electricity and 5 water make 2.5 oxygen and 5 hydrogen. The electricity is added directly, as
        // anything reaching the puddle unreacted would be.
        float oxygen, hydrogen;
        using (w.World.Enter())
        {
            oxygen = GasAround<datum_gas_oxygen>(b.Floor);
            hydrogen = GasAround<datum_gas_hydrogen>(b.Floor);
            Waiting.NoSleep(Holder(puddle).add_reagent(typeof(datum_reagent_consumable_liquidelectricity), 2));
        }
        w.Run(3 * Second);
        using (w.World.Enter())
        {
            Assert.Equal(0, Units<datum_reagent_hydrogen>(puddle));
            Assert.Equal(0, Units<datum_reagent_oxygen>(puddle));
            // DEVIATION(DV811): the hydrogen leaves as gas too, at 1/20 mol a unit as the oxygen does: twice the oxygen's moles.
            float madeOxygen = GasAround<datum_gas_oxygen>(b.Floor) - oxygen, madeHydrogen = GasAround<datum_gas_hydrogen>(b.Floor) - hydrogen;
            Assert.True(madeOxygen > 0, "the oxygen left as gas");
            Assert.Equal(2 * madeOxygen, madeHydrogen, 0.01f);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
