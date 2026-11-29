using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV806 through a real server: stepping onto a floor puddle in shoes touches nothing; barefoot, or crawling in shoes, 1 u
/// of the mix goes onto the skin through tg's touch exposure (trans_to with TOUCH). The steps are staged moves; what is
/// tested is the puddle's answer to someone entering its tile.
/// </summary>
public class PuddleTouchGameplayTests
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    [Fact]
    public void Shoes_keep_a_step_dry_and_a_barefoot_or_crawling_step_takes_one_unit_of_the_mix()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(981, pen: false);
        using var w = b.World;
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        float Step()
        {
            using (w.World.Enter())
            {
                Waiting.NoSleep(b.Me.forceMove(locate(10, 10, 1)));
                Waiting.NoSleep(b.Me.forceMove(b.Floor));
            }
            w.Run(Second);
            using (w.World.Enter())
                return Holder(puddle).total_volume;
        }

        using (w.World.Enter())
        {
            Waiting.NoSleep(b.Me.drop_all_held_items());
            if (b.Me.shoes == null)
                Assert.True(Dm.truthy(Waiting.NoSleep(b.Me.equip_to_slot_or_del(Dm.@new<obj_item_clothing_shoes_sneakers_black>(b.Me.loc), ITEM_SLOT_FEET))));
        }
        Assert.Equal(20, Step(), 1); // in shoes: untouched

        obj_item shoes;
        using (w.World.Enter())
        {
            shoes = b.Me.shoes;
            Waiting.NoSleep(b.Me.dropItemToGround(shoes));
            Assert.Null(b.Me.shoes);
        }
        Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch, Step(), 1); // barefoot

        using (w.World.Enter())
        {
            Assert.True(Dm.truthy(Waiting.NoSleep(b.Me.equip_to_slot_or_del(Dm.@new<obj_item_clothing_shoes_sneakers_black>(b.Me.loc), ITEM_SLOT_FEET))));
            Waiting.NoSleep(b.Me.set_resting(Dm.TRUE, instant: Dm.TRUE));
        }
        w.Run(5);
        using (w.World.Enter())
            Assert.True(Dm.eq(b.Me.body_position, LYING_DOWN), "lying down");
        Assert.Equal(20 - 2 * obj_effect_decal_cleanable_mixed_spill.Touch, Step(), 1); // crawling, shoes on
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
