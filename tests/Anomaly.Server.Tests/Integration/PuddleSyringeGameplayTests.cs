using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV799 through a real server: a player right-clicks a floor puddle with an empty syringe (tg's draw, syringes.dm:96).
/// The sample has the puddle's proportions, and the puddle loses exactly what the syringe took.
/// </summary>
public class PuddleSyringeGameplayTests
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;
    private static float Units<T>(atom a) where T : datum_reagent => Dm.num(Holder(a).get_reagent_amount(typeof(T)));

    [Fact]
    public void A_syringe_draws_a_sample_with_the_puddles_proportions()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(943, pen: false);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 18), (typeof(datum_reagent_consumable_limejuice), 12));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (w.World.Enter())
            b.Me.set_combat_mode(Dm.FALSE);
        var syringe = b.Hold(loc => Dm.@new<obj_item_reagent_containers_syringe>(loc));
        w.Run(Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Right, ClickModifiers.None));
        w.Run(Second);
        using (w.World.Enter())
        {
            float drawn = Holder(syringe).total_volume;
            Assert.Equal(Dm.num(syringe.amount_per_transfer_from_this), drawn);
            Assert.Equal(drawn * 0.6f, Units<datum_reagent_consumable_orangejuice>(syringe), 2);
            Assert.Equal(drawn * 0.4f, Units<datum_reagent_consumable_limejuice>(syringe), 2);
            Assert.Equal(30 - drawn, Holder(puddle).total_volume, 2);
        }
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
