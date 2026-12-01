using Anomaly.Client.Shared;
using Anomaly.Core.DmShim;
using Anomaly.Core.Kernel;
using Anomaly.Core.Tg;
using Anomaly.Net;
using Anomaly.Protocol;
using static Anomaly.Core.Tg.Builtins;
using static Anomaly.Core.Tg.Defines;
using static Anomaly.Core.Tg.GlobalProcs;

namespace Anomaly.Server.Tests.Integration;

/// <summary>
/// DV804 through a real server: with an empty hand and combat mode off, a player left-clicks a floor puddle, kneels for two
/// seconds and swallows one 5 u gulp, as a cup's self-drink does. Moving off cancels it; a gas mask refuses it with the cup's
/// message.
/// </summary>
public class PuddleDrinkGameplayTests
{
    private const int Second = 20;

    private static datum_reagents Holder(atom a) => (datum_reagents)a.reagents;

    private static float Swallowed(mob_living_carbon_human me)
    {
        float total = Dm.num(Holder(me).get_reagent_amount(typeof(datum_reagent_consumable_orangejuice)));
        if (me.get_organ_slot(ORGAN_SLOT_STOMACH) is obj_item_organ_stomach stomach && stomach.reagents != null)
            total += Dm.num(Holder(stomach).get_reagent_amount(typeof(datum_reagent_consumable_orangejuice)));
        return total;
    }

    [Fact]
    public void An_empty_handed_click_kneels_two_seconds_and_swallows_one_gulp_from_the_puddle()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(971, pen: false);
        using var w = b.World;
        var chat = new List<string>();
        b.Player.Client.ServerTextReceived += message => chat.Add(message.Html ?? "");
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        Assert.NotNull(puddle);
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(b.Me.drop_all_held_items());
        }
        w.Run(Second);
        var click = new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16);
        Assert.True(b.Player.Session.Click(click, ClickButton.Left, ClickModifiers.None));
        w.Run(Second); // one second in: still kneeling
        using (w.World.Enter())
            Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch, Holder(puddle).total_volume, 1); // DV833: the hand touches the puddle first
        Assert.Contains(chat, line => line.Contains("You kneel down to drink from", StringComparison.Ordinal));
        w.Run(2 * Second);
        using (w.World.Enter())
        {
            Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch - FloorPuddle.Gulp, Holder(puddle).total_volume, 1); // DV833: the touch, then the gulp
            Assert.True(Swallowed(b.Me) > 0, "the gulp went into the drinker");
        }
        Assert.Contains(chat, line => line.Contains("You swallow a gulp of", StringComparison.Ordinal));

        // Moving off during the kneel cancels it: nothing is drunk.
        Assert.True(b.Player.Session.Click(click, ClickButton.Left, ClickModifiers.None));
        w.Run(10);
        using (w.World.Enter())
            Waiting.NoSleep(b.Me.forceMove(locate(10, 11, 1)));
        w.Run(3 * Second);
        using (w.World.Enter())
            Assert.Equal(20 - 2 * obj_effect_decal_cleanable_mixed_spill.Touch - FloorPuddle.Gulp, Holder(puddle).total_volume, 1); // DV833: the second click's touch; no gulp
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }

    [Fact]
    public void A_covered_mouth_refuses_the_drink_with_the_cups_message()
    {
        var b = FloorPuddleGameplayTests.Bench.Start(972, pen: false);
        using var w = b.World;
        var chat = new List<string>();
        b.Player.Client.ServerTextReceived += message => chat.Add(message.Html ?? "");
        b.Beaker((typeof(datum_reagent_consumable_orangejuice), 20));
        b.Splash();
        var puddle = b.Puddle();
        using (w.World.Enter())
        {
            b.Me.set_combat_mode(Dm.FALSE);
            Waiting.NoSleep(b.Me.drop_all_held_items());
            Assert.True(Dm.truthy(Waiting.NoSleep(b.Me.equip_to_slot_or_del(Dm.@new<obj_item_clothing_mask_gas>(b.Me.loc), ITEM_SLOT_MASK))));
        }
        w.Run(Second);
        Assert.True(b.Player.Session.Click(new ClickTarget(TargetKind.Entity, puddle.dm_id, 0, 0, 0, 16, 16), ClickButton.Left, ClickModifiers.None));
        w.Run(3 * Second);
        using (w.World.Enter())
            Assert.Equal(20 - obj_effect_decal_cleanable_mixed_spill.Touch, Holder(puddle).total_volume, 1); // DV833: the hand touches before the mask refuses
        Assert.Contains(chat, line => line.Contains("You have to remove your mask first!", StringComparison.Ordinal));
        Assert.Equal(0, w.World.RuntimeErrorCount);
    }
}
